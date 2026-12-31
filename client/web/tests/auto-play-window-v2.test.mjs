import test from 'node:test';
import assert from 'node:assert/strict';
import {
  AUTO_PLAY_V2_PALETTES,
  getAutoPlayV2Labels,
  isAdvancedTabOpen,
  resolveAutoPlayPalette,
  resolveSkillIconStyle,
  visibleTabs,
} from '../public/js/ui/autoPlayWindowV2.js';

test('autoPlayWindowV2: resolveSkillIconStyle maps real MU skill atlas sprites cleanly', () => {
  const s = resolveSkillIconStyle('skill-icon-skill2-lit-1-8');
  assert.ok(s && s.includes('/data/Interface/newui_skill2.jpg'));
  assert.ok(s.includes('background-position:-42px -470px'));
  assert.equal(resolveSkillIconStyle(''), null);
  assert.equal(resolveSkillIconStyle('unknown'), null);
});

test('autoPlayWindowV2: approved palettes match auto-play.html for s6, s9, classic, arena', () => {
  assert.equal(resolveAutoPlayPalette('s6').acc, '#6db7ee');
  assert.equal(resolveAutoPlayPalette('s9').acc, '#ff7a4a');
  assert.equal(resolveAutoPlayPalette('classic').acc, '#d9543f');
  assert.equal(resolveAutoPlayPalette('arena').key, 's6');
  assert.equal(AUTO_PLAY_V2_PALETTES.s9.head1, '#6e1a12');
});

test('autoPlayWindowV2: Advanced tab is hidden when server policy closes it', () => {
  const closedPolicy = { v: 2, enabled: false, isVip: false, features: {} };
  assert.equal(isAdvancedTabOpen(closedPolicy), false);
  assert.deepEqual(
    visibleTabs('vi', closedPolicy).map((t) => t.id),
    ['combat', 'recovery', 'pickup', 'presets'],
  );

  const openPolicy = {
    v: 2,
    enabled: true,
    isVip: true,
    features: { extrasTown: { mode: 2, allowed: true, vipRequired: true } },
  };
  assert.equal(isAdvancedTabOpen(openPolicy), true);
  assert.deepEqual(
    visibleTabs('vi', openPolicy).map((t) => t.id),
    ['combat', 'recovery', 'pickup', 'advanced', 'presets'],
  );
});

test('autoPlayWindowV2: EN and VI labels contain all 5 approved tabs', () => {
  const vi = getAutoPlayV2Labels('vi');
  const en = getAutoPlayV2Labels('en');
  assert.equal(vi.tabs.combat, 'Chiến đấu');
  assert.equal(vi.tabs.recovery, 'Hồi phục');
  assert.equal(vi.tabs.pickup, 'Nhặt đồ');
  assert.equal(vi.tabs.advanced, 'Nâng cao');
  assert.equal(vi.tabs.presets, 'Mẫu lưu');
  assert.equal(en.tabs.combat, 'Combat');
  assert.equal(en.tabs.presets, 'Presets');
});

test('row 133: class presets fit season (Classic excludes RF and SUM) and smart loot filter round-trips', async () => {
  const {
    DEFAULT_SMART_LOOT_FILTER,
    getClassCodesForSeason,
    getLootFilterToggles,
    getLootFilterTogglesForSeason,
    lootFilterStorageKey,
    parseLootFilter,
    serializeLootFilter,
    shouldPickupLoot,
  } = await import('../public/js/ui/autoPlayPresetsAndLoot.js');

  const classic = getClassCodesForSeason('classic');
  assert.ok(!classic.includes('RF'));
  assert.ok(!classic.includes('SUM'));
  assert.deepEqual(classic, ['DK', 'DW', 'ELF', 'MG', 'DL']);
  assert.equal(getClassCodesForSeason('s6').length, 7);
  assert.equal(getClassCodesForSeason('s9').length, 7);
  assert.equal(getClassCodesForSeason('arena').length, 7);

  // Per-realm and per-character storage keys must differ.
  assert.notEqual(lootFilterStorageKey('s6', 'HeroA'), lootFilterStorageKey('s6', 'HeroB'));
  assert.notEqual(lootFilterStorageKey('s6', 'HeroA'), lootFilterStorageKey('classic', 'HeroA'));
  assert.equal(lootFilterStorageKey('s9', 'MyHero'), 'hnmo.autoplay.smartLootFilter.s9.myhero');

  // Classic excludes Ancient items from Smart Loot Filter toggles.
  assert.equal(getLootFilterToggles('en').length, 9);
  assert.equal(getLootFilterToggles('vi').length, 9);
  assert.equal(getLootFilterTogglesForSeason('en', 's6').length, 9);
  assert.ok(getLootFilterTogglesForSeason('en', 's6').some((t) => t.key === 'pickAncient'));
  assert.equal(getLootFilterTogglesForSeason('en', 'classic').length, 8);
  assert.ok(!getLootFilterTogglesForSeason('en', 'classic').some((t) => t.key === 'pickAncient'));
  assert.ok(!getLootFilterTogglesForSeason('vi', 'classic').some((t) => t.key === 'pickAncient'));
  const custom = { ...DEFAULT_SMART_LOOT_FILTER, pickJewelChaos: false, minExcellentOptions: 2 };
  const roundTripped = parseLootFilter(serializeLootFilter(custom));
  assert.equal(roundTripped.pickJewelChaos, false);
  assert.equal(roundTripped.minExcellentOptions, 2);
  assert.equal(shouldPickupLoot(roundTripped, { category: 'jewel_chaos' }), false);
  assert.equal(shouldPickupLoot(roundTripped, { category: 'excellent', excellentOptionCount: 1 }), false);
  assert.equal(shouldPickupLoot(roundTripped, { category: 'excellent', excellentOptionCount: 2 }), true);
});
