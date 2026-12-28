// Web coverage items 21-25: pentagramWindow.renderDisc, cashShop.igs_dialog_button, itemWindows.npc_shop_repair_all_click, cashShop.openWindow, liveItemArt.trimPicture.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

function makeFakeElement(tag = 'div') {
  const listeners = new Map();
  const children = [];
  const attrs = new Map();
  const el = {
    tagName: tag.toUpperCase(),
    type: '',
    className: '',
    alt: '',
    loading: '',
    decoding: '',
    title: '',
    textContent: '',
    hidden: false,
    src: '',
    style: { setProperty(k, v) { this[k] = v; } },
    dataset: {},
    classList: {
      _set: new Set(),
      add(...names) { names.forEach((n) => this._set.add(n)); },
      remove(...names) { names.forEach((n) => this._set.delete(n)); },
      toggle(n, force) { if (force === undefined ? !this._set.has(n) : force) this._set.add(n); else this._set.delete(n); },
      contains(n) { return this._set.has(n); },
    },
    setAttribute(k, v) { attrs.set(k, String(v)); },
    getAttribute(k) { return attrs.get(k) ?? null; },
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    removeEventListener(type, fn) {
      const list = listeners.get(type);
      if (list) listeners.set(type, list.filter((f) => f !== fn));
    },
    dispatchEvent(event) {
      const list = listeners.get(event.type) ?? [];
      for (const fn of [...list]) fn(event);
      return true;
    },
    append(...nodes) {
      for (const n of nodes) {
        if (n && typeof n === 'object') n.parentElement = el;
        children.push(n);
      }
    },
    replaceChildren(...nodes) {
      children.length = 0;
      el.append(...nodes);
    },
    remove() {},
    closest() { return null; },
    querySelector(sel) {
      if (sel.startsWith('[data-part="')) {
        const name = sel.slice(12, -2);
        return children.find((c) => c?.dataset?.part === name) ?? null;
      }
      if (sel.startsWith('#')) return children.find((c) => c?.id === sel.slice(1)) ?? null;
      return null;
    },
    querySelectorAll() { return []; },
    getBoundingClientRect() { return { left: 0, top: 0, width: 100, height: 20, right: 100, bottom: 20 }; },
    getClientRects() { return []; },
    focus() {},
    children,
    childNodes: children,
    nodeType: 1,
    attributes: [],
    listeners,
    attrs,
    shadowRoot: { append() {}, replaceChildren() {}, querySelector() { return null; }, querySelectorAll() { return []; } },
    attachShadow() { return el.shadowRoot; },
  };
  return el;
}

const canvasOps = [];
function makeFakeCanvas() {
  const el = makeFakeElement('canvas');
  el.width = 0;
  el.height = 0;
  el.getContext = () => ({
    measureText(t) { return { width: String(t).length * 7 }; },
    drawImage(src, dx, dy) { canvasOps.push({ op: 'drawImage', width: el.width, height: el.height, dx, dy, src }); },
    getImageData(_x, _y, w, h) {
      // 4x4 image where only (1,1) and (2,2) have alpha >= 16.
      const data = new Uint8ClampedArray(w * h * 4);
      if (w === 4 && h === 4) {
        data[(1 * 4 + 1) * 4 + 3] = 255;
        data[(2 * 4 + 2) * 4 + 3] = 255;
      }
      return { data };
    },
  });
  el.toDataURL = (mime) => `data:${mime};trimmed:${el.width}x${el.height}`;
  return el;
}

