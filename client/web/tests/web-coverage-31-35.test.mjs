// Web coverage items 31-35: mixRecipes.isMixSource, itemWindows.layout, TradeWindow.updateModel, itemWindows.openTrade, pentagramMixWindow.open.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

function makeEl(tag = 'div') {
  return {
    tagName: tag.toUpperCase(),
    style: { setProperty() {} },
    dataset: {},
    classList: { add() {}, remove() {}, toggle() {}, contains: () => false },
    setAttribute() {},
    getAttribute: () => null,
    addEventListener() {},
    removeEventListener() {},
    append() {},
    replaceChildren() {},
    remove() {},
    querySelector: () => null,
    querySelectorAll: () => [],
    getBoundingClientRect: () => ({ left: 0, top: 0, width: 100, height: 20, right: 100, bottom: 20 }),
    getClientRects: () => [],
    children: [],
    childNodes: [],
    nodeType: 1,
    attributes: [],
    shadowRoot: { append() {}, replaceChildren() {}, querySelector: () => null, querySelectorAll: () => [] },
    attachShadow() { return this.shadowRoot; },
    getContext: () => ({ measureText: (t) => ({ width: String(t).length * 7 }) }),
  };
}

globalThis.window = { addEventListener() {}, removeEventListener() {}, innerWidth: 1280, innerHeight: 720, setTimeout: (...a) => setTimeout(...a), clearTimeout: (...a) => clearTimeout(...a), getComputedStyle: () => ({ fontFamily: 'sans-serif', fontSize: '12px', getPropertyValue: () => '' }) };
globalThis.getComputedStyle = globalThis.window.getComputedStyle;
globalThis.DOMParser = class { parseFromString() { const b = makeEl('body'); const d = makeEl('rml'); d.append(makeEl('head'), b); return { documentElement: d, body: b, querySelector: (s) => (s === 'body' ? b : null), querySelectorAll: () => [] }; } };
globalThis.document = { addEventListener() {}, documentElement: { lang: 'en', classList: { contains: () => false } }, head: makeEl('head'), body: makeEl('body'), fonts: { ready: Promise.resolve() }, createElement: (t) => makeEl(t), importNode: (n) => n, querySelector: () => null, querySelectorAll: () => [] };
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.localStorage = { getItem: () => null, setItem() {} };
globalThis.Element = class {};
globalThis.HTMLElement = class {};
globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
globalThis.requestAnimationFrame = (fn) => setImmediate(fn);
globalThis.fetch = async (url) => {
  const s = String(url);
  const file = path.join(root, 'public', s.replace(/^\//, ''));
  if (fs.existsSync(file)) {
    const text = fs.readFileSync(file, 'utf8');
    return { ok: true, status: 200, text: async () => text, json: async () => JSON.parse(text) };
  }
  if (s.endsWith('.rml')) return { ok: true, status: 200, text: async () => '<rml><head></head><body><div id="panel"></div></body></rml>' };
  if (s.endsWith('.rcss')) return { ok: true, status: 200, text: async () => '' };
  return { ok: false, status: 404, text: async () => '', json: async () => ({}) };
};

const { MixRecipes } = await load('game/mixRecipes.js');
const { ShopWindow, TradeWindow, ItemWindows } = await load('ui/itemWindows.js');
const { PentagramMixWindow } = await load('ui/pentagramMixWindow.js');

const baseItem = (group, number, extra = {}) => ({
  group,
  number,
  level: 0,
  durability: 1,
  width: 1,
  height: 1,
  optionLevel: 0,
  optionType: 0,
  excellentFlags: 0,
  ancientDiscriminator: 0,
  ancientSet: 0,
  harmonyOption: 0,
  harmonyLevel: 0,
  socketBonus: 255,
  sockets: [],
  hasSkill: false,
  hasLuck: false,
  ...extra,
});

test('31. mixRecipes.isMixSource checks recipe sources, charm bonus rules, and chaos charm limit', () => {
  const recipes = new MixRecipes();
  recipes.recipes = [
    {
      index: 0,
      id: 1,
      name: 'Bless Mix',
      charmOption: 'B',
      mixOption: 'A',
      sources: [{ typeMin: 14 * 512 + 13, typeMax: 14 * 512 + 13, levelMin: 0, levelMax: 15, optionMin: 0, optionMax: 255, durabilityMin: 0, durabilityMax: 255, countMin: 1, countMax: 1, specialItem: 0 }],
    },
  ];

  const bless = baseItem(14, 13);
  const apple = baseItem(14, 0);
  const chaosCharm = baseItem(14, 96);

  assert.equal(recipes.isMixSource(bless, 1, []), true);
  assert.equal(recipes.isMixSource(apple, 1, []), false);

  // Chaos charm (14:96) allowed when none on grid, rejected when 1 already on grid.
  assert.equal(recipes.isMixSource(chaosCharm, 1, []), true);
  assert.equal(recipes.isMixSource(chaosCharm, 1, [{ isChaosCharm: true, isCharm: false, count: 1 }]), false);

  // When a regular charm is on the grid (totalCharmBonus > 0), charmOption 'B' recipe is skipped.
  assert.equal(recipes.isMixSource(bless, 1, [{ isCharm: true, isChaosCharm: false, count: 1 }]), false);
});

test('32. itemWindows.layout stores #item_grid offsetLeft and offsetTop into gridOrigin', () => {
  const shop = new ShopWindow({
    inventory: { items: () => [], repair() {} },
    picked: { source: null, drop() {} },
    onClose: () => {},
    onRepairMode: () => {},
    onSell: () => {},
  });
  shop.doc = { $: (sel) => (sel === '#item_grid' ? { offsetLeft: 24, offsetTop: 68 } : null) };
  shop.layout();
  assert.deepEqual(shop.gridOrigin, { x: 24, y: 68 });
});

test('33. TradeWindow.updateModel populates partner cells, level bucket, gold, and confirm flags', () => {
  const trade = new TradeWindow({
    inventory: { items: () => [] },
    picked: { source: null, drop() {} },
    onClose: () => {},
    onZen: () => {},
    onConfirm: () => {},
  });
  trade.view = {
    partner: new Map([[0, baseItem(14, 13)]]),
    partnerName: 'Alice',
    partnerLevel: 400,
    partnerGold: 50000,
    partnerConfirmed: true,
    myName: 'Hero',
    myGold: 1000,
    myConfirmed: false,
    waitUntil: 0,
    warnings: new Set(),
  };

  trade.updateModel();
  assert.equal(trade.model.your_id_text, 'Alice');
  assert.equal(trade.model.your_level_text, 'Lv.400');
  assert.equal(trade.model.your_confirm_checked, true);
  assert.equal(trade.model.my_id_text, 'Hero');
  assert.equal(trade.model.my_confirm_checked, false);
  assert.equal(trade.model.partner_cells[0].tint, 'tint-normal');
});

test('34. ItemWindows.openTrade closes vault/shop, opens bag and trade, and aborts on closeGeneration mismatch', async () => {
  const calls = [];
  const iw = Object.create(ItemWindows.prototype);
  iw.tooltip = { hide() { calls.push('tooltip.hide'); } };
  iw.picked = { source: null, drop() {} };
  iw.vault = { isOpen: true, close() { calls.push('vault.close'); } };
  iw.shop = { isOpen: false, close() {} };
  iw.inventory = { closeVault() { calls.push('inv.closeVault'); }, closeShop() {} };
  iw.vaultEnded = () => calls.push('vaultEnded');
  iw.onVaultShown = (v) => calls.push(`onVaultShown:${v}`);
  iw._closeGeneration = 1;
  iw.onWillOpen = (k) => calls.push(`willOpen:${k}`);
  iw.parent = makeEl('div');
  iw.bag = { async open() { calls.push('bag.open'); }, close() { calls.push('bag.close'); } };
  iw.trade = { async open() { calls.push('trade.open'); }, close() { calls.push('trade.close'); } };
  iw.placeAll = () => calls.push('placeAll');
  iw.syncBagToggle = () => calls.push('syncBagToggle');

  await iw.openTrade();
  assert.deepEqual(calls, ['tooltip.hide', 'vault.close', 'inv.closeVault', 'vaultEnded', 'onVaultShown:false', 'willOpen:secondary', 'bag.open', 'trade.open', 'placeAll', 'syncBagToggle']);

  // Generation mismatch mid-open closes trade and bag without placeAll.
  calls.length = 0;
  iw.vault.isOpen = false;
  iw.trade.open = async () => { iw._closeGeneration++; calls.push('trade.open'); };
  await iw.openTrade();
  assert.deepEqual(calls, ['tooltip.hide', 'willOpen:secondary', 'bag.open', 'trade.open', 'trade.close', 'bag.close']);
});

test('35. PentagramMixWindow.open opens bag & window, sets work on askWork, and closesAll when cancelled', async () => {
  const calls = [];
  const pmw = new PentagramMixWindow({
    itemWindows: {
      parent: makeEl('div'),
      picked: { source: null, drop() {} },
      closeGeneration: 1,
      willOpenSecondary: () => calls.push('willOpenSecondary'),
      placeAll: () => calls.push('placeAll'),
      closeAll: () => calls.push('closeAll'),
      dock: () => () => {},
      bag: { interceptRightClick: () => () => {}, async open() { calls.push('bag.open'); }, close() { calls.push('bag.close'); } },
    },
    inventory: { onChange: () => () => {} },
    state: () => null,
    look: () => {},
    confirm: () => {},
  });
  pmw.window = { isOpen: true, open: async () => { calls.push('win.open'); }, close() { calls.push('win.close'); }, refresh() {} };
  pmw.refresh = () => calls.push('refresh');
  pmw.askWork = async () => 'combine';

  await pmw.open();
  assert.equal(pmw.work, 'combine');
  assert.ok(calls.includes('bag.open'));
  assert.ok(calls.includes('win.open'));
  assert.ok(calls.includes('placeAll'));

  calls.length = 0;
  pmw.askWork = async () => null;
  await pmw.open();
  assert.ok(calls.includes('closeAll'));
});
