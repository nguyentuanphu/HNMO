// Unit tests of the additional option's share of an item's price in itemValue.ts: up to +16 (option level 4) as
// classic MU, and above it, now that the Jewel of Life goes up to +28 (level 7), HNMO's server formula
// (ItemPriceCalculator.ApplyOptionModifiers):
//   level 1:      price + (long)(price * 0.6)
//   level n >= 2: price + (long)(price * 0.7 * 2^(n - 1))
// Run: node --test client/web/tests/*.test.mjs (after npm run build). The data comes from client/src/bin/Data, as
// the bridge serves it under /data.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const dataDirectory = path.resolve(__dirname, '../../src/bin/Data');

globalThis.fetch = async (url) => {
  const match = /^\/data\/(.+)$/.exec(String(url));
  if (!match) return { ok: false, status: 404, json: async () => null };
  try {
    const text = await readFile(path.join(dataDirectory, match[1]), 'utf8');
    return { ok: true, status: 200, json: async () => JSON.parse(text.replace(/^﻿/, '')) };
  } catch {
    return { ok: false, status: 404, json: async () => null };
  }
};

const { addAdditionalOptionPrice, itemValue, loadItemValueData } =
  await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/itemValue.js')).href);

// The server's formula, for the expected numbers.
const serverPrice = (price, level) => level === 0 ? price
  : level === 1 ? price + Math.trunc(price * 0.6)
  : price + Math.trunc(price * 0.7 * 2 ** (level - 1));

test('the additional option adds what the server adds at every option level up to 7', () => {
  // 1,000,000 zen: +60 %, +140 %, +280 %, +560 %, then +1120 %, +2240 %, +4480 % (0.7 * 16, 32, 64).
  assert.deepEqual([0, 1, 2, 3, 4, 5, 6, 7].map((level) => addAdditionalOptionPrice(1000000, level)),
    [1000000, 1600000, 2400000, 3800000, 6600000, 12200000, 23400000, 45800000]);
  for (const price of [7654321, 123457, 245]) {
    for (let level = 0; level <= 7; level++) {
      assert.equal(addAdditionalOptionPrice(price, level), serverPrice(price, level), `${price} at level ${level}`);
    }
  }
});

const item = (group, number, level, optionLevel) => ({
  group, number, level, durability: 255, luck: false, skill: false, guardian: false, optionLevel, optionType: 0,
  excellent: 0, ancientSet: 0, ancientBonus: 0, harmony: 0, sockets: [], socketBonus: 0, length: 0, width: 1, height: 1,
});

// The shop's price (rounded to hundreds) of a +15 Kris (0/0, +4 damage a level) and Small Shield (6/0, +5 defense
// rate a level), one-handed, so 80 % of 100 + (40 + L) * L * L / 8 with L = the drop level + 15 * 3 + 365:
// Kris 7,891,433 zen, Small Shield 7,726,855 zen; then the server's formula at the option levels 0 to 7.
test('a weapon and a shield cost more at +20, +24 and +28 as the server prices them', async () => {
  await loadItemValueData();
  const expected = {
    kris: [7891400, 12626200, 18939400, 29987400, 52083400, 96275400, 184659500, 361427600],
    smallShield: [7726800, 12362900, 18544400, 29362000, 50997200, 94267600, 180808400, 353889900],
  };
  for (let level = 0; level <= 7; level++) {
    assert.equal(itemValue(item(0, 0, 15, level), 0), expected.kris[level], `Kris, option level ${level}`);
    assert.equal(itemValue(item(6, 0, 15, level), 0), expected.smallShield[level], `Small Shield, option level ${level}`);
  }
});

test('no item sells for a negative price', async () => {
  await loadItemValueData();
  // 0/38 has more durability than its maximum.
  for (const [group, number] of [[0, 38], [5, 32], [0, 0]]) {
    for (const level of [0, 9, 15]) assert.ok(itemValue(item(group, number, level, 0), 1) >= 0, `${group}/${number} +${level}`);
  }
});

test('the price of second wings at +15 does not wrap at 32 bits', async () => {
  await loadItemValueData();
  // (L + 40) * L * L * 11 + 40,000,000 with L = the drop level + 15 * 3 + 365, and 25 more when excellent; at most
  // the highest price.
  for (const number of [3, 4, 5, 6, 42]) {
    for (const excellent of [0, 1]) {
      const wings = { ...item(12, number, 15, 0), excellent };
      assert.ok(itemValue(wings, 0) >= 1900000000, `12/${number} excellent ${excellent}: ${itemValue(wings, 0)}`);
    }
  }
});

