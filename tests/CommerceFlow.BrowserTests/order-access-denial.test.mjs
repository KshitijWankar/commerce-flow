import {test, before, after} from 'node:test';
import assert from 'node:assert/strict';
import {createServer} from 'node:http';
import {chromium} from 'playwright-core';
import {assertOrderHidden} from './order-access-denial.mjs';

const id = '10000000-0000-0000-0000-000000000001';
let browser;
before(async () => {
  const channel = process.env.CF_BROWSER_CHANNEL || undefined;
  browser = await chromium.launch({headless: true, ...(channel ? {channel} : {})});
});
after(async () => { await browser?.close(); });

// Isolated browser/HTTP transport regressions, not SQL/RabbitMQ acceptance.
async function fixture(status, body, run) {
  const requests = [];
  const server = createServer((req, res) => {
    requests.push({path: req.url, cookie: req.headers.cookie});
    if (req.url === '/session') {
      res.writeHead(200, {'Content-Type': 'text/html', 'Set-Cookie': 'fixture-session=foreign-customer; HttpOnly; SameSite=Lax; Path=/'});
      res.end('<!doctype html><title>Browser transport fixture</title>');
    } else if (req.url === '/login') {
      res.writeHead(200, {'Content-Type': 'text/html'});
      res.end('<!doctype html><title>Login redirect must not be accepted</title>');
    } else if (req.url.startsWith('/DistributedStore/')) {
      res.writeHead(status, {'Content-Length': Buffer.byteLength(body), ...(status === 302 ? {Location: '/login'} : {})});
      res.end(body);
    } else {
      res.writeHead(404, {'Content-Length': 0});
      res.end();
    }
  });
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  let context;
  try {
    context = await browser.newContext({baseURL: 'http://127.0.0.1:' + server.address().port});
    const page = await context.newPage();
    await page.goto('/session');
    await run(page, requests);
  } finally {
    await context?.close();
    await new Promise(resolve => server.close(resolve));
  }
}

test('Empty order denials retain exact HTTP 404 and the browser session on both reads', async () => {
  await fixture(404, '', async (page, requests) => {
    await assertOrderHidden(page, id);
    assert.deepEqual(requests.filter(r => r.path.startsWith('/DistributedStore/')).map(r => r.path), [
      '/DistributedStore/Order/' + id, '/DistributedStore/Status/' + id
    ]);
    for (const r of requests.filter(r => r.path.startsWith('/DistributedStore/'))) {
      assert.equal(r.cookie, 'fixture-session=foreign-customer');
    }
    assert.equal(new URL(page.url()).pathname, '/session');
  });
});

test('Order denial probe rejects success, authorization changes, server errors and login redirects', async () => {
  for (const status of [200, 302, 403, 500]) {
    await fixture(status, '', async (page, requests) => {
      await assert.rejects(assertOrderHidden(page, id), /must receive HTTP 404/);
      assert.equal(requests.filter(r => r.path === '/login').length, 0);
    });
  }
});

test('HTTP 404 cannot hide an order data leak in the denial body', async () => {
  await fixture(404, JSON.stringify({orderId: id, phase: 'Confirmed'}), async page => {
    await assert.rejects(assertOrderHidden(page, id), /must not disclose a response body/);
  });
});
