import assert from 'node:assert/strict';
import test from 'node:test';
import {
  buildTerrainBatches,
  defaultPbrMaterial,
  PbrMaterialFlags,
  REFLECTION_PROBE_CONFIG,
  stepReflectionProbe,
  TERRAIN_FLAG_HAS_WATER,
  UNUSED_TERRAIN_LAYER,
} from '../src/render/pbrProbeAndBatch.ts';

test('defaultPbrMaterial matches C2 contract defaults', () => {
  const mat = defaultPbrMaterial();
  assert.deepEqual(mat, {
    normalScale: 0.0,
    defaultOcclusion: 1.0,
    defaultRoughness: 0.85,
    defaultMetallic: 0.0,
    flags: PbrMaterialFlags.None,
    metalGain: 1.0,
  });
});

test('stepReflectionProbe updates 1 face every 2 frames and filters every 14th frame', () => {
  assert.equal(REFLECTION_PROBE_CONFIG.faceResolution, 128);
  assert.equal(REFLECTION_PROBE_CONFIG.filteredMipCount, 5);
  assert.deepEqual(stepReflectionProbe(0), { renderFace: 0, runFilterPass: false });
  assert.deepEqual(stepReflectionProbe(1), { renderFace: null, runFilterPass: false });
  assert.deepEqual(stepReflectionProbe(2), { renderFace: 1, runFilterPass: false });
  assert.deepEqual(stepReflectionProbe(12), { renderFace: 0, runFilterPass: false });
  assert.deepEqual(stepReflectionProbe(14), { renderFace: 1, runFilterPass: true });
  assert.deepEqual(stepReflectionProbe(-1), { renderFace: null, runFilterPass: false });
});

test('buildTerrainBatches groups 1-3 layer tuples and culls noGround tiles', () => {
  const batches = buildTerrainBatches([
    { tileIndex: 0, baseLayerId: 1, overlay1LayerId: 2 },
    { tileIndex: 1, noGround: true, baseLayerId: 1 },
    { tileIndex: 2, baseLayerId: 1, overlay1LayerId: 2 },
    { tileIndex: 3, baseLayerId: 5, hasWater: true },
  ]);
  assert.equal(batches.length, 2);
  assert.deepEqual(batches[0].tileIndices, [0, 2]);
  assert.equal(batches[0].overlay2LayerId, UNUSED_TERRAIN_LAYER);
  assert.deepEqual(batches[1].tileIndices, [3]);
  assert.equal(batches[1].flags, TERRAIN_FLAG_HAS_WATER);
});
