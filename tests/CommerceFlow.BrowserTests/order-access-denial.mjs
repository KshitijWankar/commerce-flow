import assert from 'node:assert/strict';

// Chromium may reject navigation to an empty HTTP error response before goto()
// returns a Response. Inspect the denial using this browser's existing cookie jar.
export async function assertOrderHidden(page, id) {
  for (const action of ['Order', 'Status']) {
    const response = await page.request.get('/DistributedStore/' + action + '/' + id, {
      maxRedirects: 0,
      failOnStatusCode: false
    });
    try {
      assert.equal(response.status(), 404, 'Another customer must receive HTTP 404 for ' + action + '.');
      assert.equal((await response.body()).length, 0, 'A hidden order must not disclose a response body.');
    } finally {
      await response.dispose();
    }
  }
}
