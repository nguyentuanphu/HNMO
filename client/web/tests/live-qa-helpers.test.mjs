// Pure logic unit tests and source-hygiene invariants for live real-server E2E & soak suites.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import {
  buildRealmSoakPlan,
  evaluateMemoryGrowth,
  parseSoakArgs,
  scanLogForErrors,
} from '../../../tools/soak/run-4realm-soak.mjs';
import {
  ALL_QA_PHASES,
  buildLiveQaPlan,
  parseLiveQaArgs,
  sanitizeQaReportText,
  writeQaSummaryReport,
} from '../../../tools/soak/run-live-108-qa.mjs';
import { dropCells } from './e2e/dropCells.mjs';
import { loopbackHubOrOff } from './release/b9-b10-helpers.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');
const e2eDir = path.join(__dirname, 'e2e');
const releaseDir = path.join(__dirname, 'release');

const LIVE_SPEC_FILES = [
  'live-gameplay-full.spec.ts',
  'live-events-end-to-end.spec.ts',
  'mobile-hud-interactive.spec.ts',
  'live-108-system-parity.spec.ts',
];
const WEBSITE_THEME_SPEC_FILES = ['website-all-themes-datapoints.spec.ts'];
const LIVE_HELPER_FILES = ['liveHelpers.ts', 'mobileHudHelpers.ts'];
const RELEASE_LIVE_FILES = ['bot-30m-soak.spec.ts'];

function evaluateCompatibility(seasonColumn, eventKey) {
  if (seasonColumn === 'arena') {
    return { supported: false, reason: 'Arena realm disables normal S6/S9 events.' };
  }
  if (seasonColumn === 'classic' && (eventKey === 'chaosCastle' || eventKey === 'illusionTemple')) {
    return { supported: false, reason: `Classic omits ${eventKey}.` };
  }
  return { supported: true };
}

function resolveColumn(envColumn, serverVersion, serverTitle, maximumLevel) {
  const norm = (envColumn ?? '').trim().toLowerCase();
  if (norm === 's9') return 's9';
  if (norm === 'arena') return 'arena';
  if (norm === 'classic' || norm === '097d' || norm === 'v097d') return 'classic';
  const ver = (serverVersion ?? '').trim().toLowerCase();
  if (ver === 'classic' || ver === '0.97d' || ver === '097d') return 'classic';
  if (serverTitle && /\b(classic|0\.97d|v097d)\b/i.test(serverTitle)) return 'classic';
  if (maximumLevel === 350) return 'classic';
  return 's6';
}

function sawHpDropFromBaseline(initialHealth, observedHp, dead) {
  const baseline = initialHealth >= 0 ? initialHealth : 1;
  return (observedHp >= 0 && observedHp < baseline) || dead;
}

test('season and compatibility matrix handles S6.3, S9, Classic (0.97d), and Arena cleanly', () => {
  assert.equal(resolveColumn(undefined, undefined, 'Season 6.3 World 1', 400), 's6');
  assert.equal(resolveColumn('s9', undefined, undefined), 's9');
  assert.equal(resolveColumn('arena', undefined, undefined), 'arena');
  assert.equal(resolveColumn(undefined, '0.97d', undefined), 'classic');
  assert.equal(resolveColumn(undefined, undefined, 'Origin (Classic 0.97d)'), 'classic');
  assert.equal(resolveColumn(undefined, undefined, 'MU Origin', 350), 'classic');

  for (const col of ['s6', 's9']) {
    for (const ev of ['bloodCastle', 'devilSquare', 'chaosCastle', 'illusionTemple']) {
      assert.equal(evaluateCompatibility(col, ev).supported, true, `${col} must run ${ev}`);
    }
  }

  for (const ev of ['bloodCastle', 'devilSquare', 'chaosCastle', 'illusionTemple']) {
    assert.equal(evaluateCompatibility('arena', ev).supported, false, `arena must skip ${ev}`);
  }

  assert.equal(evaluateCompatibility('classic', 'bloodCastle').supported, true);
  assert.equal(evaluateCompatibility('classic', 'devilSquare').supported, true);
  assert.equal(evaluateCompatibility('classic', 'chaosCastle').supported, false);
  assert.equal(evaluateCompatibility('classic', 'illusionTemple').supported, false);
});

test('HP drop baseline refuses false positives for pre-injured targets and confirms real drops', () => {
  assert.equal(sawHpDropFromBaseline(-1, -1, false), false);
  assert.equal(sawHpDropFromBaseline(-1, 0.85, false), true);
  assert.equal(sawHpDropFromBaseline(0.6, 0.6, false), false);
  assert.equal(sawHpDropFromBaseline(0.6, 0.4, false), true);
  assert.equal(sawHpDropFromBaseline(0.6, 0, true), true);
});

