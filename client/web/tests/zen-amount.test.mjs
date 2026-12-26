// The zen typed for a trade or a store price: as much as an inventory holds, on the web and on the desktop.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { MAX_ZEN, ZEN_DIGITS, parseZenAmount } from '../public/js/game/zenAmount.js';

test('an amount above 99,999,999 is taken, more than an inventory holds is cut', () => {
  assert.equal(ZEN_DIGITS, 10);
  assert.equal(parseZenAmount(''), 0);
  assert.equal(parseZenAmount('100000000'), 100_000_000);
  assert.equal(parseZenAmount('1,500,000,000'), 1_500_000_000);
  assert.equal(parseZenAmount('9999999999'), MAX_ZEN);
});

test('the desktop has the same limit', () => {
  const header = readFileSync(new URL('../../src/source/GameLogic/Items/ZenAmount.h', import.meta.url), 'utf8');
  const limit = /kMaxInventoryZen = ([\d']+);/.exec(header)?.[1].replaceAll("'", '');
  assert.equal(Number(limit), MAX_ZEN);
});
