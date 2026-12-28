// Unit tests for web coverage items 195, 203, 208, and 210:
// - 195: client/web/src/game/characterCalc.ts :: characterSheet
// - 203: client/web/src/game/itemTooltip.ts :: computeContext (via tooltipLines & itemRequiredLevel)
// - 208: client/web/src/game/characterCalc.ts :: calculateDamage (via characterSheet)
// - 210: client/web/src/game/itemValue.ts :: optionSlots (via itemValue)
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
const { loadItemCatalog } = await load('game/items.js');
const { loadTooltipData, tooltipLines, itemCombatValues } = await load('game/itemTooltip.js');
const { loadItemValueData, itemValue } = await load('game/itemValue.js');
const { BaseClass, Slot, characterSheet } = await load('game/characterCalc.js');

setSeason('s6');
await Promise.all([loadItemCatalog(), loadTooltipData(), loadItemValueData()]);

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

const emptyEquipment = () => new Array(12).fill(null);

function worn(item) {
  return {
    level: item.level,
    durability: item.durability,
    excellent: item.excellent,
    ancient: item.ancientSet,
    values: itemCombatValues(item),
  };
}

test('195 & 208: characterSheet & calculateDamage compute class, helper, ring, and skill stats', () => {
  const knight = { classIndex: BaseClass.KNIGHT, classLevel: 3, level: 400, strength: 1000, agility: 600, vitality: 400, energy: 300, leadership: 0 };
  const eqKnight = emptyEquipment();
  eqKnight[Slot.RIGHT] = worn(baseItem(0, 19, { level: 9, luck: true, skill: true })); // Divine Sword of Archangel
  eqKnight[Slot.HELPER] = worn(baseItem(13, 64, { durability: 255 })); // Demon (+40% damage)
  eqKnight[Slot.RING_RIGHT] = worn(baseItem(13, 76)); // Panda Transformation Ring (+30)

  const knightSheet = characterSheet(knight, eqKnight, null);
  assert.equal(knightSheet.skillDamage, 230); // 200 + trunc(300 / 10)
  assert.equal(knightSheet.attackSpeedSource, 'buffed');
  assert.equal(knightSheet.lifeSource, 'base');
  assert.equal(knightSheet.magic, null);
  assert.equal(knightSheet.curse, null);
  assert.equal(knightSheet.meleeDamage, null);
  assert.ok(knightSheet.damage.max >= knightSheet.damage.min && knightSheet.damage.min > 0);

  const wizard = { classIndex: BaseClass.WIZARD, classLevel: 3, level: 400, strength: 300, agility: 400, vitality: 200, energy: 1200, leadership: 0 };
  const eqWizard = emptyEquipment();
  eqWizard[Slot.RIGHT] = worn(baseItem(5, 18, { level: 9, durability: 90 })); // Kundun Staff
  const wizardSheet = characterSheet(wizard, eqWizard, { minDamage: 50, maxDamage: 80, id: 9 });
  assert.ok(wizardSheet.magic !== null && wizardSheet.magic.max >= wizardSheet.magic.min);
  assert.ok(wizardSheet.magic.staffBonus !== null && wizardSheet.magic.staffBonus > 0);
  assert.equal(wizardSheet.skillDamage, null);

  const summoner = { classIndex: BaseClass.SUMMONER, classLevel: 3, level: 400, strength: 300, agility: 400, vitality: 200, energy: 1000, leadership: 0 };
  const eqSummoner = emptyEquipment();
  eqSummoner[Slot.LEFT] = worn(baseItem(5, 21, { level: 9, durability: 90 })); // Book of Sahamutt
  const summonerSheet = characterSheet(summoner, eqSummoner, null);
  assert.ok(summonerSheet.curse !== null && summonerSheet.curse.max >= summonerSheet.curse.min);

  const rf = { classIndex: BaseClass.RAGE_FIGHTER, classLevel: 2, level: 400, strength: 500, agility: 500, vitality: 800, energy: 200, leadership: 0 };
  const eqRf = emptyEquipment();
  eqRf[Slot.HELPER] = worn(baseItem(13, 65, { durability: 255 })); // Spirit of Guardian
  const rfSheet = characterSheet(rf, eqRf, null);
  assert.equal(rfSheet.meleeDamage, 130); // 50 + trunc(800 / 10)
  assert.equal(rfSheet.lifeSource, 'buffed');
});

test('203: itemTooltip computeContext builds tooltip lines for timed, bundle, and wizardry items', () => {
  const past = Math.floor(Date.now() / 1000) - 3600;
  const timedSword = baseItem(0, 19, { level: 9, luck: true, skill: true, optionLevel: 2, expiresAt: past });
  const swordLines = tooltipLines(timedSword, { level: 400, classIndex: BaseClass.KNIGHT, classLevel: 3, strength: 1000, agility: 1000, vitality: 100, energy: 100, leadership: 0 });
  assert.ok(swordLines.length > 3);
  assert.ok(swordLines.some((l) => /expired|hết hạn/i.test(l.text)));

  const jewelBundle = baseItem(12, 30, { level: 2 }); // Jewel of Bless bundle +2 -> 30
  const bundleLines = tooltipLines(jewelBundle, null);
  assert.ok(bundleLines.some((l) => l.text.includes('30')));

  const staff = baseItem(5, 18, { level: 9, excellent: 0x01 });
  const staffLines = tooltipLines(staff, { level: 400, classIndex: BaseClass.WIZARD, classLevel: 3, strength: 500, agility: 500, vitality: 100, energy: 1500, leadership: 0 });
  assert.ok(staffLines.length > 3);
});

test('210: itemValue optionSlots accounts for wing excellent flags, skill, luck, and optionLevel', () => {
  const plainWing = baseItem(12, 3, { level: 9 }); // Wings of Satan (2nd wing)
  const excOnlyWing = baseItem(12, 3, { level: 9, excellent: 0x05 });
  assert.ok(itemValue(excOnlyWing, 0) > itemValue(plainWing, 0));
  const excWing = baseItem(12, 3, { level: 9, luck: true, optionLevel: 2, excellent: 0x05 });
  assert.ok(itemValue(excWing, 0) > itemValue(excOnlyWing, 0));

  const plainThird = baseItem(12, 36, { level: 9 }); // Wing of Storm (3rd wing)
  const excThird = baseItem(12, 36, { level: 9, luck: true, optionLevel: 2, excellent: 0x03 });
  assert.ok(itemValue(excThird, 0) > itemValue(plainThird, 0));
});
