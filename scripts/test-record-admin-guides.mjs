import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import {
  GUIDE_CATEGORIES,
  GUIDE_SCENARIOS,
  resolveScenarioSelection,
  validateScenarioRegistry,
} from './guides-scenarios.mjs';
import {
  CDN_BASE_URL,
  assertLoopbackBaseUrl,
  buildManifestFragment,
  computeSha256Hex,
  parseArgs,
  scanTextForLeaks,
  scrubScenarioContent,
  validateDurationSeconds,
} from './record-admin-guides.mjs';

test('registry has 6 categories x 5 clips = 30 valid EN/VI scenarios (VG-T07)', () => {
  const errors = validateScenarioRegistry(GUIDE_SCENARIOS, GUIDE_CATEGORIES);
  assert.deepEqual(errors, []);
  assert.equal(GUIDE_CATEGORIES.length, 6);
  assert.equal(GUIDE_SCENARIOS.length, 30);

  for (const s of GUIDE_SCENARIOS) {
    assert.deepEqual(scrubScenarioContent(s), [], `Leak detected in ${s.guideId}`);
  }
});

test('scenario selector resolves single id, group:<categoryId>, and all', () => {
  assert.equal(resolveScenarioSelection('all').length, 30);
  assert.equal(resolveScenarioSelection('group:setup-online').length, 5);
  assert.equal(resolveScenarioSelection('g17-merchant-shops-hot-reload').length, 1);
  assert.throws(() => resolveScenarioSelection('group:unknown'));
  assert.throws(() => resolveScenarioSelection('g99-missing'));
});

test('duration gate and loopback URL guard enforce safety bounds', () => {
  assert.equal(validateDurationSeconds(30), true);
  assert.equal(validateDurationSeconds(60), true);
  assert.throws(() => validateDurationSeconds(19));
  assert.throws(() => validateDurationSeconds(76));

  assert.equal(assertLoopbackBaseUrl('http://127.0.0.1:8080/'), 'http://127.0.0.1:8080');
  assert.equal(assertLoopbackBaseUrl('http://localhost:5000'), 'http://localhost:5000');
  assert.throws(() => assertLoopbackBaseUrl('https://hnmo.au'));
  assert.throws(() => assertLoopbackBaseUrl('ftp://127.0.0.1:21'));

  assert.throws(() => parseArgs(['--lang', 'fr']));
});

test('PII, secret, and GitHub scrub gate catches leaks cleanly', () => {
  const fakeEmail = ['player', '@', 'example', '.com'].join('');
  const fakeIp = ['10', '20', '30', '40'].join('.');
  const fakeStripe = ['sk', 'live', '1234567890abcdef'].join('_');
  const fakeGhToken = ['ghp', '1234567890abcdefghij123456'].join('_');
  const fakeRepo = ['git', 'hub.com'].join('');

  assert.ok(scanTextForLeaks(fakeEmail).includes('email'));
  assert.ok(scanTextForLeaks(fakeIp).includes('ipv4'));
  assert.ok(scanTextForLeaks(fakeStripe).includes('stripe-key'));
  assert.ok(scanTextForLeaks(fakeGhToken).includes('github-token'));
  assert.ok(scanTextForLeaks(fakeRepo).includes('repo-link'));
  assert.deepEqual(scanTextForLeaks('Welcome to HNMO Admin Panel 1.1.0'), []);
});

test('manifest fragment emits schemaVersion 2 with strict download.hnmo.au origins', () => {
  const digest = computeSha256Hex('clip-bytes');
  assert.match(digest, /^[0-9a-f]{64}$/);

  const digests = new Map([['g01-first-time-setup:en', digest]]);
  const manifest = buildManifestFragment([GUIDE_SCENARIOS[0]], digests, '2026-12-30T07:25:00Z');
  assert.equal(manifest.schemaVersion, 2);
  assert.equal(manifest.cdnBaseUrl, CDN_BASE_URL);
  assert.equal(manifest.categories.length, 6);
  assert.equal(manifest.guides.length, 1);
  assert.equal(manifest.guides[0].videoSources.en.sha256, digest);
  assert.equal(manifest.guides[0].videoSources.en.url, 'https://download.hnmo.au/guides/g01-first-time-setup-en.mp4');
  assert.equal(manifest.guides[0].videoSources.vi.sha256, null);
});

test('CLI --guide all --lang both --dry-run validates all 60 EN/VI runs (VG-T05)', () => {
  const tmp = mkdtempSync(join(tmpdir(), 'hnmo-guides-dry-'));
  try {
    const out = execFileSync(
      process.execPath,
      ['scripts/record-admin-guides.mjs', '--guide', 'all', '--lang', 'both', '--out', tmp, '--dry-run'],
      { encoding: 'utf8' },
    );
    assert.match(out, /Validated 30 scenarios \(60 EN\/VI runs\)/);
    assert.match(out, /HNMO_DEVELOPER_HUB=off/);
    assert.match(out, /HNMO_PORT_OFFSET=3000/);

    const manifestPath = join(tmp, 'guides-manifest.dry-run.json');
    assert.equal(existsSync(manifestPath), true);
    const parsed = JSON.parse(readFileSync(manifestPath, 'utf8'));
    assert.equal(parsed.schemaVersion, 2);
    assert.equal(parsed.guides.length, 30);
  } finally {
    rmSync(tmp, { recursive: true, force: true });
  }
});
