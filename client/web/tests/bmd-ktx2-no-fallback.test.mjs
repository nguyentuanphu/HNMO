import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const THREE = await import('three');
const bmd = await import(pathToFileURL(path.resolve(__dirname, '../public/js/bmd.js')).href);
const { shouldConvert, convertibleFiles } = await import(pathToFileURL(path.resolve(__dirname, '../tools/convert-textures-ktx2.mjs')).href);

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
  // The pack has most item textures in Item/Texture, which the web server gives as Item/<file>.
  const items = new Set(['s9/item/texture/necklace.ozt', 's9/item/cherryblossom/texture/petal.ozj', 'player/necklace.ozt']);
  assert.deepEqual(bmd.textureFolders(items, ['Item', 'Player'], 'necklace.tga', 's9'), ['Item', 'Player']);
  assert.deepEqual(bmd.textureFolders(items, ['Item', 'Player'], 'necklace.tga', 's6'), ['Player']);
  assert.deepEqual(bmd.textureFolders(items, ['Player', 'Item/cherryblossom'], 'petal.jpg', 's9'), ['Item/cherryblossom']);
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

// Lorencia's bushes are Object1/tree_01.tga and its tree stumps Object1/tree_01.jpg: one tree_01.ktx2 can't be both.
test('two textures of one name share no .ktx2: each is loaded from its own file', async () => {
  const origFetch = globalThis.fetch;
  const origStorage = globalThis.localStorage;
  const requested = [];
  installMockStorage('compressed');
  globalThis.fetch = async (url) => {
    const u = String(url);
    requested.push(u);
    if (u === '/data/manifest.json') {
      return { ok: true, status: 200, json: async () => ({ files: ['object1/tree_01.ozj', 'object1/tree_01.ozt', 'object1/tree_01.ktx2'] }) };
    }
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
  };
  bmd.setKtx2LoaderForTests({ loadAsync: async () => new THREE.Texture(), dispose: () => {} });
  try {
    await bmd.loadTexture('Object1', 'tree_01.tga');
    assert.deepEqual(requested.filter((u) => !u.includes('manifest')), ['/data/Object1/tree_01.tga']);
  } finally {
    bmd.setKtx2LoaderForTests(null);
    globalThis.fetch = origFetch;
    globalThis.localStorage = origStorage;
  }
});

// The web server has one list for both seasons: /data/s9/manifest.json does not exist.
test('Season 9 reads the same list of files, so a shared name keeps its own picture there too', async () => {
  const { setSeason } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/dataRoot.js')).href);
  const origFetch = globalThis.fetch;
  const origStorage = globalThis.localStorage;
  const requested = [];
  installMockStorage('compressed');
  globalThis.fetch = async (url) => {
    const u = String(url);
    requested.push(u);
    if (u === '/data/manifest.json') {
      return { ok: true, status: 200, json: async () => ({ files: ['s9/item/texture/shield07.ozj', 's9/item/texture/shield07.ozt', 's9/item/texture/shield07.ktx2'] }) };
    }
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
  };
  bmd.setKtx2LoaderForTests({ loadAsync: async () => new THREE.Texture(), dispose: () => {} });
  setSeason('s9');
  try {
    await bmd.loadTexture('Item', 'shield07.tga');
    assert.deepEqual(requested, ['/data/manifest.json', '/data/s9/Item/shield07.tga']);
  } finally {
    setSeason('s6');
    bmd.setKtx2LoaderForTests(null);
    globalThis.fetch = origFetch;
    globalThis.localStorage = origStorage;
  }
});

test('sharesItsKtx2 looks at both seasons for Season 9, and only at the base files else', () => {
  const manifest = new Set(['object1/a.ozj', 'object1/a.ozt', 'object1/b.ozj', 'object1/b.ktx2', 's9/object1/c.ozj', 'object1/c.ozt', 'object1/d.jpg', 'object1/d.ozj']);
  assert.equal(bmd.sharesItsKtx2(manifest, 'Object1', 'A.jpg', 's6'), true);
  assert.equal(bmd.sharesItsKtx2(manifest, 'Object1', 'a.tga', 'classic'), true);
  assert.equal(bmd.sharesItsKtx2(manifest, 'Object1', 'b.jpg', 's6'), false);
  assert.equal(bmd.sharesItsKtx2(manifest, 'Object1', 'c.tga', 's6'), false);
  assert.equal(bmd.sharesItsKtx2(manifest, 'Object1', 'c.tga', 's9'), true);
  assert.equal(bmd.sharesItsKtx2(manifest, 'Object1', 'd.jpg', 's6'), false, 'the same kind of file twice');
  assert.equal(bmd.sharesItsKtx2(null, 'Object1', 'a.jpg', 's6'), false);
  // An item which only Season 9 has names the pack's folder itself (Data/s9/Item), whatever the season.
  const pack = new Set(['s9/item/texture/necklace.ozj', 's9/item/texture/necklace.ozt', 's9/item/texture/necklace.ktx2']);
  assert.equal(bmd.sharesItsKtx2(pack, 's9/Item', 'necklace.tga', 's6'), true);
  assert.equal(bmd.sharesItsKtx2(pack, 's9/Item', 'necklace.tga', 's9'), true);
  assert.deepEqual(bmd.textureFolders(pack, ['Player', 's9/Item'], 'necklace.tga', 's6'), ['s9/Item']);
});

test("a folder of the Season 9 pack also has the base files of the same folder, as the server answers it", () => {
  // The pack leaves out files which are the same as the base game's.
  const manifest = new Set(['effect/gra.ozj', 's9/item/texture/gra.ozj', 'skill/fury.ozj', 'skill/fury.ozt', 'skill/fury.ktx2']);
  for (const season of ['s6', 's9']) {
    assert.deepEqual(bmd.textureFolders(manifest, ['s9/Effect', 's9/Skill', 's9/Item'], 'gra.jpg', season), ['s9/Effect', 's9/Item']);
    assert.equal(bmd.sharesItsKtx2(manifest, 's9/Skill', 'fury.jpg', season), true);
  }
});

test('the package makes no .ktx2 for a name which a .jpg and a .tga share', () => {
  assert.deepEqual(
    convertibleFiles(['Object1/tree_01.ozj', 'Object1/Tree_01.OZT', 'Object1/rock.ozj', 'Object1/rock.jpg', 'Object2/tree_01.ozt', 'Interface/x.ozj']),
    ['Object1/rock.ozj', 'Object2/tree_01.ozt'],
  );
});