test('4-realm soak orchestrator builds dry-run plans, checks memory growth, and flags log errors', () => {
  const opts = parseSoakArgs(['--dry-run', '--realms=s6,classic,arena', '--duration-ms=120000', '--with-bot-soak', '--no-killall'], {});
  const plan = buildRealmSoakPlan(opts);
  assert.equal(plan.length, 3);
  assert.equal(plan[0].env.HNMO_SEASON_COLUMN, 's6');
  assert.equal(plan[1].env.HNMO_SEASON_COLUMN, 'classic');
  assert.equal(plan[2].env.HNMO_SEASON_COLUMN, 'arena');
  assert.equal(plan[0].env.HNMO_LIVE_NO_KILLALL, '1');
  assert.ok(plan[0].command.includes('tests/release/bot-30m-soak.spec.ts'));

  assert.equal(evaluateMemoryGrowth([200, 240, 260], 100).ok, true);
  assert.equal(evaluateMemoryGrowth([200, 350], 100).ok, false);

  const hits = scanLogForErrors('[Information] ok\n[Error] boom\n[Fatal] halt\n');
  assert.equal(hits.length, 2);
});

function findOverlappingRects(rects, minOverlapPx = 1) {
  const overlaps = [];
  for (let i = 0; i < rects.length; i++) {
    for (let j = i + 1; j < rects.length; j++) {
      const a = rects[i];
      const b = rects[j];
      const overlapX = Math.min(a.right, b.right) - Math.max(a.left, b.left);
      const overlapY = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
      if (overlapX > minOverlapPx && overlapY > minOverlapPx) {
        overlaps.push({ a: a.name, b: b.name, overlapX, overlapY });
      }
    }
  }
  return overlaps;
}

function isWithinViewport(rect, viewport, tolerancePx = 2) {
  return (
    rect.left >= -tolerancePx
    && rect.top >= -tolerancePx
    && rect.right <= viewport.width + tolerancePx
    && rect.bottom <= viewport.height + tolerancePx
  );
}

function isInsideCenterPlayArea(rect, viewport) {
  const center = {
    left: viewport.width * 0.3,
    right: viewport.width * 0.7,
    top: viewport.height * 0.3,
    bottom: viewport.height * 0.7,
  };
  return (
    rect.left < center.right
    && rect.right > center.left
    && rect.top < center.bottom
    && rect.bottom > center.top
  );
}

test('mobile HUD landscape geometry guards detect collisions, clipping, and center obstruction', () => {
  const cleanCornerHud = [
    { name: 'hero', left: 8, top: 6, right: 182, bottom: 64, width: 174, height: 58 },
    { name: 'menu', left: 750, top: 6, right: 790, bottom: 46, width: 40, height: 40 },
    { name: 'stick', left: 12, top: 282, right: 108, bottom: 378, width: 96, height: 96 },
    { name: 'fight', left: 770, top: 316, right: 834, bottom: 380, width: 64, height: 64 },
  ];
  assert.deepEqual(findOverlappingRects(cleanCornerHud, 1), []);
  for (const r of cleanCornerHud) {
    assert.equal(isWithinViewport(r, { width: 844, height: 390 }), true);
    assert.equal(isInsideCenterPlayArea(r, { width: 844, height: 390 }), false);
  }

  const collidingSkillArc = [
    { name: 's2', left: 696, top: 301, right: 736, bottom: 341, width: 40, height: 40 },
    { name: 's3', left: 718, top: 264, right: 758, bottom: 304, width: 40, height: 40 },
  ];
  const detected = findOverlappingRects(collidingSkillArc, 1);
  assert.equal(detected.length, 1);
  assert.deepEqual({ overlapX: detected[0].overlapX, overlapY: detected[0].overlapY }, { overlapX: 18, overlapY: 3 });

  assert.equal(isWithinViewport({ name: 'clipped', left: 0, top: 0, right: 200, bottom: 429, width: 200, height: 429 }, { width: 844, height: 390 }), false);
  assert.equal(isInsideCenterPlayArea({ name: 'centerModal', left: 320, top: 150, right: 500, bottom: 250, width: 180, height: 100 }, { width: 844, height: 390 }), true);
});

