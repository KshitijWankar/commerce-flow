import {test} from 'node:test';
import assert from 'node:assert/strict';
import {createServer} from 'node:http';
import {request} from 'playwright-core';
import {waitForOrderPhase} from './order-phase-polling.mjs';
const id='10000000-0000-0000-0000-000000000001';
// Local HTTP contract tests only; these do not replace CommerceFlow/SQL/AMQP acceptance.
async function fixture(handler,action){
 const server=createServer(handler);await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
 const client=await request.newContext({baseURL:'http://127.0.0.1:'+server.address().port});
 try{await action({request:client});}finally{await client.dispose();await new Promise(resolve=>server.close(resolve));}
}
test('Polling awaits successive real HTTP responses before accepting the expected phase',async()=>{
 let calls=0;
 await fixture((req,res)=>{calls++;res.setHeader('Content-Type','application/json');res.end(JSON.stringify({phase:calls<3?'Reserving':'AwaitingPayment'}));},async page=>{
   const order=await waitForOrderPhase(page,id,'AwaitingPayment',{timeout:3000,interval:10});assert.equal(order.phase,'AwaitingPayment');assert.equal(calls,3);
 });
});
test('Polling fails closed on authorization errors without accepting a redirect',async()=>{
 let calls=0;
 await fixture((req,res)=>{calls++;res.writeHead(403);res.end();},async page=>{
   await assert.rejects(waitForOrderPhase(page,id,'AwaitingPayment',{timeout:3000,interval:10}),/authenticated and available/);assert.equal(calls,1);
 });
});
test('A genuinely stuck phase fails at its bounded deadline with the observed state',async()=>{
 await fixture((req,res)=>{res.setHeader('Content-Type','application/json');res.end(JSON.stringify({phase:'Reserving'}));},async page=>{
   await assert.rejects(waitForOrderPhase(page,id,'AwaitingPayment',{timeout:100,interval:10}),/last observed phase: Reserving/);
 });
});
