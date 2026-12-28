// Unit tests for web coverage items 228, 234, and 236:
// - 228: client/web/src/game/combatLook.ts :: playerAttackAction
// - 234: client/web/src/game/items.ts :: buildItemCatalog (via loadItemCatalog)
// - 236: client/web/src/game/itemTooltip.ts :: itemCombatValues
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const roots = [path.resolve(here, '../public/data'), path.resolve(here, '../../../client/src/bin/Data')];

function find(root, relative) {
  let current = root;
  for (const part of relative.split('/').filter(Boolean)) {
    const match = fs.existsSync(current) && fs.readdirSync(current).find((entry) => entry.toLowerCase() === part.toLowerCase());
    if (!match) return null;
    current = path.join(current, match);
  }
  return current;
}

globalThis.fetch = async (input) => {
  const { pathname } = new URL(typeof input === 'string' ? input : input.url, 'http://localhost');
  const file = pathname.startsWith('/data/') ? roots.map((root) => find(root, pathname.slice('/data/'.length))).find(Boolean) : null;
  return file ? new Response(fs.readFileSync(file)) : new Response('Not found', { status: 404 });
};

const load = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);
const { setSeason } = await load('dataRoot.js');
const { loadItemCatalog, itemDefinition, allItemDefinitions } = await load('game/items.js');
const { loadTooltipData, itemCombatValues } = await load('game/itemTooltip.js');
const { PlayerActions, playerAttackAction } = await load('game/combatLook.js');

const baseItem = (group, number, extra = {}) => ({
  group,
  number,
  level: 0,
  durability: 100,
  luck: false,
  skill: false,
  guardian: false,
  optionLevel: 0,
  optionType: 0,
  excellent: 0,
  ancientSet: 0,
  ancientBonus: 0,
  harmony: 0,
  sockets: [],
  socketBonus: 0xff,
  length: 12,
  width: 1,
  height: 1,
  ...extra,
});

test('234: items buildItemCatalog loads definitions per season', async () => {
  setSeason('s6');
  await Promise.all([loadItemCatalog(), loadTooltipData()]);
  const defs = [...allItemDefinitions()];
  assert.ok(defs.length > 50, `expected > 50 item definitions, got ${defs.length}`);
  const bless = itemDefinition(14, 13);
  assert.ok(bless && bless.number === 13);
});

test('228: combatLook playerAttackAction selects actions across mounts, weapons, and wings', () => {
  const A = PlayerActions;
  assert.equal(playerAttackAction({ rightHand: null, leftHand: null }, 0), A.ATTACK_FIST);
  assert.equal(playerAttackAction({ mount: 'darkHorse', rightHand: null, leftHand: null }, 0), A.ATTACK_RIDE_HORSE_SWORD);
  assert.equal(playerAttackAction({ mount: 'darkHorse', safeZone: true, rightHand: null, leftHand: null }, 0), A.ATTACK_FIST);

  const sword = { group: 0, number: 0, twoHanded: false };
  assert.equal(playerAttackAction({ mount: 'fenrir', rightHand: sword, leftHand: sword }, 0), A.FENRIR_ATTACK_TWO_SWORD);
  assert.equal(playerAttackAction({ mount: 'fenrir', classIndex: 4, rightHand: sword, leftHand: null }, 0), A.FENRIR_ATTACK_DARKLORD_SWORD);

  // Dual sword 4-swing alternation
  assert.equal(playerAttackAction({ rightHand: sword, leftHand: sword }, 0), A.ATTACK_SWORD_RIGHT1);
  assert.equal(playerAttackAction({ rightHand: sword, leftHand: sword }, 1), A.ATTACK_SWORD_LEFT1);
  assert.equal(playerAttackAction({ rightHand: sword, leftHand: sword }, 2), A.ATTACK_SWORD_RIGHT1 + 1);
  assert.equal(playerAttackAction({ rightHand: sword, leftHand: sword }, 3), A.ATTACK_SWORD_LEFT1 + 1);

  // Bow with/without wings (bows are held in leftHand)
  const bow = { group: 4, number: 0, twoHanded: true };
  assert.equal(playerAttackAction({ rightHand: null, leftHand: bow, wings: false }, 0), A.ATTACK_BOW);
  assert.equal(playerAttackAction({ rightHand: null, leftHand: bow, wings: true }, 0), A.ATTACK_FLY_BOW);
});

test('236: itemTooltip itemCombatValues extracts ring bonuses, options, and weapon stats', () => {
  const wizRing = itemCombatValues(baseItem(13, 20, { level: 0 }), 400);
  assert.ok(wizRing.options.some((o) => o.effect === 'improveMagicPercent' && o.value === 10));
  assert.ok(wizRing.options.some((o) => o.effect === 'improveAttackSpeed' && o.value === 10));

  const lethalRing = itemCombatValues(baseItem(13, 107, { level: 0 }), 400);
  assert.ok(lethalRing.options.some((o) => o.effect === 'improveDamagePercent' && o.value === 15));

  const sword = itemCombatValues(baseItem(0, 19, { level: 9, luck: true, optionLevel: 2, excellent: 0x04 }), 400);
  assert.ok(sword.damageMax >= sword.damageMin && sword.damageMin > 0);
  assert.ok(sword.options.length >= 2);
});