test('master 1.0.8 QA orchestrator builds phase plans for quick, standard, and soak modes and parses --summary-out', () => {
  const quick = parseLiveQaArgs(['--dry-run', '--mode=quick', '--with-dotnet', '--summary-out', 'docs/reference/qa-logs/quick.md'], {});
  const quickPlan = buildLiveQaPlan(quick);
  assert.deepEqual(quick.phases, ['unit']);
  assert.equal(quick.summaryOut, 'docs/reference/qa-logs/quick.md');
  assert.equal(quickPlan.some((s) => s.id === 'unit:typecheck'), true);
  assert.equal(quickPlan.some((s) => s.id === 'unit:dotnet-tests'), true);
  assert.equal(quickPlan.some((s) => s.phase === 'soak'), false);
  for (const step of quickPlan) {
    assert.equal(step.env.HNMO_DEVELOPER_HUB, 'off', `${step.id} must set HNMO_DEVELOPER_HUB=off`);
  }

  const soak = parseLiveQaArgs(['--dry-run', '--mode=soak', '--realms=s6,arena,classic', '--duration-ms=1800000', '--summary-out=docs/reference/qa-logs/soak.json'], {});
  const soakPlan = buildLiveQaPlan(soak);
  assert.deepEqual(soak.phases, ALL_QA_PHASES);
  assert.equal(soak.summaryOut, 'docs/reference/qa-logs/soak.json');
  assert.equal(soakPlan.some((s) => s.id === 'themes:website-all-6'), true);
  assert.equal(soakPlan.some((s) => s.id === 'gameplay:s6'), true);
  assert.equal(soakPlan.some((s) => s.id === 'events:s6'), true);
  assert.equal(soakPlan.some((s) => s.id === 'gameplay:arena'), false);
  assert.equal(soakPlan.some((s) => s.id === 'events:arena'), false);
  assert.equal(soakPlan.some((s) => s.id === 'mobile:arena'), true);
  assert.equal(soakPlan.some((s) => s.id === 'gameplay:classic'), true);
  assert.equal(soakPlan.some((s) => s.id === 'autoplay:window1-s6'), true);
  assert.equal(soakPlan.some((s) => s.id === 'parity:108-system'), true);
  const soakStep = soakPlan.find((s) => s.phase === 'soak');
  assert.ok(soakStep && soakStep.env.BOT_SOAK_DURATION_MS === '1800000');
  for (const step of soakPlan) {
    assert.equal(step.env.HNMO_DEVELOPER_HUB, 'off', `soak plan step ${step.id} must set HNMO_DEVELOPER_HUB=off`);
  }
  assert.throws(() => parseLiveQaArgs(['--summary-out'], {}));
});

test('master 1.0.8 QA orchestrator sets BASE_URL/ADMIN_URL, isolated-demo, hub=off, per-realm admin map, forwards soak args, and never exposes env credentials', () => {
  const secretEnv = {
    BASE_URL: 'http://127.0.0.1:8081',
    ADMIN_URL: 'http://127.0.0.1:8095',
    ADMIN_USER: 'env-only-operator',
    ADMIN_PASSWORD: 'env-only-secret-value',
  };
  const opts = parseLiveQaArgs(
    [
      '--dry-run',
      '--mode=soak',
      '--realms=s6,s9,classic,arena',
      '--duration-ms=120000',
      '--base-url=http://127.0.0.1:18081',
      '--admin-url=http://127.0.0.1:18095',
      '--admin-urls=s6=http://127.0.0.1:18095,s9=http://127.0.0.1:18096,arena=http://127.0.0.1:18097,classic=http://127.0.0.1:18098',
      '--log-dir=./rc-logs',
    ],
    secretEnv,
  );
  const plan = buildLiveQaPlan(opts);

  const themes = plan.find((s) => s.id === 'themes:website-all-6');
  assert.equal(themes.env.BASE_URL, 'http://127.0.0.1:18081');
  assert.equal(themes.env.HNMO_DEVELOPER_HUB, 'off');

  const expectedAdmin = {
    s6: 'http://127.0.0.1:18095',
    s9: 'http://127.0.0.1:18096',
    arena: 'http://127.0.0.1:18097',
    classic: 'http://127.0.0.1:18098',
  };
  for (const realm of ['s6', 's9', 'classic', 'arena']) {
    const mobile = plan.find((s) => s.id === `mobile:${realm}`);
    assert.equal(mobile.env.BASE_URL, 'http://127.0.0.1:18081');
    assert.equal(mobile.env.ADMIN_URL, expectedAdmin[realm]);
    assert.equal(mobile.env.HNMO_E2E_ISOLATED_DEMO, '1');
    assert.equal(mobile.env.HNMO_DEVELOPER_HUB, 'off');
    assert.equal(mobile.env.HNMO_SEASON_COLUMN, realm);
  }
  assert.equal(plan.find((s) => s.id === 'gameplay:s9').env.ADMIN_URL, 'http://127.0.0.1:18096');
  assert.equal(plan.find((s) => s.id === 'events:classic').env.HNMO_RUN_LIVE_EVENTS, '1');

  // Default offset derivation (+0/+1/+2/+3) when --admin-urls is omitted on multi-realm runs:
  const derivedOpts = parseLiveQaArgs(['--dry-run', '--mode=standard', '--realms=s6,s9,arena,classic', '--admin-url=http://127.0.0.1:8095'], {});
  const derivedPlan = buildLiveQaPlan(derivedOpts);
  assert.equal(derivedPlan.find((s) => s.id === 'mobile:s6').env.ADMIN_URL, 'http://127.0.0.1:8095');
  assert.equal(derivedPlan.find((s) => s.id === 'mobile:s9').env.ADMIN_URL, 'http://127.0.0.1:8096');
  assert.equal(derivedPlan.find((s) => s.id === 'mobile:arena').env.ADMIN_URL, 'http://127.0.0.1:8097');
  assert.equal(derivedPlan.find((s) => s.id === 'mobile:classic').env.ADMIN_URL, 'http://127.0.0.1:8098');

  // Soak command forwards URLs + admin-urls + log-dir and works with run-4realm-soak parser:
  const soakStep = plan.find((s) => s.id === 'soak:4realm');
  assert.ok(soakStep.command.includes('--base-url=http://127.0.0.1:18081'));
  assert.ok(soakStep.command.includes('--admin-url=http://127.0.0.1:18095'));
  assert.ok(soakStep.command.includes('--admin-urls=s6=http://127.0.0.1:18095,s9=http://127.0.0.1:18096,classic=http://127.0.0.1:18098,arena=http://127.0.0.1:18097'));
  assert.ok(soakStep.command.includes('--log-dir=./rc-logs'));
  const forwardedArgs = soakStep.command.split(/\s+/).slice(2);
  const soakParsed = parseSoakArgs(forwardedArgs, secretEnv);
  const soakSubPlan = buildRealmSoakPlan(soakParsed);
  assert.equal(soakSubPlan.find((s) => s.realm === 's9').env.ADMIN_URL, 'http://127.0.0.1:18096');
  assert.equal(soakSubPlan.find((s) => s.realm === 'classic').env.BASE_URL, 'http://127.0.0.1:18081');

  // CLI credential flags are forbidden, and env credentials never leak into plan/opts JSON:
  assert.throws(() => parseLiveQaArgs(['--admin-user=bad'], {}), /environment variables only/);
  assert.throws(() => parseLiveQaArgs(['--admin-password=bad'], {}), /environment variables only/);
  assert.throws(() => parseSoakArgs(['--admin-password=bad'], {}), /environment variables only/);
  const serialized = JSON.stringify({ opts, plan, soakParsed, soakSubPlan });
  assert.equal(serialized.includes('env-only-operator'), false);
  assert.equal(serialized.includes('env-only-secret-value'), false);
  assert.equal(serialized.includes('ADMIN_USER'), false);
  assert.equal(serialized.includes('ADMIN_PASSWORD'), false);
});

