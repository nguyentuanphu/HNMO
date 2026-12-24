import test from 'node:test';
import assert from 'node:assert/strict';
import { MixRecipes, SourceStatus, mixItemsOf, restorePrice } from '../public/js/game/mixRecipes.js';

const CHAOS = [12, 15], BLESS = [14, 13], SOUL = [14, 14], LIFE = [14, 16], SPLINTER = [13, 32];
const NUMBER = 0, DIV = 4, MAXRATE = 32, ITEM = 33;

const item = ([group, number], durability = 1, level = 0) => ({
  group, number, level, durability, luck: false, skill: false, guardian: false, optionLevel: 0, optionType: 0, excellent: 0,
  ancientSet: 0, ancientBonus: 0, harmony: 0, sockets: [], socketBonus: 0, length: 0, width: 1, height: 1,
});
const source = ([group, number], countMin, countMax, durabilityMin = 0, durabilityMax = 255) => ({
  typeMin: group * 512 + number, typeMax: group * 512 + number, levelMin: 0, levelMax: 255, optionMin: 0, optionMax: 255,
  durabilityMin, durabilityMax, countMin, countMax, special: 0,
});
const recipesOf = (sources, rate = [{ op: MAXRATE, value: 0 }], successRate = 70) => new MixRecipes([{
  index: 0, id: 5, names: [0, 0, 0], descriptions: [0, 0, 0], advice: [0, 0, 0], width: 1, height: 1, requiredLevel: 0,
  zenType: 'B', zen: 10000, rate, successRate, mixOption: 'A', charmOption: 'U', chaosCharmOption: 'U', sources,
}]);
const matches = (recipes, items) => recipes.checkRecipe(mixItemsOf(items)) === 5;

test('a stack of jewels has the pieces a mix needs, and more than it needs', () => {
  const recipes = recipesOf([source(LIFE, 5, 5), source(CHAOS, 1, 1)]);
  assert.equal(matches(recipes, [item(LIFE, 5), item(CHAOS)]), true);
  assert.equal(matches(recipes, [item(LIFE, 30), item(CHAOS, 9)]), true);
  assert.equal(matches(recipes, [item(LIFE, 2), item(LIFE, 3), item(CHAOS)]), true);
  assert.equal(matches(recipes, [item(LIFE, 4), item(CHAOS)]), false, 'too few pieces');
  assert.equal(matches(recipes, [item(LIFE), item(LIFE), item(LIFE), item(LIFE), item(LIFE), item(CHAOS)]), true, 'single jewels');
  assert.equal(matches(recipes, [item(LIFE, 9), item(BLESS), item(CHAOS)]), false, 'a foreign item');
  assert.equal(matches(recipes, [item(LIFE, 9), item(CHAOS, 2), item(CHAOS, 3)]), false, 'more items than the mix takes');
});

test('a material which is needed as a full stack is accepted with more pieces', () => {
  const recipes = recipesOf([source(SPLINTER, 1, 1, 20, 20)]);
  assert.equal(matches(recipes, [item(SPLINTER, 20)]), true);
  assert.equal(matches(recipes, [item(SPLINTER, 35)]), true);
  assert.equal(matches(recipes, [item(SPLINTER, 19)]), false);
});

test('the value of all pieces makes the rate, up to its highest value', () => {
  const rate = [{ op: ITEM, value: 0 }, { op: DIV, value: 0 }, { op: NUMBER, value: 20000 }];
  const recipes = recipesOf([source(CHAOS, 1, 255), source(SOUL, 0, 255)], rate, 100);
  assert.equal(matches(recipes, [item(CHAOS)]), true);
  assert.equal(recipes.successRate, 2);
  matches(recipes, [item(CHAOS, 10), item(SOUL, 2)]);
  assert.equal(recipes.successRate, 27);
  assert.equal(recipes.requiredZen, 270000);
  matches(recipes, [item(CHAOS, 200)]);
  assert.equal(recipes.successRate, 100);
});

test('the ingredient line of a stack shows as met', () => {
  const recipes = recipesOf([source(LIFE, 5, 5), source(CHAOS, 1, 1)]);
  const items = mixItemsOf([item(LIFE, 8), item(CHAOS)]);
  recipes.checkSimilarity(items);
  assert.equal(recipes.sourceName(0, items, false).status, SourceStatus.YES);
  const few = mixItemsOf([item(LIFE, 3), item(CHAOS)]);
  recipes.checkSimilarity(few);
  assert.equal(recipes.sourceName(0, few, false).status, SourceStatus.PARTIALLY);
});

test('restoring a harmony option costs what the server takes for its level', () => {
  assert.equal(restorePrice(0), 100000);
  assert.equal(restorePrice(9), 280000);
  assert.equal(restorePrice(13), 500000);
  assert.equal(restorePrice(15), 500000, 'levels above the list cost as much as its last one');
});

test('the rate and the price of the server replace the calculated ones of the same mix only', () => {
  const recipes = recipesOf([source(CHAOS, 1, 1)]);
  matches(recipes, [item(CHAOS)]);
  const calculated = [recipes.successRate, recipes.requiredZen];
  assert.equal(recipes.useServerPreview(null), false);
  assert.equal(recipes.useServerPreview({ mixId: 0, successRate: 0, price: 0 }), false, 'the server knows no mix of these items');
  assert.equal(recipes.useServerPreview({ mixId: 9, successRate: 1, price: 2 }), false, 'another mix');
  assert.deepEqual([recipes.successRate, recipes.requiredZen], calculated);
  assert.equal(recipes.useServerPreview({ mixId: 5, successRate: 63, price: 550000 }), true);
  assert.deepEqual([recipes.successRate, recipes.requiredZen], [63, 550000]);
  matches(recipes, [item(CHAOS), item(CHAOS)]);
  assert.equal(recipes.useServerPreview({ mixId: 5, successRate: 63, price: 550000 }), false, 'the items make nothing');
});
