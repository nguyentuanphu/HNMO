import assert from 'node:assert/strict';
import test from 'node:test';
import {
  findItemExplanationByCommand,
  findSetExplanationByCommand,
  isSupportedExplanationGroup,
} from '../public/js/ui/itemExplanation.js';

const sampleItems = [
  { group: 0, definition: { number: 14, name: { en: 'Lightning Sword', vi: 'Kiếm Sét' }, inventory: { width: 1, height: 3 } } },
  { group: 14, definition: { number: 13, name: { en: 'Jewel of Bless', vi: 'Ngọc Ước Nguyện' }, inventory: { width: 1, height: 1 } } },
  { group: 7, definition: { number: 0, name: { en: 'Bronze Helm', vi: 'Mũ Đồng' }, inventory: { width: 0, height: 0 } } },
];

const sampleSets = [
  { index: 0, name: 'Warrior', optionCount: 7 },
  { index: 1, name: 'Hyon', optionCount: 6 },
];

test('matches /<item name> case-insensitively in EN and VI', () => {
  const en = findItemExplanationByCommand('/lightning sword', sampleItems);
  assert.ok(en);
  assert.equal(en.group, 0);
  assert.equal(en.number, 14);

  const vi = findItemExplanationByCommand('/kiếm sét', sampleItems);
  assert.ok(vi);
  assert.equal(vi.group, 0);
  assert.equal(vi.number, 14);
});

test('ignores unsupported groups and zero-width items', () => {
  assert.equal(isSupportedExplanationGroup(14), false);
  assert.equal(findItemExplanationByCommand('/Jewel of Bless', sampleItems), null);
  assert.equal(findItemExplanationByCommand('/Bronze Helm', sampleItems), null);
  assert.equal(findItemExplanationByCommand('Lightning Sword', sampleItems), null);
});

test('matches /<ancient set name> case-insensitively', () => {
  const hit = findSetExplanationByCommand('/hyon', sampleSets);
  assert.ok(hit);
  assert.equal(hit.index, 1);
  assert.equal(hit.optionCount, 6);
  assert.equal(findSetExplanationByCommand('/unknown', sampleSets), null);
});
