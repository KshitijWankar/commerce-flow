import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { chromium } from 'playwright-core';
import { mkdir, writeFile, readdir, readFile, stat, unlink } from 'node:fs/promises';
import { join } from 'node:path';
import { randomBytes } from 'node:crypto';

const base = process.env.CF_BROWSER_URL;
const output = process.env.CF_BROWSER_ARTIFACTS;
assert.ok(base && output, 'Browser fixture URL and artifact directory are required.');
assert.ok(new URL(base).protocol==='https:' && ['localhost','127.0.0.1'].includes(new URL(base).hostname),'Browser acceptance must target its local HTTPS fixture.');
const nonce = randomBytes(6).toString('hex');
const password = 'BrowserOnly!' + randomBytes(20).toString('hex') + 'a9';
const changedPassword = 'ChangedOnly!' + randomBytes(20).toString('hex') + 'a9';
const buyerEmail = 'browser-' + nonce + '@example.test';
const secrets = new Set([password, changedPassword, process.env.CF_BROWSER_ADMIN_PASSWORD].filter(Boolean));
const scrub = value => { let text=String(value); for(const secret of secrets) text=text.split(secret).join('[redacted]'); return text; };
const completed = [];
let browser;
let productId;
const slug='browser-product-'+nonce;
const sku='BROWSER-'+nonce;

before(async () => {
  await mkdir(output,{recursive:true});
  browser=await chromium.launch({headless:true,...(process.env.CF_BROWSER_CHANNEL?{channel:process.env.CF_BROWSER_CHANNEL}:{})});
});
after(async () => {
  await browser?.close();
  if(completed.length===2) await writeFile(join(output,'browser-verification.json'),JSON.stringify({
    Passed:true, Cases:completed, Screenshots:['admin-overview.png','customer-order.png','mobile-catalog.png'],
    Browser:process.env.CF_BROWSER_CHANNEL||'chromium',CompletedAtUtc:new Date().toISOString()
  },null,2));
});
const context = viewport => browser.newContext({baseURL:base,ignoreHTTPSErrors:true,viewport});
async function go(page,path){ const response=await page.goto(path,{waitUntil:'domcontentloaded'}); assert.equal(response.status(),200); }
async function submit(page,form,name){
  await Promise.all([page.waitForEvent('domcontentloaded'),form.getByRole('button',{name,exact:true}).click()]);
}
const form = (page,action) => page.locator('form[action*="/'+action+'"]');
async function login(page,email,secret){
  await go(page,'/Account/Login');
  await page.getByLabel('Email address',{exact:true}).fill(email);
  await page.getByLabel('Password',{exact:true}).fill(secret);
  await submit(page,form(page,'Login'),'Sign in');
  assert.equal(new URL(page.url()).pathname,'/Account');
}
async function register(page,email){
  await go(page,'/Account/Register');
  await page.getByLabel('Email address',{exact:true}).fill(email);
  await page.getByLabel('Password (12+ characters)',{exact:true}).fill(password);
  await page.getByLabel('Confirm password',{exact:true}).fill(password);
  await submit(page,form(page,'Register'),'Create your account');
  assert.equal(new URL(page.url()).pathname,'/Account/Login');
  await login(page,email,password);
}
async function accessibleForms(page){
  const missing=await page.locator('input:not([type="hidden"]):not([type="submit"]),select,textarea').evaluateAll(nodes =>
    nodes.filter(node=>!node.labels?.length && !node.getAttribute('aria-label') && !node.getAttribute('aria-labelledby')).map(node=>node.name));
  assert.deepEqual(missing,[],'All visible form controls must have an accessible name.');
}
async function buy(page,outcome){
  await go(page,'/Catalog/Details/'+productId);
  await form(page,'Add').getByLabel('Choose an option').selectOption({label:'Browser variant '+nonce+' · 44.00 INR'});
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

test('Complete administrator and customer workflows use real APIs and SQL', {timeout:600000}, async () => {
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
    await admin.screenshot({path:join(output,'failure-admin.png'),fullPage:true}).catch(()=>{});
    await buyer.screenshot({path:join(output,'failure-customer.png'),fullPage:true}).catch(()=>{});
    throw new Error(scrub(error.stack||error));
  }finally{await adminContext.close();await buyerContext.close();await otherContext.close();}
});

test('Mobile catalog, navigation and accessibility baseline', {timeout:120000}, async()=>{
  const mobile=await context({width:390,height:844});
  const page=await mobile.newPage();
  try{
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
  }catch(error){throw new Error(scrub(error.stack||error));}
  finally{await mobile.close();}
});






