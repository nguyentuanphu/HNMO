import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

test('websiteTheme.loadWebsiteSettings() fetches /website/settings cleanly with GET, applies theme, and falls back to classic', async () => {
  const prevFetch = globalThis.fetch;
  const prevDoc = globalThis.document;
  const calls = [];
  const docEl = {
    dataset: {},
    style: { setProperty() {}, removeProperty() {} },
  };
  try {
    globalThis.document = {
      documentElement: docEl,
      head: { querySelector: () => null },
      querySelectorAll: () => [],
    };
    globalThis.fetch = async (url, init) => {
      calls.push({ url: String(url), method: init?.method ?? 'GET' });
      return new Response(JSON.stringify({ theme: 'azure', googleClientId: 'gid-1' }), { status: 200 });
    };

    const { loadWebsiteSettings, applyWebsiteTheme } = await import('../public/js/websiteTheme.js');
    const clientId = await loadWebsiteSettings();
    assert.equal(clientId, 'gid-1');
    assert.equal(calls.length, 1);
    assert.equal(calls[0].url, '/website/settings');
    assert.equal(calls[0].method, 'GET');
    assert.equal(docEl.dataset.websiteTheme, 'azure');

    applyWebsiteTheme('bogus');
    assert.equal(docEl.dataset.websiteTheme, 'classic');
  } finally {
    globalThis.fetch = prevFetch;
    globalThis.document = prevDoc;
  }
});

test('main.ts fetches public website settings via /website/settings and measures ping via GET /health', () => {
  const mainSrc = fs.readFileSync(path.resolve(__dirname, '../src/main.ts'), 'utf8');
  assert.doesNotMatch(mainSrc, /['"]\/api\/website\/settings(?:\/public)?['"]/);
  assert.match(mainSrc, /fetch\(\s*'\/website\/settings'\s*\)/);
  assert.match(mainSrc, /websiteSettingsUrlForSeason\(/);
  assert.match(mainSrc, /syncVipBodyClass\(/);
  assert.match(mainSrc, /window\.addEventListener\(\s*'hnmo-vip-open'\s*,\s*\(\)\s*=>\s*\{\s*if\s*\(\s*!vipEnabled\s*\)\s*return;/);
  assert.doesNotMatch(mainSrc, /fetch\(\s*'\/website\/settings'\s*,\s*\{\s*method:\s*'HEAD'/);
  assert.match(mainSrc, /fetch\(\s*'\/health'\s*,\s*\{\s*method:\s*'GET'/);
});
