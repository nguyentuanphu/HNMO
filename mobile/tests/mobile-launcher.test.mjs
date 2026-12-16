import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const mobileRoot = path.resolve(__dirname, '..');

const {
  extractEnabledRealms,
  isValidHealthPayload,
  probeHnmoServer,
  buildTargetGameUrl,
  buildTargetAccountUrl,
} = await import('../public/js/mobileLauncher.js');

test('mobile/src/mobileBridge.ts stays byte-identical to canonical client/web/src/mobileBridge.ts', () => {
  const canonical = fs.readFileSync(path.resolve(mobileRoot, '../client/web/src/mobileBridge.ts'), 'utf8');
  const mirror = fs.readFileSync(path.join(mobileRoot, 'src/mobileBridge.ts'), 'utf8');
  assert.equal(mirror, canonical);
});

test('extractEnabledRealms filters disabled realms and includes classic when active', () => {
  assert.deepEqual(
    extractEnabledRealms({ connect: { s6: 44406, s9: false, arena: false, classic: 44706 } }),
    ['classic', 's6'],
  );

  assert.deepEqual(
    extractEnabledRealms({ connect: { s6: 44406, s9: 44506, arena: false, classic: false } }),
    ['s6', 's9'],
  );

  assert.deepEqual(
    extractEnabledRealms({ realms: { s6: true, classic: { enabled: true }, arena: { enabled: false }, s9: false } }),
    ['s6', 'classic'],
  );

  assert.equal(extractEnabledRealms(undefined), undefined);
});

test('isValidHealthPayload accepts "ok" or JSON status and rejects HTML captive portal 200 responses', () => {
  assert.equal(isValidHealthPayload('ok'), true);
  assert.equal(isValidHealthPayload(' ok\n'), true);
  assert.equal(isValidHealthPayload({ ok: true }), true);
  assert.equal(isValidHealthPayload('<!doctype html><html><body>Wi-Fi Login</body></html>'), false);
  assert.equal(isValidHealthPayload(''), false);
});

test('probeHnmoServer verifies /health === "ok" and forwards selected ?season= to game and account URLs', async () => {
  const origFetch = globalThis.fetch;
  try {
    globalThis.fetch = async (url) => {
      const s = String(url);
      if (s.endsWith('/health')) return new Response('<!doctype html><html>Captive</html>', { status: 200 });
      return new Response('{}', { status: 200 });
    };
    const captive = await probeHnmoServer('https://play.hnmo.au');
    assert.equal(captive.reachable, false);
    assert.match(captive.error ?? '', /captive portal/i);

    globalThis.fetch = async (url) => {
      const s = String(url);
      if (s.endsWith('/health')) return new Response('ok', { status: 200 });
      if (s.endsWith('/game-name.json')) return new Response(JSON.stringify({ name: 'Test Realm' }), { status: 200 });
      if (s.endsWith('/website/settings')) return new Response(JSON.stringify({ requireWebsiteLogin: true }), { status: 200 });
      if (s.endsWith('/data/seasons.json')) return new Response(JSON.stringify({ connect: { s6: 44406, s9: 44506 } }), { status: 200 });
      return new Response('', { status: 404 });
    };
    const ok = await probeHnmoServer('https://play.hnmo.au');
    assert.equal(ok.reachable, true);
    assert.equal(ok.serverName, 'Test Realm');
    assert.equal(ok.requireWebsiteLogin, true);
    assert.deepEqual(ok.seasons, ['s6', 's9']);
  } finally {
    globalThis.fetch = origFetch;
  }

  assert.equal(
    buildTargetGameUrl('https://play.hnmo.au', null, 's9'),
    'https://play.hnmo.au/index.html#season=s9',
  );
  assert.equal(
    buildTargetAccountUrl('https://play.hnmo.au', 's9'),
    'https://play.hnmo.au/account.html?from=launcher&season=s9',
  );
});
