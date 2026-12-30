import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';
import { buildSeasonPack, formatSummary } from '../tools/build-s9-pack.ts';

test('build-s9-pack.ts skips identical shipped files, includes unshipped ones, and ignores outside/notes', () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-pack-ts-'));
  try {
    const season = path.join(root, 'season');
    const base = path.join(root, 'base');
    const out = path.join(root, 'out');
    fs.mkdirSync(path.join(season, 'World1'), { recursive: true });
    fs.mkdirSync(path.join(season, 'Object4'), { recursive: true });
    fs.mkdirSync(path.join(season, 'Local'), { recursive: true });
    fs.mkdirSync(path.join(base, 'world1'), { recursive: true });
    fs.mkdirSync(path.join(base, 'Object4'), { recursive: true });

    fs.writeFileSync(path.join(season, 'World1', 'same.att'), 'same');
    fs.writeFileSync(path.join(base, 'world1', 'same.att'), 'same');
    fs.writeFileSync(path.join(season, 'World1', 'diff.att'), 'new-bytes');
    fs.writeFileSync(path.join(base, 'world1', 'diff.att'), 'old');
    fs.writeFileSync(path.join(season, 'Object4', 'itp01.ozj'), 'unshipped');
    fs.writeFileSync(path.join(base, 'Object4', 'itp01.ozj'), 'unshipped');
    fs.writeFileSync(path.join(season, 'Object4', 'Thumbs.db'), 'junk');
    fs.writeFileSync(path.join(season, 'Local', 'text.bmd'), 'skip');

    const summary = buildSeasonPack({
      season,
      base,
      out,
      baseAllowlist: ['World1/same.att', 'World1/diff.att'],
    });
    assert.equal(summary.same, 1);
    assert.equal(summary.notShipped, 1);
    assert.equal(summary.taken, 2);
    assert.equal(summary.outside, 1);
    assert.deepEqual(summary.outsideFolders, ['Local']);
    assert.equal(fs.existsSync(path.join(out, 'World1', 'diff.att')), true);
    assert.equal(fs.existsSync(path.join(out, 'Object4', 'itp01.ozj')), true);
    assert.equal(fs.existsSync(path.join(out, 'World1', 'same.att')), false);
    assert.match(formatSummary(summary), /Total\s+2/);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test('build-s9-pack.ts refuses output directory inside season folder', () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-pack-guard-'));
  try {
    const season = path.join(root, 'season');
    const base = path.join(root, 'base');
    fs.mkdirSync(season, { recursive: true });
    fs.mkdirSync(base, { recursive: true });
    assert.throws(
      () => buildSeasonPack({ season, base, out: path.join(season, 'nested') }),
      /must not be inside/,
    );
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});
