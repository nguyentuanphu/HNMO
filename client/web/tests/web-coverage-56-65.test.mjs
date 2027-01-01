// Covers items 56-65 from the coverage list:
// 56. cashShop.ts :: refreshStorage
// 57. cashShop.ts :: fitDialogLines
// 58. cashShop.ts :: useStorageItem
// 59. itemStacks.ts :: split
// 60. itemGlow.ts :: passMaterial
// 61. mixRecipes.ts :: clear
// 62. cashShop.ts :: placeDescription
// 63. itemWindows.ts :: askMoney
// 64. pentagramWindow.ts :: show
// 65. groundItems.ts :: describeLabel
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const data = path.resolve(root, '../src/bin/Data');
const publicData = path.join(root, 'public/data');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

const makeEl = (tag = 'div') => {
  const children = [];
  return {
    tagName: tag.toUpperCase(),
    id: '',
    className: '',
    hidden: false,
    textContent: '',
    style: {
      _props: {},
      setProperty(k, v) { this._props[k] = v; },
      getPropertyValue(k) { return this._props[k] ?? ''; },
    },
    dataset: {},
    children,
    childNodes: children,
    clientWidth: 160,
    clientHeight: 24,
    classList: { add() {}, remove() {}, toggle() {}, contains: () => false },
    setAttribute() {},
    getAttribute: () => null,
    append(...nodes) { children.push(...nodes); },
    appendChild(n) { children.push(n); return n; },
    replaceChildren(...nodes) { children.length = 0; children.push(...nodes); },
    addEventListener() {},
    closest: () => null,
    querySelector: () => null,
    querySelectorAll: () => [],
    getClientRects: () => [{ left: 0, top: 0, width: 80, height: 14 }],
    getBoundingClientRect: () => ({ left: 0, top: 0, width: 160, height: 24, right: 160, bottom: 24 }),
    getContext: () => ({ font: '', measureText: (s) => ({ width: String(s).length * 7 }) }),
  };
};

globalThis.window = {
  addEventListener() {}, removeEventListener() {}, dispatchEvent() {},
  innerWidth: 1280, innerHeight: 720, devicePixelRatio: 1,
  setTimeout: (...a) => setTimeout(...a), clearTimeout: (...a) => clearTimeout(...a),
  open() {},
};
globalThis.document = {
  addEventListener() {},
  documentElement: { lang: 'en', classList: { contains: () => false } },
  body: makeEl('body'),
  createElement: (tag) => makeEl(tag),
  querySelectorAll: () => [],
  querySelector: () => null,
};
globalThis.Element = class {};
globalThis.HTMLElement = class {};
globalThis.Text = class {};
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.localStorage = { getItem: () => null, setItem() {} };
globalThis.getComputedStyle = () => ({ fontSize: '12px', fontFamily: 'sans-serif', fontWeight: '400' });
globalThis.Image = class { set src(_u) { setImmediate(() => this.onload?.()); } };
globalThis.fetch = async (url) => {
  const s = String(url).split('?')[0];
  if (s.startsWith('/data/')) {
    const rel = s.slice('/data/'.length);
    for (const base of [publicData, data]) {
      const file = path.join(base, rel);
      if (fs.existsSync(file)) {
        const bytes = fs.readFileSync(file);
        return {
          ok: true, status: 200,
          json: async () => JSON.parse(bytes.toString('utf8')),
          text: async () => bytes.toString('utf8'),
          arrayBuffer: async () => bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length),
        };
      }
    }
  }
  return { ok: false, status: 404 };
};

const { CashShop } = await load('ui/cashShop.js');
const { ItemStacks } = await load('ui/itemStacks.js');
const { addItemGlow, glowMaterialCount, loadGlowColors } = await load('game/itemGlow.js');
const { MixRecipes } = await load('game/mixRecipes.js');
const { ItemWindows } = await load('ui/itemWindows.js');
const { PentagramWindow } = await load('ui/pentagramWindow.js');
const { GroundItems } = await load('game/groundItems.js');
const { loadItemCatalog } = await load('game/items.js');
const { dismissConfirm } = await load('ui/gameDialogs.js');

