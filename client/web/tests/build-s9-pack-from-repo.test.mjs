// Unit tests of tools/build-s9-pack-from-repo.mjs with small made-up files (run: node --test client/web/tests/*.test.mjs).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { assembleSeasonData, readSameList } from '../tools/build-s9-pack-from-repo.mjs';

function makeTree(root, files) {
  for (const [rel, content] of Object.entries(files)) {
    const file = path.join(root, rel);
    fs.mkdirSync(path.dirname(file), { recursive: true });
    fs.writeFileSync(file, content);
  }
}

function setUp() {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-s9-repo-'));
  const base = path.join(root, 'Data');
  const delta = path.join(root, 'Data_S9');
  const full = path.join(root, 'full');
  makeTree(base, {
    'item/sword01.bmd': 'same sword',
    'Player/player.bmd': 'base player',
    'Sound/hit.wav': 'same sound',
    'Local/OnlyS6.txt': 'season 6 only',
  });
  makeTree(delta, {
    'Player/player.bmd': 'season 9 player',
    'Object92/new.bmd': 'season 9 map object',
  });
  return { root, base, delta, full };
}

test('the same-as-Data list skips comments and blank lines', () => {
  assert.deepEqual(readSameList('# note\r\nItem/Sword01.bmd\r\n\r\n  Sound/hit.wav  \n'), ['Item/Sword01.bmd', 'Sound/hit.wav']);
});

test('listed base files (found ignoring case) and every Data_S9 file make the full Season 9 Data', () => {
  const { root, base, delta, full } = setUp();
  try {
    const counts = assembleSeasonData({ base, delta, sameList: ['Item/Sword01.bmd', 'Sound/hit.wav'], full });
    assert.deepEqual(counts, { fromBase: 2, fromDelta: 2 });
    assert.equal(fs.readFileSync(path.join(full, 'Item/Sword01.bmd'), 'utf8'), 'same sword');
    assert.equal(fs.readFileSync(path.join(full, 'Player/player.bmd'), 'utf8'), 'season 9 player');
    assert.equal(fs.readFileSync(path.join(full, 'Object92/new.bmd'), 'utf8'), 'season 9 map object');
    // A base file Season 9 does not list stays out.
    assert.equal(fs.existsSync(path.join(full, 'Local/OnlyS6.txt')), false);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test('a listed file missing from the base game is an error, not a silent gap', () => {
  const { root, base, delta, full } = setUp();
  try {
    assert.throws(() => assembleSeasonData({ base, delta, sameList: ['Item/Gone.bmd'], full }), /not in the base game Data.*Item\/Gone\.bmd/);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});
