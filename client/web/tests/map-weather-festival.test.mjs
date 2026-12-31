import test from 'node:test';
import assert from 'node:assert/strict';
import {
  DESKTOP_MAX_PARTICLES,
  MOBILE_LOW_SPEC_MAX_PARTICLES,
  MAX_ESTIMATED_GPU_BUDGET_PERCENT,
  VALID_WEATHER_MODES,
  createWeatherParticles,
  normalizeWeatherMode,
  resolveWeatherLightingProfile,
  stepWeatherParticles,
} from '../public/js/ui/mapWeatherFestival.js';

test('supports all 6 weather/festival modes with EN/VI labels and <2% GPU budget', () => {
  for (const mode of VALID_WEATHER_MODES) {
    const profile = resolveWeatherLightingProfile({
      enabled: true,
      mapNumber: 2,
      mode,
      intensity: 1.0,
    });
    assert.equal(profile.mode, mode);
    assert.equal(profile.zeroBinaryAssets, true);
    assert.ok(profile.label.en.length > 0 && profile.label.vi.length > 0);
    assert.ok(profile.particleCount <= DESKTOP_MAX_PARTICLES);
    assert.ok(profile.estimatedGpuBudgetPercent <= MAX_ESTIMATED_GPU_BUDGET_PERCENT);
  }
});

test('caps particles on mobile/low-spec and falls back to clear when disabled or unknown', () => {
  const rainMobile = resolveWeatherLightingProfile({
    enabled: true,
    mapNumber: 0,
    mode: 'rain',
    intensity: 1.0,
    mobile: true,
  });
  assert.ok(rainMobile.particleCount <= MOBILE_LOW_SPEC_MAX_PARTICLES);

  const disabled = resolveWeatherLightingProfile({
    enabled: false,
    mapNumber: 2,
    mode: 'snow',
  });
  assert.equal(disabled.mode, 'clear');
  assert.equal(disabled.particleCount, 0);
  assert.equal(disabled.estimatedGpuBudgetPercent, 0);

  assert.equal(normalizeWeatherMode('unknown-mode'), 'clear');
});

test('particle stepper is deterministic, wraps bounds [0,1), and clamps huge dt spikes', () => {
  const profile = resolveWeatherLightingProfile({
    enabled: true,
    mapNumber: 2,
    mode: 'festival-lanterns',
  });
  const initial = createWeatherParticles(profile.particleCount, 42);
  assert.equal(initial.length, profile.particleCount);

  const stepped = stepWeatherParticles(initial, profile, 10.0);
  assert.equal(stepped.length, initial.length);
  for (const p of stepped) {
    assert.ok(p.x >= 0 && p.x < 1);
    assert.ok(p.y >= 0 && p.y < 1);
  }
  // Festival lanterns float upward (negative fallSpeed).
  const clampedStep = stepWeatherParticles([{ x: 0.5, y: 0.5, speedScale: 1, phase: 0, sizeScale: 1 }], profile, 10.0);
  const exactStep = stepWeatherParticles([{ x: 0.5, y: 0.5, speedScale: 1, phase: 0, sizeScale: 1 }], profile, 0.1);
  assert.deepEqual(clampedStep, exactStep);
});

import {
  applyWeatherFog,
  defaultWeatherModeForMap,
  resolveAuthenticWeatherSpec,
} from '../public/js/ui/mapWeatherRenderer.js';

test('resolveAuthenticWeatherSpec matches ZzzEffectFireLeave.cpp maps and excludes Atlans rain / Noria lanterns', () => {
  const lorencia = resolveAuthenticWeatherSpec(0);
  assert.equal(lorencia?.kind, 'lorencia-leaf');
  assert.equal(lorencia?.glow, false);

  const devias = resolveAuthenticWeatherSpec(2);
  assert.equal(devias?.kind, 'devias-snow');
  assert.equal(devias?.glow, true);
  assert.ok(devias?.secondaryFiles?.includes('leaf02.jpg'));

  const noria = resolveAuthenticWeatherSpec(3);
  assert.equal(noria?.kind, 'noria-leaf');
  assert.notEqual(noria?.profileMode, 'festival-lanterns');

  const atlans = resolveAuthenticWeatherSpec(7);
  assert.equal(atlans?.kind, 'atlans-leaf');
  assert.equal(atlans?.glow, true);
  assert.notEqual(atlans?.kind, 'rain');

  const icarus = resolveAuthenticWeatherSpec(10);
  assert.equal(icarus?.kind, 'rain');
  assert.ok(icarus?.splashFiles?.includes('rain02.tga'));

  assert.equal(defaultWeatherModeForMap(999), 'clear');
  assert.equal(resolveAuthenticWeatherSpec(999), null);
});

test('applyWeatherFog modulates fog when enabled and restores exact base values when clear', () => {
  const base = { r: 0.04, g: 0.05, b: 0.08 };
  const fog = {
    color: {
      r: 0,
      g: 0,
      b: 0,
      setRGB(r, g, b) { this.r = r; this.g = g; this.b = b; },
    },
    near: 0,
    far: 0,
  };
  const snowProfile = resolveWeatherLightingProfile({ enabled: true, mapNumber: 2, mode: 'snow', intensity: 0.85 });
  applyWeatherFog(fog, base, 2600, 4200, snowProfile);
  assert.ok(fog.near < 2600);
  assert.ok(fog.far < 4200);
  assert.ok(fog.color.b > base.b);

  const clearProfile = resolveWeatherLightingProfile({ enabled: false, mapNumber: 2, mode: 'snow' });
  applyWeatherFog(fog, base, 2600, 4200, clearProfile);
  assert.equal(fog.color.r, base.r);
  assert.equal(fog.color.g, base.g);
  assert.equal(fog.color.b, base.b);
  assert.equal(fog.near, 2600);
  assert.equal(fog.far, 4200);
});
