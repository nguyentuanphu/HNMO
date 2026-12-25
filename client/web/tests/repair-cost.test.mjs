import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { calcRepairCost, loadItemValueData, repairAllCost, repairCost } from '../public/js/game/itemValue.js';

// The server's numbers: ItemPriceCalculator.CalculateRepairPrice with the same base price.
test('the repair cost is the one the server takes', () => {
  assert.equal(calcRepairCost(10_000, 5, 10, false, false), 1_500, 'half the durability at a merchant');
  assert.equal(calcRepairCost(10_000, 0, 10, false, false), 4_200, 'broken: 40% more');
  assert.equal(calcRepairCost(10_000, 0, 10, false, true), 10_500, "the inventory's own button: 2.5 times as much");
  assert.equal(calcRepairCost(10_000, 0, 10, true, false), 6_000, 'a dead pet: double');
  assert.equal(calcRepairCost(10_000, 10, 10, false, false), 0, 'nothing lost');
});

test('"repair all" costs what it repairs: the worn items, not the pet and not the bag', async () => {
  globalThis.fetch = async (url) => {
    const text = await readFile(new URL(`../../src/bin/Data/${String(url).replace('/data/', '')}`, import.meta.url), 'utf8').catch(() => null);
    return { ok: text !== null, status: text === null ? 404 : 200, json: async () => JSON.parse(text.replace(/^\uFEFF/, '')) };
  };
  await loadItemValueData();
  const item = (group, number) => ({
    group, number, level: 0, durability: 1, luck: false, skill: false, guardian: false, optionLevel: 0, optionType: 0,
    excellent: 0, ancientSet: 0, ancientBonus: 0, harmony: 0, sockets: [], socketBonus: 0, length: 0, width: 1, height: 1,
  });
  const sword = item(0, 3);
  const one = repairCost(sword, false);
  assert.ok(one > 0);
  assert.equal(repairAllCost([[0, sword], [11, sword]]), 2 * one);
  assert.equal(repairAllCost([[0, sword], [8, sword], [12, sword], [40, sword]]), one);
  assert.equal(repairAllCost([[0, sword], [8, sword]], true), repairCost(sword, true));
});
