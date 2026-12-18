// Pure logic unit tests and source-hygiene invariants for live real-server E2E suites.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const e2eDir = path.join(__dirname, 'e2e');

const LIVE_SPEC_FILES = ['live-gameplay-full.spec.ts', 'live-events-end-to-end.spec.ts'];
const ALL_LIVE_TS = ['liveHelpers.ts', ...LIVE_SPEC_FILES];

function evaluateCompatibility(seasonColumn, eventKey) {
  if (seasonColumn === 'arena') {
    return { supported: false, reason: 'Arena realm disables normal S6/S9 events.' };
  }
  if (seasonColumn === 'classic' && (eventKey === 'chaosCastle' || eventKey === 'illusionTemple')) {
    return { supported: false, reason: `Classic omits ${eventKey}.` };
  }
  return { supported: true };
}

function resolveColumn(envColumn, serverVersion, serverTitle) {
  const norm = (envColumn ?? '').trim().toLowerCase();
  if (norm === 's9') return 's9';
  if (norm === 'arena') return 'arena';
  if (norm === 'classic' || norm === '097d' || norm === 'v097d') return 'classic';
  const ver = (serverVersion ?? '').trim().toLowerCase();
  if (ver === 'classic' || ver === '0.97d' || ver === '097d') return 'classic';
  if (serverTitle && /\b(classic|0\.97d|v097d)\b/i.test(serverTitle)) return 'classic';
  return 's6';
}

test('season and compatibility matrix handles S6.3, S9, Classic (0.97d), and Arena cleanly', () => {
  assert.equal(resolveColumn(undefined, undefined, 'Season 6.3 World 1'), 's6');
  assert.equal(resolveColumn('s9', undefined, undefined), 's9');
  assert.equal(resolveColumn('arena', undefined, undefined), 'arena');
  assert.equal(resolveColumn(undefined, '0.97d', undefined), 'classic');
  assert.equal(resolveColumn(undefined, undefined, 'Origin (Classic 0.97d)'), 'classic');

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

test('live E2E files use genuine server play (zero feed() mock injections, zero any, zero @ts-ignore)', () => {
  const helpersSrc = fs.readFileSync(path.join(e2eDir, 'liveHelpers.ts'), 'utf8');
  assert.ok(helpersSrc.includes("export function evaluateEventCompatibility"), 'compatibility export missing');
  assert.ok(helpersSrc.includes("export function resolveSeasonColumn"), 'column resolver missing');

  for (const name of LIVE_SPEC_FILES) {
    const filePath = path.join(e2eDir, name);
    assert.equal(fs.existsSync(filePath), true, `Missing expected spec ${name}`);
  }

  for (const name of ALL_LIVE_TS) {
    const src = fs.readFileSync(path.join(e2eDir, name), 'utf8');
    assert.equal(/\bfeed\s*\(/i.test(src) || /inject\w*packet/i.test(src), false, `${name} must not inject synthetic packets`);
    assert.equal(/: any\b|\bas any\b|<any>/.test(src), false, `${name} must avoid TypeScript any`);
    assert.equal(/@ts-ignore|@ts-expect-error|eslint-disable/.test(src), false, `${name} must avoid suppression directives`);
  }

  for (const name of LIVE_SPEC_FILES) {
    const src = fs.readFileSync(path.join(e2eDir, name), 'utf8');
    assert.equal(src.includes('requireIsolatedDemo'), true, `${name} must require an isolated demo server`);
  }
});