test('QA summary sanitizer redacts local paths, worktrees, handles, GitHub URLs, secrets, and external IPs for qa-logs', () => {
  const ghHost = ['github', 'com'].join('.');
  const wsWord = ['Work', 'Space'].join('');
  const handle = ['nguyen', 'tuan', 'phu'].join('');
  const wtName = ['HNMO', '108', 'live', 'qa', 'spec'].join('-');
  const winPrefix = ['C', ':\\\\Users\\\\', 'ng', 'uye\\\\', wsWord, '\\\\', wtName, '\\\\client'].join('');
  const msysPrefix = ['/d/', wsWord, '/', wtName, '/log.txt'].join('');
  const unixHome = ['/Users/', handle, '/src'].join('');
  const url = `https://${ghHost}/${handle}/HNMO/issues/1`;
  const token = ['ghp', '_1234567890abcdef123456'].join('');
  const extIp = [8, 8, 8, 8].join('.');

  const dirty = [
    `fail at ${winPrefix}`,
    `msys ${msysPrefix}`,
    `unix ${unixHome}`,
    `actor @${handle} url ${url}`,
    `secret token=${token} ext ${extIp} local 127.0.0.1 private 192.168.1.50 ver Version=1.0.8.0`,
  ].join('\n');

  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-qa-summary-'));
  try {
    const outPath = path.join(tmpDir, 'summary.md');
    const written = writeQaSummaryReport(outPath, {
      status: 'fail',
      mode: 'standard',
      realms: ['s6'],
      phases: ['unit'],
      startedAtIso: '2026-12-19T00:00:00.000Z',
      finishedAtIso: '2026-12-19T00:00:05.000Z',
      durationMs: 5000,
      rssSamplesMb: [40, 42],
      rssDeltaMb: 2,
      steps: [{ id: 'unit:typecheck', phase: 'unit', realm: 'all', status: 'pass', durationMs: 5000, command: 'npm --prefix client/web run typecheck' }],
      logFindings: [],
      error: dirty,
    });

    assert.equal(fs.existsSync(outPath), true);
    assert.equal(sanitizeQaReportText(dirty).includes(handle), false);
    assert.equal(written.includes(ghHost), false);
    assert.equal(written.includes(wsWord), false);
    assert.equal(written.includes(wtName), false);
    assert.equal(written.includes(token), false);
    assert.equal(written.includes(extIp), false);
    assert.equal(/[A-Za-z]:[\\/]/.test(written), false);
    assert.equal(written.includes('127.0.0.1'), true);
    assert.equal(written.includes('192.168.1.50'), true);
    assert.equal(written.includes('Version=1.0.8.0'), true);
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
});

test('Classic VIP gating honors /website/settings?season= and hnmo-no-vip across E2E specs', () => {
  for (const name of ['live-gameplay-full.spec.ts', 'mobile-hud-interactive.spec.ts', 'live-108-system-parity.spec.ts']) {
    const src = fs.readFileSync(path.join(e2eDir, name), 'utf8');
    assert.ok(src.includes('/website/settings?season='), `${name} must scope /website/settings with ?season=`);
    assert.ok(src.includes('hnmo-no-vip'), `${name} must inspect body.hnmo-no-vip alongside vipEnabled`);
  }
});

test('resolveLiveEventPlan maps Classic 0.97d away from post-0.97d tiers and maps', () => {
  const liveHelpersSrc = fs.readFileSync(path.join(e2eDir, 'liveHelpers.ts'), 'utf8');
  assert.ok(liveHelpersSrc.includes('export function resolveLiveEventPlan'));
  assert.ok(liveHelpersSrc.includes("miniGameName: 'Blood Castle 6'"));
  assert.ok(liveHelpersSrc.includes("miniGameName: 'Devil Square 4'"));
  assert.ok(liveHelpersSrc.includes('expectedMaps: [16]'));
  assert.ok(liveHelpersSrc.includes('expectedMaps: [9]'));

  const gameplaySrc = fs.readFileSync(path.join(e2eDir, 'live-gameplay-full.spec.ts'), 'utf8');
  assert.ok(gameplaySrc.includes("compat.seasonColumn === 'classic'"), 'Chaos Machine and progression must branch for Classic 0.97d');
  assert.ok(gameplaySrc.includes('Fruit'), 'Classic Chaos Machine test must target 0.97d Fruit mix (mix 6)');
});

test('live E2E and soak files use genuine server play (zero packet feed(), zero any, zero @ts-ignore)', () => {
  const helpersSrc = fs.readFileSync(path.join(e2eDir, 'liveHelpers.ts'), 'utf8');
  assert.ok(helpersSrc.includes('export function evaluateEventCompatibility'), 'compatibility export missing');
  assert.ok(helpersSrc.includes('export function resolveSeasonColumn'), 'column resolver missing');
  assert.match(helpersSrc, /openStageWorld\(page, only \? undefined : requested/, 'enterSeasonAccount & compatibility must open the requested season in the 3D stage');

  const mobileHelpersSrc = fs.readFileSync(path.join(e2eDir, 'mobileHudHelpers.ts'), 'utf8');
  assert.ok(mobileHelpersSrc.includes('MOBILE_LANDSCAPE_VIEWPORTS'));
  assert.ok(mobileHelpersSrc.includes('844') && mobileHelpersSrc.includes('932') && mobileHelpersSrc.includes('1024'));
  assert.ok(mobileHelpersSrc.includes('export function findOverlappingRects'));
  assert.ok(mobileHelpersSrc.includes('export async function inspectRmlArtwork'));

  const themeSpecSrc = fs.readFileSync(path.join(e2eDir, 'website-all-themes-datapoints.spec.ts'), 'utf8');
  for (const theme of ['classic', 'azure', 'ember', 'jade', 'violet', 'parchment']) {
    assert.ok(themeSpecSrc.includes(`'${theme}'`), `website-all-themes-datapoints.spec.ts missing theme ${theme}`);
  }

  const filesToScan = [
    ...LIVE_SPEC_FILES.map((name) => ({ label: name, fullPath: path.join(e2eDir, name), requireDemo: true })),
    ...WEBSITE_THEME_SPEC_FILES.map((name) => ({ label: name, fullPath: path.join(e2eDir, name), requireDemo: false })),
    ...LIVE_HELPER_FILES.map((name) => ({ label: name, fullPath: path.join(e2eDir, name), requireDemo: false })),
    ...RELEASE_LIVE_FILES.map((name) => ({ label: name, fullPath: path.join(releaseDir, name), requireDemo: true })),
    { label: 'tools/soak/run-4realm-soak.mjs', fullPath: path.join(repoRoot, 'tools/soak/run-4realm-soak.mjs'), requireDemo: false },
    { label: 'tools/soak/run-live-108-qa.mjs', fullPath: path.join(repoRoot, 'tools/soak/run-live-108-qa.mjs'), requireDemo: false },
  ];

  for (const entry of filesToScan) {
    assert.equal(fs.existsSync(entry.fullPath), true, `Missing expected file ${entry.label}`);
    const src = fs.readFileSync(entry.fullPath, 'utf8');
    assert.equal(/\bfeed\s*\(/i.test(src) || /inject\w*packet/i.test(src), false, `${entry.label} must not inject synthetic packets`);
    assert.equal(/: any\b|\bas any\b|<any>/.test(src), false, `${entry.label} must avoid TypeScript any`);
    assert.equal(/@ts-ignore|@ts-expect-error|eslint-disable/.test(src), false, `${entry.label} must avoid suppression directives`);
    if (entry.requireDemo) {
      assert.equal(src.includes('requireIsolatedDemo'), true, `${entry.label} must require an isolated demo server`);
    }
  }
});

function walkFiles(dir, out = []) {
  if (!fs.existsSync(dir)) return out;
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    if (entry.name === 'bin' || entry.name === 'obj' || entry.name === 'node_modules' || entry.name === 'test-results') {
      continue;
    }
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      walkFiles(full, out);
    } else if (entry.isFile()) {
      out.push(full);
    }
  }
  return out;
}

function hasHubOffOrLoopbackStub(src) {
  // "??=" and "||=" are only a default: an address inherited from the shell would still be used.
  return !/HNMO_DEVELOPER_HUB['"\]]*\s*(?:\?\?|\|\|)=/.test(src)
    && (/HNMO_DEVELOPER_HUB[^\r\n]{0,80}(?:['"]off['"]|=\s*off\b|127\.0\.0\.1|localhost)/i.test(src)
      || /HNMO_DEVELOPER_HUB\s*=\s*loopbackHubOrOff\(/.test(src));
}

/** The hub address which is left after a Playwright config's own line ran with the given address in the environment. */
function hubAfterConfig(src, inherited) {
  const line = /^process\.env\.HNMO_DEVELOPER_HUB\b.*$/m.exec(src)?.[0] ?? '';
  const fakeProcess = { env: { HNMO_DEVELOPER_HUB: inherited } };
  new Function('process', 'loopbackHubOrOff', line)(fakeProcess, loopbackHubOrOff);
  return fakeProcess.env.HNMO_DEVELOPER_HUB;
}

test('the hub guard refuses a runner which keeps an inherited hub address', () => {
  assert.equal(hasHubOffOrLoopbackStub("process.env.HNMO_DEVELOPER_HUB = 'off';"), true);
  assert.equal(hasHubOffOrLoopbackStub('process.env.HNMO_DEVELOPER_HUB = loopbackHubOrOff(process.env.HNMO_DEVELOPER_HUB);'), true);
  assert.equal(hasHubOffOrLoopbackStub("process.env.HNMO_DEVELOPER_HUB ??= 'off';"), false);
  assert.equal(hasHubOffOrLoopbackStub("process.env['HNMO_DEVELOPER_HUB'] ||= 'off';"), false);
  assert.equal(hubAfterConfig("process.env.HNMO_DEVELOPER_HUB ??= 'off';", 'https://hub.example.invalid'), 'https://hub.example.invalid');
});

test('test, QA, soak, e2e, and throwaway smoke runners never report to the real developer hub', () => {
  // 1. Explicit regression guard for every audited runner, Playwright config, smoke script, and process-spawning test.
  const auditedTargets = [
    'tools/soak/run-live-108-qa.mjs',
    'tools/soak/run-4realm-soak.mjs',
    'tools/local-checks/npc-sweep/playwright.npc-sweep.config.ts',
    'client/web/playwright.config.ts',
    'client/web/playwright.reconnect-real.config.ts',
    'client/web/playwright.release.config.ts',
    'client/web/tests/fixtures/server-config/playwright.config.ts',
    'client/web/tests/e2e/control.spec.ts',
    'client/web/tests/e2e/performance-mode.spec.ts',
    'client/web/tests/reconnect-real/stack.sh',
    'client/web/tests/reconnect-real/run-audit.sh',
    'client/web/tests/reconnect-real/support.ts',
    'client/web/tests/host-update-e2e.py',
    'client/web/tools/hnmo/release-gate.mjs',
    'client/web/tools/hnmo/smoke-unix-package.sh',
    'client/web/tools/hnmo/smoke-windows-folder.ps1',
    'client/web/tools/hnmo/verify-linux-container.sh',
    'client/web/tools/hnmo/smoke-security-obfuscated.py',
    'server/tests/asset-crash-harness/run.sh',
    'client/web/launcher-tests/SeasonArenaRuleTests.cs',
    'client/web/launcher-tests/BridgeAuditFixesTests.cs',
    'client/web/launcher-tests/ShieldAndBridgeHardeningTests.cs',
    'client/web/launcher-tests/ObfuscatedSignedSmokeTests.cs',
    'server/tests/HNMO.Tests/SecondaryPostgresStartupTests.cs',
    'server/tests/HNMO.Tests/FolderProcessTests.cs',
  ];

  for (const rel of auditedTargets) {
    const full = path.join(repoRoot, rel);
    assert.equal(fs.existsSync(full), true, `Missing audited target ${rel}`);
    const src = fs.readFileSync(full, 'utf8');
    assert.equal(hasHubOffOrLoopbackStub(src), true, `${rel} must set or enforce HNMO_DEVELOPER_HUB=off (or a loopback stub)`);
    assert.equal(/HNMO_DEVELOPER_HUB[^\r\n]*hnmo\.au/i.test(src), false, `${rel} must never point HNMO_DEVELOPER_HUB to the real hub`);
  }

  // 2. Dynamic scan across soak tools, Playwright configs, and runtime-spawning scripts/tests.
  const scanRoots = [
    path.join(repoRoot, 'tools'),
    path.join(repoRoot, 'client/web/tests'),
    path.join(repoRoot, 'client/web/launcher-tests'),
    path.join(repoRoot, 'server/tests'),
  ];
  const allScanned = [
    ...walkFiles(path.join(repoRoot, 'client/web')).filter((f) => path.dirname(f) === path.join(repoRoot, 'client/web') && /^playwright.*\.config\.ts$/.test(path.basename(f))),
    ...scanRoots.flatMap((root) => walkFiles(root)),
  ];

  for (const full of allScanned) {
    const rel = path.relative(repoRoot, full).replace(/\\/g, '/');
    const ext = path.extname(full).toLowerCase();
    const src = fs.readFileSync(full, 'utf8');

    if (/^playwright.*\.config\.ts$/.test(path.basename(full))) {
      assert.equal(hasHubOffOrLoopbackStub(src), true, `${rel} must set HNMO_DEVELOPER_HUB=off`);
      for (const inherited of [undefined, '', 'https://hub.example.invalid']) {
        assert.equal(hubAfterConfig(src, inherited), 'off', `${rel} must not keep the inherited hub address "${inherited}"`);
      }
    }

    if (rel.startsWith('tools/soak/') && ['.mjs', '.js', '.ts', '.ps1', '.sh'].includes(ext)) {
      assert.equal(hasHubOffOrLoopbackStub(src), true, `${rel} must set HNMO_DEVELOPER_HUB=off`);
    }

    // Any test/script spawning a live HNMO bridge or server binary must disable the hub or point to a loopback stub.
    const spawnsRuntime =
      (/(?:spawn|execFile|execSync|subprocess\.(?:Popen|run))\s*\([^)]*(?:bridgeDll|SERVER_DLL|BRIDGE_DLL|HNMO\.dll|HNMO\.Startup)/s.test(src))
      || (/spawn\s*\(\s*['"]dotnet['"]\s*,\s*\[[^\]]*(?:dll|HNMO\.dll|HNMO\.Startup)/is.test(src) && /(?:HNMO\.dll|HNMO\.Startup)/.test(src))
      || (/new\s+ProcessStartInfo\([^)]*(?:bridgeDll|startupDll|probe|python)/i.test(src) && /(?:HNMO\.dll|HNMO\.Startup\.dll|smoke-security-obfuscated\.py)/.test(src));

    if (spawnsRuntime) {
      assert.equal(hasHubOffOrLoopbackStub(src), true, `${rel} spawns HNMO runtime without HNMO_DEVELOPER_HUB=off or loopback stub`);
    }
  }
});

test('the live QA runner fails when its realms and phases leave nothing to test', () => {
  const summary = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-qa-')), 'summary.json');
  try {
    const run = spawnSync(process.execPath, [
      path.join(repoRoot, 'tools/soak/run-live-108-qa.mjs'), '--realms=arena', '--phases=gameplay,events', `--summary-out=${summary}`,
    ], { cwd: repoRoot, encoding: 'utf8', timeout: 30_000, env: { ...process.env, HNMO_DEVELOPER_HUB: 'off' } });

    assert.equal(run.status, 1, run.stdout + run.stderr);
    assert.doesNotMatch(run.stdout, /PASS/);
    assert.match(run.stderr, /Nothing to test/);
    assert.equal(JSON.parse(fs.readFileSync(summary, 'utf8')).status, 'fail');
  } finally {
    fs.rmSync(path.dirname(summary), { recursive: true, force: true });
  }

  // The same realm with a phase it has is planned as before.
  const planned = buildLiveQaPlan(parseLiveQaArgs(['--realms=arena', '--phases=gameplay,mobile'], {}));
  assert.deepEqual(planned.map((step) => step.id), ['mobile:arena']);
});

test('items left in the bag are dropped on different tiles around the hero', () => {
  const cells = dropCells({ x: 130, y: 120 });
  assert.equal(new Set(cells.map((c) => `${c.x}:${c.y}`)).size, 9);
  assert.ok(cells.every((c) => Math.abs(c.x - 130) <= 1 && Math.abs(c.y - 120) <= 1));
  assert.deepEqual(cells.at(-1), { x: 130, y: 120 }, 'the tile the hero stands on is always walkable');
  assert.ok(dropCells({ x: 255, y: 0 }).every((c) => c.x <= 255 && c.y >= 0), 'never outside the map');

  // Every tile gets its turn: a hero beside a wall gets rid of each item after a few attempts.
  const source = fs.readFileSync(path.join(e2eDir, 'liveHelpers.ts'), 'utf8');
  assert.match(source, /cells\[\(attempt \+ index\) % cells\.length\]/);
});

test('events-instance avoids blocked c.x+1 drops, and moveAndSettle handles map-0 heroes below warp level 10', () => {
  const helpersSrc = fs.readFileSync(path.join(e2eDir, 'liveHelpers.ts'), 'utf8');
  const eventsInstanceSrc = fs.readFileSync(path.join(e2eDir, 'events-instance.spec.ts'), 'utf8');
  assert.equal(eventsInstanceSrc.includes('~0x01'), true, 'events-instance cleanup must filter drop cells with walkability bitmask ~0x01');
  assert.equal(eventsInstanceSrc.includes('dropToGround(s, { x: c.x + 1, y: c.y })'), false, 'events-instance cleanup must not hardcode { x: c.x + 1, y: c.y }');

  const settleBlock = helpersSrc.slice(
    helpersSrc.indexOf('export async function moveAndSettle'),
    helpersSrc.indexOf('export async function configureEscrowForTest'),
  );
  assert.equal(settleBlock.includes('level ?? 0) < 10'), true, 'moveAndSettle must avoid /move lorencia on map 0 below Lv10 requirement');

  const gameplaySrc = fs.readFileSync(path.join(e2eDir, 'live-gameplay-full.spec.ts'), 'utf8');
  const partABlock = gameplaySrc.slice(
    gameplaySrc.indexOf("test('progression & train"),
    gameplaySrc.indexOf('// Part B:'),
  );
  assert.equal(partABlock.includes('stillOutside'), true, 'progression & train Part A finally must return Lv<10 heroes to Lorencia safezone');
});

test('CashShop precheck distinguishes closing-mode hidden state from open-and-buy and Classic', async () => {
  const { cashShopPrecheckAction } = await import('./e2e/liveQaOutcome.mjs');
  assert.equal(cashShopPrecheckAction({ seasonColumn: 'classic', cashShopAvailable: false, hasNoCashShopClass: true }), 'verify-disabled');
  assert.equal(cashShopPrecheckAction({ seasonColumn: 's6', cashShopAvailable: false, hasNoCashShopClass: true }), 'skip-hidden');
  assert.equal(cashShopPrecheckAction({ seasonColumn: 's9', cashShopAvailable: false, hasNoCashShopClass: true }), 'skip-hidden');
  assert.equal(cashShopPrecheckAction({ seasonColumn: 's6', cashShopAvailable: true, hasNoCashShopClass: false }), 'open-and-buy');

  const gameplaySource = fs.readFileSync(path.join(e2eDir, 'live-gameplay-full.spec.ts'), 'utf8');
  assert.match(gameplaySource, /cashShopPrecheckAction\(/);
  assert.match(gameplaySource, /closed case checked, buying not run/);
});

test('Chaos Castle test picks whichever contestant survived instead of assuming pageA won', async () => {
  const { pickChaosCastleWinner } = await import('./e2e/liveQaOutcome.mjs');
  assert.equal(pickChaosCastleWinner([
    { id: 'A', completed: true, failed: false, inCc: true },
    { id: 'B', completed: false, failed: true, inCc: false },
  ]), 'A');
  assert.equal(pickChaosCastleWinner([
    { id: 'A', completed: false, failed: true, inCc: false },
    { id: 'B', completed: true, failed: false, inCc: true },
  ]), 'B');
  assert.equal(pickChaosCastleWinner([
    { id: 'A', completed: false, failed: true, inCc: false },
    { id: 'B', completed: false, failed: false, inCc: true },
  ]), 'B');
  assert.equal(pickChaosCastleWinner([
    { id: 'A', completed: false, failed: true, inCc: false },
    { id: 'B', completed: false, failed: true, inCc: false },
  ]), null);

  const ccSource = fs.readFileSync(path.join(e2eDir, 'live-events-end-to-end.spec.ts'), 'utf8');
  assert.match(ccSource, /pickChaosCastleWinner\(/);
});
