import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { chromium } from 'playwright-core';
import { selectCatalogVariant } from './variant-selection.mjs';
import {submitCommerceForm,pageEvidence,inspectSeededKeyboard} from './commerce-browser-evidence.mjs';
import { mkdir, writeFile, readdir, readFile, stat, unlink } from 'node:fs/promises';
import { join } from 'node:path';
import { randomBytes } from 'node:crypto';
import { execFile } from 'node:child_process';
import { promisify } from 'node:util';

const base = process.env.CF_BROWSER_URL;
const output = process.env.CF_BROWSER_ARTIFACTS;
assert.ok(base && output, 'Browser fixture URL and artifact directory are required.');
assert.ok(new URL(base).protocol==='https:' && ['localhost','127.0.0.1'].includes(new URL(base).hostname),'Browser acceptance must target its local HTTPS fixture.');
const nonce = randomBytes(6).toString('hex');
const password = 'BrowserOnly!' + randomBytes(20).toString('hex') + 'a9';
const changedPassword = 'ChangedOnly!' + randomBytes(20).toString('hex') + 'a9';
const buyerEmail = 'browser-' + nonce + '@example.test';
const secrets = new Set([password, changedPassword, process.env.CF_BROWSER_ADMIN_PASSWORD].filter(Boolean));
const scrub = value => { let text=String(value); for(const secret of secrets) text=text.split(secret).join('[redacted]'); return text.replace(/((?:set-cookie|cookie|authorization):)[^\r\n]*/gi,'$1 [redacted]'); };
const selection=process.env.CF_BROWSER_COMMERCE_SELECTION||'All';
assert.ok(['All','Affected','Administrator'].includes(selection),'Unknown commerce test selection.');
const affectedNames=['Complete administrator and customer workflows use real APIs and SQL','Mobile catalog, navigation and accessibility baseline'];
const commerceTest=(name,options,body)=>{if(selection==='All'||selection==='Affected'&&affectedNames.includes(name)||selection==='Administrator'&&name===affectedNames[0])test(name,options,body);};
const completed = [];
let browser;
let productId;
let selectedVariantId;
let registrationAttempt=0;
let loginAttempt=0;
const slug='browser-product-'+nonce;
const sku='BROWSER-'+nonce;

