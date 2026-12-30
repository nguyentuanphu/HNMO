import test from 'node:test';
import assert from 'node:assert/strict';
import { GUIDE_CATEGORIES, GUIDE_SCENARIOS } from './guides-scenarios.mjs';
import { CDN_BASE_URL, buildManifestFragment, scanTextForLeaks } from './record-admin-guides.mjs';
import { ADMIN_NAV_ROUTES } from '../client/web/tools/hnmo/release-gate.mjs';

const ROUTE_PATTERN = /^\/[a-z0-9]+(?:-[a-z0-9]+)*$/;
const GUIDE_ID_PATTERN = /^g(?:0[1-9]|[12][0-9]|30)-[a-z0-9]+(?:-[a-z0-9]+)*$/;

function foldVietnamese(text) {
  return String(text ?? '')
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/đ/g, 'd')
    .replace(/Đ/g, 'D')
    .toLowerCase();
}

function searchGuides(query, scenarios = GUIDE_SCENARIOS) {
  const tokens = foldVietnamese(query).split(/\s+/).filter(Boolean);
  return scenarios.filter((s) => {
    const haystack = foldVietnamese(
      [
        s.guideId,
        s.title.en,
        s.title.vi,
        s.summary.en,
        s.summary.vi,
        ...s.keywords.en,
        ...s.keywords.vi,
        ...s.routes,
      ].join(' '),
    );
    return tokens.every((t) => haystack.includes(t));
  });
}

test('all 30 scenarios (g01..g30) produce valid schemaVersion 2 manifest entries', () => {
  const manifest = buildManifestFragment(GUIDE_SCENARIOS, new Map(), '2026-12-30T08:25:00Z');
  assert.equal(manifest.schemaVersion, 2);
  assert.equal(manifest.cdnBaseUrl, CDN_BASE_URL);
  assert.equal(manifest.categories.length, 6);
  assert.equal(manifest.guides.length, 30);

  const orders = manifest.guides.map((g) => g.order);
  assert.deepEqual(orders, Array.from({ length: 30 }, (_, i) => i + 1));

  const validCategoryIds = new Set(GUIDE_CATEGORIES.map((c) => c.categoryId));
  for (const g of manifest.guides) {
    assert.match(g.guideId, GUIDE_ID_PATTERN);
    assert.ok(validCategoryIds.has(g.categoryId));
    assert.equal(g.enabled, true);
    assert.ok(g.durationSeconds >= 30 && g.durationSeconds <= 60);
    assert.ok(g.routes.length >= 1);

    for (const lang of ['en', 'vi']) {
      assert.ok(g.title[lang].length > 0);
      assert.ok(g.summary[lang].length > 0);
      assert.ok(g.keywords[lang].length >= 2);
      assert.ok(g.fallbackSteps[lang].length >= 2);
      const src = g.videoSources[lang];
      assert.equal(src.kind, 'cdn-mp4');
      assert.equal(src.url, `${CDN_BASE_URL}${g.guideId}-${lang}.mp4`);
      assert.equal(src.webmFallbackUrl, `${CDN_BASE_URL}${g.guideId}-${lang}.webm`);
      assert.equal(src.posterUrl, `${CDN_BASE_URL}${g.guideId}-${lang}.webp`);
      assert.deepEqual(scanTextForLeaks(src.url), []);
      assert.deepEqual(scanTextForLeaks(g.title[lang]), []);
      assert.deepEqual(scanTextForLeaks(g.summary[lang]), []);
    }
  }
});

test('all scenario routes follow strict lowercase /kebab-case format and map cleanly', () => {
  const navSet = new Set(ADMIN_NAV_ROUTES.map((r) => `/${r}`).filter((r) => r !== '/'));
  let directMatches = 0;

  for (const s of GUIDE_SCENARIOS) {
    const seen = new Set();
    for (const route of s.routes) {
      assert.match(route, ROUTE_PATTERN, `Invalid route format '${route}' on ${s.guideId}`);
      assert.equal(seen.has(route), false, `Duplicate route '${route}' on ${s.guideId}`);
      seen.add(route);
      if (navSet.has(route)) {
        directMatches++;
      }
    }
  }

  // Ensure a strong majority directly match current AdminNavCatalog routes (others are 1.1 planned routes/aliases).
  assert.ok(directMatches >= 20, `Expected >= 20 direct AdminNavCatalog route hits, got ${directMatches}`);
});

test('diacritic-insensitive Vietnamese and English search resolves target clips', () => {
  const shopHits = searchGuides('cua hang elf');
  assert.ok(shopHits.some((g) => g.guideId === 'g17-merchant-shops-hot-reload'));

  const backupHits = searchGuides('khoi phuc');
  assert.ok(backupHits.some((g) => g.guideId === 'g28-undo-restore-backups'));

  const alphaHits = searchGuides('trong suot');
  assert.ok(alphaHits.some((g) => g.guideId === 'g20-hd-visuals-transmog-dropguide'));

  const antiCheatHits = searchGuides('chong gian lan');
  assert.ok(antiCheatHits.some((g) => g.guideId === 'g27-anticheat-limits-bans-logs'));

  const tunnelHits = searchGuides('cloudflare tunnel');
  assert.ok(tunnelHits.some((g) => g.guideId === 'g03-one-click-cloudflare-tunnel'));
});
