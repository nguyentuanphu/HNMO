import test from 'node:test';
import assert from 'node:assert/strict';
import {
  AUTO_PLAY_V2_PALETTES,
  getAutoPlayV2Labels,
  isAdvancedTabOpen,
  resolveAutoPlayPalette,
  visibleTabs,
} from '../public/js/ui/autoPlayWindowV2.js';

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
  assert.equal(en.tabs.presets, 'Saved sets');
});
