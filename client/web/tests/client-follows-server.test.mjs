// What the client shows and allows is what the server does.
import test from 'node:test';
import assert from 'node:assert/strict';
import { gateAt } from '../public/js/game/gates.js';
import { warpLevel } from '../public/js/game/warps.js';
import { MixType } from '../public/js/game/mixRecipes.js';
import { consumeDecision, jewelApplies } from '../public/js/game/itemUse.js';
import { mixPriceWithTax } from '../public/js/ui/mixWindow.js';
import { ravenAttackRate } from '../public/js/ui/petInfoWindow.js';
import { calculateAll } from '../public/js/game/characterCalc.js';

const RAGE_FIGHTER = 6;
const DARK_KNIGHT = 1;

test('the castle tax counts only at the Chaos Goblin', () => {
  for (const type of [MixType.GOBLIN_NORMAL, MixType.GOBLIN_CHAOSITEM, MixType.GOBLIN_ADD380]) assert.equal(mixPriceWithTax(1_000_000, 3, type), 1_030_000);
  for (const type of [MixType.TRAINER, MixType.JERRIDON, MixType.EXTRACT_SEED, MixType.CASTLE_SENIOR]) assert.equal(mixPriceWithTax(1_000_000, 3, type), 1_000_000);
});

test('Magic Gladiators, Dark Lords and Rage Fighters need 34 % less level, but not for the level 400 maps', () => {
  assert.equal(warpLevel({ level: 280 }, RAGE_FIGHTER), 184);
  assert.equal(warpLevel({ level: 30 }, RAGE_FIGHTER), 19);
  assert.equal(warpLevel({ level: 280 }, DARK_KNIGHT), 280);
  assert.equal(warpLevel({ level: 400 }, RAGE_FIGHTER), 400);
});

test('a Dark Horse flies through the gate to Icarus, a tired one does not', () => {
  const gate = { index: 63, map: 0, x1: 1, y1: 1, x2: 3, y2: 3, level: 170 };
  const hero = (durability) => ({ map: 0, x: 2, y: 2, level: 300, classIndex: 4, wings: undefined, helper: { group: 13, number: 4, durability } });
  assert.deepEqual(gateAt([gate], hero(100)), { kind: 'enter', gate: 63 });
  assert.equal(gateAt([gate], hero(0)).kind, 'message');
});

test('a Jewel of Life works on the rings and pendants with an item option, the other jewels do not', () => {
  const item = (group, number) => ({ group, number, level: 0, durability: 100, sockets: [], harmony: 0 });
  const life = item(14, 16);
  for (const number of [8, 9, 12, 13, 21, 24, 28]) assert.equal(jewelApplies(life, item(13, number)), true, `13:${number}`);
  for (const number of [2, 10, 20, 37]) assert.equal(jewelApplies(life, item(13, number)), false, `13:${number}`);
  assert.equal(jewelApplies(item(14, 14), item(13, 8)), false);
});

test('the Dark Raven hits as often as the server rolls', () => {
  assert.equal(ravenAttackRate(0), 1000);
  assert.equal(ravenAttackRate(15), 1016);
  assert.equal(ravenAttackRate(50), 1053);
});

const HERO = { classLevel: 3, level: 300, strength: 900, agility: 700, vitality: 300, energy: 900, leadership: 0 };
const NOTHING = Array(12).fill(null);

test('Classic: the rates against players are those against monsters', () => {
  for (let classIndex = 0; classIndex < 4; classIndex++) {
    const classic = calculateAll({ ...HERO, classIndex, isClassic: true }, NOTHING);
    assert.equal(classic.attackRatingPK, classic.attackRating);
    assert.equal(classic.successfulBlockingPK, classic.successfulBlocking);
    const other = calculateAll({ ...HERO, classIndex }, NOTHING);
    assert.notEqual(other.attackRatingPK, other.attackRating);
  }
});

const HARMONY = { strength: 0, dexterity: 0, minAttack: 0, maxAttack: 0, magicalPower: 0, attackRate: 0, criticalDamage: 0, defense: 0, defenseRate: 0 };
/** A whole weapon (or a shield) without damage of its own. */
const worn = (group, options) => ({
  level: 0, durability: 50, excellent: 0, ancient: 0,
  values: {
    type: group * 512, weaponKind: null, tags: [], wingTier: null, baseDurability: 50, baseMagicDurability: 50, damageMin: 0, damageMax: 0,
    magicPower: 0, blockRate: 0, defense: 0, require: { level: 0, strength: 0, agility: 0, vitality: 0, energy: 0, leadership: 0 },
    classes: [1, 1, 1, 1, 1, 1, 1], options, raisesWizardry: false, harmony: HARMONY, guardianAttackRate: 0, guardianDefenseRate: 0,
  },
});

test('the wizardry option of the right hand counts once, whatever the left hand holds', () => {
  const hero = { ...HERO, classIndex: 0 };
  const staff = worn(5, [{ effect: 'improveMagic', value: 16 }]);
  const leftStaff = worn(5, [{ effect: 'improveMagicLevel', value: 10 }]);
  leftStaff.values.weaponKind = 'staff';
  const wear = (right, left) => { const equipment = [...NOTHING]; equipment[0] = right; equipment[1] = left; return calculateAll(hero, equipment); };
  const bare = calculateAll(hero, NOTHING);
  assert.equal(wear(staff, null).magicDamageMin, bare.magicDamageMin + 16);
  assert.equal(wear(staff, worn(6, [])).magicDamageMin, bare.magicDamageMin + 16);
  assert.equal(wear(staff, leftStaff).magicDamageMin, bare.magicDamageMin + 26);
});

test('a Magic Backpack and a Vault Expansion Certificate are used, not dropped', () => {
  const context = { level: 1, strength: 0, energy: 0, safeZone: true, classIndex: 0, message: () => {} };
  for (const number of [162, 163]) assert.equal(consumeDecision({ group: 14, number, level: 0, durability: 1 }, context), 'use');
  for (const number of [15, 54, 55, 56, 57, 58, 66]) assert.equal(consumeDecision({ group: 13, number, level: 0, durability: 1 }, context), 'handled');
});
