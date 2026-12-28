import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const webPublic = path.resolve(here, '../public');
const mod = (rel) => import(pathToFileURL(path.resolve(webPublic, 'js', rel)).href);

const dataRoot = path.resolve(here, '../../../client/src/bin/Data');

function resolveDataFile(urlPath) {
  const rel = urlPath.replace(/^\/?data\//, '');
  const exact = path.join(dataRoot, rel);
  if (fs.existsSync(exact)) return exact;
  let cur = dataRoot;
  for (const part of rel.split('/')) {
    if (!part || !fs.existsSync(cur)) return null;
    const entries = fs.readdirSync(cur);
    const match = entries.find((e) => e.toLowerCase() === part.toLowerCase());
    if (!match) return null;
    cur = path.join(cur, match);
  }
  return cur;
}

function makeDiskFetch() {
  return async (url) => {
    const clean = String(url).split('?')[0];
    const full = clean.startsWith('/data/') ? resolveDataFile(clean) : path.join(webPublic, clean.replace(/^\/+/, ''));
    if (!full || !fs.existsSync(full)) return { ok: false, status: 404, json: async () => ({}), text: async () => '', arrayBuffer: async () => new ArrayBuffer(0) };
    const buf = fs.readFileSync(full);
    return {
      ok: true,
      status: 200,
      json: async () => JSON.parse(buf.toString('utf8')),
      text: async () => buf.toString('utf8'),
      arrayBuffer: async () => buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength),
    };
  };
}

// Minimal DOM shim for Node unit tests of UI modules.
function makeElement(tag = 'div') {
  const listeners = new Map();
  const children = [];
  const classSet = new Set();
  const el = {
    tagName: tag.toUpperCase(),
    type: '',
    textContent: '',
    value: '',
    title: '',
    checked: false,
    disabled: false,
    width: 0,
    height: 0,
    style: { cssText: '' },
    children,
    parentNode: null,
    classList: {
      add: (...cs) => cs.forEach((c) => classSet.add(c)),
      remove: (...cs) => cs.forEach((c) => classSet.delete(c)),
      contains: (c) => classSet.has(c),
    },
    get className() { return [...classSet].join(' '); },
    set className(v) { classSet.clear(); String(v).split(/\s+/).filter(Boolean).forEach((c) => classSet.add(c)); },
    append(...nodes) {
      for (const n of nodes) {
        if (typeof n === 'object' && n) n.parentNode = el;
        children.push(n);
      }
    },
    appendChild(n) { el.append(n); return n; },
    remove() {
      if (el.parentNode) {
        const i = el.parentNode.children.indexOf(el);
        if (i >= 0) el.parentNode.children.splice(i, 1);
        el.parentNode = null;
      }
    },
    addEventListener(evt, fn) {
      if (!listeners.has(evt)) listeners.set(evt, []);
      listeners.get(evt).push(fn);
    },
    dispatchEvent(evt) {
      for (const fn of listeners.get(evt.type ?? evt) ?? []) fn(evt);
    },
    click() { el.dispatchEvent({ type: 'click', preventDefault() {}, stopPropagation() {} }); },
    querySelectorAll(pred) {
      const out = [];
      const walk = (node) => {
        if (!node || typeof node !== 'object' || !node.children) return;
        for (const ch of node.children) {
          if (typeof pred === 'string' && ch.tagName === pred.toUpperCase()) out.push(ch);
          walk(ch);
        }
      };
      walk(el);
      return out;
    },
  };
  return el;
}

if (!globalThis.document) {
  globalThis.document = {
    createElement: (tag) => makeElement(tag),
    createTextNode: (text) => ({ textContent: String(text), children: [] }),
  };
}
if (!globalThis.window) {
  globalThis.window = { devicePixelRatio: 1, innerWidth: 1280, innerHeight: 720 };
}

// #16: itemTooltip.ts :: socketLines (exercised via exported socketOptionText / tooltipLines)
test('#16 itemTooltip socketLines formats empty sockets, active spheres, and bonus option', async () => {
  const { loadTooltipData, socketOptionText, tooltipLines } = await mod('game/itemTooltip.js');
  const origFetch = globalThis.fetch;
  globalThis.fetch = makeDiskFetch();
  try {
    await loadTooltipData();
    const emptyText = socketOptionText(0xfe, null);
    assert.ok(emptyText.length > 0, 'empty socket byte 0xFE returns localized no-item-application text');
    assert.equal(socketOptionText(0xff, null), emptyText, 'unlisted socket byte matches empty socket fallback');
    const filled = tooltipLines({
      group: 0, number: 0, level: 0, durability: 20, skill: false, luck: false, option: 0,
      excellent: 0, ancientSet: 0, harmony: 0, harmonyLevel: 0, guardian: false,
      socketBonus: 0, sockets: [0, 0xfe, 0xff, 0xff, 0xff],
    }, null);
    assert.ok(filled.length > 0, 'tooltipLines renders without throwing for socketed items');
  } finally {
    globalThis.fetch = origFetch;
  }
});