before(async () => {
  await mkdir(output,{recursive:true});
  browser=await chromium.launch({headless:true,...(process.env.CF_BROWSER_SECURED_DEMO==='true'?{slowMo:300}:{}),...(process.env.CF_BROWSER_CHANNEL?{channel:process.env.CF_BROWSER_CHANNEL}:{})});
});
after(async () => {
  await browser?.close();
  if(completed.length===(selection==='Administrator'?1:selection==='Affected'?2:['6','7','8','9'].includes(process.env.CF_BROWSER_PHASE)?4:2)) await writeFile(join(output,selection==='Administrator'?'commerce-administrator-verification.json':selection==='Affected'?'commerce-affected-verification.json':'browser-verification.json'),JSON.stringify({
    Passed:true, Selection:selection, Cases:completed, Screenshots:['admin-overview.png','customer-order.png',...(selection==='Administrator'?[]:['mobile-catalog.png']),...(selection==='All'&&['6','7','8','9'].includes(process.env.CF_BROWSER_PHASE)?['phase6-last-unit-recovery.png','phase6-price-review.png']:[])],
    Browser:process.env.CF_BROWSER_CHANNEL||'chromium',CompletedAtUtc:new Date().toISOString()
  },null,2));
});
if(process.env.CF_BROWSER_SECURED_DEMO==='true') assert.equal(new URL(base).href,'https://localhost:7443/','Packaged TLS verification targets only the owned local ingress.');
const context = viewport => browser.newContext({baseURL:base,ignoreHTTPSErrors:process.env.CF_BROWSER_SECURED_DEMO!=='true',viewport});
async function go(page,path){ const response=await page.goto(path,{waitUntil:'domcontentloaded'}); assert.equal(response.status(),200); }
async function submit(page,form,name){return await submitCommerceForm(page,form,name);}
const form = (page,action) => page.locator('form[action*="/'+action+'"]');
async function login(page,email,secret){
  await go(page,'/Account/Login');
  await page.getByLabel('Email address',{exact:true}).fill(email);
  await page.getByLabel('Password',{exact:true}).fill(secret);
  const result=await submit(page,form(page,'Login'),'Sign in');
  const label='login-'+(++loginAttempt);
  const cookie= (await page.context().cookies(base)).find(c=>c.name==='__Host-CommerceFlow');
  await writeFile(join(output,label+'-result.json'),JSON.stringify({...result,finalPath:new URL(page.url()).pathname,sessionCookiePresent:!!cookie,secure:cookie?.secure??null,httpOnly:cookie?.httpOnly??null,sameSite:cookie?.sameSite??null},null,2));
  if(new URL(page.url()).pathname!=='/Account')await pageEvidence(page,output,label+'-failure');
  assert.equal(new URL(page.url()).pathname,'/Account');
  assert.equal(result.status,302);assert.equal(result.redirectPath,'/Account');
  assert.ok(cookie?.secure&&cookie?.httpOnly,'Login must establish the secure HttpOnly fixture session.');
}
async function register(page,email){
  const label='registration-'+(++registrationAttempt);
  await go(page,'/Account/Register');
  await page.getByLabel('Email address',{exact:true}).fill(email);
  await page.getByLabel('Password (12+ characters)',{exact:true}).fill(password);
  await page.getByLabel('Confirm password',{exact:true}).fill(password);
  const result=await submit(page,form(page,'Register'),'Create your account');
  if(new URL(page.url()).pathname!=='/Account/Login')await pageEvidence(page,output,label+'-failure');
  await writeFile(join(output,label+'-result.json'),JSON.stringify({...result,finalPath:new URL(page.url()).pathname},null,2));
  assert.equal(new URL(page.url()).pathname,'/Account/Login','Registration must redirect to /Account/Login after successful API acceptance.');
  assert.equal(result.status,302);assert.equal(result.redirectPath,'/Account/Login');
  await login(page,email,password);
}
async function accessibleForms(page){
  const missing=await page.locator('input:not([type="hidden"]):not([type="submit"]),select,textarea').evaluateAll(nodes =>
    nodes.filter(node=>!node.labels?.length && !node.getAttribute('aria-label') && !node.getAttribute('aria-labelledby')).map(node=>node.name));
  assert.deepEqual(missing,[],'All visible form controls must have an accessible name.');
}
async function buy(page,outcome){
  await go(page,'/Catalog/Details/'+productId);
  const select=form(page,'Add').getByLabel('Choose an option');
  const apiUrl=new URL(process.env.CF_BROWSER_API_URL);
  assert.ok(['localhost','127.0.0.1'].includes(apiUrl.hostname),'Catalog evidence must use the local API fixture.');
  const response=await page.request.get(new URL('api/v1/catalog/products/'+productId,apiUrl).toString());
  assert.equal(response.status(),200);
  const catalog=await response.json();
  const options=await select.locator('option').evaluateAll(nodes=>nodes.map(node=>({value:node.value,label:node.textContent,disabled:node.disabled})));
  await writeFile(join(output,'catalog-variant-selection.json'),JSON.stringify({productId,expectedVariantId:selectedVariantId,catalog,options},null,2));
  const offer=catalog.variants.find(value=>value.id===selectedVariantId);
  assert.ok(offer,'The edited variant must be present in the public API.');
  assert.equal(offer.name,'Browser variant '+nonce);
  assert.equal(offer.price,44);
  assert.ok(offer.available>0,'The public API must report stock for the selected variant.');
  await selectCatalogVariant(select,selectedVariantId,'Browser variant '+nonce,'44.00');
  await form(page,'Add').getByLabel('Quantity',{exact:true}).fill('1');
  await submit(page,form(page,'Add'),'Add to cart');
  assert.equal(new URL(page.url()).pathname,'/Store/Cart');
  // Exercise a versioned cart edit in the browser.
  await form(page,'Quantity').getByLabel('Quantity',{exact:true}).fill('2');
  await submit(page,form(page,'Quantity'),'Update quantity');
  await form(page,'Quantity').getByLabel('Quantity',{exact:true}).fill('1');
  await submit(page,form(page,'Quantity'),'Update quantity');
  await page.getByRole('link',{name:'Continue to checkout',exact:true}).click();
  await page.getByRole('heading',{name:'Shipping information',exact:true}).waitFor();
  await accessibleForms(page);
  await page.getByLabel('Full name',{exact:true}).fill('Browser Customer');
  await page.getByLabel('Street address',{exact:true}).fill('12 Demonstration Road');
  await page.getByLabel('City',{exact:true}).fill('Pune');
  await page.getByLabel('State or region',{exact:true}).fill('Maharashtra');
  await page.getByLabel('Postal code',{exact:true}).fill('411001');
  await page.getByLabel('Country code (two uppercase letters)',{exact:true}).fill('IN');
  await submit(page,form(page,'Checkout'),'Place order');
  const id=new URL(page.url()).pathname.split('/').pop();
  assert.match(id,/^[0-9a-f-]{36}$/i);
  if(outcome==='CancelUnpaid') return id;
  await page.getByLabel('Payment outcome',{exact:true}).selectOption(outcome);
  await submit(page,form(page,'Payment'),'Run simulation');
  await page.getByRole('heading',{name:outcome==='Success'?'Confirmed':outcome==='Failure'?'Failed':'PaymentPending',exact:true}).waitFor();
  return id;
}

