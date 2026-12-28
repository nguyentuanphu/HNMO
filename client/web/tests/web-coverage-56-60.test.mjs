// Web coverage items 56-60: cashShop.refreshStorage, cashShop.fitDialogLines, cashShop.useStorageItem, itemStacks.split, itemGlow.passMaterial.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

const windowListeners = new Map();
function makeEl(tag = 'div') {
  const listeners = new Map();
  const children = [];
  const el = {
    tagName: tag.toUpperCase(),
    id: '',
    value: '',
    textContent: '',
    className: '',
    style: {
      fontSize: '20px',
      setProperty(k, v) { this[k] = v; },
      getPropertyValue(k) { return this[k] ?? ''; },
    },
    dataset: {},
    classList: { add() {}, remove() {}, toggle() {}, contains: () => false },
    setAttribute() {},
    getAttribute: () => null,
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    removeEventListener() {},
    append(...nodes) {
      for (const n of nodes) {
        if (n && typeof n === 'object') n.parentElement = el;
        children.push(n);
      }
    },
    appendChild(n) { el.append(n); return n; },
    replaceChildren(...nodes) { children.length = 0; el.append(...nodes); },
    remove() {},
    focus() {},
    select() {},
    querySelector: () => null,
    querySelectorAll: () => [],
    getBoundingClientRect: () => ({ left: 0, top: 0, width: 100, height: 20, right: 100, bottom: 20 }),
    getClientRects: () => [{ left: 0, right: 50 }],
    getContext: () => ({ measureText: (t) => ({ width: String(t).length * 7 }) }),
    children,
    childNodes: children,
    nodeType: 1,
    attributes: [],
    shadowRoot: { append() {}, replaceChildren() {}, querySelector: () => null, querySelectorAll: () => [] },
    attachShadow() { return this.shadowRoot; },
  };
  return el;
}

