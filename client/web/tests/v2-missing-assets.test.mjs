import test from 'node:test';
import assert from 'node:assert/strict';
import {
  getMissingAssetCount,
  getMissingAssets,
  recordMissingAsset,
  resetMissingAssetsForTests,
  setCurrentMapForDiagnostics,
} from '../public/js/render/missingAssets.js';

test('missingAssets logs each missing texture/model once per (map, objectId, file)', () => {
  resetMissingAssetsForTests();
  setCurrentMapForDiagnostics(0);

  assert.equal(recordMissingAsset({ objectId: 80, file: 'Object1/missing.jpg', kind: 'texture' }), true);
  // Duplicate on same map + objectId + file (case-insensitive) is ignored:
  assert.equal(recordMissingAsset({ objectId: 80, file: 'object1/missing.jpg', kind: 'texture' }), false);
  // Different objectId or different map is recorded once:
  assert.equal(recordMissingAsset({ objectId: 81, file: 'Object1/missing.jpg', kind: 'texture' }), true);
  assert.equal(recordMissingAsset({ map: 2, objectId: 80, file: 'Object1/missing.jpg', kind: 'texture' }), true);

  assert.equal(getMissingAssetCount(), 3);
  const entries = getMissingAssets();
  assert.equal(entries[0].map, 0);
  assert.equal(entries[0].objectId, 80);
  assert.equal(entries[0].kind, 'texture');
  resetMissingAssetsForTests();
});
