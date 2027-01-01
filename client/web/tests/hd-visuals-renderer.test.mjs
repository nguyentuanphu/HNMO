import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import {
  applyQuality,
  applyTextureAnisotropy,
  availableHdVisualsTiers,
  DEFAULT_QUALITY,
  hdVisualsState,
} from '../public/js/render/quality.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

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

test('applyTextureAnisotropy caches textures across crowded-town refreshes and updates new objects only', () => {
  const meshes = Array.from({ length: 2000 }, () => ({
    material: {
      map: { isTexture: true, anisotropy: 1, needsUpdate: false },
      uniforms: { uDetail: { value: { isTexture: true, anisotropy: 1, needsUpdate: false } } },
    },
  }));
  const scene = { traverse(fn) { for (const m of meshes) fn(m); } };

  const first = applyTextureAnisotropy(scene, 8);
  assert.equal(first, 4000);

  // A wall-clock limit fails on a busy computer: count the work instead. A cached texture isn't read again.
  let reads = 0;
  for (const mesh of meshes) {
    Object.defineProperty(mesh.material.map, 'anisotropy', { configurable: true, get: () => { reads++; return 1; }, set: () => { reads++; } });
  }
  assert.equal(applyTextureAnisotropy(scene, 8), 0);
  assert.equal(reads, 0, 'cached textures must be skipped on a repeated refresh');

  const lateTex = { isTexture: true, anisotropy: 1, needsUpdate: false };
  meshes.push({ material: { map: lateTex, uniforms: {} } });
  const late = applyTextureAnisotropy(scene, 8);
  assert.equal(late, 1);
  assert.equal(lateTex.anisotropy, 8);
  assert.equal(lateTex.needsUpdate, true);
});

test('settingsWindow HD visuals dropdown exposes combobox/listbox ARIA roles and keyboard handling', () => {
  const src = readFileSync(path.join(__dirname, '../src/ui/settingsWindow.ts'), 'utf8');
  assert.match(src, /role', 'combobox'/);
  assert.match(src, /aria-haspopup', 'listbox'/);
  assert.match(src, /aria-expanded'/);
  assert.match(src, /aria-selected'/);
  assert.match(src, /role', 'listbox'/);
  assert.match(src, /role', 'option'/);
  assert.match(src, /ArrowDown/);
  assert.match(src, /ArrowUp/);
});
