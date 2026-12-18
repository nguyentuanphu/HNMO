// Pure logic unit tests and source-hygiene invariants for live real-server E2E & soak suites.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  buildRealmSoakPlan,
  evaluateMemoryGrowth,
  parseSoakArgs,
  scanLogForErrors,
} from '../../../tools/soak/run-4realm-soak.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');
const e2eDir = path.join(__dirname, 'e2e');
const releaseDir = path.join(__dirname, 'release');

const LIVE_SPEC_FILES = ['live-gameplay-full.spec.ts', 'live-events-end-to-end.spec.ts'];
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

test('live E2E and soak files use genuine server play (zero packet feed(), zero any, zero @ts-ignore)', () => {
  const helpersSrc = fs.readFileSync(path.join(e2eDir, 'liveHelpers.ts'), 'utf8');
  assert.ok(helpersSrc.includes('export function evaluateEventCompatibility'), 'compatibility export missing');
  assert.ok(helpersSrc.includes('export function resolveSeasonColumn'), 'column resolver missing');
  assert.ok(helpersSrc.includes('.season-${requested} .choice'), 'enterSeasonAccount & compatibility must support requested season column');

  const filesToScan = [
    ...LIVE_SPEC_FILES.map((name) => ({ label: name, fullPath: path.join(e2eDir, name), requireDemo: true })),
    { label: 'liveHelpers.ts', fullPath: path.join(e2eDir, 'liveHelpers.ts'), requireDemo: false },
    ...RELEASE_LIVE_FILES.map((name) => ({ label: name, fullPath: path.join(releaseDir, name), requireDemo: true })),
    { label: 'tools/soak/run-4realm-soak.mjs', fullPath: path.join(repoRoot, 'tools/soak/run-4realm-soak.mjs'), requireDemo: false },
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
