import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import {
  explanationClassLines,
  formatAncientSetOption,
  listLoadedAncientSets,
} from '../public/js/game/itemTooltip.js';
import { setSeason } from '../public/js/dataRoot.js';
import {
  buildExplanationColumns,
  canEquipItemInfoRow,
  findItemExplanationByCommand,
  findSetExplanationByCommand,
  isSupportedExplanationGroup,
  magicColumnKind,
} from '../public/js/ui/itemExplanation.js';

const sampleItems = [
  { group: 0, definition: { number: 14, name: { en: 'Lightning Sword', vi: 'Kiếm Sét' }, inventory: { width: 1, height: 3 } } },
  { group: 14, definition: { number: 13, name: { en: 'Jewel of Bless', vi: 'Ngọc Ước Nguyện' }, inventory: { width: 1, height: 1 } } },
  { group: 7, definition: { number: 0, name: { en: 'Bronze Helm', vi: 'Mũ Đồng' }, inventory: { width: 0, height: 0 } } },
];

const sampleSets = [
  { index: 0, name: 'Warrior', optionCount: 7, options: ['Strength +10', 'Skill Damage +10'] },
  { index: 1, name: 'Hyon', optionCount: 6, options: ['Defense +25', 'Double Damage Rate +10%'] },
];

const dummyStats = (overrides = {}) => ({
  type: 0,
  weaponKind: null,
  tags: [],
  wingTier: null,
  baseDurability: 30,
  baseMagicDurability: 0,
  damageMin: 0,
  damageMax: 0,
  magicPower: 0,
  blockRate: 0,
  defense: 0,
  require: { level: 0, strength: 0, dexterity: 0, energy: 0, vitality: 0, leadership: 0 },
  classes: [1, 1, 1, 1, 1, 1, 1],
  options: [],
  raisesWizardry: false,
  harmony: null,
  ...overrides,
});

const hero = { level: 100, strength: 150, dexterity: 80, energy: 200, vitality: 50, leadership: 60, classIndex: 0 };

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

test('matches /<ancient set name> case-insensitively and preserves option lines', () => {
  const hit = findSetExplanationByCommand('/hyon', sampleSets);
  assert.ok(hit);
  assert.equal(hit.index, 1);
  assert.equal(hit.optionCount, 6);
  assert.deepEqual(hit.options, ['Defense +25', 'Double Damage Rate +10%']);
  assert.equal(findSetExplanationByCommand('/unknown', sampleSets), null);
});

test('staff shows WIZ Dmg, omits DEF/Command, and colors can_equip per level', () => {
  const perLevel = [
    dummyStats({ weaponKind: 'staff', damageMin: 20, damageMax: 25, magicPower: 35, require: { level: 50, strength: 40, dexterity: 20, energy: 120, vitality: 0, leadership: 0 } }),
    dummyStats({ weaponKind: 'staff', damageMin: 23, damageMax: 28, magicPower: 37, require: { level: 50, strength: 40, dexterity: 20, energy: 250, vitality: 0, leadership: 0 } }),
  ];
  const cols = buildExplanationColumns(5, 0, perLevel, hero, (k) => k);
  assert.deepEqual(cols.map((c) => c.heading), ['LV', 'Req LV', 'ATK Dmg', 'WIZ Dmg', 'STR', 'AGI', 'ENG']);
  assert.equal(cols[3].cells[0].text, '35%');
  assert.equal(cols[0].cells[0].can_equip, true);
  assert.equal(cols[0].cells[1].can_equip, false);
});

test('shield shows DEF and DEF Rate and omits ATK/WIZ', () => {
  const perLevel = [
    dummyStats({ defense: 12, blockRate: 28, require: { level: 0, strength: 70, dexterity: 30, energy: 0, vitality: 0, leadership: 0 } }),
  ];
  const cols = buildExplanationColumns(6, 0, perLevel, hero, (k) => k);
  assert.deepEqual(cols.map((c) => c.heading), ['LV', 'DEF', 'DEF Rate', 'STR', 'AGI']);
  assert.equal(cols[1].cells[0].text, '12');
  assert.equal(cols[2].cells[0].text, '28');
});

test('Dark Lord sceptre shows pet Attack and Command; Summoner book shows Curse', () => {
  assert.equal(magicColumnKind(2, 8, 'scepter'), 'pet_attack');
  assert.equal(magicColumnKind(5, 21, 'book'), 'curse');
  assert.equal(magicColumnKind(5, 0, 'staff'), 'magic');

  const sceptre = [
    dummyStats({ weaponKind: 'scepter', damageMin: 40, damageMax: 50, magicPower: 18, require: { level: 80, strength: 90, dexterity: 40, energy: 0, vitality: 0, leadership: 100 } }),
  ];
  const cols = buildExplanationColumns(2, 8, sceptre, hero, (k) => k);
  assert.deepEqual(cols.map((c) => c.heading), ['LV', 'Req LV', 'ATK Dmg', 'Attack', 'STR', 'AGI', 'Command']);
  assert.equal(cols[3].cells[0].text, '18%');
  assert.equal(canEquipItemInfoRow(sceptre[0], hero), false);
});

