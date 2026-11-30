import {assertOrderHidden} from './order-access-denial.mjs';
import {waitForOrderPhase} from './order-phase-polling.mjs';
import {selectCatalogVariant} from './variant-selection.mjs';
import {test,before,after} from 'node:test';
import assert from 'node:assert/strict';
import {chromium} from 'playwright-core';
import {mkdir,writeFile} from 'node:fs/promises';
import {join} from 'node:path';
import {randomBytes} from 'node:crypto';
import {execFile} from 'node:child_process';
import {promisify} from 'node:util';
const base=process.env.CF_BROWSER_URL,output=process.env.CF_BROWSER_ARTIFACTS;
assert.ok(base&&output);
const securedDemo=process.env.CF_BROWSER_SECURED_DEMO==='true';
const secrets=new Set([process.env.CF_BROWSER_ADMIN_PASSWORD].filter(Boolean));
const scrub=value=>{let text=String(value);for(const secret of secrets)text=text.split(secret).join('[redacted]');return text.replace(/((?:set-cookie|cookie|authorization):)[^\r\n]*/gi,'$1 [redacted]');};
// Fixture-only exception: Node's associated APIRequestContext does not inherit
// Windows/Edge's development-certificate trust. Never apply this to production
// clients or permit this context to target an operator-supplied remote origin.
assert.equal(new URL(base).href,securedDemo?'https://localhost:7443/':'https://localhost:18896/','The isolated HTTPS fixture origin is required.');
const localContext=viewport=>browser.newContext({baseURL:base,ignoreHTTPSErrors:!securedDemo,...(viewport?{viewport}:{})});
const product='20000000-0000-0000-0000-000000000001';
const variant='30000000-0000-0000-0000-000000000001';
const stage=process.env.CF_DISTRIBUTED_BROWSER_STAGE||'All';
assert.ok(['All','Representative','Remaining'].includes(stage),'Unknown distributed browser stage.');
const representativeName='Distributed browser confirmation, exact refund, CSRF and customer ownership';
const expectedCount=stage==='All'?5:stage==='Representative'?1:4;
function scenario(name,options,body){
  if(stage==='Representative'&&name!==representativeName)return;
  if(stage==='Remaining'&&name===representativeName)return;
  test(name,options,async context=>{try{await body(context);}catch(error){throw new Error(scrub(error.stack||error));}});
}
const completed=[];let browser;
before(async()=>{await mkdir(output,{recursive:true});browser=await chromium.launch({headless:true,...(securedDemo?{slowMo:300}:{}),...(process.env.CF_BROWSER_CHANNEL?{channel:process.env.CF_BROWSER_CHANNEL}:{})});});
after(async()=>{await browser?.close();if(completed.length===expectedCount)await writeFile(join(output,stage==='All'?'distributed-browser-verification.json':'distributed-browser-'+stage.toLowerCase()+'.json'),JSON.stringify({Passed:true,Stage:stage,Cases:completed,CompletedAtUtc:new Date().toISOString()},null,2));});
const form=(p,action)=>p.locator('form[action*="/'+action+'"]');
async function go(p,path,status=200){const r=await p.goto(path,{waitUntil:'domcontentloaded'});assert.equal(r.status(),status);}
async function submit(p,f,name){await Promise.all([p.waitForEvent('domcontentloaded'),f.getByRole('button',{name,exact:true}).click()]);}
async function login(p,email,password){await go(p,'/Account/Login');await p.getByLabel('Email address',{exact:true}).fill(email);await p.getByLabel('Password',{exact:true}).fill(password);await submit(p,form(p,'Login'),'Sign in');assert.equal(new URL(p.url()).pathname,'/Account');}
async function customer(){const context=await localContext({width:1280,height:900}),p=await context.newPage();const password='BrowserOnly!'+randomBytes(16).toString('hex')+'a9',email='distributed-'+randomBytes(8).toString('hex')+'@example.test';await go(p,'/Account/Register');await p.getByLabel('Email address',{exact:true}).fill(email);await p.getByLabel('Password (12+ characters)',{exact:true}).fill(password);await p.getByLabel('Confirm password',{exact:true}).fill(password);await submit(p,form(p,'Register'),'Create your account');await login(p,email,password);await context.tracing.start({screenshots:true,snapshots:true});return {context,p};}
async function phase(p,id,expected,timeout=60000){
  await waitForOrderPhase(p,id,expected,{timeout});
  await go(p,'/DistributedStore/Order/'+id);
  assert.equal(await p.locator('[data-phase]').getAttribute('data-phase'),expected);
}
async function prepareCheckout(p,productId=product,variantId=variant){
  await go(p,'/Catalog/Details/'+productId);const f=form(p,'Add');const select=f.getByLabel('Choose an option');
  await select.waitFor({state:'visible'});
  const api=new URL(process.env.CF_BROWSER_API_URL);assert.ok(['localhost','127.0.0.1'].includes(api.hostname));
  const response=await p.request.get(new URL('api/v1/catalog/products/'+productId,api).toString());assert.equal(response.status(),200);
  const productData=await response.json();const offer=productData.variants.find(item=>item.id===variantId);
  assert.ok(offer,'The selected persisted variant must exist in the real catalog API.');assert.ok(offer.available>0,'The catalog must report availability before adding.');
  await selectCatalogVariant(select,variantId,offer.name,offer.price.toLocaleString('en-IN',{minimumFractionDigits:2,maximumFractionDigits:2}));await f.getByLabel('Quantity',{exact:true}).fill('1');await submit(p,f,'Add to cart');assert.equal(new URL(p.url()).pathname,'/DistributedStore/Cart');
  await p.getByRole('link',{name:'Continue to checkout',exact:true}).click();await p.getByLabel('Recipient',{exact:true}).fill('Distributed fixture');await p.getByLabel('Address line 1',{exact:true}).fill('42 Test Road');await p.getByLabel('City',{exact:true}).fill('Pune');await p.getByLabel('State or region',{exact:true}).fill('MH');await p.getByLabel('Postal code',{exact:true}).fill('411001');await p.getByLabel('Country code',{exact:true}).fill('IN');}