commerceTest('Complete administrator and customer workflows use real APIs and SQL', {timeout:600000}, async () => {
  const adminContext=await context({width:1440,height:1000});
  const buyerContext=await context({width:1280,height:900});
  const otherContext=await context({width:1000,height:800});
  const admin=await adminContext.newPage(), buyer=await buyerContext.newPage(), other=await otherContext.newPage();
  const errors=[];
  for(const page of [admin,buyer,other]) page.on('pageerror',error=>errors.push(scrub(error.message)));
  try{
    await login(admin,process.env.CF_BROWSER_ADMIN_EMAIL,process.env.CF_BROWSER_ADMIN_PASSWORD);
    await go(admin,'/AdminManage/CreateCategory');
    await admin.getByLabel('Category name',{exact:true}).fill('Browser category '+nonce);
    await admin.getByLabel('Stable URL slug',{exact:true}).fill('browser-category-'+nonce);
    await submit(admin,form(admin,'CreateCategory'),'Create category');
    await admin.getByRole('link',{name:'Browser category '+nonce,exact:true}).waitFor();
    await go(admin,'/AdminManage/CreateProduct');
    await admin.getByLabel('Category',{exact:true}).selectOption({label:'Browser category '+nonce});
    await admin.getByLabel('Name',{exact:true}).fill('Browser product '+nonce);
    await admin.getByLabel('Slug',{exact:true}).fill(slug);
    await admin.getByLabel('Sku',{exact:true}).fill(sku);
    await admin.getByLabel('Description',{exact:true}).fill('Created through the real administrator browser workflow.');
    await admin.getByLabel('Unit price (INR)',{exact:true}).fill('42.50');
    await admin.getByLabel('Initial available stock',{exact:true}).fill('8');
    await admin.getByLabel('Product illustration',{exact:true}).selectOption('keyboard');
    await submit(admin,form(admin,'CreateProduct'),'Create product');
    await admin.getByRole('link',{name:'Browser product '+nonce,exact:true}).click();
    await admin.getByRole('heading', { name: 'Browser product ' + nonce, level: 1, exact: true }).waitFor();
    productId=new URL(admin.url()).pathname.split('/').pop();
    await form(admin,'Product').getByLabel('Description',{exact:true}).fill('Updated through the real browser.');
    await form(admin,'Product').getByLabel('Product illustration',{exact:true}).selectOption('hub');
    await submit(admin,form(admin,'Product'),'Save product');
    const variant=form(admin,'EditVariant').first();
    selectedVariantId=[...new URL(await variant.getAttribute('action'),base).searchParams].find(([key])=>key.toLowerCase()==='variantid')?.[1];
    assert.match(selectedVariantId||'',/^[0-9a-f-]{36}$/i,'The editor must identify the actual persisted variant.');
    await variant.getByLabel('Variant name',{exact:true}).fill('Browser variant '+nonce);
    await variant.getByLabel('Price (INR)',{exact:true}).fill('44.00');
    await submit(admin,variant,'Save variant');
    const addVariant=form(admin,'CreateVariant');
    await addVariant.getByLabel('Variant name',{exact:true}).fill('Secondary '+nonce);
    await addVariant.getByLabel('Unique SKU',{exact:true}).fill(sku+'-SECOND');
    await addVariant.getByLabel('Price (INR)',{exact:true}).fill('12.50');
    await addVariant.getByLabel('Initial stock',{exact:true}).fill('2');
    await submit(admin,addVariant,'Add variant');
    const secondary=admin.locator('section.report-panel').filter({hasText:sku+'-SECOND'});
    await secondary.locator('summary').click();
    await submit(admin,secondary.locator('form[action*="/RetireVariant/"]'),'Retire variant');
    await go(admin,'/Admin/Inventory');
    await admin.getByRole('row').filter({hasText:sku}).filter({hasText:'Browser variant '+nonce}).getByRole('link',{name:'Browser variant '+nonce,exact:true}).click();
    await admin.getByRole('heading',{name:'Stock management',exact:true}).waitFor();
    await form(admin,'Receive').getByLabel('Quantity received',{exact:true}).fill('2');
    await form(admin,'Receive').getByLabel('Receipt reason / reference',{exact:true}).fill('Browser receipt');
    await submit(admin,form(admin,'Receive'),'Receive stock');
    await form(admin,'Adjust').getByLabel('Available quantity change',{exact:true}).fill('-1');
    await form(admin,'Adjust').getByLabel('Adjustment reason',{exact:true}).fill('Browser count correction');
    await submit(admin,form(admin,'Adjust'),'Record adjustment');
    await form(admin,'Threshold').getByLabel('Low-stock threshold',{exact:true}).fill('2');
    await submit(admin,form(admin,'Threshold'),'Save threshold');
    await admin.getByRole('link',{name:'Movement history',exact:true}).click();
    await admin.getByRole('cell',{name:'Adjusted',exact:true}).waitFor();

    await register(buyer,buyerEmail);
    const cookie=(await buyerContext.cookies(base)).find(value=>value.name==='__Host-CommerceFlow');
    assert.ok(cookie?.secure && cookie?.httpOnly && cookie?.sameSite==='Lax');
    assert.deepEqual(await buyer.evaluate(()=>[Object.keys(localStorage),Object.keys(sessionStorage)]),[[],[]]);
    const denied=await buyer.goto('/Admin');
    assert.equal(denied.status(),403);
    await buyer.getByRole('heading',{name:'Account update',exact:true}).waitFor();
    const refundedOrder=await buy(buyer,'Success');
    await buyer.screenshot({path:join(output,'customer-order.png'),fullPage:true});
    await go(admin,'/AdminManage/Order/'+refundedOrder);
    await form(admin,'Cancel').getByLabel('Reason',{exact:true}).fill('Browser administrator approved refund');
    await submit(admin,form(admin,'Cancel'),'Refund full amount');
    assert.ok((await admin.locator('main').innerText()).includes('Refunded'));
    await go(buyer,'/Store/Order/'+refundedOrder);
    await buyer.getByRole('heading',{name:'Refunded',exact:true}).waitFor();
    await buy(buyer,'Failure');
    const pendingOrder=await buy(buyer,'Pending');
    await buyer.getByLabel('Payment outcome',{exact:true}).selectOption('Failure');
    await submit(buyer,form(buyer,'Payment'),'Run simulation');
    await buyer.getByRole('heading',{name:'Failed',exact:true}).waitFor();
    await buy(buyer,'CancelUnpaid');
    await form(buyer,'Cancel').getByLabel('Reason',{exact:true}).fill('Customer cancelled before payment');
    await submit(buyer,form(buyer,'Cancel'),'Cancel order');
    await buyer.getByRole('heading',{name:'Cancelled',exact:true}).waitFor();
    const deliveredOrder=await buy(buyer,'Success');
    await go(admin,'/AdminManage/Order/'+deliveredOrder);
    for(const button of ['Start processing','Mark shipped','Mark delivered'])
      await submit(admin,form(admin,'Fulfill'),button);
    assert.ok((await admin.locator('main').innerText()).includes('Delivered'));
    await go(buyer,'/Store/Orders');
    assert.ok((await buyer.locator('main').innerText()).includes('Delivered'));
    await register(other,'other-'+nonce+'@example.test');
    const hidden=await other.goto('/Store/Order/'+deliveredOrder);
    assert.equal(hidden.status(),404);

    await go(admin,'/Admin/Customers');
    await admin.getByRole('link',{name:buyerEmail,exact:true}).click();
    const customerUrl=admin.url();
    await admin.getByLabel('Account state',{exact:true}).selectOption('false');
    await admin.getByLabel('Reason',{exact:true}).fill('Browser support disable');
    await submit(admin,form(admin,'Customer'),'Save account state');
    await buyer.goto('/Account');assert.equal(new URL(buyer.url()).pathname,'/Account/Login');
    await go(admin,customerUrl);
    await admin.getByLabel('Account state',{exact:true}).selectOption('true');
    await admin.getByLabel('Reason',{exact:true}).fill('Browser support restore');
    await submit(admin,form(admin,'Customer'),'Save account state');
    await login(buyer,buyerEmail,password);
    await buyer.getByLabel('Current password',{exact:true}).fill(password);
    await buyer.getByLabel('New password (12+ characters)',{exact:true}).fill(changedPassword);
    await submit(buyer,form(buyer,'Password'),'Change password');
    await login(buyer,buyerEmail,changedPassword);
    await submit(buyer,form(buyer,'Logout'),'Sign out');
    await go(buyer,'/Account/Forgot');
    await buyer.getByLabel('Email address',{exact:true}).fill(buyerEmail);
    const requestedAt=Date.now();
    await submit(buyer,form(buyer,'Forgot'),'Recover your account');
    assert.ok((await buyer.locator('main').innerText()).includes('If the account is eligible'));
    const outbox=process.env.CF_BROWSER_MAIL_OUTBOX;
    if(process.env.CF_BROWSER_SECURED_DEMO==='true'){
      const container=process.env.CF_BROWSER_MAIL_CONTAINER;
      assert.match(container||'',/^commerceflow-acceptance-[a-f0-9]{32}-notifications-1$/);
      assert.ok(outbox&&outbox.includes('.local'),'Reset simulation must stay in private fixture storage.');
      const labels=JSON.parse((await promisify(execFile)('docker',['inspect','--format','{{json .Config.Labels}}',container],{windowsHide:true})).stdout);
      assert.equal(labels['com.docker.compose.project'],container.slice(0,-'-notifications-1'.length));
      const deadline=Date.now()+15000;let delivered=false;
      while(Date.now()<deadline){
        try{
          await promisify(execFile)('docker',['cp',container+':/var/mail/reset/.',outbox],{windowsHide:true});
          for(const entry of await readdir(outbox,{withFileTypes:true})){
            if(entry.isFile()&&entry.name.endsWith('.json')){
              const candidate=JSON.parse(await readFile(join(outbox,entry.name),'utf8'));
              if(candidate.Email===buyerEmail){delivered=true;break;}
            }
          }
        }catch(error){if(error.code!=='ENOENT'&&!String(error.stderr||'').includes('Could not find'))throw error;}
        if(delivered)break;
        await new Promise(resolve=>setTimeout(resolve,200));
      }
      assert.ok(delivered,'Real remote worker must deliver the matched private reset simulation.');
    }
    let mail,mailPath;
    for(const entry of await readdir(outbox,{withFileTypes:true})){
      if(!entry.isFile() || !entry.name.endsWith('.json')) continue;
      const path=join(outbox,entry.name);
      if((await stat(path)).mtimeMs<requestedAt-2000) continue;
      const candidate=JSON.parse(await readFile(path,'utf8'));
      if(candidate.Email===buyerEmail){mail=candidate;mailPath=path;break;}
    }
    assert.ok(mail,'Local recovery simulation must deliver the test account token.');
    secrets.add(mail.Token);
    await go(buyer,'/Account/Reset');
    await buyer.getByLabel('Email address',{exact:true}).fill(buyerEmail);
    await buyer.getByLabel('Recovery token',{exact:true}).fill(mail.Token);
    await buyer.getByLabel('New password (12+ characters)',{exact:true}).fill(password);
    await submit(buyer,form(buyer,'Reset'),'Reset password');
    await unlink(mailPath); // Only the file matched to this run's random account.
    await login(buyer,buyerEmail,password);
    await go(admin,'/Admin');
    await accessibleForms(admin);
    await admin.screenshot({path:join(output,'admin-overview.png'),fullPage:true});
    for(const route of ['/Admin/Orders','/Admin/Customers','/Admin/Inventory','/Admin/Audit','/Admin/SystemStatus','/AdminManage/Products','/AdminManage/Categories'])
      await go(admin,route);

    await go(admin,'/AdminManage/CreateCategory');
    await admin.getByLabel('Category name',{exact:true}).fill('Temporary '+nonce);
    await admin.getByLabel('Stable URL slug',{exact:true}).fill('temporary-'+nonce);
    await submit(admin,form(admin,'CreateCategory'),'Create category');
    await admin.getByRole('link',{name:'Temporary '+nonce,exact:true}).click();
    await form(admin,'Category').getByLabel('Category name',{exact:true}).fill('Temporary renamed '+nonce);
    await submit(admin,form(admin,'Category'),'Save category');
    await admin.locator('summary').filter({hasText:'Delete unused category'}).click();
    await submit(admin,form(admin,'DeleteCategory'),'Delete unused category');
    assert.equal(await admin.getByRole('link',{name:'Temporary renamed '+nonce,exact:true}).count(),0);

    await go(admin,'/AdminManage/Product/'+productId);
    await admin.locator('details').filter({hasText:'Retire product'}).locator('summary').click();
    await submit(admin,form(admin,'RetireProduct'),'Retire product');
    assert.ok((await admin.locator('main').innerText()).includes('Retired'));
    assert.deepEqual(errors,[]);
    completed.push('customer-and-administrator-real-browser-workflows');
  }catch(error){
    await pageEvidence(other,output,'failure-other').catch(()=>{});
    await admin.screenshot({path:join(output,'failure-admin.png'),fullPage:true}).catch(()=>{});
    await buyer.screenshot({path:join(output,'failure-customer.png'),fullPage:true}).catch(()=>{});
    throw new Error(scrub(error.stack||error));
  }finally{await adminContext.close();await buyerContext.close();await otherContext.close();}
});

