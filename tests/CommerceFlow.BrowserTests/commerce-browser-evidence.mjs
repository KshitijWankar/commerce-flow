import assert from 'node:assert/strict';
import {writeFile} from 'node:fs/promises';
import {join} from 'node:path';
const notices=[['timed out','dependency_timeout'],['temporarily unavailable','dependency_unavailable'],['could not be completed','request_rejected'],['No products found','empty_catalog']];
export async function pageEvidence(page,output,label){
 const path=new URL(page.url()).pathname;
 const body=await page.locator('body').innerText({timeout:3000}).catch(()=> '');
 const evidence={path,noticeKinds:notices.filter(([text])=>body.includes(text)).map(([,kind])=>kind)};
 if(path.startsWith('/Catalog'))evidence.productLinks=await page.locator('.product-meta h3 a').allTextContents();
 await writeFile(join(output,label+'.json'),JSON.stringify(evidence,null,2));
 await page.screenshot({path:join(output,label+'.png'),fullPage:true}).catch(()=>{});
 return evidence;
}
export async function submitCommerceForm(page,form,name){
 const action=new URL(await form.getAttribute('action'),page.url());
 const method=(await form.getAttribute('method')||'get').toUpperCase();
 const responsePromise=page.waitForResponse(response=>response.request().isNavigationRequest()&&response.frame()===page.mainFrame()&&response.request().method()===method&&new URL(response.url()).pathname===action.pathname);
 const [response]=await Promise.all([responsePromise,Promise.all([page.waitForEvent('domcontentloaded'),form.getByRole('button',{name,exact:true}).click()])]);
 // Never accept a degraded page as a successfully completed navigation.
 assert.ok(response.status()>=200&&response.status()<400,'Form '+action.pathname+' returned HTTP '+response.status());
 return {path:action.pathname,status:response.status(),redirectPath:response.headers().location?new URL(response.headers().location,page.url()).pathname:null};
}
export async function inspectSeededKeyboard(page,apiBase,output){
 const api=new URL(apiBase);assert.ok(['localhost','127.0.0.1'].includes(api.hostname),'Readiness must target the local fixture.');
 const started=Date.now();let response;
 try{response=await page.request.get(new URL('api/v1/catalog/products?search=keyboard',api).toString(),{timeout:8000,maxRedirects:0});}
 catch(error){if(output)await writeFile(join(output,'seeded-keyboard-api.json'),JSON.stringify({status:null,durationMs:Date.now()-started,transportError:error.name},null,2));throw error;}
 const evidence={status:response.status(),durationMs:Date.now()-started};
 if(response.status()===200){const body=await response.json();evidence.products=body.items.map(p=>({id:p.id,name:p.name,available:p.available}));}
 if(output)await writeFile(join(output,'seeded-keyboard-api.json'),JSON.stringify(evidence,null,2));
 assert.equal(evidence.status,200,'Authoritative catalog readiness must return HTTP200.');
 assert.ok(evidence.products.some(p=>p.id==='20000000-0000-0000-0000-000000000001'&&p.name==='Compact mechanical keyboard'),'The actual API must contain the unchanged seeded keyboard.');
 return evidence;
}