async function place(p){await submit(p,form(p,'Checkout'),'Place pending order');assert.match(new URL(p.url()).pathname,/^\/DistributedStore\/Order\/[a-f0-9-]+$/i);return new URL(p.url()).pathname.split('/').at(-1);
}
async function checkout(p){await prepareCheckout(p);return await place(p);}
async function payment(p,outcome,settle=false){await form(p,'Payment').getByLabel('Payment outcome').selectOption(outcome);await submit(p,form(p,'Payment'),settle?'Settle simulated payment':'Run simulation');}
async function finish(f,name,ok){await f.context.tracing.stop({path:join(output,name+'.trace.zip')});await f.context.close();if(ok)completed.push(name);}
async function broker(action){
 assert.ok(['pause','unpause'].includes(action));const project=process.env.CF_TEST_BROKER_PROJECT,container=process.env.CF_TEST_BROKER_CONTAINER;
 assert.match(project||'',securedDemo?/^commerceflow-acceptance-[a-f0-9]{32}$/:/^cfphase8-[a-f0-9]{32}$/);assert.equal(container,project+'-rabbitmq-1');
 const inspected=await promisify(execFile)('docker',['inspect','--format','{{json .Config.Labels}}',container],{timeout:30000,windowsHide:true});
 const labels=JSON.parse(inspected.stdout);assert.equal(labels['com.docker.compose.project'],project);assert.equal(labels['com.docker.compose.service'],'rabbitmq');
 await promisify(execFile)('docker',[action,container],{timeout:30000,windowsHide:true});
}
scenario('Distributed browser confirmation, exact refund, CSRF and customer ownership',{timeout:150000},async()=>{
 const f=await customer();let ok=false;
 try{const id=await checkout(f.p);await phase(f.p,id,'AwaitingPayment');const noCsrf=await f.p.request.post('/DistributedStore/Payment',{form:{id,key:'forged-without-csrf',outcome:'Success'}});assert.equal(noCsrf.status(),400);await payment(f.p,'Success');await phase(f.p,id,'Confirmed');await f.p.screenshot({path:join(output,'distributed-confirmed.png'),fullPage:true});
 const other=await localContext();try{const anonymous=await other.request.get('/DistributedStore/Status/'+id,{maxRedirects:0});assert.equal(anonymous.status(),302);}finally{await other.close();}
 const foreign=await customer();try{await assertOrderHidden(foreign.p,id);await go(foreign.p,'/DistributedAdmin',403);}finally{await finish(foreign,'ownership-probe',false);}
 await form(f.p,'Cancel').getByLabel('Reason',{exact:true}).fill('Browser full refund');await submit(f.p,form(f.p,'Cancel'),'Refund full amount');await phase(f.p,id,'Refunded');await go(f.p,'/DistributedStore/Orders');assert.ok((await f.p.locator('body').innerText()).includes('Refunded'));ok=true;
 }finally{await finish(f,'distributed-confirm-refund-ownership',ok);}
});
scenario('Distributed browser decline compensation and pending settlement',{timeout:150000},async()=>{
 const f=await customer();let ok=false;try{const declined=await checkout(f.p);await phase(f.p,declined,'AwaitingPayment');await payment(f.p,'Failure');await phase(f.p,declined,'Failed');const pending=await checkout(f.p);await phase(f.p,pending,'AwaitingPayment');await payment(f.p,'Pending');await phase(f.p,pending,'PaymentPending');await payment(f.p,'Success',true);await phase(f.p,pending,'Confirmed');await f.p.screenshot({path:join(output,'distributed-settled.png'),fullPage:true});ok=true;}finally{await finish(f,'distributed-decline-and-settle',ok);}
});
scenario('Distributed browser broker interruption, durable recovery and administration',{timeout:150000},async()=>{
 const f=await customer();let paused=false,ok=false;let admin;
 try{await broker('pause');paused=true;const id=await checkout(f.p);assert.equal(await f.p.locator('[data-phase]').getAttribute('data-phase'),'Reserving');await broker('unpause');paused=false;await phase(f.p,id,'AwaitingPayment');await payment(f.p,'Success');await phase(f.p,id,'Confirmed');
 admin=await localContext();const p=await admin.newPage();await login(p,process.env.CF_BROWSER_ADMIN_EMAIL,process.env.CF_BROWSER_ADMIN_PASSWORD);await go(p,'/DistributedAdmin/Stock/'+variant);await p.getByLabel('Available stock adjustment').fill('1');await p.getByLabel('Reason',{exact:true}).fill('Browser owned inventory adjustment');await submit(p,form(p,'Adjust'),'Save stock change');assert.equal(await p.getByRole('heading',{name:'Stock management',exact:true}).count(),1);assert.ok((await p.locator('body').innerText()).includes('Browser owned inventory adjustment'));
 await go(p,'/DistributedAdmin/Order/'+id);await p.getByLabel('Fulfillment',{exact:true}).selectOption('Process');await submit(p,form(p,'Fulfill'),'Apply fulfillment');assert.equal(await p.getByRole('heading',{name:'Processing',exact:true}).count(),1);await go(p,'/DistributedAdmin/Messages');await go(p,'/DistributedAdmin');await p.screenshot({path:join(output,'distributed-admin.png'),fullPage:true});ok=true;
 }finally{if(paused)await broker('unpause');await admin?.close();await finish(f,'distributed-broker-recovery-administration',ok);}
});

