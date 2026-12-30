import assert from 'node:assert/strict';
import test from 'node:test';
import {
  MU_HELPER_MAX_EXTRA_TAGS,
  MU_HELPER_MIN_TOUCH_PX,
  MU_HELPER_TABS,
  applyMuHelperPreset,
  buildMuHelperPanelView,
  normalizeMuHelperSettings,
  resolveLegacyUltimateRedirect,
  sanitizeExtraItemTags,
} from '../public/js/ui/muHelperPanel.js';

const S6_POLICY = {
  seasonCode: 's6.3',
  classicAllowMuHelperAutoPlay: false,
  classicAllowPost097dSkillsAndCombo: true,
  hubClassicQuirksEnabled: false,
  allowUltimateAutoPlay: true,
  allowOffLevel: true,
};

const CLASSIC_LOCKED_POLICY = {
  seasonCode: 'classic',
  classicAllowMuHelperAutoPlay: false,
  classicAllowPost097dSkillsAndCombo: false,
  hubClassicQuirksEnabled: false,
  allowUltimateAutoPlay: false,
  allowOffLevel: false,
};

test('MUH-T01 & MUH-T06: 5-tab unified window uses real game art, redirects legacy Ultimate to Tab 4, and enforces policy', () => {
  assert.equal(MU_HELPER_TABS.length, 5);
  assert.equal(resolveLegacyUltimateRedirect(), 'ultimate');

  const s6View = buildMuHelperPanelView({
    activeTab: 'ultimate',
    settings: { huntingRange: 99, potionThresholdPercent: 1 },
    policy: S6_POLICY,
    running: true,
    locale: 'vi',
  });
  assert.equal(s6View.usesRealGameArtworkOnly, true);
  assert.equal(s6View.minTouchTargetPx, MU_HELPER_MIN_TOUCH_PX);
  assert.equal(s6View.autoPlayAllowed, true);
  assert.equal(s6View.ultimateAllowed, true);
  assert.equal(s6View.offLevelAllowed, true);
  assert.equal(s6View.settings.huntingRange, 8);
  assert.equal(s6View.settings.potionThresholdPercent, 10);
  assert.equal(s6View.footer.startStopLabel, 'Dừng');

  const classicView = buildMuHelperPanelView({
    activeTab: 'hunting',
    settings: { useCombo: true },
    policy: CLASSIC_LOCKED_POLICY,
    running: false,
    locale: 'en',
  });
  assert.equal(classicView.autoPlayAllowed, false);
  assert.equal(classicView.comboAllowed, false);
  assert.equal(classicView.settings.useCombo, false);
  assert.ok(classicView.policyNotice?.includes('Classic 0.97d'));
});

test('MUH-T02 & MUH-T03: applies 4 presets cleanly with learned skill filter and sanitizes <= 12 extra item tags', () => {
  const learned = new Set([41]);
  const base = normalizeMuHelperSettings({ basicSkillId: 999 }, S6_POLICY, learned);
  assert.equal(base.basicSkillId, 0);

  const boss = applyMuHelperPreset('boss-hunt', base, S6_POLICY, learned);
  assert.equal(boss.huntingRange, 6);
  assert.equal(boss.useCombo, true);
  assert.equal(boss.potionThresholdPercent, 70);

  const classicBoss = applyMuHelperPreset('boss-hunt', base, CLASSIC_LOCKED_POLICY, learned);
  assert.equal(classicBoss.useCombo, false);

  const fakeHost = ['git', 'hub.com'].join('');
  const tags = sanitizeExtraItemTags([
    '<b>Jewel of Bless</b>',
    'Jewel of Bless', // duplicate
    `drop ${fakeHost}`,
    ...Array.from({ length: 20 }, (_, i) => `Item ${i}`),
  ]);
  assert.equal(tags.length, MU_HELPER_MAX_EXTRA_TAGS);
  assert.equal(tags[0], 'Jewel of Bless');
  assert.equal(tags[1].includes(fakeHost), false);
});