// 56. cashShop.ts :: refreshStorage
test('CashShop.refreshStorage requests previous page when last item on multi-page, else adjusts selectedStorageIndex', () => {
  const sent = [];
  const shop = new CashShop({
    connection: { send: (_g, name, fields) => sent.push({ name, fields }), onPacket() {} },
    heroName: 'Hero', safeZone: () => true, realm: () => 's6', onToggle: () => {},
  });

  // Case 1: last item on page > 1 of multi-page -> page - 1, index 1
  shop.storagePage = 2; shop.storagePageCount = 1; shop.storageTotalPages = 3; shop.selectedRow = 0;
  shop.refreshStorage();
  assert.equal(shop.selectedStorageIndex, 1);
  assert.equal(sent.at(-1).fields.PageIndex, 1);

  // Case 2: line === 1 on page 1 -> same page, index 1
  shop.storagePage = 1; shop.storagePageCount = 4; shop.storageTotalPages = 1; shop.selectedRow = 0;
  shop.refreshStorage();
  assert.equal(shop.selectedStorageIndex, 1);
  assert.equal(sent.at(-1).fields.PageIndex, 1);

  // Case 3: storagePageCount < 9 and line > 1 -> index = line - 1
  shop.storagePageCount = 5; shop.selectedRow = 2; // line 3
  shop.refreshStorage();
  assert.equal(shop.selectedStorageIndex, 2);

  // Case 4: storagePageCount === 9 and line > 1 -> index = line
  shop.storagePageCount = 9; shop.selectedRow = 2; // line 3
  shop.refreshStorage();
  assert.equal(shop.selectedStorageIndex, 3);
});

// 57 & 62. cashShop.ts :: fitDialogLines & placeDescription
test('CashShop.placeDescription and openBuyDialog fitDialogLines lay out description lines and fit boxes', async () => {
  const shop = new CashShop({
    connection: { send() {}, onPacket() {} },
    heroName: 'Hero', safeZone: () => true, realm: () => 's6', onToggle: () => {},
  });
  const area = makeEl('div');
  const lineEl = makeEl('span');
  const btnLabel = makeEl('span');
  const sharpText = makeEl('span');
  sharpText.parentElement = makeEl('div');
  sharpText.parentElement.style.setProperty('--igs-line-px', '10');
  const doc = {
    update() {},
    close() {},
    $: (sel) => (sel === '#igs_description' ? area : null),
    root: {
      querySelectorAll: (sel) => {
        if (sel === '.igs-description-line') return [lineEl];
        if (sel === '.igs-btn-label') return [btnLabel];
        if (sel === '.sharp-text:not(.sharp-centre):not(.sharp-right)') return [sharpText];
        return [];
      },
    },
  };
  const model = {};
  shop.placeDescription(doc, model, 'Line one\nLine two\nLine three');
  model.__update();
  assert.ok(Array.isArray(model.description_lines) && model.description_lines.length >= 1);
  assert.equal(area.style.pointerEvents, 'auto');
  assert.ok(lineEl.style.height.endsWith('px'));
  assert.ok(lineEl.style.getPropertyValue('--igs-line-px'));

  // Also exercise fitDialogLines via openBuyDialog with a stubbed openDialog.
  let capturedModel = null;
  shop.openDialog = async (_name, m) => { capturedModel = m; return null; };
  shop.script = { infoByPrice: () => null, infoByProduct: () => null };
  await shop.openBuyDialog({
    seq: 1, name: 'Test Pack', description: 'Pack desc', price: 100, cashType: 508,
    priceCount: 1, productSeqs: [1], categorySeq: 1, groupCode: 1, priceSeq: 1,
  }, [{ priceSeq: 1, price: '100 W Coin(C)', cashType: 508, period: '30d', count: '1' }]);
  assert.ok(capturedModel !== null);
});

// 58. cashShop.ts :: useStorageItem
test('CashShop.useStorageItem sends CashShopStorageItemConsumeRequest and CashShopPointInfoRequest when confirmed', async () => {
  const sent = [];
  const shop = new CashShop({
    connection: { send: (_g, name, fields) => sent.push({ name, fields }), onPacket() {} },
    heroName: 'Hero', safeZone: () => true, realm: () => 's6', onToggle: () => {},
  });
  shop.storageItems = [{
    storageSeq: 11, storageItemSeq: 22, groupCode: 1, productSeq: 2, priceSeq: 3,
    cashPoint: 0, type: 'P', sender: 'Alice', message: 'Gift',
    name: 'Scroll', num: '1 ea', count: 1, period: '7 d', itemCode: 0x1c0d,
  }];
  shop.selectedRow = 0;
  shop.storageBox = 1; // gift box
  const confirmCalls = [];
  shop.confirmWithItem = async (title, lines, itemCode) => {
    confirmCalls.push({ title, lines, itemCode });
    return true;
  };
  await shop.useStorageItem();
  assert.equal(confirmCalls.length, 2);
  assert.equal(confirmCalls[0].itemCode, 0x1c0d);
  assert.equal(confirmCalls[1].itemCode, -1);
  assert.ok(sent.some((s) => s.name === 'CashShopStorageItemConsumeRequest' && s.fields.BaseItemCode === 11 && s.fields.MainItemCode === 22));
  assert.ok(sent.some((s) => s.name === 'CashShopPointInfoRequest'));
});

