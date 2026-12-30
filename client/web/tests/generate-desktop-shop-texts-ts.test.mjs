import assert from 'node:assert/strict';
import test from 'node:test';
import {
  addTranslatedText,
  escapeWideStringLiteral,
  formatShopTextTable,
} from '../tools/generate-desktop-shop-texts.ts';

test('escapeWideStringLiteral escapes backslashes, quotes, and C++ trigraphs', () => {
  assert.equal(escapeWideStringLiteral('a\\b "c" ??='), '"a\\\\b \\"c\\" ?\\?="');
});

test('addTranslatedText trims and skips empty or untranslated entries', () => {
  const map = new Map();
  addTranslatedText(map, '  ', 'Trống');
  addTranslatedText(map, 'Potion', 'Potion');
  addTranslatedText(map, 'Potion', null);
  addTranslatedText(map, '  Blessing  ', 'Ban phước');
  assert.deepEqual([...map.entries()], [['Blessing', 'Ban phước']]);
});

test('formatShopTextTable sorts entries deterministically and formats L"..." pairs', () => {
  const map = new Map([
    ['Scroll', 'Cuộn giấy'],
    ['Armor', 'Áo giáp'],
  ]);
  const table = formatShopTextTable(map);
  assert.ok(table.includes('{L"Armor", L"Áo giáp"},\n{L"Scroll", L"Cuộn giấy"},'));
});
