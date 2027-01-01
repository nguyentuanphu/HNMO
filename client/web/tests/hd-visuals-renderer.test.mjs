import test from 'node:test';
import assert from 'node:assert/strict';
import {
  applyQuality,
  availableHdVisualsTiers,
  DEFAULT_QUALITY,
  hdVisualsState,
} from '../public/js/render/quality.js';

function createFakeTarget(opts = { webgl2: true, maxAnisotropy: 16, hasFloat: true }) {
  const tex = { isTexture: true, anisotropy: 1, needsUpdate: false };
  const mesh = {
    material: {
      map: tex,
      uniforms: {},
      userData: {},
    },
  };
  const scene = {
    traverse(fn) { fn(mesh); },
  };
  const renderer = {
    domElement: { clientWidth: 1280, clientHeight: 720 },
    capabilities: { isWebGL2: opts.webgl2, getMaxAnisotropy: () => opts.maxAnisotropy },
    extensions: { has: () => opts.hasFloat },
    getPixelRatio: () => 1,
    setPixelRatio: () => {},
  };
  const camera = { far: 10000, updateProjectionMatrix: () => {} };
  return { target: { renderer, scene, camera }, tex };
}

test('DEFAULT_QUALITY keeps Classic as default and WebGL1 omits unsupported HD tier', () => {
  assert.equal(DEFAULT_QUALITY.hdVisuals, 'classic');

  const webgl2 = createFakeTarget({ webgl2: true, maxAnisotropy: 16, hasFloat: true });
  assert.deepEqual(availableHdVisualsTiers(webgl2.target.renderer), ['classic', 'enhanced', 'hd']);

  const webgl1 = createFakeTarget({ webgl2: false, maxAnisotropy: 4, hasFloat: false });
  assert.deepEqual(availableHdVisualsTiers(webgl1.target.renderer), ['classic', 'enhanced']);
});

test('switching hdVisuals Classic -> Enhanced -> HD changes texture anisotropy on the renderer', () => {
  const prevWindow = globalThis.window;
  globalThis.window = { devicePixelRatio: 1, innerWidth: 1280, innerHeight: 720, matchMedia: () => ({ matches: false }) };
  try {
    const { target, tex } = createFakeTarget({ webgl2: true, maxAnisotropy: 16, hasFloat: true });

    applyQuality(target, { ...DEFAULT_QUALITY, hdVisuals: 'classic' });
    assert.equal(hdVisualsState().effectiveTier, 'classic');
    assert.equal(tex.anisotropy, 1);

    applyQuality(target, { ...DEFAULT_QUALITY, hdVisuals: 'enhanced' });
    assert.equal(hdVisualsState().effectiveTier, 'enhanced');
    assert.ok(tex.anisotropy > 1, `expected enhanced anisotropy > 1, got ${tex.anisotropy}`);
    assert.equal(tex.needsUpdate, true);

    tex.needsUpdate = false;
    applyQuality(target, { ...DEFAULT_QUALITY, hdVisuals: 'hd' });
    assert.equal(hdVisualsState().effectiveTier, 'hd');
    assert.equal(tex.anisotropy, 16);
    assert.equal(tex.needsUpdate, true);
  } finally {
    globalThis.window = prevWindow;
  }
});