globalThis.window = {
  addEventListener(type, fn) {
    if (!windowListeners.has(type)) windowListeners.set(type, []);
    windowListeners.get(type).push(fn);
  },
  removeEventListener(type, fn) {
    const list = windowListeners.get(type);
    if (list) windowListeners.set(type, list.filter((f) => f !== fn));
  },
  dispatchEvent(event) {
    for (const fn of [...(windowListeners.get(event.type) ?? [])]) fn(event);
    return true;
  },
  innerWidth: 1280,
  innerHeight: 720,
  setTimeout: (...a) => setTimeout(...a),
  clearTimeout: (...a) => clearTimeout(...a),
  getComputedStyle: (el) => ({ fontFamily: 'sans-serif', fontSize: el?.style?.fontSize || '20px', getPropertyValue: () => '' }),
};
globalThis.getComputedStyle = globalThis.window.getComputedStyle;
globalThis.document = {
  addEventListener() {},
  documentElement: { lang: 'en', classList: { contains: () => false } },
  head: makeEl('head'),
  body: makeEl('body'),
  fonts: { ready: Promise.resolve() },
  createElement: (t) => makeEl(t),
  importNode: (n) => n,
  querySelector: () => null,
  querySelectorAll: () => [],
};
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.localStorage = { getItem: () => null, setItem() {} };
globalThis.Element = class {};
globalThis.HTMLElement = class {};
globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
globalThis.Text = class { constructor(t = '') { this.textContent = t; } };
globalThis.requestAnimationFrame = (fn) => setImmediate(fn);
globalThis.DOMParser = class {
  parseFromString() {
    const b = makeEl('body');
    const d = makeEl('rml');
    d.append(makeEl('head'), b);
    return { documentElement: d, body: b, querySelector: (s) => (s === 'body' ? b : null), querySelectorAll: () => [] };
  }
};
globalThis.THREE = {
  Color: class {
    constructor(r = 0, g = 0, b = 0) { this.r = r; this.g = g; this.b = b; }
    clone() { return new globalThis.THREE.Color(this.r, this.g, this.b); }
    setRGB(r, g, b) { this.r = r; this.g = g; this.b = b; }
  },
  Vector2: class {
    constructor(x = 0, y = 0) { this.x = x; this.y = y; }
    set(x, y) { this.x = x; this.y = y; }
  },
  ShaderMaterial: class {
    constructor(opts) { Object.assign(this, opts); }
  },
  DataTexture: class {
    constructor(data, w, h, fmt) { this.uuid = 'tex-1'; this.data = data; this.width = w; this.height = h; this.format = fmt; this.needsUpdate = false; }
  },
  RGBAFormat: 1023,
  RepeatWrapping: 1000,
  SRGBColorSpace: 'srgb',
  AdditiveBlending: 2,
  LessEqualDepth: 3,
  DoubleSide: 2,
};
globalThis.fetch = async (url) => {
  const s = String(url);
  const file = path.join(root, 'public', s.replace(/^\//, ''));
  if (fs.existsSync(file)) {
    const text = fs.readFileSync(file, 'utf8');
    return { ok: true, status: 200, text: async () => text, json: async () => JSON.parse(text) };
  }
  if (s.endsWith('.tga')) {
    const tga = new Uint8Array(22);
    tga[2] = 2; tga[12] = 1; tga[14] = 1; tga[16] = 32;
    return { ok: true, status: 200, arrayBuffer: async () => tga.buffer };
  }
  if (s.endsWith('.rml')) return { ok: true, status: 200, text: async () => '<rml><head></head><body><div id="panel"></div></body></rml>' };
  if (s.endsWith('.rcss')) return { ok: true, status: 200, text: async () => '' };
  return { ok: false, status: 404, text: async () => '', json: async () => ({}) };
};

const { CashShop } = await load('ui/cashShop.js');
const { ItemStacks } = await load('ui/itemStacks.js');
const { reflectionMaterial } = await load('game/itemGlow.js');

test('56. cashShop.refreshStorage adjusts selectedStorageIndex and requests the right storage page', () => {
  const requested = [];
  const shop = new CashShop({ connection: { send() {}, onPacket() {} }, heroName: 'Hero', safeZone: () => true });
  shop.requestStorage = (page) => requested.push(page);

  // Single item on page > 1 -> steps back a page and picks index 1.
  shop.storagePage = 3;
  shop.storagePageCount = 1;
  shop.storageTotalPages = 4;
  shop.selectedRow = 0;
  shop.refreshStorage();
  assert.equal(shop.selectedStorageIndex, 1);
  assert.equal(requested.at(-1), 2);

  // Row > 0 on partial page (< 9) -> moves selection up 1 on same page.
  shop.storagePage = 2;
  shop.storagePageCount = 5;
  shop.storageTotalPages = 2;
  shop.selectedRow = 2;
  shop.refreshStorage();
  assert.equal(shop.selectedStorageIndex, 2);
  assert.equal(requested.at(-1), 2);

  // Full page (9) -> keeps line index (selectedRow + 1).
  shop.storagePageCount = 9;
  shop.selectedRow = 2;
  shop.refreshStorage();
  assert.equal(shop.selectedStorageIndex, 3);
  assert.equal(requested.at(-1), 2);
});

test('57. cashShop.fitDialogLines clamps oversized sharp-text fontSize to --igs-line-px', async () => {
  const shop = new CashShop({ connection: { send() {}, onPacket() {} }, heroName: 'Hero', safeZone: () => true });
  shop.script = { infoByProduct: () => ({ value: 1, text: 'Day' }), infoByPrice: () => ({ value: 10, text: 'WCoin' }) };
  shop.drawDialogItem = () => {};

  const box = makeEl('div');
  box.id = 'line-box';
  box.style.setProperty('--igs-line-px', '11');
  const span = makeEl('span');
  span.style.fontSize = '20px';
  span.textContent = 'Test line';
  box.append(span);

  const rootNode = makeEl('div');
  rootNode.querySelectorAll = (sel) => (sel.includes('.sharp-text') ? [span] : []);
  rootNode.querySelector = () => null;
  const fakeDoc = { root: rootNode, update: () => {}, $: () => null, close() {} };
  shop.openDialog = async () => fakeDoc;
  shop.placeDialog = () => {};

  const pack = { packageSeq: 1, name: 'Pack', description: 'Line', itemCode: 0, giftFlag: 0, productSeqs: [1], priceSeqs: [1] };
  await shop.openBuyDialog(pack, [{ name: 'Opt', detail: '', price: '10', priceSeq: 1, itemCode: 0 }], false);
  assert.equal(span.style.fontSize, '11px');
});

test('58. cashShop.useStorageItem sends CashShopStorageItemConsumeRequest after both confirmations', async () => {
  const sent = [];
  let pointsRequested = 0;
  const shop = new CashShop({
    connection: { send: (_g, name, fields) => sent.push({ name, fields: { ...fields } }), onPacket() {} },
    heroName: 'Hero',
    safeZone: () => true,
  });
  shop.requestPoints = () => { pointsRequested++; };
  shop.storageItems = [{
    storageSeq: 77,
    storageItemSeq: 88,
    itemCode: (14 << 9) | 63,
    name: 'Firecracker',
    type: 'C',
    num: 1,
    period: '7d',
    sender: 'Bob',
    message: 'Hi',
  }];
  shop.selectedRow = 0;
  shop.confirmWithItem = async () => true;

  await shop.useStorageItem();
  assert.equal(sent.length, 1);
  assert.equal(sent[0].name, 'CashShopStorageItemConsumeRequest');
  assert.deepEqual(sent[0].fields, { BaseItemCode: 77, MainItemCode: 88, ItemIndex: (14 << 9) | 63, ProductType: 67 });
  assert.equal(pointsRequested, 1);

  // If confirmation is declined, nothing is sent.
  shop.confirmWithItem = async () => false;
  await shop.useStorageItem();
  assert.equal(sent.length, 1);
});

test('59. itemStacks.split rejects non-stackables and sends HnmoItemStackCommand on confirm', async () => {
  const sent = [];
  const stacks = new ItemStacks({
    send: (name, fields) => sent.push({ name, fields }),
    message: () => {},
    vi: () => false,
    onChanged: () => {},
  });

  // Durability < 2 cannot be split.
  const single = { group: 14, number: 13, durability: 1 };
  assert.equal(await stacks.split(0, 12, single), false);
  assert.equal(sent.length, 0);

  // Stack of 5 -> default split count is floor(5/2) = 2 when Enter is pressed.
  const stack = { group: 14, number: 13, durability: 5 };
  const p = stacks.split(0, 12, stack);
  for (let i = 0; i < 10; i++) await new Promise((r) => setImmediate(r));
  globalThis.window.dispatchEvent({ type: 'keydown', key: 'Enter', composedPath: () => [], preventDefault() {}, stopPropagation() {}, stopImmediatePropagation() {} });
  const handled = await p;

  assert.equal(handled, true);
  assert.equal(sent.length, 1);
  assert.equal(sent[0].name, 'HnmoItemStackCommand');
  assert.deepEqual(sent[0].fields, { Action: 1, Storage: 0, Slot: 12, Count: 2, Kind: '' });
});

test('60. itemGlow.passMaterial creates and caches ShaderMaterial with mode, color, and blending', async () => {
  const m1 = await reflectionMaterial('slowDrift', 'Effect/Chrome01.tga', [0.5, 0.25, 1.0], false, false);
  const m2 = await reflectionMaterial('slowDrift', 'Effect/Chrome01.tga', [0.5, 0.25, 1.0], false, false);
  assert.ok(m1, 'material created');
  assert.equal(m1, m2, 'identical parameters reuse cached ShaderMaterial');
  assert.equal(m1.blending, globalThis.THREE.AdditiveBlending);
  assert.equal(m1.uniforms.color.value.r, 0.5);
  assert.equal(m1.uniforms.color.value.b, 1.0);
});
