import { test } from 'node:test';
import assert from 'node:assert/strict';
import { chromium } from 'playwright-core';
import { watch } from 'node:fs';
import { readFile, readdir, unlink, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { randomBytes } from 'node:crypto';

const base=process.env.CF_BROWSER_URL, outbox=process.env.CF_BROWSER_MAIL_OUTBOX, output=process.env.CF_BROWSER_ARTIFACTS;
assert.ok(base&&outbox&&output);
assert.ok(new URL(base).protocol==='https:'&&['localhost','127.0.0.1'].includes(new URL(base).hostname));
const password='RemoteOnly!'+randomBytes(20).toString('hex')+'a9';
const changed='ChangedOnly!'+randomBytes(20).toString('hex')+'a9';
const email='remote-browser-'+randomBytes(8).toString('hex')+'@example.test';
const secrets=new Set([password,changed]);
function scrub(value){let result=String(value);for(const secret of secrets)result=result.split(secret).join('[redacted]');return result;}
async function submit(page,action,button){
  const [response]=await Promise.all([
    page.waitForNavigation({waitUntil:'domcontentloaded'}),
    page.locator('form[action*="/'+action+'"]').getByRole('button',{name:button,exact:true}).click()
  ]);
  assert.equal(response?.status(),200,'Account '+action+' submission must succeed before waiting for delivery.');
}
async function deliveredMail(action){
  let watcher,timer,done=false;
  const pending=new Promise((resolve,reject)=>{
    function finish(error,value){if(done)return;done=true;clearTimeout(timer);watcher?.close();if(error)reject(error);else resolve(value);}
    async function inspect(name){
      if(!name?.endsWith('.json'))return;
      try{
        const path=join(outbox,name),mail=JSON.parse(await readFile(path,'utf8'));
        if(mail.Email===email&&mail.DeliveryId&&Date.parse(mail.ExpiresAtUtc)>Date.now())finish(null,{path,mail});
      }catch(error){if(error.code!=='ENOENT')finish(new Error('Could not inspect this run delivery.'));}
    }
    watcher=watch(outbox,(_,name)=>{void inspect(name?.toString());});
    watcher.on('error',()=>finish(new Error('Private mail watcher failed.')));
    timer=setTimeout(()=>finish(new Error('Remote delivery did not arrive before the bounded deadline.')),20000);
    void readdir(outbox).then(names=>Promise.all(names.map(inspect))).catch(()=>finish(new Error('Private mailbox unavailable.')));
  });
  // Attach the rejection handler immediately even if form submission fails.
  pending.catch(()=>{});
  try{await action();return await pending;}
  finally{clearTimeout(timer);watcher?.close();}
}
test('Remote service delivers password recovery and revokes the previous browser session',{timeout:120000},async()=>{
  const browser=await chromium.launch({headless:true,...(process.env.CF_BROWSER_CHANNEL?{channel:process.env.CF_BROWSER_CHANNEL}:{})});
  const context=await browser.newContext({baseURL:base,ignoreHTTPSErrors:true});
  const page=await context.newPage();
  try{
    await page.goto('/Account/Register');
    await page.getByLabel('Email address',{exact:true}).fill(email);
    await page.getByLabel('Password (12+ characters)',{exact:true}).fill(password);
    await page.getByLabel('Confirm password',{exact:true}).fill(password);
    await submit(page,'Register','Create your account');
    await page.getByLabel('Email address',{exact:true}).fill(email);
    await page.getByLabel('Password',{exact:true}).fill(password);
    await submit(page,'Login','Sign in');
    assert.equal(new URL(page.url()).pathname,'/Account');
    await page.goto('/Account/Forgot');await page.getByLabel('Email address',{exact:true}).fill(email);
    const delivery=await deliveredMail(async()=>{
      await submit(page,'Forgot','Recover your account');
      assert.ok((await page.locator('main').innerText()).includes('If the account is eligible'));
      await writeFile(join(output,'remote-request-verification.json'),JSON.stringify({
        WebResponse:200,GenericRecoveryMessage:true,RecordedAtUtc:new Date().toISOString()
      },null,2));
    });
    secrets.add(delivery.mail.Token);
    assert.ok((await page.locator('main').innerText()).includes('If the account is eligible'));
    await page.goto('/Account/Reset');
    await page.getByLabel('Email address',{exact:true}).fill(email);
    await page.getByLabel('Recovery token',{exact:true}).fill(delivery.mail.Token);
    await page.getByLabel('New password (12+ characters)',{exact:true}).fill(changed);
    await submit(page,'Reset','Reset password');
    assert.ok((await page.locator('main').innerText()).includes('Password reset completed'));
    await unlink(delivery.path); // Matched only to this run's random account/job.
    await page.goto('/Account');assert.equal(new URL(page.url()).pathname,'/Account/Login');
    await page.getByLabel('Email address',{exact:true}).fill(email);
    await page.getByLabel('Password',{exact:true}).fill(changed);
    await submit(page,'Login','Sign in');
    assert.equal(new URL(page.url()).pathname,'/Account');
    await page.screenshot({path:join(output,'remote-recovery.png'),fullPage:true});
    await writeFile(join(output,'remote-browser-verification.json'),JSON.stringify({
      Passed:true,Cases:['remote-delivery-password-recovery'],CompletedAtUtc:new Date().toISOString()
    },null,2));
  }catch(error){throw new Error(scrub(error.stack||error));}
  finally{await context.close();await browser.close();}
});

