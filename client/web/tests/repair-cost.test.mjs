import test from 'node:test';
import assert from 'node:assert/strict';
import { calcRepairCost } from '../public/js/game/itemValue.js';

// The server's numbers: ItemPriceCalculator.CalculateRepairPrice with the same base price.
test('the repair cost is the one the server takes', () => {
  assert.equal(calcRepairCost(10_000, 5, 10, false, false), 1_500, 'half the durability at a merchant');
  assert.equal(calcRepairCost(10_000, 0, 10, false, false), 4_200, 'broken: 40% more');
  assert.equal(calcRepairCost(10_000, 0, 10, false, true), 10_500, "the inventory's own button: 2.5 times as much");
  assert.equal(calcRepairCost(10_000, 0, 10, true, false), 6_000, 'a dead pet: double');
  assert.equal(calcRepairCost(10_000, 10, 10, false, false), 0, 'nothing lost');
});
