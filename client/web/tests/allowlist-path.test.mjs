import assert from 'node:assert/strict';
import test from 'node:test';
import {
  findCompanionM4a,
  isExcludedNonGameFile,
  resolveAllowlistPath,
} from '../tools/allowlist-path.ts';

test('isExcludedNonGameFile rejects OS and editor leftovers', () => {
  assert.equal(isExcludedNonGameFile('Thumbs.db'), true);
  assert.equal(isExcludedNonGameFile('.DS_Store'), true);
  assert.equal(isExcludedNonGameFile('texture.psd'), true);
  assert.equal(isExcludedNonGameFile('backup.bak'), true);
  assert.equal(isExcludedNonGameFile('Terrain.att'), false);
});

test('resolveAllowlistPath normalizes data/ prefix and maps packed extensions', () => {
  const index = new Map([
    ['world1/tile.ozj', 'World1/Tile.ozj'],
    ['effect/glow.ozt', 'Effect/Glow.ozt'],
    ['sound/hit.opus', 'Sound/Hit.opus'],
    ['sound/hit.m4a', 'Sound/Hit.m4a'],
    ['world1/terrain.att', 'World1/Terrain.att'],
  ]);

  assert.equal(resolveAllowlistPath('Data\\World1\\Tile.JPG', index), 'World1/Tile.ozj');
  assert.equal(resolveAllowlistPath('/Effect/Glow.tga', index), 'Effect/Glow.ozt');
  assert.equal(resolveAllowlistPath('data/Sound/Hit.wav', index), 'Sound/Hit.opus');
  assert.equal(resolveAllowlistPath('World1/Terrain.att', index), 'World1/Terrain.att');
  assert.equal(resolveAllowlistPath('World1/Missing.png', index), null);

  assert.equal(findCompanionM4a('Sound/Hit.opus', index), 'Sound/Hit.m4a');
  assert.equal(findCompanionM4a('World1/Terrain.att', index), null);
});
