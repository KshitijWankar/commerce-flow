// Browser transport/evidence contracts only; real CommerceFlow/SQL remains mandatory.
import {test,before,after} from 'node:test';
import assert from 'node:assert/strict';
import {createServer} from 'node:http';
import {chromium} from 'playwright-core';
import {submitCommerceForm,inspectSeededKeyboard} from './commerce-browser-evidence.mjs';
let server,browser,base,posts=0;
before(async()=>{
 server=createServer((request,response)=>{
  const path=new URL(request.url,'http://localhost').pathname;
  if(path==='/favicon.ico'){response.writeHead(204).end();return;}
  if(request.method==='POST'){
   posts++;
   if(path==='/Register'){response.writeHead(302,{location:'/Login'}).end();return;}
   response.writeHead(200,{'content-type':'text/html'}).end('<p>The account service timed out. Please try again.</p>');return;
  }
  if(path==='/api/v1/catalog/products'){
   if(request.url.includes('search=keyboard')){response.writeHead(200,{'content-type':'application/json'}).end(JSON.stringify({items:[{id:'20000000-0000-0000-0000-000000000001',name:'Compact mechanical keyboard',available:20}]}));return;}
  }
  if(path==='/failed/api/v1/catalog/products'){response.writeHead(503).end();return;}
  if(path==='/missing/api/v1/catalog/products'){response.writeHead(200,{'content-type':'application/json'}).end('{"items":[]}');return;}
  const action=path==='/timeout'?'/TimeoutRegister':'/Register';
  response.writeHead(200,{'content-type':'text/html'}).end('<form method="post" action="'+action+'"><button>Create</button></form>');
 });
 await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));base='http://127.0.0.1:'+server.address().port;
 browser=await chromium.launch({headless:true,...(process.env.CF_BROWSER_CHANNEL||process.platform==='win32'?{channel:process.env.CF_BROWSER_CHANNEL||'msedge'}:{})});
});
after(async()=>{await browser?.close();await new Promise(resolve=>server.close(resolve));});
test('Registration transport records the real POST redirect and final login URL',async()=>{
 const page=await browser.newPage();try{await page.goto(base+'/');const result=await submitCommerceForm(page,page.locator('form'),'Create');assert.deepEqual(result,{path:'/Register',status:302,redirectPath:'/Login'});assert.equal(new URL(page.url()).pathname,'/Login');}finally{await page.close();}
});
test('Uncertain registration response is recorded without retrying the mutation',async()=>{
 const page=await browser.newPage();try{await page.goto(base+'/timeout');const before=posts;const result=await submitCommerceForm(page,page.locator('form'),'Create');assert.equal(result.status,200);assert.equal(result.redirectPath,null);assert.equal(new URL(page.url()).pathname,'/TimeoutRegister');assert.equal(posts,before+1);}finally{await page.close();}
});
test('Catalog readiness checks the actual seeded identity and exact name',async()=>{
 const page=await browser.newPage();try{const result=await inspectSeededKeyboard(page,base);assert.equal(result.products[0].name,'Compact mechanical keyboard');}finally{await page.close();}
});
test('Unavailable or missing catalog data cannot pass readiness',async()=>{
 const page=await browser.newPage();try{await assert.rejects(()=>inspectSeededKeyboard(page,base+'/failed/'),/HTTP200/);await assert.rejects(()=>inspectSeededKeyboard(page,base+'/missing/'),/unchanged seeded keyboard/);}finally{await page.close();}
});
