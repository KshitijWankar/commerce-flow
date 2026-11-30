import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import { chromium } from 'playwright-core';
import { selectCatalogVariant } from './variant-selection.mjs';

const id = '30000000-0000-0000-0000-000000000001';
let browser;
before(async () => {
  const channel = process.env.CF_BROWSER_CHANNEL || (process.platform === 'win32' ? 'msedge' : undefined);
  browser = await chromium.launch({ headless: true, ...(channel ? { channel } : {}) });
});
after(async () => { await browser?.close(); });
async function fixture(disabled = false) {
  const page = await browser.newPage();
  // Isolated selector regression fixture, not CommerceFlow acceptance or SQL.
  await page.setContent('<label for="variant">Choose an option</label><select id="variant">' +
    '<option value="other">Other option</option><option value="' + id + '"' +
    (disabled ? ' disabled' : '') + '>Browser variant fixture \u00b7 44.00 INR</option></select>');
  return page;
}
test('Variant GUID selects the enabled option while asserting its name and price', async () => {
  const page = await fixture();
  try { await selectCatalogVariant(page.getByLabel('Choose an option'), id, 'Browser variant fixture', '44.00'); }
  finally { await page.close(); }
});
test('Missing variant, changed price and disabled stock fail instead of selecting a fallback', async () => {
  const page = await fixture();
  try {
    const select = page.getByLabel('Choose an option');
    await assert.rejects(selectCatalogVariant(select, '30000000-0000-0000-0000-000000000002', 'Browser variant fixture', '44.00'));
    await assert.rejects(selectCatalogVariant(select, id, 'Browser variant fixture', '99.00'));
    assert.equal(await select.inputValue(), 'other');
  } finally { await page.close(); }
  const unavailable = await fixture(true);
  try {
    await assert.rejects(selectCatalogVariant(unavailable.getByLabel('Choose an option'), id, 'Browser variant fixture', '44.00'));
  } finally { await unavailable.close(); }
});
