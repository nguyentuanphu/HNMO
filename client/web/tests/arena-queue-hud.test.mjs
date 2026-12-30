import assert from 'node:assert/strict';
import test from 'node:test';
import {
  formatArenaMatchResult,
  formatArenaQueueHud,
  resolveRankTier,
} from '../src/ui/arenaQueueHudFormatter.ts';

test('resolves rank tiers and formats Arena queue HUD in EN and VI', () => {
  assert.equal(resolveRankTier(800), 'bronze');
  assert.equal(resolveRankTier(1100), 'silver');
  assert.equal(resolveRankTier(1400), 'gold');
  assert.equal(resolveRankTier(1700), 'platinum');
  assert.equal(resolveRankTier(2000), 'diamond');
  assert.equal(resolveRankTier(2500), 'master');

  const en = formatArenaQueueHud(
    { mode: '1v1', state: 'queued', waitSeconds: 75, rating: 1950 },
    'en',
  );
  assert.equal(en.isKnownMode, true);
  assert.equal(en.modeLabel, '1v1 Duel');
  assert.equal(en.stateText, 'Searching for match…');
  assert.equal(en.waitText, '01:15');
  assert.equal(en.rankBadge, 'Diamond');

  const unknownVi = formatArenaQueueHud(
    { mode: 'futureMode', state: 'idle', waitSeconds: -10, rating: Number.NaN },
    'vi',
  );
  assert.equal(unknownVi.isKnownMode, false);
  assert.equal(unknownVi.modeLabel, 'Chế độ khác');
  assert.equal(unknownVi.waitText, '00:00');
  assert.equal(unknownVi.rankBadge, 'Đồng');
});

test('formats match results, signed points delta, Battle Royale placement, and null opponents', () => {
  const winEn = formatArenaMatchResult(
    { mode: '5v5', outcome: 'victory', opponentName: 'RedSquad', pointsDelta: 24 },
    'en',
  );
  assert.equal(winEn.pointsText, '+24 pts');
  assert.equal(winEn.summaryText, '5v5 Team Arena · Victory vs RedSquad (+24 pts)');

  const lossVi = formatArenaMatchResult(
    { mode: 'guildWar', outcome: 'defeat', opponentName: null, pointsDelta: -15 },
    'vi',
  );
  assert.equal(lossVi.opponentText, 'Đối thủ ẩn danh');
  assert.equal(lossVi.pointsText, '-15 pts');
  assert.ok(lossVi.summaryText.includes('Thất bại'));

  const br = formatArenaMatchResult(
    { mode: 'battleRoyale', outcome: 'victory', pointsDelta: 40, placement: 1 },
    'en',
  );
  assert.equal(br.opponentText, '#1');
});
