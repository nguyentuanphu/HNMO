import test from 'node:test';
import assert from 'node:assert/strict';

import {
  clearCustomVisualsSlice,
  fetchCustomVisualsSlice,
  formatRankBadgeLabel,
  getActiveCustomTitle,
  getActiveRankBadge,
} from '../public/js/ui/customTitlesAndShaderTint.js';

function mockSlice(season, overrides = {}) {
  return {
    enabled: true,
    realmKey: season,
    revision: 7,
    expiresAtUtc: new Date(Date.now() + 60_000).toISOString(),
    zeroGameplayStatChange: true,
    pvpBonusZero: true,
    titles: [
      {
        id: 'founder',
        sourceKind: 'host',
        titleEn: 'Legend of Lorencia',
        titleVi: 'Huyền Thoại Lorencia',
        colorHex: '#ffd76a',
        zeroGameplayStatChange: true,
      },
    ],
    tints: [],
    weather: [],
    rankBadges: [
      {
        tierIndex: 3,
        pvmDamageBonusPercent: 0,
        pvmDefenseBonusPercent: 0,
        pvmExpBonusPercent: 0,
        pvpDamageBonusPercent: 0,
        pvpDefenseBonusPercent: 0,
        pvpExpBonusPercent: 0,
      },
    ],
    ...overrides,
  };
}

for (const season of ['s6', 's9', 'arena', 'classic']) {
  test(`N74 custom title and rank badge load and clear immediately for ${season}`, async () => {
    clearCustomVisualsSlice();
    const slice = mockSlice(season);
    await fetchCustomVisualsSlice(season, async () => ({
      ok: true,
      status: 200,
      headers: { get: () => '"etag-1"' },
      json: async () => slice,
    }));

    const titleEn = getActiveCustomTitle('en');
    const titleVi = getActiveCustomTitle('vi');
    assert.equal(titleEn?.text, 'Legend of Lorencia');
    assert.equal(titleEn?.colorHex, '#FFD76A');
    assert.equal(titleVi?.text, 'Huyền Thoại Lorencia');

    const badge = getActiveRankBadge();
    assert.equal(badge?.tierIndex, 3);
    assert.equal(formatRankBadgeLabel(badge, 'en'), 'Rank 3 Badge (PvP +0%)');
    assert.equal(formatRankBadgeLabel(badge, 'vi'), 'Huy hiệu hạng 3 (PvP +0%)');

    // Revoke immediately
    clearCustomVisualsSlice();
    assert.equal(getActiveCustomTitle('en'), null);
    assert.equal(getActiveRankBadge(), null);
  });
}

test('N74 custom visuals returning 204 or expired clears overhead title and badge immediately', async () => {
  clearCustomVisualsSlice();
  await fetchCustomVisualsSlice('s6', async () => ({
    ok: true,
    status: 200,
    headers: { get: () => '"etag-2"' },
    json: async () => mockSlice('s6'),
  }));
  assert.ok(getActiveCustomTitle('en'));
  assert.ok(getActiveRankBadge());

  await fetchCustomVisualsSlice('s6', async () => ({
    ok: false,
    status: 204,
    headers: { get: () => null },
    json: async () => null,
  }));
  assert.equal(getActiveCustomTitle('en'), null);
  assert.equal(getActiveRankBadge(), null);

  await fetchCustomVisualsSlice('s6', async () => ({
    ok: true,
    status: 200,
    headers: { get: () => '"etag-3"' },
    json: async () => mockSlice('s6', { expiresAtUtc: new Date(Date.now() - 5_000).toISOString() }),
  }));
  assert.equal(getActiveCustomTitle('en'), null);
  assert.equal(getActiveRankBadge(), null);
});