commerceTest('Mobile catalog, navigation and accessibility baseline', {timeout:120000}, async()=>{
  const mobile=await context({width:390,height:844});
  const page=await mobile.newPage();
  try{
    await inspectSeededKeyboard(page,process.env.CF_BROWSER_API_URL,output);
    await go(page,'/');
    await page.getByRole('link',{name:'Explore the collection',exact:true}).click();
    await page.getByRole('heading',{name:'Find your everyday.',exact:true}).waitFor();
    await page.getByLabel('Search products',{exact:true}).fill('keyboard');
    await submit(page,page.locator('form[data-loading]'),'Apply filters');
    await page.getByRole('link',{name:'Compact mechanical keyboard',exact:true}).click();
    await page.getByRole('heading',{name:'Compact mechanical keyboard',exact:true}).waitFor();
    await page.getByRole('link',{name:'Sign in to shop',exact:true}).click();
    assert.equal(new URL(page.url()).pathname,'/Account/Login');
    await accessibleForms(page);
    await go(page,'/Catalog');
    assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=window.innerWidth+1),'Mobile page must not overflow horizontally.');
    await page.locator('.product-art img').evaluateAll(images=>Promise.all(images.map(image=>{image.loading='eager';return image.decode();})));
    const badImages=await page.locator('.product-art img').evaluateAll(images=>images.filter(image=>!image.complete||image.naturalWidth===0||!image.alt).length);
    assert.equal(badImages,0);
    await page.screenshot({path:join(output,'mobile-catalog.png'),fullPage:true});
    completed.push('mobile-navigation-accessibility-and-original-product-artwork');
  }catch(error){await pageEvidence(page,output,'failure-mobile').catch(()=>{});throw new Error(scrub(error.stack||error));}
  finally{await mobile.close();}
});







