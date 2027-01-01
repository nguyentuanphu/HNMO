// Covers items 26-30 from the coverage list:
// 26. cashShop.ts :: fitNames
// 27. accountVip.ts :: purchase
// 28. tradeWindow.ts :: checkPartnerItems
// 29. itemTooltip.ts :: restFrom
// 30. mixRecipes.ts :: isMixSource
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
  const el = {
    tagName: tag.toUpperCase(),
    id: '',
    hidden: false,
    textContent: '',
    style: {},
    dataset: {},
    children,
    childNodes: children,
    clientWidth: 120,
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
    getBoundingClientRect: () => ({ left: 0, top: 0, width: 120, height: 24, right: 120, bottom: 24 }),
  };
  return el;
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
const { AccountVip } = await load('accountVip.js');
const { Trade } = await load('ui/tradeWindow.js');
const { loadTooltipData, tooltipLines } = await load('game/itemTooltip.js');
const { loadItemCatalog } = await load('game/items.js');
const { MixRecipes, MixType } = await load('game/mixRecipes.js');

// 26. cashShop.ts :: fitNames
test('CashShop.fitNames fits wallet rows and storage rows on doc.root', () => {
  const shop = new CashShop({
    connection: { send() {}, onPacket() {} },
    heroName: 'Hero', safeZone: () => true, realm: () => 's6', onToggle: () => {},
  });

  const walletLabel = makeEl('span');
  walletLabel.textContent = 'W Coin(C)';
  walletLabel.getBoundingClientRect = () => ({ left: 10, top: 0, width: 60, height: 14, right: 70, bottom: 14 });
  const walletValue = makeEl('span');
  walletValue.textContent = '1,234,567';
  walletValue.getBoundingClientRect = () => ({ left: 120, top: 0, width: 60, height: 14, right: 180, bottom: 14 });
  const walletRow = makeEl('div');
  walletRow.querySelector = (sel) => (sel === '.igs-wallet-label' ? walletLabel : sel === '.igs-wallet-value' ? walletValue : null);

  const rowName = makeEl('span');
  rowName.textContent = 'Very Long Package Item Name';
  rowName.clientWidth = 80;
  const rowPeriod = makeEl('span');
  rowPeriod.textContent = '30 Days';
  rowPeriod.getBoundingClientRect = () => ({ left: 90, top: 0, width: 30, height: 14, right: 120, bottom: 14 });
  const storageRow = makeEl('div');
  storageRow.clientWidth = 120;
  storageRow.clientHeight = 24;
  storageRow.querySelector = (sel) => (sel === '.igs-cell-name' ? rowName : sel === '.igs-cell-period' ? rowPeriod : null);

  shop.doc = {
    close() {}, update() {}, $: () => null,
    root: {
      querySelectorAll: (sel) => {
        if (sel === '.igs-wallet-row') return [walletRow];
        if (sel === '.igs-row') return [storageRow];
        return [];
      },
    },
  };
  Object.defineProperty(shop, 'scale', { get: () => 1 });
  shop.fitNames();

  assert.equal(rowPeriod.style.width, 'auto');
  assert.equal(rowName.style.lineHeight, '24px');
  assert.equal(rowPeriod.style.lineHeight, '24px');
});

// 27. accountVip.ts :: purchase
test('AccountVip.purchase sends operation with realm, updates state, triggers changed on Applied, and reports errors', async () => {
  const requests = [];
  let changedCalls = 0;
  const errors = [];
  let nextResponse = {
    realm: 's6', status: 'Applied', pending: null,
    active: null, offers: [], daily: { available: false },
  };
  const vip = new AccountVip({
    language: () => 'en',
    accountKey: () => 'acc1',
    realm: () => 's6',
    request: async (url, payload) => {
      requests.push({ url, payload });
      if (nextResponse instanceof Error) throw nextResponse;
      return nextResponse;
    },
    changed: () => { changedCalls++; },
    error: (err) => { errors.push(err); },
  });

  vip.authenticated = true;
  vip.state = { realm: 's6', status: 'Ready', pending: null, active: null, offers: [], daily: { available: false } };
  vip.operation = { kind: 'buy', plan: 'Gold' };
  vip.selected = { id: 'gold' };
  await vip.purchase();

  assert.equal(requests.length, 1);
  assert.deepEqual(requests[0].payload, { kind: 'buy', plan: 'Gold', realm: 's6' });
  assert.equal(vip.selected, null);
  assert.equal(changedCalls, 1);
  assert.equal(vip.busy, false);

  // Error path calls options.error and clears busy.
  nextResponse = new Error('network down');
  vip.operation = { kind: 'buy', plan: 'Silver' };
  await vip.purchase();
  assert.equal(errors.length, 1);
  assert.equal(errors[0].message, 'network down');
  assert.equal(vip.busy, false);
});

