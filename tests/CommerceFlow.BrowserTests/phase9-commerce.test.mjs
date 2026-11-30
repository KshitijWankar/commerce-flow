import {test,before,after} from 'node:test';
import assert from 'node:assert/strict';
import {chromium} from 'playwright-core';
import {randomBytes,randomUUID} from 'node:crypto';
import {readFile,writeFile,rename,mkdir} from 'node:fs/promises';
import {join} from 'node:path';
import {setTimeout as delay} from 'node:timers/promises';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
import {waitForOrderPhase} from './order-phase-polling.mjs';
import {selectCatalogVariant} from './variant-selection.mjs';
const base=process.env.CF_P9_BROWSER_URL,output=process.env.CF_BROWSER_ARTIFACTS;
assert.equal(new URL(base).href,'https://localhost:18897/');assert.ok(output);
const trace=process.env.CF_P9_TRACE_ID;assert.match(trace,/^[a-f0-9]{32}$/);
let browser;const completed=[],orders=[];
before(async()=>{await mkdir(output,{recursive:true});browser=await chromium.launch({headless:true,...(process.env.CF_BROWSER_CHANNEL?{channel:process.env.CF_BROWSER_CHANNEL}:{})});});
after(async()=>{await browser?.close();if(completed.length===3)await writeFile(join(output,'phase9-browser-verification.json'),JSON.stringify({Passed:true,Cases:completed,Orders:orders,CompletedAtUtc:new Date().toISOString()},null,2));});
const form=(p,action)=>p.locator('form[action*="/'+action+'"]');
async function go(p,path,status=200){const response=await p.goto(path,{waitUntil:'domcontentloaded'});assert.equal(response.status(),status);}
async function submit(p,f,name){await Promise.all([p.waitForEvent('domcontentloaded'),f.getByRole('button',{name,exact:true}).click()]);}
async function context(){return await browser.newContext({baseURL:base,ignoreHTTPSErrors:true,extraHTTPHeaders:{traceparent:'00-'+trace+'-1234567890abcdef-01'}});}
async function login(p,email,password){await go(p,'/Account/Login');await p.getByLabel('Email address',{exact:true}).fill(email);await p.getByLabel('Password',{exact:true}).fill(password);await submit(p,form(p,'Login'),'Sign in');assert.equal(new URL(p.url()).pathname,'/Account');assert.equal(new URL(p.url()).port,'18897');}
async function customer(){const c=await context(),p=await c.newPage();const email='phase9-'+randomBytes(8).toString('hex')+'@example.test',password='FixtureOnly!'+randomBytes(16).toString('hex')+'a9';await go(p,'/Account/Register');await p.getByLabel('Email address',{exact:true}).fill(email);await p.getByLabel('Password (12+ characters)',{exact:true}).fill(password);await p.getByLabel('Confirm password',{exact:true}).fill(password);await submit(p,form(p,'Register'),'Create your account');await login(p,email,password);return {c,p};}
async function checkout(p){
 const product='20000000-0000-0000-0000-000000000001',variant='30000000-0000-0000-0000-000000000001';
 const response=await p.request.get('/api/v1/catalog/products/'+product);assert.equal(response.status(),200);const data=await response.json();const offer=data.variants.find(x=>x.id===variant);assert.ok(offer.available>0);
 await go(p,'/Catalog/Details/'+product);const f=form(p,'Add');await selectCatalogVariant(f.getByLabel('Choose an option'),variant,offer.name,offer.price.toLocaleString('en-IN',{minimumFractionDigits:2,maximumFractionDigits:2}));await f.getByLabel('Quantity',{exact:true}).fill('1');await submit(p,f,'Add to cart');
 await p.getByRole('link',{name:'Continue to checkout',exact:true}).click();
 for(const [label,value] of [['Recipient','Fixture'],['Address line 1','42 Test Road'],['City','Pune'],['State or region','MH'],['Postal code','411001'],['Country code','IN']])await p.getByLabel(label,{exact:true}).fill(value);
 await submit(p,form(p,'Checkout'),'Place pending order');assert.match(new URL(p.url()).pathname,/^\/DistributedStore\/Order\/[a-f0-9-]+$/i);assert.equal(new URL(p.url()).port,'18897');return new URL(p.url()).pathname.split('/').at(-1);
}
async function phase(p,id,state){await waitForOrderPhase(p,id,state);await go(p,'/DistributedStore/Order/'+id);assert.equal(await p.locator('[data-phase]').getAttribute('data-phase'),state);}
async function pay(p,outcome){await form(p,'Payment').getByLabel('Payment outcome').selectOption(outcome);await submit(p,form(p,'Payment'),'Run simulation');}
async function until(condition,timeout=60000){const end=Date.now()+timeout;while(Date.now()<end){if(await condition())return;await delay(Math.min(200,Math.max(1,end-Date.now())));}assert.fail('Condition did not become true before its bounded deadline.');}
async function notification(p){let count=0;await until(async()=>{const r=await p.request.get('/Notifications/Count',{maxRedirects:0});assert.equal(r.status(),200);count=(await r.json()).unread;return count>0;});return count;}
async function control(action){
 const id=randomUUID(),nonce=process.env.CF_P9_CONTROL_NONCE;assert.match(nonce,/^[a-f0-9]{32}$/);
 const path=join(output,'control.request.json'),temporary=path+'.'+id;await writeFile(temporary,JSON.stringify({Id:id,Nonce:nonce,Action:action}));await rename(temporary,path);
 let ack;await until(async()=>{try{ack=JSON.parse((await readFile(join(output,'control.ack.json'),'utf8')).replace(/^\uFEFF/,''));return ack.Id===id;}catch(e){if(e.code==='ENOENT')return false;throw e;}},30000);assert.equal(ack.Passed,true);return ack;
}
async function docker(action,kind){
 const project=kind==='redis'?process.env.CF_TEST_REDIS_PROJECT:process.env.CF_TEST_BROKER_PROJECT;
 assert.match(project,kind==='redis'?/^cfphase9-[a-f0-9]{32}$/:/^cfphase8-[a-f0-9]{32}$/);
 const container=project+'-'+(kind==='redis'?'redis':'rabbitmq')+'-1';
 const {stdout}=await promisify(execFile)('docker',['inspect','--format','{{index .Config.Labels "com.docker.compose.project"}}',container],{timeout:10000,windowsHide:true});assert.equal(stdout.trim(),project);
 await promisify(execFile)('docker',[action,container],{timeout:30000,windowsHide:true});
}

