import test from 'node:test';
import assert from 'node:assert/strict';
import {
  DEFAULT_TITLE_COLOR_HEX,
  MAX_EMISSIVE_INTENSITY,
  MAX_RESKIN_CONFIG_BYTES,
  MAX_TITLE_CODE_POINTS,
  TITLE_GLOW_LABELS,
  activeCustomVisualsSlice,
  buildOverheadTitle,
  clearCustomVisualsSlice,
  fetchCustomVisualsSlice,
  formatRankBadgeLabel,
  getActiveCustomTitle,
  getActiveItemTint,
  getActiveRankBadge,
  validateShaderTintConfig,
} from '../public/js/ui/customTitlesAndShaderTint.js';

test('overhead title sanitizes XSS, strips bidi/URLs, preserves VI code points, and caps length', () => {
  const title = buildOverheadTitle({
    rawText: '  <script>alert(1)</script>Chiến Binh\u202E https://evil.example  ',
    colorHex: '#a1b2c3',
    glowTier: 'champion',
    guildCrestGlowAlpha: 1.5,
  });
  assert.equal(title.visible, true);
  assert.equal(title.zeroGameplayStatChange, true);
  assert.equal(title.text.includes('<script>'), false);
  assert.equal(title.text.includes('\u202E'), false);
  assert.equal(title.text.includes('http'), false);
  assert.equal(title.colorHex, '#A1B2C3');
  assert.equal(title.glowBlurPx, 12);
  assert.equal(title.guildCrestGlowAlpha, 1);
  assert.ok(Array.from(title.text).length <= MAX_TITLE_CODE_POINTS);

  const fallbackColor = buildOverheadTitle({
    rawText: 'A & B "Hero"',
    colorHex: 'not-a-color',
    glowTier: 'subtle',
  });
  assert.equal(fallbackColor.colorHex, DEFAULT_TITLE_COLOR_HEX);
  assert.equal(fallbackColor.escapedHtml, 'A &amp; B &quot;Hero&quot;');

  for (const tier of Object.keys(TITLE_GLOW_LABELS)) {
    assert.ok(TITLE_GLOW_LABELS[tier].en.length > 0);
    assert.ok(TITLE_GLOW_LABELS[tier].vi.length > 0);
  }
});

test('shader-tint reskin validator enforces < 5 KB cap, clamps RGB/emissive, and sets statBonus = 0', () => {
  const validJson = JSON.stringify({
    entries: [
      {
        slot: 'wing_main',
        baseTint: { r: 1.8, g: 0.5, b: -0.2 },
        emissiveTint: { r: 0.9, g: 0.7, b: 0.2 },
        emissiveIntensity: 9.0,
        blendStrength: 0.75,
      },
      {
        slot: 'BAD SLOT!!',
        baseTint: { r: 1, g: 1, b: 1 },
      },
    ],
  });
  const ok = validateShaderTintConfig(validJson);
  assert.equal(ok.ok, true);
  assert.equal(ok.statBonus, 0);
  assert.equal(ok.zeroGameplayStatChange, true);
  assert.ok(ok.byteLength <= MAX_RESKIN_CONFIG_BYTES);
  assert.equal(ok.entries.length, 1);
  assert.deepEqual(ok.entries[0].baseTint, { r: 1, g: 0.5, b: 0 });
  assert.equal(ok.entries[0].emissiveIntensity, MAX_EMISSIVE_INTENSITY);

  const oversized = JSON.stringify({ entries: [{ slot: 'wing', pad: 'x'.repeat(MAX_RESKIN_CONFIG_BYTES + 10) }] });
  assert.equal(validateShaderTintConfig(oversized).reason, 'too-large');
  assert.equal(validateShaderTintConfig('{broken').reason, 'invalid-json');
  assert.equal(validateShaderTintConfig('{}').reason, 'invalid-shape');
  assert.equal(validateShaderTintConfig('').reason, 'empty');
});