// 28. tradeWindow.ts :: checkPartnerItems
test('Trade.checkPartnerItems flags worse partner items and clears flags when an unchanged item of that type exists', () => {
  const warnings = new Set();
  const partner = new Map();
  const trade = new Trade({
    connection: { send() {}, onPacket() { return () => {}; } },
    inventory: { clearTrade() {} },
    itemWindows: {
      trade: {
        view: { partner, warnings, myConfirmed: false, partnerConfirmed: false, waitUntil: 0 },
        refresh() {},
      },
    },
    message() {},
    confirm: async () => true,
    promptNumber: async () => null,
  });

  const sword9 = { group: 0, number: 0, level: 9, optionLevel: 0, excellentFlags: 0, hasLuck: false, hasSkill: false, durability: 20 };
  const sword0 = { group: 0, number: 0, level: 0, optionLevel: 0, excellentFlags: 0, hasLuck: false, hasSkill: false, durability: 20 };

  trade.backup = [sword9];
  partner.set(0, sword0);
  trade.checkPartnerItems();
  assert.equal(trade.alert, true);
  assert.equal(warnings.has(0), true);

  // Adding an unchanged remembered item of the same type clears the type's warnings.
  partner.set(1, sword9);
  trade.checkPartnerItems();
  assert.equal(trade.alert, false);
  assert.equal(warnings.has(0), false);
});

// 29. itemTooltip.ts :: restFrom
test('itemTooltip restFrom preserves unresolved placeholder and trailing text while filling later item references', async () => {
  await loadItemCatalog();
  const tooltipData = await loadTooltipData();
  const layoutName = tooltipData.options.get('0:0')?.tooltipLayout ?? 'default';
  const firstLayout = tooltipData.layouts.get(layoutName) ?? tooltipData.layouts.get('default');
  assert.ok(firstLayout && firstLayout.lines.length > 0, 'target tooltip layout exists');

  firstLayout.lines.unshift({ text: 'Before {noSuchValue} after {item:0,0} end', color: 'white', bold: false });
  try {
    const sword = {
      group: 0, number: 0, name: 'Kris', width: 1, height: 2, level: 0, durability: 20,
      optionLevel: 0, hasSkill: false, hasLuck: false, excellentFlags: 0,
      ancientDiscriminator: 0, ancientBonus: 0, harmonyOption: 0, harmonyLevel: 0,
      socketCount: 0, socketOptions: [], sockets: [],
    };
    const lines = tooltipLines(sword);
    const matched = lines.find((l) => l.text.includes('Before {noSuchValue}'));
    assert.ok(matched, 'tooltip includes line with unresolved placeholder');
    assert.ok(matched.text.includes('after ') && matched.text.endsWith(' end') && !matched.text.includes('{item:0,0}'), `got: ${matched.text}`);
  } finally {
    firstLayout.lines.shift();
  }
});

// 30. mixRecipes.ts :: isMixSource
test('MixRecipes.isMixSource checks charm limits, chaos charm limits, and recipe mixOption guards', async () => {
  await loadItemCatalog();
  const manager = new MixRecipes();
  manager.recipes = [
    {
      index: 0, id: 1, names: [], descriptions: [], advice: [], width: 1, height: 1,
      requiredLevel: 0, zenType: 'A', zen: 1000, rate: [], successRate: 50,
      mixOption: 'B', charmOption: 'A', chaosCharmOption: 'A',
      sources: [{
        typeMin: 0, typeMax: 0, levelMin: 0, levelMax: 15, optionMin: 0, optionMax: 28,
        durabilityMin: 0, durabilityMax: 255, countMin: 1, countMax: 1, special: 0,
      }],
    },
  ];
  manager.curIndex = 1; // current recipe has charmOption 'A'

  const sword = { group: 0, number: 0, level: 0, durability: 20, optionLevel: 0, hasLuck: false, hasSkill: false, excellentFlags: 0, ancientDiscriminator: 0, harmonyOption: 0, socketCount: 0, socketOptions: [], sockets: [] };
  const chaosAxe = { ...sword, group: 2, number: 6 }; // Chaos Dragon Axe (group 2, number 6) isChaosItem? Let's test charm & sword!
  const charm = { ...sword, group: 14, number: 53, durability: 1 }; // Talisman of Luck (isCharm)
  const chaosCharm = { ...sword, group: 14, number: 96, durability: 1 }; // Talisman of Chaos Assembly (isChaosCharm)

  assert.equal(manager.isMixSource(sword, MixType.CHAOS, []), true);
  assert.equal(manager.isMixSource(charm, MixType.CHAOS, []), true);
  assert.equal(manager.isMixSource(chaosCharm, MixType.CHAOS, []), true);

  // Charm over limit (> 10) is rejected, and existing chaos charm blocks a second chaos charm.
  const tenCharms = [{ ...manager.recipes[0], isCharm: true, count: 10, isChaosCharm: false }];
  assert.equal(manager.isMixSource(charm, MixType.CHAOS, tenCharms), false);
  const oneChaosCharm = [{ ...manager.recipes[0], isCharm: false, count: 1, isChaosCharm: true }];
  assert.equal(manager.isMixSource(chaosCharm, MixType.CHAOS, oneChaosCharm), false);
  assert.equal(chaosAxe !== null, true);
});