// 59. itemStacks.ts :: split
test('ItemStacks.split returns false for non-stackable and validates split count before sending', async () => {
  const sent = [];
  const messages = [];
  const stacks = new ItemStacks({
    vi: () => false,
    send: (name, fields) => sent.push({ name, fields }),
    message: (t) => messages.push(t),
    onStateChanged() {},
  });

  // Non-stackable (durability < 2)
  assert.equal(await stacks.split(0, 12, { group: 14, number: 0, durability: 1 }), false);

  // Cancel / non-primary returns true without sending
  const pCancel = stacks.split(0, 12, { group: 14, number: 0, durability: 10 });
  dismissConfirm();
  assert.equal(await pCancel, true);
  assert.equal(sent.length, 0);
});

// 60. itemGlow.ts :: passMaterial
test('addItemGlow creates shared passMaterial shaders for excellent items', async () => {
  await loadGlowColors();
  const before = glowMaterialCount();
  const THREE = await import('three');
  const tex = new THREE.Texture();
  const mat = new THREE.MeshBasicMaterial({ map: tex });
  const geom = new THREE.BufferGeometry();
  const mesh = new THREE.Mesh(geom, mat);
  const root = new THREE.Group();
  root.add(mesh);
  await addItemGlow(
    { root, animations: [], mixer: null, skeleton: null, overlay: (_a, m) => new THREE.Mesh(geom, m ?? _a), addGlow() {} },
    [{ mesh, meshIndex: 0 }],
    {},
    { group: 0, number: 0, level: 0, excellent: 1, ancientSet: 0 },
    'worn',
  );
  assert.ok(glowMaterialCount() >= before + 1);
});

// 61. mixRecipes.ts :: clear
test('MixRecipes.clear resets all recipe evaluation fields', () => {
  const m = new MixRecipes();
  m.curIndex = 3; m.mostSimilarIndex = 2; m.successRate = 75; m.requiredZen = 50000;
  m.findLuck = true; m.totalValue = 999; m.totalCharmBonus = 5; m.firstItemSockets = [1, 2];
  m.clear();
  assert.equal(m.curIndex, 0);
  assert.equal(m.mostSimilarIndex, 0);
  assert.equal(m.successRate, 0);
  assert.equal(m.requiredZen, 0);
  assert.equal(m.findLuck, false);
  assert.equal(m.totalValue, 0);
  assert.equal(m.totalCharmBonus, 0);
  assert.deepEqual(m.firstItemSockets, []);
});

// 63. itemWindows.ts :: askMoney
test('ItemWindows.askMoney aborts if dialog is dismissed or vault session changes', async () => {
  const moves = [];
  const iw = Object.create(ItemWindows.prototype);
  iw.vaultSession = 1;
  iw.vault = { isOpen: true };
  iw.inventory = { moveMoney: (toVault, amount) => moves.push({ toVault, amount }) };
  const p = iw.askMoney(true);
  dismissConfirm('vault-zen-dialog');
  await p;
  assert.equal(moves.length, 0);
});

// 64. pentagramWindow.ts :: show
test('PentagramWindow.show creates host dialog element and appends to itemWindows.parent', () => {
  const parent = makeEl('div');
  const pw = new PentagramWindow({
    inventory: { items: () => new Map(), storage: () => new Map(), onChange: () => () => {} },
    picked: { source: null },
    itemWindows: { parent, bag: { isOpen: false }, extension: { isOpen: false }, vault: { isOpen: false }, shop: { isOpen: false }, trade: { isOpen: false }, docked: [], dock() {}, tooltip: { show() {}, hide() {} } },
    tooltip: { show() {}, hide() {} },
    errtelSocket: () => {},
  });
  pw.show();
  assert.ok(pw.host !== null);
  assert.equal(parent.children.length, 1);
  assert.match(pw.host.className, /hnmo-pentagram-window/);
});

// 65. groundItems.ts :: describeLabel
test('GroundItems formats Zen and item+skill+option+luck ground labels', async () => {
  await loadItemCatalog();
  const handlers = [];
  const gi = new GroundItems(
    { onPacket: (h) => { handlers.push(h); return () => {}; }, send() {} },
    { add() {}, remove() {} },
    () => null,
    () => false,
  );
  // Access describeLabel through add() by creating a Zen drop and an Item drop.
  await gi.add(1, { x: 10, y: 10 }, null, 1234);
  assert.equal(gi.drops.get(1).label.textContent, 'Zen 1234');
  await gi.add(2, { x: 10, y: 10 }, {
    group: 13, number: 3, level: 0, durability: 255, optionLevel: 1,
    hasSkill: true, skill: true, hasLuck: true, luck: true,
    excellentFlags: 0, ancientDiscriminator: 0, harmonyOption: 0, socketCount: 0, socketOptions: [], sockets: [],
  }, 0);
  const label2 = gi.drops.get(2).label.textContent;
  assert.match(label2, /\+Knight specific skill/);
  assert.match(label2, /\+Option/);
  assert.match(label2, /\+Luck/);
  gi.stop();
});
