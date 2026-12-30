import assert from 'node:assert/strict';
import test from 'node:test';
import {
  HD_VISUALS_STORAGE_KEY,
  getHdVisualsTierOptions,
  mapHdVisualsUniforms,
  parseHdVisualsTier,
  resolveHdVisualsSettings,
  serializeHdVisualsTier,
} from '../public/js/ui/hdVisualsProfile.js';

test('persists and parses HD visuals tier safely with classic fallback on bad data', () => {
  assert.equal(HD_VISUALS_STORAGE_KEY, 'hnmo.graphics.hdVisualsTier');
  assert.equal(parseHdVisualsTier(serializeHdVisualsTier('hd')), 'hd');
  assert.equal(parseHdVisualsTier(serializeHdVisualsTier('enhanced')), 'enhanced');
  assert.equal(parseHdVisualsTier('enhanced'), 'enhanced');
  assert.equal(parseHdVisualsTier('not-json'), 'classic');
  assert.equal(parseHdVisualsTier('{"tier":"ultra"}'), 'classic');
  assert.equal(parseHdVisualsTier(null), 'classic');
  assert.equal(parseHdVisualsTier(''), 'classic');
});

test('gracefully falls back when WebGL2, float textures, or mobile caps are limited', () => {
  const hdFull = resolveHdVisualsSettings('hd', {
    webgl2: true,
    maxAnisotropy: 16,
    hasFloatTextures: true,
    isLowEndOrMobile: false,
  });
  assert.equal(hdFull.effectiveTier, 'hd');
  assert.equal(hdFull.fallbackApplied, false);
  assert.equal(hdFull.anisotropy, 16);
  assert.equal(hdFull.skillBloomEnabled, true);

  const hdNoWebgl2 = resolveHdVisualsSettings(
    'hd',
    { webgl2: false, maxAnisotropy: 4, hasFloatTextures: false },
    'en',
  );
  assert.equal(hdNoWebgl2.effectiveTier, 'enhanced');
  assert.equal(hdNoWebgl2.fallbackApplied, true);
  assert.ok(hdNoWebgl2.fallbackReason?.includes('WebGL2'));

  const hdMobile = resolveHdVisualsSettings(
    'hd',
    { webgl2: true, maxAnisotropy: 8, hasFloatTextures: true, isLowEndOrMobile: true },
    'vi',
  );
  assert.equal(hdMobile.effectiveTier, 'enhanced');
  assert.equal(hdMobile.fallbackApplied, true);
  assert.ok(hdMobile.fallbackReason?.includes('Nâng cao'));

  const missingCaps = resolveHdVisualsSettings('hd', null);
  assert.equal(missingCaps.effectiveTier, 'classic');
  assert.equal(missingCaps.fallbackApplied, true);
  assert.equal(missingCaps.anisotropy, 1);
});

test('maps shader uniforms accurately and provides EN + VI labels', () => {
  const settings = resolveHdVisualsSettings('hd', {
    webgl2: true,
    maxAnisotropy: 8,
    hasFloatTextures: true,
  });
  const uniforms = mapHdVisualsUniforms(settings);
  assert.deepEqual(uniforms, {
    uArmorSpecular: 1.45,
    uWingAuraGlow: 1.4,
    uParticleScale: 1.5,
    uAnisotropy: 8,
    uSkillBloom: 1,
  });

  const classicUniforms = mapHdVisualsUniforms(
    resolveHdVisualsSettings('classic', {
      webgl2: true,
      maxAnisotropy: 16,
      hasFloatTextures: true,
    }),
  );
  assert.equal(classicUniforms.uSkillBloom, 0);
  assert.equal(classicUniforms.uAnisotropy, 1);
  assert.equal(classicUniforms.uParticleScale, 0.65);

  assert.deepEqual(getHdVisualsTierOptions('en').map((o) => o.label), ['Classic', 'Enhanced', 'HD']);
  assert.deepEqual(getHdVisualsTierOptions('vi').map((o) => o.label), ['Cổ điển', 'Nâng cao', 'HD']);
});
