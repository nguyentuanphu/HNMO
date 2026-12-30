import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ALL_CLASS_CODES,
  DEFAULT_SMART_LOOT_FILTER,
  LOOT_FILTER_STORAGE_KEY,
  getAutoPlayClassPreset,
  getLootFilterToggles,
  parseLootFilter,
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
