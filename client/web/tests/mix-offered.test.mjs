// The mixes which the game's own recipe file offers: the socket weapon, and on Classic only what its server knows.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

globalThis.fetch = async (url) => {
  assert.match(String(url), /mix\.bmd/i);
  return new Response(await readFile(new URL('../../src/bin/Data/Local/mix.bmd', import.meta.url)));
};
const { MixRecipes, loadMixRecipes, mixItemsOf, recipeName } = await import('../public/js/game/mixRecipes.js');
const { resetRealmFeatures } = await import('../public/js/game/seasonNineClient.js');

const item = (group, number, more = {}) => ({
  group, number, level: 0, durability: 1, luck: false, skill: false, guardian: false, optionLevel: 0, optionType: 0, excellent: 0,
  ancientSet: 0, ancientBonus: 0, harmony: 0, sockets: [], socketBonus: 0, length: 0, width: 1, height: 1, ...more,
});
const EMPTY = 0xfe;
const socketWeapon = (sockets) => [item(0, 26, { sockets }), item(12, 100), item(12, 15), item(14, 22), item(14, 191)];
const goblin = async () => new MixRecipes((await loadMixRecipes())[0]);

test('the socket weapon is offered with 40 percent for 1,000,000 zen', async () => {
  resetRealmFeatures('s6');
  const recipes = await goblin();
  assert.equal(recipes.checkRecipe(mixItemsOf(socketWeapon([3, EMPTY, EMPTY]))), 57);
  assert.equal(recipes.successRate, 40);
  assert.equal(recipes.requiredZen, 1_000_000);
  assert.equal(recipeName(recipes.current), 'Create Socket Weapon');
});

test('an item without a mounted seed sphere does not make the socket weapon', async () => {
  resetRealmFeatures('s6');
  const recipes = await goblin();
  assert.equal(recipes.checkRecipe(mixItemsOf(socketWeapon([EMPTY, EMPTY, EMPTY]))), -1);
  assert.equal(recipes.checkRecipe(mixItemsOf(socketWeapon([]))), -1);
});

test('Classic offers no mix which its server does not know', async () => {
  resetRealmFeatures('s6');
  const recipes = await goblin();
  const known = recipes.checkRecipe(mixItemsOf(socketWeapon([3])));
  resetRealmFeatures('classic');
  try {
    assert.equal(known, 57);
    assert.equal(recipes.checkRecipe(mixItemsOf(socketWeapon([3]))), -1);
  } finally { resetRealmFeatures('s6'); }
});

test('the refining takes neither ancient items nor ones with a harmony option', async () => {
  resetRealmFeatures('s6');
  const refine = new MixRecipes((await loadMixRecipes())[5]);
  const accepts = (more) => refine.isMixSource(item(0, 16, { level: 5, durability: 20, ...more }), 5, []);
  assert.equal(accepts({}), true);
  assert.equal(accepts({ ancientSet: 1 }), false);
  assert.equal(accepts({ harmony: 0x11 }), false);
});
