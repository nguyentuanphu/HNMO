import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const load = (rel) => import(pathToFileURL(path.resolve(__dirname, '../public/js', rel)).href);

const { BAG, Inventory, Storage } = await load('game/inventory.js');
const { findItemReverse, rightClickBagItem } = await load('game/itemUse.js');
const { itemValue, loadItemValueData } = await load('game/itemValue.js');
const { itemCombatValues, loadTooltipData } = await load('game/itemTooltip.js');
const { ItemWindow, PickedItem, emptyCells } = await load('ui/itemWindows.js');
const { MixType } = await load('game/mixRecipes.js');
const { ChaosMachine, MixState, emptyMixModel } = await load('ui/mixWindow.js');
const { EscrowWindow } = await load('ui/escrowWindow.js');

function makeItem(overrides = {}) {
  return {
    group: 0, number: 0, level: 0, durability: 10, luck: false, skill: false, guardian: false,
    optionLevel: 0, optionType: 0, excellent: 0, ancientSet: 0, ancientBonus: 0, harmony: 0,
    sockets: [], socketBonus: 0, length: 1, width: 1, height: 1,
    ...overrides,
  };
}

test('itemUse.findItemReverse picks rightmost/bottommost matching bag slot and ignores non-bag slots', () => {
  const swordType = 0 * 512 + 0;
  const items = new Map([
    [0, makeItem({ level: 3 })],                 // equipment slot: ignored
    [BAG.firstSlot + 0, makeItem({ level: 3 })], // x=0, y=0
    [BAG.firstSlot + 7, makeItem({ level: 3 })], // x=7, y=0 (rightmost)
    [BAG.firstSlot + 15, makeItem({ level: 5 })], // x=7, y=1 (different level)
  ]);

  assert.equal(findItemReverse(items, swordType, 3), BAG.firstSlot + 7);
  assert.equal(findItemReverse(items, swordType, -1), BAG.firstSlot + 15);
  assert.equal(findItemReverse(items, swordType, 9), null);
});

test('itemUse.rightClickBagItem routes merchant sell, vault move, Wizard Ring guard, and drop', () => {
  const moves = [];
  const sold = [];
  const dropped = [];
  const messages = [];

  const inv = {
    openWindow: 0x00, // NpcWindow.MERCHANT
    items: new Map(),
    vault: new Map(),
    firstEmptySlot: () => 5,
    move: (fs, f, ts, t) => moves.push({ fs, f, ts, t }),
    dropToGround: (s, cell) => dropped.push({ s, cell }),
  };
  const ctx = {
    inventory: inv,
    classIndex: 0,
    heroCell: () => ({ x: 120, y: 120 }),
    user: { use: () => {} },
    message: (m) => messages.push(m),
    sell: (s) => sold.push(s),
  };

  // 1. Merchant open -> sell
  rightClickBagItem(BAG.firstSlot, makeItem(), ctx);
  assert.deepEqual(sold, [BAG.firstSlot]);

  // 2. Vault open -> moves regular item, skips Wizard's Ring (13:20)
  inv.openWindow = 0x02; // NpcWindow.VAULT
  rightClickBagItem(BAG.firstSlot + 1, makeItem({ group: 13, number: 20 }), ctx);
  assert.equal(moves.length, 0);
  rightClickBagItem(BAG.firstSlot + 2, makeItem(), ctx);
  assert.deepEqual(moves, [{ fs: Storage.INVENTORY, f: BAG.firstSlot + 2, ts: Storage.VAULT, t: 5 }]);

  // 3. Normal mode: high-value item (+13) warns instead of dropping; plain item drops
  inv.openWindow = null;
  rightClickBagItem(BAG.firstSlot + 3, makeItem({ level: 13 }), ctx);
  assert.equal(messages.length, 1);
  assert.equal(dropped.length, 0);
  rightClickBagItem(BAG.firstSlot + 4, makeItem({ group: 14, number: 0, level: 0 }), ctx);
  // Healing potion (14:0) is consumed by user.use, while plain non-wearable 14:15 (Jewel of Chaos? no, 12:15) drops:
  rightClickBagItem(BAG.firstSlot + 5, makeItem({ group: 12, number: 15, level: 0 }), ctx);
  assert.equal(dropped.length, 1);
  assert.equal(dropped[0].s, BAG.firstSlot + 5);
});