test('fetchCustomVisualsSlice loads all 4 seasons, supports ETag 304, fails closed on 204/expired, EN+VI, zero PvP bonus', async () => {
  clearCustomVisualsSlice();
  const seenHeaders = [];
  const samplePayload = (season) => ({
    enabled: true,
    realmKey: season,
    revision: 7,
    expiresAtUtc: '2099-01-08T12:00:00+00:00',
    zeroGameplayStatChange: true,
    pvpBonusZero: true,
    titles: [{ id: 'champ', sourceKind: 'weekly_top', titleEn: 'Hero!', titleVi: 'Anh hùng', colorHex: '#F1C67E', zeroGameplayStatChange: true }],
    tints: [{ itemGroup: 12, itemNumber: 36, baseTintRgb: '#FFAA00', emissiveRgb: '#00FF88', emissiveStrength: 1.5, statBonus: 0 }],
    weather: [{ enabled: true, mapNumber: 0, mode: 'festival-lanterns', intensity: 0.8, labelEn: 'Festival Lanterns', labelVi: 'Đèn lồng lễ hội' }],
    rankBadges: [{ tierIndex: 1, pvmDamageBonusPercent: 10, pvmDefenseBonusPercent: 10, pvmExpBonusPercent: 15, pvpDamageBonusPercent: 99, pvpDefenseBonusPercent: 99, pvpExpBonusPercent: 99 }],
  });

  for (const season of ['s6', 's9', 'arena', 'classic']) {
    const slice = await fetchCustomVisualsSlice(season, async (url, init) => {
      assert.equal(url, `/portal/custom-visuals?season=${season}`);
      seenHeaders.push(init?.headers ?? {});
      return new Response(JSON.stringify(samplePayload(season)), {
        status: 200,
        headers: { 'content-type': 'application/json', etag: `"sha-${season}"` },
      });
    });
    assert.ok(slice);
    assert.equal(slice.realmKey, season);
    assert.equal(slice.zeroGameplayStatChange, true);
    assert.equal(slice.pvpBonusZero, true);
    assert.equal(getActiveCustomTitle('en')?.text, 'Hero!');
    assert.equal(getActiveCustomTitle('vi')?.text, 'Anh hùng');
    assert.equal(getActiveItemTint(12, 36)?.statBonus, 0);
    const badge = getActiveRankBadge(1);
    assert.equal(badge?.pvpDamageBonusPercent, 0);
    assert.equal(badge?.pvpDefenseBonusPercent, 0);
    assert.equal(badge?.pvpExpBonusPercent, 0);
    assert.ok(formatRankBadgeLabel(badge, 'en').includes('PvP +0%'));
    assert.ok(formatRankBadgeLabel(badge, 'vi').includes('PvP +0%'));
  }

  // 304 Not Modified sends If-None-Match and keeps cached slice
  const cachedSlice = await fetchCustomVisualsSlice('s6', async (_url, init) => {
    assert.equal(init?.headers?.['If-None-Match'], '"sha-s6"');
    return new Response(null, { status: 304 });
  });
  assert.equal(cachedSlice?.realmKey, 's6');

  // 204 No Content (OFF) clears active slice
  const offSlice = await fetchCustomVisualsSlice('s6', async () => new Response(null, { status: 204 }));
  assert.equal(offSlice, null);
  assert.equal(activeCustomVisualsSlice(), null);
  assert.equal(getActiveCustomTitle('en'), null);
  assert.equal(getActiveItemTint(12, 36), null);
  assert.equal(getActiveRankBadge(1), null);

  // Expired slice fails closed
  const expired = await fetchCustomVisualsSlice('s6', async () => new Response(JSON.stringify({
    ...samplePayload('s6'),
    expiresAtUtc: '2020-01-01T00:00:00Z',
  }), { status: 200 }));
  assert.equal(expired, null);
  assert.equal(activeCustomVisualsSlice(), null);
});
