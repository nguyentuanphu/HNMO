import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ALL_CLASS_CODES,
  CLASSIC_CLASS_CODES,
  DEFAULT_SMART_LOOT_FILTER,
  LOOT_FILTER_STORAGE_KEY,
  getAutoPlayClassPreset,
  getAutoPlayClassPresetsForRealm,
  getLootFilterToggles,
  loadCharacterLootFilter,
  lootFilterStorageKey,
  parseLootFilter,
  saveCharacterLootFilter,
  serializeLootFilter,
  shouldPickupLoot,
} from '../public/js/ui/autoPlayPresetsAndLoot.js';

test('provides valid 1-click AutoPlay presets for all 7 MU classes', () => {
  assert.deepEqual(ALL_CLASS_CODES, ['DK', 'DW', 'ELF', 'MG', 'DL', 'SUM', 'RF']);
  for (const code of ALL_CLASS_CODES) {
    const preset = getAutoPlayClassPreset(code);
    assert.equal(preset.classCode, code);
    assert.ok(preset.primarySkill.length > 0);
    assert.ok(preset.nameEn.length > 0 && preset.nameVi.length > 0);
    assert.ok(preset.huntRange >= 3 && preset.huntRange <= 10);
    assert.ok(preset.potionHpPercent > 0 && preset.potionHpPercent < 100);
  }
});

test('matches Smart Loot Filter rules for jewels, excellent option counts, ancient, kundun box, and event items', () => {
  const filter = {
    ...DEFAULT_SMART_LOOT_FILTER,
    pickJewelChaos: false,
    minExcellentOptions: 2,
  };

  assert.equal(shouldPickupLoot(filter, { category: 'jewel_bless' }), true);
  assert.equal(shouldPickupLoot(filter, { category: 'jewel_soul' }), true);
  assert.equal(shouldPickupLoot(filter, { category: 'jewel_chaos' }), false);
  assert.equal(shouldPickupLoot(filter, { category: 'jewel_life' }), true);
  assert.equal(shouldPickupLoot(filter, { category: 'jewel_creation' }), true);

  assert.equal(shouldPickupLoot(filter, { category: 'excellent', excellentOptionCount: 1 }), false);
  assert.equal(shouldPickupLoot(filter, { category: 'excellent', excellentOptionCount: 2 }), true);
  assert.equal(shouldPickupLoot(filter, { category: 'excellent', excellentOptionCount: 3 }), true);

  assert.equal(shouldPickupLoot(filter, { category: 'ancient' }), true);
  assert.equal(shouldPickupLoot(filter, { category: 'box_of_kundun' }), true);
  assert.equal(shouldPickupLoot(filter, { category: 'event_material' }), true);
  assert.equal(shouldPickupLoot(filter, { category: 'normal' }), false);

  assert.equal(getLootFilterToggles('en').length, 9);
  assert.equal(getLootFilterToggles('vi').length, 9);
});

test('persists and parses Smart Loot Filter safely with clamping and corrupted-data fallback', () => {
  assert.equal(LOOT_FILTER_STORAGE_KEY, 'hnmo.autoplay.smartLootFilter');

  const custom = {
    ...DEFAULT_SMART_LOOT_FILTER,
    pickJewelLife: false,
    minExcellentOptions: 3,
  };
  const roundTripped = parseLootFilter(serializeLootFilter(custom));
  assert.deepEqual(roundTripped, custom);

  const clamped = parseLootFilter('{"minExcellentOptions":99,"pickAncient":false}');
  assert.equal(clamped.minExcellentOptions, 3);
  assert.equal(clamped.pickAncient, false);
  assert.equal(clamped.pickJewelBless, true);

  assert.deepEqual(parseLootFilter('broken-json'), DEFAULT_SMART_LOOT_FILTER);
  assert.deepEqual(parseLootFilter(null), DEFAULT_SMART_LOOT_FILTER);
});

test('row 133: keeps Auto Play loot template per character and excludes Classic-unavailable kinds', () => {
  assert.deepEqual(CLASSIC_CLASS_CODES, ['DK', 'DW', 'ELF', 'MG']);
  assert.deepEqual(getAutoPlayClassPresetsForRealm('classic').map((p) => p.classCode), ['DK', 'DW', 'ELF', 'MG']);
  assert.equal(getAutoPlayClassPresetsForRealm('s6').length, 7);
  assert.equal(getAutoPlayClassPresetsForRealm('s9').length, 7);
  assert.equal(getAutoPlayClassPresetsForRealm('arena').length, 7);

  const classicEn = getLootFilterToggles('en', 'classic').map((t) => t.key);
  const classicVi = getLootFilterToggles('vi', 'classic').map((t) => t.key);
  assert.equal(classicEn.includes('pickAncient'), false);
  assert.equal(classicEn.includes('pickJewelCreation'), false);
  assert.equal(classicVi.includes('pickAncient'), false);
  assert.equal(classicVi.includes('pickJewelCreation'), false);
  assert.equal(classicEn.length, 7);

  assert.equal(shouldPickupLoot(DEFAULT_SMART_LOOT_FILTER, { category: 'ancient' }, 'classic'), false);
  assert.equal(shouldPickupLoot(DEFAULT_SMART_LOOT_FILTER, { category: 'jewel_creation' }, 'classic'), false);
  assert.equal(shouldPickupLoot(DEFAULT_SMART_LOOT_FILTER, { category: 'jewel_bless' }, 'classic'), true);
  assert.equal(shouldPickupLoot(DEFAULT_SMART_LOOT_FILTER, { category: 'ancient' }, 's6'), true);

  const map = new Map();
  const storage = { getItem: (k) => map.get(k) ?? null, setItem: (k, v) => { map.set(k, v); } };
  assert.notEqual(lootFilterStorageKey('Alice', 's6'), lootFilterStorageKey('Bob', 's6'));
  assert.notEqual(lootFilterStorageKey('Alice', 's6'), lootFilterStorageKey('Alice', 'classic'));

  saveCharacterLootFilter('Alice', 's6', { ...DEFAULT_SMART_LOOT_FILTER, pickJewelChaos: false, minExcellentOptions: 3 }, storage);
  saveCharacterLootFilter('Bob', 's6', { ...DEFAULT_SMART_LOOT_FILTER, pickJewelBless: false, minExcellentOptions: 1 }, storage);
  saveCharacterLootFilter('Alice', 'classic', DEFAULT_SMART_LOOT_FILTER, storage);

  const aliceS6 = loadCharacterLootFilter('Alice', 's6', storage);
  const bobS6 = loadCharacterLootFilter('Bob', 's6', storage);
  const aliceClassic = loadCharacterLootFilter('Alice', 'classic', storage);
  assert.equal(aliceS6.pickJewelChaos, false);
  assert.equal(aliceS6.pickJewelBless, true);
  assert.equal(aliceS6.minExcellentOptions, 3);
  assert.equal(bobS6.pickJewelBless, false);
  assert.equal(bobS6.pickJewelChaos, true);
  assert.equal(aliceClassic.pickAncient, false);
  assert.equal(aliceClassic.pickJewelCreation, false);
});