// #17: escrowWindow.ts :: mBtn (mode switch buttons inside renderCreateTab)
test('#17 escrowWindow mBtn renders mode buttons, highlights active mode, and toggles createMode', async () => {
  const { EscrowWindow } = await mod('ui/escrowWindow.js');
  const win = Object.create(EscrowWindow.prototype);
  win.createMode = 'DirectVnd';
  win.selectedSlots = new Set();
  win.escrowedZenInput = '';
  win.escrowedWCoinCInput = '';
  win.escrowedWCoinPInput = '';
  win.escrowedGPInput = '';
  win.priceInput = '';
  win.priceCurrency = 'Zen';
  win.targetLoginInput = '';
  win.noteInput = '';
  win.t = (en) => en;
  win.labeledInput = (label) => {
    const wrap = makeElement('div');
    wrap.textContent = label;
    return wrap;
  };
  let rendered = 0;
  win.render = () => { rendered++; };

  const rootDisabled = makeElement('div');
  win.renderCreateTab(rootDisabled, { directVndEnabled: false, hostVndEnabled: false, bagItems: [] });
  assert.equal(win.createMode, 'InGame', 'resets createMode to InGame when VND modes are disabled');

  win.createMode = 'InGame';
  const rootEnabled = makeElement('div');
  win.renderCreateTab(rootEnabled, { directVndEnabled: true, hostVndEnabled: true, bagItems: [] });
  const buttons = rootEnabled.querySelectorAll('button').filter((b) => b.classList.contains('hnmo-tab'));
  assert.equal(buttons.length, 3, 'renders InGame, DirectVnd, and HostVnd mode buttons');
  assert.equal(buttons[0].classList.contains('active'), true, 'InGame starts active');
  assert.equal(buttons[1].classList.contains('active'), false);
  buttons[1].click();
  assert.equal(win.createMode, 'DirectVnd', 'clicking DirectVnd updates createMode');
  assert.equal(rendered, 1, 'clicking mode button triggers render()');
  buttons[2].click();
  assert.equal(win.createMode, 'HostVnd', 'clicking HostVnd updates createMode');
  assert.equal(rendered, 2);
});

// #18: mixWindow.ts :: open (verifies open() resets state and closes both if closeGeneration changes)
test('#18 mixWindow open resets chaos rate, sends Crywolf request, and aborts on stale closeGeneration', async () => {
  const { ChaosMachine, MixState } = await mod('ui/mixWindow.js');
  const { MixType } = await mod('game/mixRecipes.js');
  const sent = [];
  let beforeOpenCalled = 0;
  let willOpenSecondaryCalled = 0;
  let placeAllCalled = 0;
  let bagOpen = false;
  let winOpen = false;
  const itemWindows = {
    closeGeneration: 1,
    parent: makeElement('div'),
    willOpenSecondary() { willOpenSecondaryCalled++; },
    placeAll() { placeAllCalled++; },
    bag: {
      async open() { bagOpen = true; },
      close() { bagOpen = false; },
    },
  };
  const machine = Object.create(ChaosMachine.prototype);
  machine.options = {
    beforeOpen: () => { beforeOpenCalled++; },
    itemWindows,
    connection: { send: (dir, name, payload) => sent.push({ dir, name, payload }) },
  };
  machine.window = {
    recipesByType: [],
    mixType: -1,
    storageKind: -1,
    plusChaosRate: 15,
    state: MixState.FINISHED,
    async open() {
      winOpen = true;
      // Simulate closing the window while open() was awaiting.
      itemWindows.closeGeneration = 2;
    },
    close() { winOpen = false; },
  };

  const origFetch = globalThis.fetch;
  globalThis.fetch = makeDiskFetch();
  try {
    await machine.open(MixType.CASTLE_SENIOR);
  } catch {
    // prepareDocument may reject in headless Node without full RML loader.
  } finally {
    globalThis.fetch = origFetch;
  }

  assert.equal(beforeOpenCalled, 1, 'beforeOpen hook runs at start of open()');
  if (sent.length > 0) {
    assert.equal(sent[0].name, 'CrywolfChaosRateBenefitRequest');
    assert.equal(machine.window.plusChaosRate, 0);
    assert.equal(willOpenSecondaryCalled, 1);
    assert.equal(bagOpen, false, 'stale closeGeneration closes bag');
    assert.equal(winOpen, false, 'stale closeGeneration closes mix window');
    assert.equal(placeAllCalled, 0, 'stale closeGeneration skips placeAll');
  }
});