test('Phase9 gateway checkout emits an owned durable notification and a real empty SignalR hint',{timeout:150000},async()=>{
 const a=await customer();let observer,foreign;
 try{
  observer=await a.c.newPage();const hints=[];let liveSocket;observer.on('websocket',ws=>{liveSocket=ws;});observer.on('websocket',ws=>ws.on('framereceived',frame=>{
   if(typeof frame.payload==='string')for(const text of frame.payload.split('\u001e').filter(Boolean)){try{const message=JSON.parse(text);if(message.target==='refresh'){assert.deepEqual(message.arguments,[]);hints.push(message);}}catch(e){if(e instanceof SyntaxError)continue;throw e;}}
  }));
  await go(observer,'/Notifications');await observer.locator('[data-notification-badge][data-connection="connected"]').waitFor();
  const id=await checkout(a.p);await phase(a.p,id,'AwaitingPayment');await pay(a.p,'Success');await phase(a.p,id,'Confirmed');await notification(a.p);await until(()=>hints.length>0);
  await go(observer,'/Notifications');const card=observer.locator('article[data-notice-id]').filter({hasText:'Confirmed'}).first();await card.waitFor();const noticeId=await card.getAttribute('data-notice-id');
  const noCsrf=await observer.request.post('/Notifications/Read',{form:{id:noticeId}});assert.equal(noCsrf.status(),400);
  foreign=await customer();await go(foreign.p,'/Notifications');const token=await foreign.p.locator('form[action="/Account/Logout"] input[name="__RequestVerificationToken"]').inputValue();
  const hidden=await foreign.p.request.post('/Notifications/Read',{form:{id:noticeId,__RequestVerificationToken:token},maxRedirects:0});assert.equal(hidden.status(),404);
  const internal=await a.p.request.post('/internal/v1/notification-hints',{data:{recipientId:randomUUID(),audience:'customer'}});assert.equal(internal.status(),404);
  await submit(observer,card.locator('form'),'Mark as read');assert.ok((await observer.locator('body').innerText()).includes('Read'));
  await go(a.p,'/Catalog?search='+encodeURIComponent(process.env.CF_P9_CANARY));
  assert.ok(liveSocket&&!liveSocket.isClosed());await submit(a.p,form(a.p,'Logout'),'Sign out');await until(()=>liveSocket.isClosed());
  orders.push({OrderId:id,State:'Confirmed'});completed.push('phase9-gateway-notification-hint-ownership-csrf');
 }finally{await foreign?.c.close();await a.c.close();}
});

test('Phase9 notification outage retains committed work across an owned service process restart',{timeout:180000},async()=>{
 const a=await customer();let stopped=false;
 try{
  const down=await control('stop-notifications');stopped=true;
  const id=await checkout(a.p);await phase(a.p,id,'AwaitingPayment');await pay(a.p,'Success');await phase(a.p,id,'Confirmed');
  const unavailable=await a.p.request.get('/Notifications',{maxRedirects:0});assert.equal(unavailable.status(),503);
  const up=await control('start-notifications');stopped=false;assert.notEqual(up.ProcessId,down.ProcessId);
  await notification(a.p);await go(a.p,'/Notifications');assert.ok((await a.p.locator('body').innerText()).includes('Confirmed'));
  await phase(a.p,id,'Confirmed');orders.push({OrderId:id,State:'Confirmed',RestartRecovered:true});completed.push('phase9-durable-notification-process-restart');
 }finally{if(stopped)await control('start-notifications');await a.c.close();}
});

test('Phase9 gateway durably accepts during broker and Redis interruption then compensates safely',{timeout:180000},async()=>{
 const a=await customer();let paused=false,redisStopped=false,telemetryStopped=false;
 try{
  await docker('pause','broker');paused=true;await docker('stop','redis');redisStopped=true;await control('stop-telemetry');telemetryStopped=true;
  const id=await checkout(a.p);assert.equal(await a.p.locator('[data-phase]').getAttribute('data-phase'),'Reserving');
  await control('start-telemetry');telemetryStopped=false;await docker('start','redis');redisStopped=false;await docker('unpause','broker');paused=false;
  await phase(a.p,id,'AwaitingPayment');await pay(a.p,'Failure');await phase(a.p,id,'Failed');await notification(a.p);
  const admin=await context();try{const p=await admin.newPage();await login(p,process.env.CF_BROWSER_ADMIN_EMAIL,process.env.CF_BROWSER_ADMIN_PASSWORD);await go(p,'/Monitoring');assert.ok((await p.locator('body').innerText()).includes('Durable acceptance'));}finally{await admin.close();}
  orders.push({OrderId:id,State:'Failed',BrokerAndCacheRecovered:true});completed.push('phase9-gateway-cache-broker-compensation-recovery');
 }finally{if(telemetryStopped)await control('start-telemetry');if(paused)await docker('unpause','broker');if(redisStopped)await docker('start','redis');await a.c.close();}
});
