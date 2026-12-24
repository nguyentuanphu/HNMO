// The icons of the effect strip: three pictures of 80 tiles each, and every tile the strip asks for exists in its sheets.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const { iconDecorator } = await import('../public/js/ui/buffStrip.js');
const data = new URL('../../src/bin/Data/', import.meta.url);

test("an effect's icon lies in one of three pictures of 80 tiles", () => {
  assert.equal(iconDecorator(1), 'image(atlas1-0)');
  assert.equal(iconDecorator(80), 'image(atlas1-79)');
  assert.equal(iconDecorator(81), 'image(atlas2-0)');
  assert.equal(iconDecorator(160), 'image(atlas2-79)');
  assert.equal(iconDecorator(161), 'image(atlas3-0)');
  assert.equal(iconDecorator(169), 'image(atlas3-8)');
});

test('both looks have the tile of every shown effect, and the game master effect is not shown', () => {
  const { buffs } = JSON.parse(readFileSync(new URL('Buffs/Buffs.json', data), 'utf8').replace(/^\uFEFF/, ''));
  assert.equal(buffs.find((buff) => buff.number === 28).hidden, true);
  for (const theme of ['legacy', 'modern']) {
    const sheet = readFileSync(new URL(`Interface/RmlUi/themes/${theme}/buff_strip.rcss`, data), 'utf8');
    for (const buff of buffs.filter((entry) => !entry.hidden)) {
      const tile = iconDecorator(buff.number).slice('image('.length, -1);
      assert.ok(sheet.includes(`\t${tile}:`), `${theme}: ${tile} of ${buff.name}`);
    }
  }
});