const body = makeFakeElement('body');
const opened = [];
globalThis.window = {
  addEventListener() {},
  removeEventListener() {},
  innerWidth: 1280,
  innerHeight: 720,
  setTimeout: (...a) => setTimeout(...a),
  clearTimeout: (...a) => clearTimeout(...a),
  open: (url) => { opened.push(url); },
  getComputedStyle: () => ({ fontFamily: 'sans-serif', fontSize: '12px' }),
};
globalThis.document = {
  addEventListener() {},
  documentElement: { lang: 'en', classList: { contains: () => false } },
  head: makeFakeElement('head'),
  body,
  fonts: { ready: Promise.resolve() },
  createElement: (tag) => (tag === 'canvas' ? makeFakeCanvas() : makeFakeElement(tag)),
  importNode: (node) => node,
  querySelectorAll: () => [],
  querySelector: () => null,
};
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.localStorage = { getItem() { return null; }, setItem() {} };
globalThis.Image = class { set src(_url) { setImmediate(() => this.onload?.()); } };
globalThis.Element = class {};
globalThis.HTMLElement = class {};
globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
globalThis.requestAnimationFrame = (fn) => setImmediate(fn);
globalThis.DOMParser = class {
  parseFromString() {
    const panel = makeFakeElement('div');
    panel.id = 'panel';
    const charEl = makeFakeElement('div');
    charEl.id = 'igs_character';
    panel.append(charEl);
    const rmlBody = makeFakeElement('body');
    rmlBody.append(panel);
    const docEl = makeFakeElement('rml');
    docEl.append(makeFakeElement('head'), rmlBody);
    return {
      documentElement: docEl,
      body: rmlBody,
      querySelector: (s) => (s === 'body' ? rmlBody : s === '#panel' ? panel : s === '#igs_character' ? charEl : null),
      querySelectorAll: () => [],
    };
  }
};
globalThis.fetch = async (url) => {
  const s = String(url);
  const rel = s.replace(/^\//, '');
  const file = path.join(root, 'public', rel);
  if (fs.existsSync(file)) {
    const text = fs.readFileSync(file, 'utf8');
    return { ok: true, status: 200, text: async () => text, json: async () => JSON.parse(text) };
  }
  if (s.endsWith('.rml')) {
    const rml = '<rml><head></head><body><div id="panel"><div id="igs_character"></div></div></body></rml>';
    return { ok: true, status: 200, text: async () => rml };
  }
  if (s.endsWith('.rcss')) {
    return { ok: true, status: 200, text: async () => '' };
  }
  return { ok: false, status: 404, text: async () => '', json: async () => ({}) };
};

const { PentagramWindow } = await load('ui/pentagramWindow.js');
const { ShopWindow } = await load('ui/itemWindows.js');
const { CashShop } = await load('ui/cashShop.js');
const { createLiveItemTile } = await load('ui/liveItemArt.js');

test('21. pentagramWindow.renderDisc renders worn pentagram, errtel lights, and slot green/red hover', () => {
  const picked = { source: null, drop() { this.source = null; } };
  const pw = new PentagramWindow({
    inventory: { send() {}, onChange: () => () => {} },
    itemWindows: {
      parent: makeFakeElement('div'),
      picked,
      onPlaced: () => {},
      onBagToggle: () => {},
      toggleBag: () => {},
      closeBag: () => {},
      dock: () => () => {},
      bag: { interceptRightClick: () => () => {}, isOpen: false },
      extension: { isOpen: false },
      vault: { isOpen: false },
      shop: { isOpen: false },
      trade: { isOpen: false },
      docked: [],
      tooltip: { showLines() {}, hide() {} },
    },
    tooltip: { showLines() {}, hide() {} },
    send: () => {},
    sendBytes: () => {},
  });

  pw.open();
  const state = {
    v: 1,
    enabled: true,
    worn: {
      slot: 0,
      number: 210,
      element: 2,
      usable: 2,
      errtels: [
        { number: 221, element: 2, options: [{ index: 0, level: 1, value: 10, name: 'Dmg +%d' }, { index: 1, level: 2, value: 20, name: 'Def +%d' }] },
        null,
      ],
    },
    items: [
      { slot: 5, number: 221, element: 2, errtel: { number: 221, element: 2, options: [] } },
      { slot: 6, number: 222, element: 1, errtel: { number: 222, element: 1, options: [] } },
    ],
  };
  pw.state = state;
  pw.render();

  const buttons = pw.host.children.filter((c) => c.tagName === 'BUTTON');
  const place0 = buttons.find((b) => b.dataset.part === 'place0');
  const place1 = buttons.find((b) => b.dataset.part === 'place1');
  assert.ok(buttons.some((b) => b.dataset.part === 'middle'), 'middle slot rendered');
  assert.ok(place0, 'occupied place0 rendered');
  assert.ok(place1, 'empty usable place1 rendered');

  // Matching element errtel on cursor -> slot_green; mismatched -> slot_red; leave -> cleared.
  picked.source = { storage: 0 /* INVENTORY */, slot: 5 };
  place1.dispatchEvent({ type: 'pointerenter' });
  assert.equal(place1.dataset.picture, 'slot_green');

  picked.source = { storage: 0 /* INVENTORY */, slot: 6 };
  place1.dispatchEvent({ type: 'pointerenter' });
  assert.equal(place1.dataset.picture, 'slot_red');

  place1.dispatchEvent({ type: 'pointerleave' });
  assert.equal(place1.dataset.picture, undefined);
  assert.equal(place1.style.backgroundImage, '');
  pw.close();
});

test('23. itemWindows.ShopWindow npc_shop_repair_all_click calls inventory.repair(0xff, false)', () => {
  const repairCalls = [];
  const shop = new ShopWindow({
    inventory: {
      repair(slot, isOne) { repairCalls.push([slot, isOne]); },
      items: () => [],
    },
    picked: { source: null, drop() {} },
    onClose: () => {},
    onRepairMode: () => {},
    onSell: () => {},
  });

  shop.model.npc_shop_repair_all_click();
  assert.deepEqual(repairCalls, [[0xff, false]]);
});

test('22 & 24. cashShop.openWindow initializes doc & panel, and igs_dialog_button dispatches buy/gift/guard', async () => {
  const dialogs = [];
  const bought = [];
  const gifted = [];
  const shop = new CashShop({
    connection: { send() {}, onPacket() {} },
    heroName: 'Hero',
    safeZone: () => true,
  });
  shop.openDialog = async (name, model) => { dialogs.push({ name, model }); return null; };
  shop.confirmBuy = async (pack, option) => { bought.push([pack.packageSeq, option.productSeq]); };
  shop.sendGift = async (pack, option) => { gifted.push([pack.packageSeq, option.productSeq]); };

  // Test 24: openWindow
  await shop.openWindow();
  assert.ok(shop.doc, 'openWindow creates doc');
  assert.equal(typeof shop.model.__update, 'function');
  shop.close();

  // Test 22: igs_dialog_button
  shop.script = {
    infoByProduct: () => ({ value: 1, text: 'Day' }),
    infoByPrice: () => ({ value: 100, text: 'WCoin(C)' }),
    packages: [],
    categories: [],
    zones: [],
  };
  const pack = {
    packageSeq: 101,
    name: 'Starter Pack',
    description: 'Test pack',
    itemCode: 0,
    giftFlag: 184,
    productSeqs: [201],
    priceSeqs: [301],
    price: 100,
    priceUnit: 'WCoin(C)',
    coinType: 0,
  };
  const options = [{ name: 'Opt 1', detail: '1 day', price: '100 WCoin', productSeq: 201, priceSeq: 301, itemCode: 0 }];
  await shop.openBuyDialog(pack, options, false);
  const { model } = dialogs[0];
  model.igs_dialog_button(0);
  assert.deepEqual(bought, [[101, 201]]);

  model.igs_dialog_button(1);
  assert.deepEqual(gifted, [[101, 201]]);

  // In give mode, button 0 (buy) is ignored while button 1 (gift) works.
  await shop.openBuyDialog(pack, options, true);
  dialogs[1].model.igs_dialog_button(0);
  assert.equal(bought.length, 1);
  dialogs[1].model.igs_dialog_button(1);
  assert.equal(gifted.length, 2);
});

test('25. liveItemArt.trimPicture crops transparent borders on image load and caches trimmed src', () => {
  canvasOps.length = 0;
  const tile = createLiveItemTile({ group: 14, number: 63, nameEn: 'Firecracker', nameVi: 'Pháo hoa' }, 'en');
  const img = tile.children.find((c) => c.tagName === 'IMG');
  assert.ok(img, 'img element created');
  img.naturalWidth = 4;
  img.naturalHeight = 4;

  img.dispatchEvent({ type: 'load' });
  assert.match(img.src, /^data:image\/png;trimmed:2x2$/);
  assert.ok(canvasOps.some((op) => op.op === 'drawImage' && op.dx === -1 && op.dy === -1));
});