test('explanationClassLines uses classLevel for 2nd and 3rd class tiers', () => {
  // classes[1] = 2 means Blade Knight (2nd class) or higher.
  const bkOnly = [0, 2, 0, 0, 0, 0, 0];
  assert.deepEqual(explanationClassLines(bkOnly, 1, 1), [{ text: 'Blade Knight', color: 'red' }]);
  assert.deepEqual(explanationClassLines(bkOnly, 1, 2), [{ text: 'Blade Knight', color: 'white' }]);
  assert.deepEqual(explanationClassLines(bkOnly, 1, 3), [{ text: 'Blade Knight', color: 'white' }]);

  // classes[1] = 3 means Blade Master (3rd class) only.
  const bmOnly = [0, 3, 0, 0, 0, 0, 0];
  assert.deepEqual(explanationClassLines(bmOnly, 1, 2), [{ text: 'Blade Master', color: 'red' }]);
  assert.deepEqual(explanationClassLines(bmOnly, 1, 3), [{ text: 'Blade Master', color: 'white' }]);
});

test('formatAncientSetOption matches CSItemOption kSetOptionFormats', () => {
  assert.equal(formatAncientSetOption(0, 10), 'Increase strength +10');
  assert.equal(formatAncientSetOption(7, 15), 'Increase Wizardry Dmg +15%');
  assert.equal(formatAncientSetOption(20, 10), 'Double damage rate 10%');
  assert.equal(formatAncientSetOption(24, 5), null);
  assert.equal(formatAncientSetOption(28, 5), null);
  assert.equal(formatAncientSetOption(29, 12), 'Ice attribute skill increase damage +12');
});

test('Classic returns no ancient sets; S9 and S6.3 sets include option lines in EN and VI patterns', () => {
  const here = path.dirname(fileURLToPath(import.meta.url));
  const webRoot = path.resolve(here, '..');
  const s9Json = JSON.parse(fs.readFileSync(path.join(webRoot, 'public/data/Season9/item-tooltips.json'), 'utf8'));
  const viJson = JSON.parse(fs.readFileSync(path.join(webRoot, 'public/data/lang/vi.json'), 'utf8')).texts;

  // Classic: setsOfSeason() returns null -> no sets.
  setSeason('classic');
  assert.deepEqual(listLoadedAncientSets(), []);
  setSeason('s6');

  // Verify S9 Mahes's (index 50) has populated option arrays matching the BMD layout.
  const mahes = s9Json.sets['50'];
  assert.ok(mahes);
  assert.deepEqual(mahes.standardOptions, [[11, 100]]);
  assert.deepEqual(mahes.fullOptions, [[21, 6], [22, 17]]);
  assert.equal(formatAncientSetOption(11, 100), 'Increase max. life +100');
  assert.equal(formatAncientSetOption(21, 6), 'Ignore enemies defensive skill 6%');
  assert.equal(formatAncientSetOption(22, 17), 'Increase defensive skill when using shield weapons 17%');

  // Verify vi.json has the pattern translations for S9 & S6.3 option lines.
  assert.ok(viJson['Increase strength +%d']);
  assert.ok(viJson['Increase max. life +%d']);
  assert.ok(viJson['Ignore enemies defensive skill %d%%']);
  assert.ok(viJson['Increase defensive skill when using shield weapons %d%%']);

  // Verify S6.3 Warrior's (index 1) from itemsetoption_eng.bmd parses cleanly and optionCount >= 255 is excluded.
  const bmd = fs.readFileSync(path.resolve(webRoot, '../src/bin/Data/Local/Eng/itemsetoption_eng.bmd'));
  const bux = [0xFC, 0xCF, 0xAB];
  const rec = Buffer.from(bmd.subarray(110, 220));
  for (let i = 0; i < rec.length; i++) rec[i] ^= bux[i % 3];
  assert.equal(rec[64], 0); // AT_SET_OPTION_IMPROVE_STRENGTH
  assert.equal(rec[76], 10);
  assert.equal(formatAncientSetOption(rec[64], rec[76]), 'Increase strength +10');

  const tooltipSrc = fs.readFileSync(path.join(webRoot, 'src/game/itemTooltip.ts'), 'utf8');
  assert.match(tooltipSrc, /const active = setsOfSeason\(\);/);
  assert.match(tooltipSrc, /s\.optionCount >= 255/);
});
