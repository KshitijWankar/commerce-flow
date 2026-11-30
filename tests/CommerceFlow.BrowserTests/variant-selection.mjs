import assert from 'node:assert/strict';

export async function selectCatalogVariant(select, id, expectedName, expectedPrice) {
  assert.match(id || '', /^[0-9a-f-]{36}$/i, 'The persisted variant ID is required.');
  const option = select.locator('option[value="' + id + '"]');
  assert.equal(await option.count(), 1, 'The edited variant must exist in the rendered select.');
  // Keep the label assertion, but do not use presentation text as identity.
  // Escape the separator so Windows code-page conversions cannot corrupt it.
  assert.equal(await option.textContent(), expectedName + ' \u00b7 ' + expectedPrice + ' INR');
  assert.equal(await option.evaluate(element => element.disabled), false, 'The variant must be available.');
  await select.selectOption({ value: id });
  assert.equal(await select.inputValue(), id);
}
