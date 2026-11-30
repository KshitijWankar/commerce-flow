import {errors} from 'playwright-core';
import assert from 'node:assert/strict';
import {setTimeout as delay} from 'node:timers/promises';

// Await each HTTP response before evaluating its JSON condition. An async
// browser waitForFunction predicate can itself be truthy before it resolves.
export async function waitForOrderPhase(page,id,expected,{timeout=60000,interval=500}={}) {
  const allowed=Array.isArray(expected)?expected:[expected];
  assert.match(id,/^[a-f0-9-]{36}$/i);assert.ok(allowed.length>0);
  const deadline=Date.now()+timeout;let last='not observed';
  while(Date.now()<deadline){
    const remaining=deadline-Date.now();
    if(remaining<=0)break;
    let response;
    try {
      response=await page.request.get('/DistributedStore/Status/'+id,{maxRedirects:0,timeout:Math.min(5000,remaining),headers:{'Cache-Control':'no-store'}});
    } catch(error) {
      // A final request can exhaust the remaining overall budget. Preserve the
      // bounded phase diagnostic; earlier transport/authentication errors fail.
      if(error instanceof errors.TimeoutError&&Date.now()>=deadline)break;
      throw error;
    }
    assert.equal(response.status(),200,'Order status must remain authenticated and available.');
    const order=await response.json();assert.equal(typeof order.phase,'string','Order status must contain a phase.');
    last=order.phase;
    if(allowed.includes(last))return order;
    const wait=Math.min(interval,deadline-Date.now());if(wait>0)await delay(wait);
  }
  assert.fail(`Order ${id} did not reach ${allowed.join(' or ')} within ${timeout}ms; last observed phase: ${last}.`);
}
