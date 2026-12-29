import assert from 'node:assert/strict';
import test from 'node:test';
import {
  findActiveHall,
  mergeLightingSheet,
  parseLightingSheetJson,
  validateLightingSheet,
  validateWorldOverlay,
} from '../src/render/lightingSheet.ts';

test('validateLightingSheet accepts valid schemaVersion 1 sheet', () => {
  const res = parseLightingSheetJson(JSON.stringify({
    schemaVersion: 1,
    azimuth: 42.5,
    elevation: 38,
    sun_colour: [1.0, 0.92, 0.8],
    sun_strength: 1.4,
    exposure: 1.1,
    horizon_paleness: 0.35,
    ground_wet: 0.2,
    tint_low: [0.95, 0.98, 1.05],
    tint_high: [1.05, 1.0, 0.95],
  }));
  assert.equal(res.ok, true);
  assert.deepEqual(res.errors, []);
  assert.equal(res.value?.exposure, 1.1);
});

test('validateLightingSheet rejects unknown properties and out-of-range values', () => {
  const res = validateLightingSheet({
    schemaVersion: 2,
    elevation: 120,
    exposure: 0.01,
    sun_colour: [1, -0.1, 0.5],
    unknown_field: true,
  });
  assert.equal(res.ok, false);
  assert.ok(res.errors.some((e) => e.includes('schemaVersion')));
  assert.ok(res.errors.some((e) => e.includes('elevation')));
  assert.ok(res.errors.some((e) => e.includes('exposure')));
  assert.ok(res.errors.some((e) => e.includes('sun_colour[1]')));
  assert.ok(res.errors.some((e) => e.includes('unknown_field')));
});

test('validateWorldOverlay validates weather, halls, and abyss and matches findActiveHall', () => {
  const res = validateWorldOverlay({
    schemaVersion: 1,
    world: 'lorencia_s6',
    map: 0,
    weather: { kind: 'rain', peak: 0.7, u_groundWet: 0.8, u_grassWake: 1.2 },
    halls: [
      { name: 'Lorencia Tavern', box: [115, 120, 132, 136], dim: 0.45, reverb: true, where: 'safe_indoors' },
    ],
    abyss: { enabled: false, rimStrength: 0.5, colour: [0.2, 0.4, 0.8] },
  });
  assert.equal(res.ok, true);
  assert.equal(findActiveHall(res.value, 123, 128)?.name, 'Lorencia Tavern');
  assert.equal(findActiveHall(res.value, 200, 200), null);
});

test('mergeLightingSheet applies overlay without mutating base', () => {
  const base = { exposure: 1.0, ambient_strength: 0.35 };
  const merged = mergeLightingSheet(base, { ambient_strength: 0.15, bloom_strength: 0.4 });
  assert.equal(base.ambient_strength, 0.35);
  assert.deepEqual(merged, { exposure: 1.0, ambient_strength: 0.15, bloom_strength: 0.4 });
});
