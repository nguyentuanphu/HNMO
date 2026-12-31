import test from 'node:test';
import assert from 'node:assert/strict';
import {
  imageColorCss,
  ninepatchBorderWidths,
  parseSpriteResolution,
} from '../public/js/ui/rcssUnits.js';

test('parseSpriteResolution handles 4x, 2, decimals, and invalid values', () => {
  assert.equal(parseSpriteResolution('4x'), 4);
  assert.equal(parseSpriteResolution('2X'), 2);
  assert.equal(parseSpriteResolution('1.5'), 1.5);
  assert.equal(parseSpriteResolution('0'), 1);
  assert.equal(parseSpriteResolution('-2x'), 1);
  assert.equal(parseSpriteResolution('bad'), 1);
});

test('ninepatchBorderWidths divides CSS border width by resolution while keeping 1x unchanged', () => {
  assert.deepEqual(ninepatchBorderWidths(16, 16, 16, 16, 4), [4, 4, 4, 4]);
  assert.deepEqual(ninepatchBorderWidths(12, 8, 12, 8, 2), [6, 4, 6, 4]);
  assert.deepEqual(ninepatchBorderWidths(16, 16, 16, 16, 1), [16, 16, 16, 16]);
});

test('imageColorCss emits no filter for white and preserves stone, worn, broken, and unusable tints', () => {
  assert.equal(imageColorCss('#ffffff'), '');
  assert.equal(imageColorCss('#fff'), '');
  assert.equal(imageColorCss('white'), '');
  // Classic stone darkening (#9e9286)
  assert.match(imageColorCss('#9e9286'), /^filter: brightness\(0\.\d+\);$/);
  // Durability & broken/unusable item tints (#ccb300, #cc8000, #cc4d4d, #ff0000, #ff331a)
  for (const hex of ['#ccb300', '#cc8000', '#cc4d4d', '#ff0000', '#ff331a']) {
    const css = imageColorCss(hex);
    assert.match(css, /^filter: sepia\(1\) saturate\([\d.]+\) hue-rotate\(-?\d+deg\) brightness\([\d.]+\);$/, `expected filter for ${hex}, got ${css}`);
  }
});