// client/tests/data/server_item_prices.csv is written by the server's ClientPriceTableTest from its own calculation.
test('every item with a price of its own costs and sells for what the server says', async () => {
  await loadItemValueData();
  const table = await readFile(path.resolve(__dirname, '../../tests/data/server_item_prices.csv'), 'utf8');
  const lines = table.trim().split(/\r?\n/).slice(1);
  assert.ok(lines.length > 1000, `only ${lines.length} prices in the table`);
  // No such item in the game: the Devil's Invitation begins at +1. The Pandora Pick has a durability of 255 only here.
  // The clients have no item 0/38, 12/73 and 12/74 yet.
  const NOT_COMPARED = new Set(['14/19 +0', '0/41 +0', '0/38', '12/73', '12/74']);
  const wrong = [];
  for (const line of lines) {
    // '-': the server doesn't let a player sell it.
    const [group, number, level, durability, buying, sellingText] = line.split(',').map((v) => (v === '-' ? null : Number(v)));
    if (NOT_COMPARED.has(`${group}/${number}`) || NOT_COMPARED.has(`${group}/${number} +${level}`)) continue;
    const one = { ...item(group, number, level, 0), durability };
    const shown = [itemValue(one, 0), itemValue(one, 1)];
    const selling = sellingText ?? shown[1];
    if (shown[0] !== buying || shown[1] !== selling) {
      wrong.push(`${group}/${number} +${level} (${durability}): ${shown} instead of ${buying},${selling}`);
    }
  }
  assert.deepEqual(wrong, []);
});

// client/tests/data/server_item_option_prices.csv: one option at a time, and stacks; from the same test of the server.
// server_item_worn_prices.csv: every item which can be worn, half worn out and with a durability of 1.
for (const [what, file] of [['an item with an option and a stack', 'server_item_option_prices.csv'], ['a worn out item', 'server_item_worn_prices.csv']]) test(`${what} costs and sells for what the server says`, async () => {
  await loadItemValueData();
  const table = await readFile(path.resolve(__dirname, '../../tests/data', file), 'utf8');
  const lines = table.trim().split(/\r?\n/).slice(1);
  assert.ok(lines.length > 1000, `only ${lines.length} prices in the table`);
  // The clients have no item 0/38, 12/73 and 12/74 yet; the Pandora Pick has another durability; the
  // Devil's Invitation begins at +1.
  // The rented jewelry (13/109 to 13/115) has no durability in the clients.
  const NOT_COMPARED = new Set(['0/38', '0/41', '12/73', '12/74', '14/19',
    ...file === 'server_item_worn_prices.csv' ? [109, 110, 111, 112, 113, 114, 115].map((number) => `13/${number}`) : []]);
  const wrong = [];
  for (const line of lines) {
    const [group, number, level, durability, skill, luck, excellent, guardian, buying, selling] = line.split(',').map(Number);
    if (NOT_COMPARED.has(`${group}/${number}`)) continue;
    const one = { ...item(group, number, level, 0), durability, skill: skill === 1, luck: luck === 1, excellent, guardian: guardian === 1 };
    const shown = [itemValue(one, 0), itemValue(one, 1)];
    if (shown[0] !== buying || shown[1] !== selling) wrong.push(`${line}: ${shown}`);
  }
  assert.deepEqual(wrong, []);
});

test('sockets do not change the price, as on the server', async () => {
  await loadItemValueData();
  const plain = item(0, 26, 0, 0);
  assert.equal(itemValue({ ...plain, sockets: [1, 1, 1, 1, 1] }, 1), itemValue(plain, 1));
});

test("the host's own price is the price of one piece at +0, and everything else grows with it", async () => {
  await loadItemValueData();
  const { applyItemOverrides, loadItemCatalog } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/items.js')).href);
  const catalog = await loadItemCatalog();
  const priceOf = (group, number, level, durability, goldType = 0) => itemValue({ ...item(group, number, level, 0), durability }, goldType);
  const kris = priceOf(0, 0, 0, 20);
  const krisPlusNine = priceOf(0, 0, 9, 20);
  const potion = priceOf(14, 1, 0, 1);
  const bundle = priceOf(4, 15, 0, 255);
  try {
    applyItemOverrides(catalog, [{ group: 0, number: 0, ownPrice: kris * 10 }, { group: 14, number: 1, ownPrice: 5000 }, { group: 4, number: 15, ownPrice: 7000 }]);
    assert.equal(priceOf(0, 0, 0, 20), kris * 10);
    assert.ok(Math.abs(priceOf(0, 0, 9, 20) / (krisPlusNine * 10) - 1) < 0.01, 'the +9 keeps its distance');
    assert.equal(priceOf(14, 1, 0, 1), 5000);
    assert.equal(priceOf(14, 1, 0, 4), 20000, 'each piece of the stack');
    assert.equal(priceOf(4, 15, 0, 255), 7000, 'the full bundle of arrows');
  } finally {
    applyItemOverrides(catalog, [{ group: 0, number: 0, ownPrice: null }, { group: 14, number: 1, ownPrice: null }, { group: 4, number: 15, ownPrice: null }]);
  }
  assert.deepEqual([priceOf(0, 0, 0, 20), priceOf(14, 1, 0, 1), priceOf(4, 15, 0, 255)], [kris, potion, bundle], 'without it the standard prices');
});

test('the wings of Season 9 cost what the server takes for wings', async () => {
  await loadItemValueData();
  // ItemPriceCalculator: 40,000,000 + (level + 40) * level^2 * 11, with the drop levels of SeasonNineOnlyItemsCatalog.
  const price = (dropLevel) => Math.floor((40_000_000 + (dropLevel + 40) * dropLevel * dropLevel * 11) / 100) * 100;
  for (const number of [262, 263, 264, 265, 266, 268]) assert.equal(itemValue({ ...item(12, number, 0, 0), durability: 220 }, 0), price(150), `12/${number}`);
  assert.equal(itemValue({ ...item(12, 267, 0, 0), durability: 220 }, 0), price(255));
});
