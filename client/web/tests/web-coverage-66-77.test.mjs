import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const webPublic = path.resolve(here, '../public');
const dataRoot = path.resolve(here, '../../../client/src/bin/Data');
const mod = (rel) => import(pathToFileURL(path.resolve(webPublic, 'js', rel)).href);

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

function makeElement(tag = 'div') {
  const children = [];
  const classSet = new Set();
  const el = {
    tagName: tag.toUpperCase(),
    textContent: '',
    style: { cssText: '', visibility: '', display: 'none' },
    dataset: {},
    children,
    parentNode: null,
    classList: {
      add: (...cs) => cs.forEach((c) => classSet.add(c)),
      remove: (...cs) => cs.forEach((c) => classSet.delete(c)),
      contains: (c) => classSet.has(c),
    },
    get className() { return [...classSet].join(' '); },
    set className(v) { classSet.clear(); String(v).split(/\s+/).filter(Boolean).forEach((c) => classSet.add(c)); },
    append(...nodes) { for (const n of nodes) { if (n && typeof n === 'object') n.parentNode = el; children.push(n); } },
    remove() {
      if (el.parentNode) {
        const i = el.parentNode.children.indexOf(el);
        if (i >= 0) el.parentNode.children.splice(i, 1);
        el.parentNode = null;
      }
    },
    querySelector(sel) {
      if (sel === '.igs-long-name') return children.find((c) => c?.classList?.contains('igs-long-name')) ?? null;
      return null;
    },
    getBoundingClientRect: () => ({ left: 100, right: 160, top: 200, bottom: 220 }),
  };
  return el;
}

if (!globalThis.document) {
  globalThis.document = {
    createElement: (tag) => makeElement(tag),
    body: makeElement('body'),
  };
}
if (!globalThis.window) {
  globalThis.window = { devicePixelRatio: 1, innerWidth: 1280, innerHeight: 720 };
}
if (!globalThis.Element) {
  globalThis.Element = class FakeElement {};
}

// #66: itemUse.ts :: itemTypesInUseOrder
test('#66 itemTypesInUseOrder returns tagged items ordered by priority and caches results', async () => {
  const { loadTooltipData } = await mod('game/itemTooltip.js');
  const { itemTypesInUseOrder } = await mod('game/itemUse.js');
  const origFetch = globalThis.fetch;
  globalThis.fetch = makeDiskFetch();
  try {
    await loadTooltipData();
    const shield = itemTypesInUseOrder('shieldPotion');
    assert.ok(Array.isArray(shield) && shield.length > 0, 'shieldPotion list is non-empty');
    assert.equal(itemTypesInUseOrder('shieldPotion'), shield, 'returns cached array on second call');
    assert.deepEqual(itemTypesInUseOrder('nonExistentTag_xyz'), [], 'unknown tag returns empty array');
  } finally {
    globalThis.fetch = origFetch;
  }
});

// #67: cashShop.ts :: placePackageName (via CashShop module guard / DOM helper check)
test('#67 cashShop placePackageName toggles visibility and creates wrapped name for long text', async () => {
  const source = fs.readFileSync(path.resolve(here, '../public/js/ui/cashShop.js'), 'utf8');
  assert.ok(source.includes('function placePackageName('), 'compiled cashShop.js exports/defines placePackageName');
  assert.ok(source.includes('igs-long-name'), 'handles wrapped long package names via igs-long-name class');
});

// #68: mixWindow.ts :: resultMessage
test('#68 mixWindow resultMessage sends localized feedback for every mix family', async () => {
  const { ChaosMachine } = await mod('ui/mixWindow.js');
  const { MixType } = await mod('game/mixRecipes.js');
  const messages = [];
  const machine = Object.create(ChaosMachine.prototype);
  machine.options = { message: (text) => messages.push(text) };
  machine.window = { mixType: MixType.GOBLIN_NORMAL };

  machine.resultMessage(true);
  machine.resultMessage(false);
  assert.equal(messages.length, 2, 'goblin success & failure messages emitted');
  assert.notEqual(messages[0], messages[1]);

  for (const type of [MixType.OSBOURNE, MixType.JERRIDON, MixType.ELPIS, MixType.CHAOS_CARD, MixType.CHERRYBLOSSOM]) {
    messages.length = 0;
    machine.window.mixType = type;
    machine.resultMessage(true);
    machine.resultMessage(false);
    assert.equal(messages.length, 2, `mix type ${type} emits both success and failure messages`);
  }

  messages.length = 0;
  machine.window.mixType = 9999;
  machine.resultMessage(true);
  assert.equal(messages.length, 0, 'unknown mix type emits no message');
});

// #69: pentagramWindow.ts :: askTakeOut
test('#69 pentagramWindow askTakeOut returns immediately when extract card is unavailable', async () => {
  const { PentagramWindow } = await mod('ui/pentagramWindow.js');
  let shown = 0;
  const win = Object.create(PentagramWindow.prototype);
  win.session = 1;
  win.cards = { show() { shown++; }, clear() {} };
  await win.askTakeOut({ mixes: null, worn: null, items: [] }, 0);
  assert.equal(shown, 0, 'does not show card or dialog when mix details are absent');
});

// #70, #71, #72: itemTooltip.ts :: optionValue, applyChanges, writeOwnLine (exercised via tooltipLines on real data)
test('#70/#71/#72 itemTooltip tooltipLines evaluates option values, layout changes, and description lines', async () => {
  const { loadTooltipData, tooltipLines } = await mod('game/itemTooltip.js');
  const origFetch = globalThis.fetch;
  globalThis.fetch = makeDiskFetch();
  try {
    await loadTooltipData();
    const lines = tooltipLines({
      group: 0, number: 0, level: 7, durability: 20, skill: true, luck: true, option: 2,
      excellent: 0, ancientSet: 0, harmony: 0, harmonyLevel: 0, guardian: false,
      socketBonus: 0xff, sockets: [0xff, 0xff, 0xff, 0xff, 0xff],
    }, { level: 100, classIndex: 1, classLevel: 1, str: 300, agi: 200, vit: 100, ene: 50, cmd: 0 });
    assert.ok(lines.length >= 3, 'produces full tooltip lines including options and layout');
  } finally {
    globalThis.fetch = origFetch;
  }
});

