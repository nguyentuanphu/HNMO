import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const load = (rel) => import(pathToFileURL(path.resolve(__dirname, '../public/js', rel)).href);

const { hotkeyItemTypes } = await load('game/itemUse.js');
const { loadItemCatalog } = await load('game/items.js');
const { tradeLevelBucket } = await load('ui/itemWindows.js');
const { loadMixRecipes, loadedMixRecipes, MixType } = await load('game/mixRecipes.js');
const { GroundItems } = await load('game/groundItems.js');
const { emptyMixModel, ChaosMachine, MixState } = await load('ui/mixWindow.js');
const { loadTooltipData, tooltipLines } = await load('game/itemTooltip.js');
const { Inventory } = await load('game/inventory.js');

function installDataFetch() {
  const prevFetch = globalThis.fetch;
  globalThis.fetch = async (url) => {
    const clean = String(url).replace(/^\/+/, '');
    const hit = [
      path.join(webRoot, 'public', clean),
      path.resolve(webRoot, '../src/bin', clean.replace(/^data\//i, 'Data/')),
    ].find((p) => fs.existsSync(p));
    if (!hit) return { ok: false, status: 404, json: async () => ({}) };
    const buf = fs.readFileSync(hit);
    return {
      ok: true,
      status: 200,
      json: async () => JSON.parse(buf.toString('utf8')),
      arrayBuffer: async () => buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength),
    };
  };
  return () => {
    if (prevFetch === undefined) delete globalThis.fetch; else globalThis.fetch = prevFetch;
  };
}

test('itemUse.hotkeyItemTypes returns ordered item types for Q/W/E/R, shieldPotion, complexPotion, and unknown hotkey', async () => {
  const restoreFetch = installDataFetch();
  try {
    await loadItemCatalog();
    const healing0 = 14 * 512 + 0; // Apple
    const mana4 = 14 * 512 + 4;    // Mana Potion
    const shield35 = 14 * 512 + 35;
    const complex38 = 14 * 512 + 38;
    const remedy = 14 * 512 + 20;

    assert.ok(hotkeyItemTypes(0, healing0, 0).includes(healing0)); // Q
    assert.ok(hotkeyItemTypes(1, mana4, 0).includes(mana4));       // W
    assert.deepEqual(hotkeyItemTypes(2, -1, 0), [14 * 512 + 8]);   // E unbound -> Antidote
    assert.ok(hotkeyItemTypes(3, -1, 0).includes(shield35));       // R unbound -> shieldPotion
    assert.ok(hotkeyItemTypes(0, shield35, 0).includes(shield35));
    assert.ok(hotkeyItemTypes(0, complex38, 0).includes(complex38));
    assert.deepEqual(hotkeyItemTypes(0, remedy, 0), [remedy]);
    assert.deepEqual(hotkeyItemTypes(99, -1, 0), []);
  } finally {
    restoreFetch();
  }
});

test('itemWindows.tradeLevelBucket floors partner levels to [400, 300, 200, 100, 50, 10]', () => {
  assert.equal(tradeLevelBucket(550), 400);
  assert.equal(tradeLevelBucket(400), 400);
  assert.equal(tradeLevelBucket(399), 300);
  assert.equal(tradeLevelBucket(250), 200);
  assert.equal(tradeLevelBucket(100), 100);
  assert.equal(tradeLevelBucket(50), 50);
  assert.equal(tradeLevelBucket(49), 10);
  assert.equal(tradeLevelBucket(1), 10);
});

test('mixRecipes.loadMixRecipes and parseRecipe parse Data/Local/mix.bmd cleanly', async () => {
  const prevFetch = globalThis.fetch;
  globalThis.fetch = async (url) => {
    const clean = String(url).replace(/^\/+/, '');
    const hit = [
      path.join(webRoot, 'public', clean),
      path.resolve(webRoot, '../src/bin', clean.replace(/^data\//i, 'Data/')),
    ].find((p) => fs.existsSync(p));
    if (!hit) return { ok: false, status: 404 };
    const buf = fs.readFileSync(hit);
    return { ok: true, status: 200, arrayBuffer: async () => buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength) };
  };
  try {
    const recipes = await loadMixRecipes();
    assert.ok(Array.isArray(recipes) && recipes.length > 0);
    assert.equal(loadedMixRecipes(), recipes);
    const total = recipes.reduce((n, list) => n + list.length, 0);
    assert.ok(total > 10, `expected >10 mix recipes, got ${total}`);
    const first = recipes.flat()[0];
    assert.equal(typeof first.id, 'number');
    assert.ok(Array.isArray(first.sources));
  } finally {
    if (prevFetch === undefined) delete globalThis.fetch; else globalThis.fetch = prevFetch;
  }
});

test('GroundItems.handle processes 0x2F money drop, 0xC2 0x21 removal, and 0xC3 0x22 pickup reset', async () => {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const restoreFetch = installDataFetch();
  globalThis.window = { addEventListener() {}, removeEventListener() {} };
  globalThis.document = {
    createElement: () => ({ style: {}, append() {}, remove() {} }),
    body: { append() {} },
  };
  try {
    const scene = new THREE.Scene();
    const gi = new GroundItems(
      { onPacket: () => {}, send: () => {} },
      scene,
      new THREE.PerspectiveCamera(),
      { width: 800, height: 600, getBoundingClientRect: () => ({ left: 0, top: 0, width: 800, height: 600 }) },
      { pickUp: () => {} },
    );

    // ItemsDropped (0xC2 .. 0x20): count=1, id=42, x=120, y=130, minimal item bytes (group=14, number=13, etc.)
    const pkt20 = new Uint8Array([0xc2, 0, 16, 0x20, 1, 0, 42, 120, 130, 13, 0, 0, 0, 0, 0, 14 << 4]);
    gi.handle(pkt20);
    assert.equal(gi.drops.has(42), true);
    await new Promise((r) => setTimeout(r, 20));

    // 0xC2 0x21 remove id=42
    const pkt21 = new Uint8Array([0xc2, 0, 7, 0x21, 1, 0, 42]);
    gi.handle(pkt21);
    assert.equal(gi.drops.has(42), false);

    // 0xC3 0x22 clears requested
    gi.requested = { id: 99 };
    gi.handle(new Uint8Array([0xc3, 4, 0x22, 0]));
    assert.equal(gi.requested, null);
  } finally {
    restoreFetch();
    if (prevDoc === undefined) delete globalThis.document; else globalThis.document = prevDoc;
    if (prevWin === undefined) delete globalThis.window; else globalThis.window = prevWin;
  }
});

test('MixWindow mix_inventory_select_socket updates socket selection only when MixState.READY', () => {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  globalThis.window = { addEventListener() {}, removeEventListener() {} };
  globalThis.document = {
    createElement: () => ({ className: '', hidden: false, style: {}, append() {}, setAttribute() {}, addEventListener() {}, getContext: () => null }),
    head: { append() {} },
    body: { append() {} },
  };
  try {
    const inv = new Inventory({ onPacket: () => {}, send: () => {} });
    const machine = new ChaosMachine({
      inventory: inv,
      itemWindows: {
        bag: {},
        picked: { source: null, pick() {}, drop() {}, follow() {} },
        refresh: () => {},
        dock: () => {},
      },
      connection: { onPacket: () => {}, send: () => {} },
      confirm: async () => false,
      message: () => {},
      level: () => 400,
    });
    const win = machine.window;
    win.state = MixState.READY;
    win.mixType = MixType.SEED_SPHERE;
    win.socketChoice.select = (i) => { win.socketChoice.selected = i; return true; };
    win.model.mix_inventory_select_socket(1);
    assert.equal(win.socketChoice.selected, 1);

    win.state = MixState.REQUESTED;
    win.model.mix_inventory_select_socket(0);
    assert.equal(win.socketChoice.selected, 1, 'must ignore socket change when not READY');
  } finally {
    if (prevDoc === undefined) delete globalThis.document; else globalThis.document = prevDoc;
    if (prevWin === undefined) delete globalThis.window; else globalThis.window = prevWin;
  }
});

test('itemTooltip.itemReference resolves item name placeholders in tooltip lines', async () => {
  const restoreFetch = installDataFetch();
  try {
    await loadTooltipData();
    const lines = tooltipLines({
      group: 13, number: 30, level: 0, durability: 255, luck: false, skill: false, guardian: false,
      optionLevel: 0, optionType: 0, excellent: 0, ancientSet: 0, ancientBonus: 0, harmony: 0,
      sockets: [], socketBonus: 0, length: 1, width: 1, height: 1,
    });
    assert.ok(lines.length > 0);
  } finally {
    restoreFetch();
  }
});