if(['6','7','8','9'].includes(process.env.CF_BROWSER_PHASE)){
  async function createOffer(admin,suffix,stock){
    const name='Reliability offer '+nonce+' '+suffix;
    await go(admin,'/AdminManage/CreateProduct');
    await admin.getByLabel('Category',{exact:true}).selectOption({index:1});
    await admin.getByLabel('Name',{exact:true}).fill(name);
    await admin.getByLabel('Slug',{exact:true}).fill('reliability-'+nonce+'-'+suffix);
    await admin.getByLabel('Sku',{exact:true}).fill('RELIABILITY-'+nonce+'-'+suffix);
    await admin.getByLabel('Description',{exact:true}).fill('Real SQL reliability acceptance offer.');
    await admin.getByLabel('Unit price (INR)',{exact:true}).fill('10.00');
    await admin.getByLabel('Initial available stock',{exact:true}).fill(String(stock));
    await submit(admin,form(admin,'CreateProduct'),'Create product');
    await admin.getByRole('link',{name,exact:true}).click();
    return {id:new URL(admin.url()).pathname.split('/').pop(),name};
  }
  async function shipping(page,id){
    await go(page,'/Catalog/Details/'+id);
    await submit(page,form(page,'Add'),'Add to cart');
    await page.getByRole('link',{name:'Continue to checkout',exact:true}).click();
    await page.getByRole('heading',{name:'Shipping information',exact:true}).waitFor();
    for(const [label,value] of [
      ['Full name','Reliability buyer'],['Street address','12 Test Road'],['City','Pune'],
      ['State or region','MH'],['Postal code','411001'],['Country code (two uppercase letters)','IN']
    ])await page.getByLabel(label,{exact:true}).fill(value);
    return page.locator('input[name="IdempotencyKey"]').inputValue();
  }
  commerceTest('Phase 6 two shoppers contend for last unit and original failed checkout recovers after release',{timeout:180000},async()=>{
    const contexts=await Promise.all([context({width:1280,height:900}),context({width:1100,height:850}),context({width:1100,height:850})]);
    const [admin,one,two]=await Promise.all(contexts.map(c=>c.newPage()));
    try{
      await login(admin,process.env.CF_BROWSER_ADMIN_EMAIL,process.env.CF_BROWSER_ADMIN_PASSWORD);
      const offer=await createOffer(admin,'last-unit',1);
      await register(one,'last-one-'+nonce+'@example.test');
      await register(two,'last-two-'+nonce+'@example.test');
      const keys=await Promise.all([shipping(one,offer.id),shipping(two,offer.id)]);
      await Promise.all([submit(one,form(one,'Checkout'),'Place order'),submit(two,form(two,'Checkout'),'Place order')]);
      const pages=[one,two];const winners=pages.filter(p=>new URL(p.url()).pathname.startsWith('/Store/Order/'));
      assert.equal(winners.length,1,'Exactly one real browser checkout must reserve the last unit.');
      const winner=winners[0],loser=pages.find(p=>p!==winner);
      assert.equal(new URL(loser.url()).pathname,'/Store/Checkout');
      assert.equal(await loser.locator('input[name="IdempotencyKey"]').inputValue(),keys[pages.indexOf(loser)]);
      assert.ok((await loser.locator('main').innerText()).includes('Checkout could not complete'));
      await form(winner,'Cancel').getByLabel('Reason',{exact:true}).fill('Release last unit for the other buyer');
      await submit(winner,form(winner,'Cancel'),'Cancel order');
      await winner.getByRole('heading',{name:'Cancelled',exact:true}).waitFor();
      await submit(loser,form(loser,'Checkout'),'Place order');
      await loser.getByRole('heading',{name:'PaymentPending',exact:true}).waitFor();
      await loser.getByLabel('Payment outcome',{exact:true}).selectOption('Failure');
      await submit(loser,form(loser,'Payment'),'Run simulation');
      await loser.getByRole('heading',{name:'Failed',exact:true}).waitFor();
      await go(admin,'/Admin/Inventory');
      await admin.getByRole('row').filter({hasText:'RELIABILITY-'+nonce+'-last-unit'}).getByRole('link',{name:offer.name,exact:true}).click();
      const metrics=await admin.locator('.metric-grid').innerText();
      assert.match(metrics,/Available\s+1/);assert.match(metrics,/Reserved\s+0/);assert.match(metrics,/Sold\s+0/);
      await admin.getByRole('link',{name:'Movement history',exact:true}).click();
      assert.equal(await admin.getByRole('cell',{name:'Released',exact:true}).count(),2);
      await admin.screenshot({path:join(output,'phase6-last-unit-recovery.png'),fullPage:true});
      completed.push('phase6-last-unit-contention-and-original-command-recovery');
    }catch(error){throw new Error(scrub(error.stack||error));}
    finally{await Promise.all(contexts.map(c=>c.close()));}
  });
  commerceTest('Phase 6 stale price requires explicit review before checkout and payment',{timeout:180000},async()=>{
    const adminContext=await context({width:1280,height:900}),buyerContext=await context({width:1100,height:850});
    const admin=await adminContext.newPage(),buyer=await buyerContext.newPage();
    try{
      await login(admin,process.env.CF_BROWSER_ADMIN_EMAIL,process.env.CF_BROWSER_ADMIN_PASSWORD);
      const offer=await createOffer(admin,'price-review',2);
      await register(buyer,'price-review-'+nonce+'@example.test');
      const oldKey=await shipping(buyer,offer.id);
      await form(admin,'EditVariant').getByLabel('Price (INR)',{exact:true}).fill('15.00');
      await submit(admin,form(admin,'EditVariant'),'Save variant');
      await submit(buyer,form(buyer,'Checkout'),'Place order');
      assert.equal(new URL(buyer.url()).pathname,'/Store/Checkout');
      assert.equal(await buyer.locator('input[name="IdempotencyKey"]').inputValue(),oldKey);
      await buyer.getByRole('link',{name:'your cart',exact:true}).click();
      assert.ok((await buyer.locator('main').innerText()).includes('15.00'));
      await shippingAfterReview(buyer);
      assert.notEqual(await buyer.locator('input[name="IdempotencyKey"]').inputValue(),oldKey);
      await submit(buyer,form(buyer,'Checkout'),'Place order');
      await buyer.getByLabel('Payment outcome',{exact:true}).selectOption('Success');
      await submit(buyer,form(buyer,'Payment'),'Run simulation');
      await buyer.getByRole('heading',{name:'Confirmed',exact:true}).waitFor();
      assert.ok((await buyer.locator('main').innerText()).includes('15.00'));
      await form(buyer,'Cancel').getByLabel('Reason',{exact:true}).fill('Accepted pre-fulfillment return');
      await submit(buyer,form(buyer,'Cancel'),'Refund full amount');
      await buyer.getByRole('heading',{name:'Refunded',exact:true}).waitFor();
      await buyer.screenshot({path:join(output,'phase6-price-review.png'),fullPage:true});
      completed.push('phase6-stale-price-review-and-valid-financial-workflow');
    }catch(error){throw new Error(scrub(error.stack||error));}
    finally{await adminContext.close();await buyerContext.close();}
  });
  async function shippingAfterReview(page){
    await page.getByRole('link',{name:'Continue to checkout',exact:true}).click();
    for(const [label,value] of [
      ['Full name','Reliability buyer'],['Street address','12 Test Road'],['City','Pune'],
      ['State or region','MH'],['Postal code','411001'],['Country code (two uppercase letters)','IN']
    ])await page.getByLabel(label,{exact:true}).fill(value);
  }
}