scenario('Distributed browser last-unit contention and cancellation restores availability',{timeout:180000},async()=>{
 const a=await customer(),b=await customer();let ok=false;
 try{await Promise.all([prepareCheckout(a.p,'20000000-0000-0000-0000-000000000003','30000000-0000-0000-0000-000000000003'),prepareCheckout(b.p,'20000000-0000-0000-0000-000000000003','30000000-0000-0000-0000-000000000003')]);const ids=await Promise.all([place(a.p),place(b.p)]);
 await Promise.all([waitForOrderPhase(a.p,ids[0],['AwaitingPayment','Failed']),waitForOrderPhase(b.p,ids[1],['AwaitingPayment','Failed'])]);
 const states=await Promise.all([a.p.request.get('/DistributedStore/Status/'+ids[0]).then(r=>r.json()),b.p.request.get('/DistributedStore/Status/'+ids[1]).then(r=>r.json())]);assert.deepEqual(states.map(x=>x.phase).sort(),['AwaitingPayment','Failed']);const winner=states[0].phase==='AwaitingPayment'?a:b,index=winner===a?0:1;await phase(winner.p,ids[index],'AwaitingPayment');await form(winner.p,'Cancel').getByLabel('Reason',{exact:true}).fill('Release last unit after contention');await submit(winner.p,form(winner.p,'Cancel'),'Cancel order');await phase(winner.p,ids[index],'Cancelled');ok=true;
 }finally{await finish(a,'distributed-last-unit-contention',ok);await finish(b,'contention-second-customer',false);}
});
scenario('Distributed browser persisted reservation expiry restores a pending order without charging',{timeout:210000},async()=>{
 const f=await customer();let ok=false;try{const id=await checkout(f.p);await phase(f.p,id,'AwaitingPayment');await payment(f.p,'Pending');await phase(f.p,id,'PaymentPending');const status=await f.p.request.get('/DistributedStore/Status/'+id);assert.equal(status.status(),200);const accepted=await status.json();const remaining=new Date(accepted.expiresAtUtc).getTime()-Date.now();assert.ok(remaining>0&&remaining<=120000,'Fixture deadline must be persisted and server controlled.');await phase(f.p,id,'Failed',remaining+45000);assert.equal(await form(f.p,'Payment').count(),0);await f.p.screenshot({path:join(output,'distributed-expired.png'),fullPage:true});ok=true;}finally{await finish(f,'distributed-pending-expiry',ok);}
});
