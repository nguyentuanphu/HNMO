import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';
import {
  getCurrentMapForDiagnostics,
  getMissingAssetCount,
  getMissingAssets,
  recordMissingAsset,
  resetMissingAssetsForTests,
  setCurrentMapForDiagnostics,
} from '../src/render/missingAssets.ts';

test('missingAssets deduplicates within same map and clears on map transition', () => {
  resetMissingAssetsForTests();
  setCurrentMapForDiagnostics(74);
  assert.equal(getCurrentMapForDiagnostics(), 74);

  assert.equal(recordMissingAsset({ file: 'Object75/Object12.bmd', kind: 'model' }), true);
  assert.equal(recordMissingAsset({ file: 'Object75/Object12.bmd', kind: 'model' }), false);
  assert.equal(getMissingAssetCount(), 1);

  // Re-setting same map keeps existing diagnostics
  setCurrentMapForDiagnostics(74);
  assert.equal(getMissingAssetCount(), 1);

  // Transitioning to Lorencia (map 0) clears stale map 74 entries
  setCurrentMapForDiagnostics(0);
  assert.equal(getMissingAssetCount(), 0);
  assert.deepEqual(getMissingAssets(), []);
  assert.equal(recordMissingAsset({ file: 'Object1/light_02.ktx2', kind: 'texture' }), true);
  assert.equal(getMissingAssetCount(), 1);
});

test('world.ts does not hide type 132 (Object133.bmd) on CharacterStage map 74', () => {
  const src = fs.readFileSync(new URL('../src/world.ts', import.meta.url), 'utf8');
  assert.ok(!src.includes('[...range(69, 74)], [79, 80, 82, 83, 84, 85, 86, 129, 130, 131, 132]'));
  assert.ok(src.includes('[[73, 74], [79, 80, 82, 83, 84, 85, 86, 129, 130, 131]]'));
});
