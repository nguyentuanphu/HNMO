// The desktop client's table of the cash shop's Vietnamese texts holds what the web client says.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { shopTexts, table, target } from '../tools/generate-desktop-shop-texts.mjs';

test('the desktop says the cash shop\'s texts as the web does', async () => {
  const texts = await shopTexts();
  assert.ok(texts.size > 500, 'the scripts were read');
  assert.equal(texts.get('Panda Ring'), 'Nhẫn Biến Hình Gấu Trúc');
  assert.equal(fs.readFileSync(target, 'utf8').replaceAll('\r\n', '\n'), table(texts), 'run node tools/generate-desktop-shop-texts.mjs');
});
