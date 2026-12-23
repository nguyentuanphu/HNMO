import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const THREE = await import('three');
const bmd = await import(pathToFileURL(path.resolve(__dirname, '../public/js/bmd.js')).href);
const { shouldConvert } = await import(pathToFileURL(path.resolve(__dirname, '../tools/convert-textures-ktx2.mjs')).href);

function installMockStorage(textureQuality) {
  const store = new Map();
  if (textureQuality) {
    store.set('hnmo.settings', JSON.stringify({ textureQuality }));
  }
  globalThis.localStorage = {
    getItem: (key) => store.get(key) ?? null,
    setItem: (key, value) => store.set(key, String(value)),
    removeItem: (key) => store.delete(key),
    clear: () => store.clear(),
    key: (i) => Array.from(store.keys())[i] ?? null,
    get length() {
      return store.size;
    },
  };
}

test('manifestHas recognizes stripped .ktx2 assets for .jpg/.tga/.png/.ozj/.ozt/.ozp requests', () => {
  const manifest = new Set(['world1/rock.ktx2', 'object2/pillar.ktx2', 'effect/glow.ktx2']);
  assert.equal(bmd.manifestHas(manifest, 'World1', 'rock.jpg'), true);
  assert.equal(bmd.manifestHas(manifest, 'World1', 'ROCK.OZJ'), true);
  assert.equal(bmd.manifestHas(manifest, 'Object2', 'pillar.tga'), true);
  assert.equal(bmd.manifestHas(manifest, 'Object2', 'pillar.ozt'), true);
  assert.equal(bmd.manifestHas(manifest, 'Effect', 'glow.png'), true);
  assert.equal(bmd.manifestHas(manifest, 'Effect', 'glow.ozp'), true);
  assert.equal(bmd.manifestHas(manifest, 'World1', 'missing.jpg'), false);
});

test('an object of a Season 9 map keeps the texture of its own folder (listed as s9/... in the manifest)', () => {
  const folders = ['Object101', 'Item', 'Player', 'NPC', 'Monster', 'Skill'];
  const manifest = new Set(['skill/skull.ozj', 's9/object101/skull.ozj', 'monster/bons.ozj', 's9/player/skull.ozj']);
  assert.deepEqual(bmd.textureFolders(manifest, folders, 'Skull.jpg', 's9'), ['Object101', 'Player', 'Skill']);
  // A Season 6.3 world plays the map with the pack's map folders, but nothing else of the pack.
  assert.deepEqual(bmd.textureFolders(manifest, folders, 'Skull.jpg', 's6'), ['Object101', 'Skill']);
  assert.deepEqual(bmd.textureFolders(manifest, folders, 'bons.jpg', 's9'), ['Monster']);
  // Listed nowhere, or no manifest: every folder is tried, its own first.
  assert.deepEqual(bmd.textureFolders(manifest, folders, 'none.jpg', 's9'), folders);
  assert.deepEqual(bmd.textureFolders(null, folders, 'Skull.jpg', 's9'), folders);
});

test('loadTexture serves .ktx2 in compressed mode with zero raw source fallback requests', async () => {
  const origFetch = globalThis.fetch;
  const origStorage = globalThis.localStorage;
  const origCreateUrl = URL.createObjectURL;
  const origRevokeUrl = URL.revokeObjectURL;

  const requested = [];
  const ktx2Texture = new THREE.Texture();
  installMockStorage('compressed');
  URL.createObjectURL = () => 'blob:mock-ktx2';
  URL.revokeObjectURL = () => {};
  globalThis.fetch = async (url) => {
    const u = String(url);
    requested.push(u);
    if (u === '/data/manifest.json') {
      return {
        ok: true,
        status: 200,
        json: async () => ({ files: ['world1/rock.ktx2'] }),
      };
    }
    if (u === '/data/World1/rock.ktx2') {
      return {
        ok: true,
        status: 200,
        blob: async () => new Blob([new Uint8Array([0xAB, 0x4B, 0x54, 0x58])]),
      };
    }
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
  };

  bmd.setKtx2LoaderForTests({
    loadAsync: async () => ktx2Texture,
    dispose: () => {},
  });

  try {
    const tex = await bmd.loadTexture('World1', 'rock.jpg');
    assert.equal(tex, ktx2Texture);
    assert.ok(requested.includes('/data/World1/rock.ktx2'));
    assert.equal(requested.some((u) => u.endsWith('.jpg') || u.endsWith('.ozj')), false);
  } finally {
    bmd.setKtx2LoaderForTests(null);
    globalThis.fetch = origFetch;
    globalThis.localStorage = origStorage;
    URL.createObjectURL = origCreateUrl;
    URL.revokeObjectURL = origRevokeUrl;
  }
});

test('loadTexture falls back cleanly to .ktx2 when original source returns 404', async () => {
  const origFetch = globalThis.fetch;
  const origStorage = globalThis.localStorage;
  const origCreateUrl = URL.createObjectURL;
  const origRevokeUrl = URL.revokeObjectURL;

  const requested = [];
  const ktx2Texture = new THREE.Texture();
  installMockStorage('original');
  URL.createObjectURL = () => 'blob:mock-ktx2-orig';
  URL.revokeObjectURL = () => {};
  globalThis.fetch = async (url) => {
    const u = String(url);
    requested.push(u);
    if (u === '/data/manifest.json') {
      return {
        ok: true,
        status: 200,
        json: async () => ({ files: ['world1/stripped.ktx2'] }),
      };
    }
    if (u === '/data/World1/stripped.ktx2') {
      return {
        ok: true,
        status: 200,
        blob: async () => new Blob([new Uint8Array([0xAB, 0x4B, 0x54, 0x58])]),
      };
    }
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
  };

  bmd.setKtx2LoaderForTests({
    loadAsync: async () => ktx2Texture,
    dispose: () => {},
  });

  try {
    const tex = await bmd.loadTexture('World1', 'stripped.jpg');
    assert.equal(tex, ktx2Texture);
    assert.ok(requested.includes('/data/World1/stripped.jpg'));
    assert.ok(requested.includes('/data/World1/stripped.ktx2'));
  } finally {
    bmd.setKtx2LoaderForTests(null);
    globalThis.fetch = origFetch;
    globalThis.localStorage = origStorage;
    URL.createObjectURL = origCreateUrl;
    URL.revokeObjectURL = origRevokeUrl;
  }
});

test('convert-textures-ktx2 skips World*/mini_map textures and terrain tiles that lack KTX2 fallback', () => {
  assert.equal(shouldConvert('World1/mini_map.ozt'), false);
  assert.equal(shouldConvert('World12/mini_map.tga'), false);
  assert.equal(shouldConvert('World1/TileGrass01.ozj'), false);
  assert.equal(shouldConvert('Interface/panel.ozj'), false);
  assert.equal(shouldConvert('World1/rock_tex.ozj'), true);
});