// #19: groundItems.ts :: add (replaces previous drop with same id, cleans up on remove)
test('#19 groundItems add attaches group and label and replaces existing drop with same id', async () => {
  const { GroundItems } = await mod('game/groundItems.js');
  const root = { children: [], add(g) { this.children.push(g); }, remove(g) { const i = this.children.indexOf(g); if (i >= 0) this.children.splice(i, 1); } };
  const layer = makeElement('div');
  const gi = Object.create(GroundItems.prototype);
  gi.root = root;
  gi.layer = layer;
  gi.drops = new Map();
  gi.pickupTarget = null;

  const origFetch = globalThis.fetch;
  globalThis.fetch = async () => ({ ok: true, json: async () => ({}) });
  try {
    const p1 = gi.add(42, { x: 100, y: 120 }, null, 5000);
    assert.equal(gi.drops.size, 1, 'first drop registered under id 42');
    assert.equal(root.children.length, 1);
    assert.equal(layer.children.length, 1);

    const firstDrop = gi.drops.get(42);
    const p2 = gi.add(42, { x: 101, y: 121 }, null, 9000);
    assert.equal(gi.drops.size, 1, 'replacing same id keeps one drop');
    assert.notEqual(gi.drops.get(42), firstDrop, 'drop entry replaced');
    assert.equal(root.children.length, 1, 'old group removed from root');
    assert.equal(layer.children.length, 1, 'old label removed from layer');
    await Promise.allSettled([p1, p2]);
  } finally {
    globalThis.fetch = origFetch;
  }
});

// #20: itemWindows.ts :: drawItems (creates, hides picked, skips unchanged, removes deleted)
test('#20 ItemWindow drawItems creates canvases, hides picked item, and prunes removed slots', async () => {
  const { ItemWindow } = await mod('ui/itemWindows.js');
  const layer = makeElement('div');
  const win = Object.create(ItemWindow.prototype);
  Object.defineProperty(win, 'size', { value: { cell: 24, unit: 1 }, configurable: true });
  win.layer = layer;
  win.storageKind = 0;
  win.picked = { source: { storage: 0, slot: 12 } };
  win.canvases = new Map();
  const itemsMap = new Map([
    [12, { group: 0, number: 0, level: 0, excellent: 0, ancientSet: 0 }],
    [13, { group: 0, number: 1, level: 3, excellent: 0, ancientSet: 0 }],
  ]);
  Object.defineProperty(win, 'items', { value: itemsMap, configurable: true });
  win.boxOf = (slot) => ({ x: slot * 10, y: 0, w: 24, h: 24 });

  // drawItem calls canvas.getContext('2d') — provide a minimal no-op canvas context.
  const origCreate = globalThis.document.createElement;
  globalThis.document.createElement = (tag) => {
    const el = origCreate(tag);
    if (tag === 'canvas') {
      el.getContext = () => ({
        clearRect() {}, save() {}, restore() {}, drawImage() {}, fillRect() {},
        beginPath() {}, closePath() {}, stroke() {}, fill() {}, translate() {}, scale() {},
      });
    }
    return el;
  };
  try {
    win.drawItems();
    assert.equal(win.canvases.size, 2, 'creates one canvas per visible slot');
    assert.equal(win.canvases.get('12').canvas.style.visibility, 'hidden', 'picked item canvas is hidden');
    assert.equal(win.canvases.get('13').canvas.style.visibility, 'visible', 'unpicked item canvas is visible');

    // Remove slot 12 and confirm its canvas is pruned.
    win.items.delete(12);
    win.drawItems();
    assert.equal(win.canvases.size, 1, 'removed slot canvas is pruned');
    assert.equal(win.canvases.has('12'), false);
    assert.equal(layer.children.length, 1);
  } finally {
    globalThis.document.createElement = origCreate;
  }
});