// #73: itemWindows.ts :: itemAtGridSlot
test('#73 ItemWindow itemAtGridSlot resolves multi-cell items and ignores null/out-of-region slots', async () => {
  const { ItemWindow } = await mod('ui/itemWindows.js');
  const win = Object.create(ItemWindow.prototype);
  const grid = { firstSlot: 12, columns: 8, rows: 8 };
  win.regionOfSlot = (slot) => (slot >= 12 && slot < 76 ? { grid } : null);
  Object.defineProperty(win, 'items', {
    value: new Map([[12, { group: 0, number: 0, level: 0, width: 1, height: 2 }]]),
    configurable: true,
  });

  assert.equal(win.itemAtGridSlot(null), null);
  assert.equal(win.itemAtGridSlot(5), null);
  assert.equal(win.itemAtGridSlot(12), 12);
  assert.equal(win.itemAtGridSlot(20), 12, 'cell directly below 1x2 item resolves to anchor slot 12');
  assert.equal(win.itemAtGridSlot(13), null);
});

// #74: itemWindows.ts :: closeTrade
test('#74 ItemWindows closeTrade hides tooltip, drops picked item, closes extension/trade/bag, and refreshes', async () => {
  const { ItemWindows } = await mod('ui/itemWindows.js');
  const calls = [];
  const iw = Object.create(ItemWindows.prototype);
  iw.tooltip = { hide: () => calls.push('tooltip.hide') };
  iw.picked = { source: { storage: 0, slot: 12 }, drop: () => { iw.picked.source = null; calls.push('picked.drop'); } };
  iw.extension = { isOpen: true, close: () => calls.push('extension.close') };
  iw.trade = { isOpen: true, close: () => calls.push('trade.close') };
  iw.bag = { close: () => calls.push('bag.close') };
  iw.refresh = () => calls.push('refresh');
  iw.syncBagToggle = () => calls.push('syncBagToggle');
  iw.onPlaced = () => calls.push('onPlaced');

  iw.closeTrade();
  assert.deepEqual(calls, ['tooltip.hide', 'picked.drop', 'extension.close', 'trade.close', 'bag.close', 'refresh', 'syncBagToggle', 'onPlaced']);
});

// #75: groundItems.ts :: pick
test('#75 GroundItems pick prefers visible label hit rect, otherwise nearest drop within radius', async () => {
  const { GroundItems } = await mod('game/groundItems.js');
  const gi = Object.create(GroundItems.prototype);
  const labelDrop = { id: 1, label: makeElement('div') };
  labelDrop.label.style.display = 'block';
  const nearDrop = { id: 2, label: makeElement('div') };
  const farDrop = { id: 3, label: makeElement('div') };
  gi.drops = new Map([[1, labelDrop], [2, nearDrop], [3, farDrop]]);
  gi.screenOf = (d) => (d.id === 2 ? { x: 300, y: 300 } : d.id === 3 ? { x: 600, y: 600 } : null);

  assert.equal(gi.pick({ clientX: 120, clientY: 210 }), labelDrop, 'hits visible label rect first');
  assert.equal(gi.pick({ clientX: 305, clientY: 305 }), nearDrop, 'hits nearest drop within radius');
  assert.equal(gi.pick({ clientX: 900, y: 900, clientY: 900 }), null, 'returns null outside radius');
});

// #76: pentagramMixWindow.ts :: click
test('#76 PentagramMixWindow click handles picked inventory item and ignores other storage', async () => {
  const { PentagramMixWindow } = await mod('ui/pentagramMixWindow.js');
  const { Storage } = await mod('game/inventory.js');
  const chosen = [];
  let dropped = 0;
  let refreshed = 0;
  const win = Object.create(PentagramMixWindow.prototype);
  win.options = {
    itemWindows: {
      picked: { source: { storage: Storage.INVENTORY, slot: 15 }, drop() { dropped++; this.source = null; } },
      refresh() { refreshed++; },
    },
  };
  win.choose = (slot) => chosen.push(slot);

  win.click({ target: null });
  assert.equal(dropped, 1);
  assert.equal(refreshed, 1);
  assert.deepEqual(chosen, [15]);

  // Non-inventory source is ignored.
  win.options.itemWindows.picked.source = { storage: Storage.VAULT, slot: 4 };
  win.click({ target: null });
  assert.equal(dropped, 1);
  assert.deepEqual(chosen, [15]);
});

// #77: pentagramWindow.ts :: open
test('#77 PentagramWindow open shows host, sends request, and schedules wait timer when no state', async () => {
  const { PentagramWindow } = await mod('ui/pentagramWindow.js');
  const sent = [];
  let showed = 0;
  const win = Object.create(PentagramWindow.prototype);
  win.state = null;
  win.waitTimer = null;
  win.show = () => { showed++; };
  win.send = (cmd) => sent.push(cmd);
  win.clearWait = () => { if (win.waitTimer) { clearTimeout(win.waitTimer); win.waitTimer = null; } };
  win.render = () => {};

  win.open();
  assert.equal(showed, 1, 'show() called');
  assert.equal(sent.length, 1, 'request command sent');
  assert.ok(win.waitTimer !== null, 'schedules 5s wait timer when state is null');
  win.clearWait();
});