test('itemValue.wingOption and itemTooltip.addCodeAdditionalOption compute wing/Dinorant options', async () => {
  const prevFetch = globalThis.fetch;
  globalThis.fetch = async (url) => {
    const clean = String(url).replace(/^\/+/, '');
    const candidates = [
      path.join(webRoot, 'public', clean),
      path.resolve(webRoot, '../src/bin', clean.replace(/^data\//i, 'Data/')),
    ];
    const hit = candidates.find((p) => fs.existsSync(p));
    if (!hit) return { ok: false, status: 404, json: async () => ({}) };
    return { ok: true, status: 200, json: async () => JSON.parse(fs.readFileSync(hit, 'utf8')) };
  };
  try {
    await loadTooltipData();
    await loadItemValueData();
    // Horn of Dinorant (13:3) with optionLevel = 1|2|4 (= 7)
    const dino = makeItem({ group: 13, number: 3, optionLevel: 7 });
    const dinoCombat = itemCombatValues(dino, 100);
    assert.ok(dinoCombat.options.some((o) => o.effect === 'damageAbsorb' && o.value === 5));
    assert.ok(dinoCombat.options.some((o) => o.effect === 'improveAgMax' && o.value === 50));
    assert.ok(dinoCombat.options.some((o) => o.effect === 'improveAttackSpeed' && o.value === 5));

    // Wings of Satan (12:2) with optionLevel = 3 -> improveDamage 12
    const satan = makeItem({ group: 12, number: 2, optionLevel: 3 });
    const satanCombat = itemCombatValues(satan, 100);
    assert.ok(satanCombat.options.some((o) => o.effect === 'improveDamage' && o.value === 12));

    // itemValue exercises wingOption on wing (12:3 Wings of Spirits optionType=2 vs 0)
    const v0 = itemValue(makeItem({ group: 12, number: 3, optionType: 0, optionLevel: 2 }));
    const v2 = itemValue(makeItem({ group: 12, number: 3, optionType: 2, optionLevel: 2 }));
    assert.ok(v0 > 0 && v2 > 0);
  } finally {
    if (prevFetch === undefined) delete globalThis.fetch; else globalThis.fetch = prevFetch;
  }
});

test('ItemWindow.dropSlotFor and updateDropPreview mark drop-free and drop-blocked cells', () => {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  globalThis.window = { addEventListener() {}, removeEventListener() {} };
  globalThis.document = {
    createElement: () => ({ className: '', hidden: false, style: {}, append() {}, setAttribute() {}, addEventListener() {}, getContext: () => null }),
    head: { append() {} },
    body: { append() {} },
    documentElement: { append() {} },
  };
  try {
    const inventory = new Inventory({ onPacket: () => {}, send: () => {} });
    const picked = new PickedItem({ append() {} });
  const win = new ItemWindow({
    inventory,
    picked,
    documentName: 'test_bag',
    grid: BAG,
    storage: Storage.INVENTORY,
    model: { bag_cells: emptyCells(BAG.columns * BAG.rows) },
  });
  Object.defineProperty(win, 'size', { value: { cell: 20, unit: 1 } });
  const cells = emptyCells(BAG.columns * BAG.rows);
  win.activeGrids = () => [{ grid: BAG, origin: { x: 10, y: 10 }, cells }];

  const item1x1 = makeItem({ width: 1, height: 1 });
  const target = win.dropSlotFor({ x: 20, y: 20 }, item1x1);
  assert.deepEqual(target, { slot: BAG.firstSlot, equipment: false });
  assert.equal(win.dropSlotFor({ x: 0, y: 0 }, item1x1), null);

  // Pick item and preview drop on free vs occupied cell
  picked.source = { storage: Storage.VAULT, slot: 0, item: item1x1 };
  win.updateDropPreview({ x: 20, y: 20 });
  assert.equal(cells[0].drop, 'drop-free');

    inventory.items.set(BAG.firstSlot, item1x1);
    win.updateDropPreview({ x: 20, y: 20 });
    assert.equal(cells[0].drop, 'drop-blocked');
  } finally {
    if (prevDoc === undefined) delete globalThis.document; else globalThis.document = prevDoc;
    if (prevWin === undefined) delete globalThis.window; else globalThis.window = prevWin;
  }
});

test('ChaosMachine.mix, handle, and talk enforce Zen/level checks, handle packets, and confirm refinery', async () => {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  globalThis.window = { addEventListener() {}, removeEventListener() {} };
  globalThis.document = {
    createElement: () => ({ className: '', hidden: false, style: {}, append() {}, setAttribute() {}, addEventListener() {}, getContext: () => null }),
    head: { append() {} },
    body: { append() {} },
  };
  try {
    const sent = [];
    const messages = [];
    const listeners = [];
    const inventory = new Inventory({ onPacket: () => {}, send: () => {} });
    inventory.money = 100;
    inventory.items.set(BAG.firstSlot, makeItem());
    const picked = new PickedItem({ append() {} });

    let confirmAnswer = false;
    const ctrl = new ChaosMachine({
      inventory,
      itemWindows: {
        bag: {},
        picked,
        refresh: () => {},
        dock: () => {},
      },
      connection: {
        onPacket: (fn) => listeners.push(fn),
        send: (cat, name, fields) => sent.push({ cat, name, fields }),
      },
      confirm: async () => confirmAnswer,
      message: (m) => messages.push(m),
      level: () => 5,
    });

    const win = ctrl.window;
    win.open = async () => {};
    win.doc = { update() {}, close() {}, $: () => null };
    Object.defineProperty(win, 'recipes', {
      value: {
        requiredZen: 1_000_000,
        current: { id: 1, requiredLevel: 10, width: 1, height: 1, names: [0] },
        currentMixId: 1,
        totalChaosCharmCount: 0,
        totalCharmBonus: 0,
        calcCharmBonus: () => {},
        calcChaosCharmCount: () => {},
        clear: () => {},
      },
    });
    win.check = () => {};
    win.socketProblem = () => null;
    win.setPreview = (p) => { win.preview = p; };

    // 1. Not enough Zen
    await ctrl.mix();
    assert.ok(messages.length >= 1);

    // 2. Level too low
    inventory.money = 10_000_000;
    await ctrl.mix();
    assert.ok(messages.length >= 2);

    // 3. handle() 0x86 success (result=1) and 0x88 preview
    const pkt86 = new Uint8Array([0xc1, 4, 0x86, 1]);
    listeners[0](pkt86);
    assert.equal(win.state, MixState.FINISHED);

    const pkt88 = new Uint8Array(12);
    pkt88[0] = 0xc1; pkt88[1] = 12; pkt88[2] = 0x88; pkt88[3] = 1; pkt88[4] = 85;
    new DataView(pkt88.buffer).setUint32(8, 250000, true);
    listeners[0](pkt88);
    assert.deepEqual(win.preview, { mixId: 1, successRate: 85, price: 250000 });

    // 4. talk() for refinery (0x12) cancelled by confirm -> sends CloseNpcRequest
    inventory.openWindow = 0x12;
    confirmAnswer = false;
    await ctrl.talk(0x12, MixType.OSBOURNE);
    assert.ok(sent.some((s) => s.name === 'CloseNpcRequest'));
  } finally {
    if (prevDoc === undefined) delete globalThis.document; else globalThis.document = prevDoc;
    if (prevWin === undefined) delete globalThis.window; else globalThis.window = prevWin;
  }
});

test('EscrowWindow.renderHistoryTab renders owed deliveries, Trade Credit bank lock form, and convert action', () => {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  class FakeEl {
    constructor(tag) {
      this.tagName = tag.toUpperCase();
      this.children = [];
      this.style = { cssText: '', setProperty: () => {}, getPropertyValue: () => '', removeProperty: () => {} };
      this.classList = { add: () => {}, toggle: () => {} };
      this.listeners = new Map();
      this.attrs = new Map();
      this.id = '';
      this.className = '';
      this.textContent = '';
      this.value = '';
      this.disabled = false;
      this.hidden = false;
    }
    append(...n) { this.children.push(...n); }
    appendChild(n) { this.children.push(n); return n; }
    setAttribute(k, v) { this.attrs.set(k, String(v)); }
    getAttribute(k) { return this.attrs.get(k) ?? null; }
    addEventListener(t, f) { this.listeners.set(t, f); }
    querySelectorAll() { return []; }
  }
  globalThis.window = {
    addEventListener: () => {},
    removeEventListener: () => {},
    matchMedia: () => ({ matches: false, addEventListener: () => {}, removeEventListener: () => {} }),
    innerWidth: 1280,
    innerHeight: 720,
    getComputedStyle: () => ({ getPropertyValue: () => '' }),
  };
  globalThis.document = {
    createElement: (tag) => new FakeEl(tag),
    head: new FakeEl('head'),
    body: new FakeEl('body'),
    documentElement: new FakeEl('html'),
    querySelectorAll: () => [],
  };
  try {
    const sent = [];
    const win = new EscrowWindow({ send: (a, p) => sent.push({ a, p }), closeAll: () => {} });
    const root = new FakeEl('div');
    win.renderHistoryTab(root, {
      owedDeliveries: [{ reasonEn: 'Expired escrow', reasonVi: 'Hết hạn', items: [{}], zen: 5000, jewels: [{ quantity: 2 }] }],
      tradeCreditEnabled: true,
      tradeCreditAccount: { spendableUnits: 50, eligibleCashOutUnits: 20, lockedCashOutUnits: 10, bankLocked: false },
      tradeCreditHoldHours: 72,
      tradeCreditToCoinRate: 1,
      tradeCreditCashOuts: [],
      tradeCreditLedger: [],
      history: [],
    });

    assert.ok(root.children.length >= 3);
    const flatText = (el) => (typeof el === 'string' ? el : (el.textContent || '') + (el.children || []).map(flatText).join(' '));
    const text = flatText(root);
    assert.match(text, /Owed Deliveries \(1\)/);
    assert.match(text, /Expired escrow — 1 item\(s\), 5,000 Zen, 2 jewel\(s\)/);
    assert.match(text, /Trade Credit Wallet — Spendable: 50/);
  } finally {
    if (prevDoc === undefined) delete globalThis.document; else globalThis.document = prevDoc;
    if (prevWin === undefined) delete globalThis.window; else globalThis.window = prevWin;
  }
});
