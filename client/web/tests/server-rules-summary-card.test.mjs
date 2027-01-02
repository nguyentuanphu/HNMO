import assert from 'node:assert/strict';
import test from 'node:test';
import { buildServerRulesSummaryCard } from '../public/js/ui/serverRulesSummaryCard.js';

test('builds read-only EN and VI Server Rules Summary Card with Difficulty, Exp/Drop/Reset, AutoPlay, and Community Links', () => {
  const en = buildServerRulesSummaryCard(
    {
      serverName: 'Season 9 Phoenix',
      difficultyPreset: 'Medium',
      expRate: 150,
      dropRatePercent: 45,
      resetEnabled: true,
      maxResets: 50,
      autoPlayTier: 'Ultimate',
      realmKey: 's9',
      communityLinks: {
        enabled: true,
        discordUrl: 'https://discord.gg/hnmo',
        zaloUrl: 'https://zalo.me/g/hnmo',
      },
    },
    'en',
  );

  assert.equal(en.readOnly, true);
  assert.equal(en.title, 'Season 9 Phoenix');
  assert.equal(en.difficultyPreset, 'Medium');
  assert.equal(en.difficultyBadge, 'Medium');
  assert.equal(en.ratesSummary, 'EXP: x150 · Drop: 45%');
  assert.equal(en.resetSummary, 'Reset: Enabled (max 50)');
  assert.equal(en.autoPlayLockedOff, false);
  assert.equal(en.autoPlayBadge, 'AutoPlay: Ultimate');
  assert.equal(en.community.visible, true);
  assert.equal(en.community.links.length, 2);

  const vi = buildServerRulesSummaryCard(
    {
      serverName: 'Cổ Điển 0.97d',
      difficultyPreset: 'Hard',
      expRate: 10,
      dropRatePercent: 25,
      resetEnabled: false,
      autoPlayTier: 'Ultimate', // Classic realm forces Classic locked OFF
      realmKey: 'classic',
      communityLinks: {
        enabled: false,
        discordUrl: 'https://discord.gg/hnmo',
      },
    },
    'vi',
  );

  assert.equal(vi.difficultyBadge, 'Khó');
  assert.equal(vi.ratesSummary, 'EXP: x10 · Tỉ lệ rơi: 25%');
  assert.equal(vi.resetSummary, 'Reset: Tắt');
  assert.equal(vi.autoPlayLockedOff, true);
  assert.equal(vi.autoPlayBadge, 'AutoPlay: Tắt (Classic)');
  assert.equal(vi.community.visible, false);
});

test('normalizes unknown difficulty presets to Custom and clamps extreme numeric rates', () => {
  const card = buildServerRulesSummaryCard(
    {
      serverName: '  ',
      difficultyPreset: 'Experimental',
      expRate: 999999,
      dropRatePercent: 180,
      resetEnabled: true,
      maxResets: null,
      autoPlayTier: 'Standard',
    },
    'en',
  );
  assert.equal(card.title, 'HNMO Server');
  assert.equal(card.difficultyPreset, 'Custom');
  assert.equal(card.ratesSummary, 'EXP: x99999 · Drop: 100%');
  assert.equal(card.resetSummary, 'Reset: Enabled (unlimited)');
  assert.equal(card.autoPlayBadge, 'AutoPlay: Standard');
});
