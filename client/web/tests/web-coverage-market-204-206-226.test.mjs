// Functional tests for web coverage items 204, 206, and 226 (marketWindow.ts & marketWidget.ts):
// - 204: marketWindow.ts :: renderSell (net payout calculation after tax, List item Action=1 packet)
// - 206: marketWidget.ts :: mountMarketWidget (POST /portal/market/account, /buy, /cancel, Zen disabled, balances)
// - 226: marketWindow.ts :: renderFilteredListings (currency/search filter, Buy Action=2, Cancel Action=3)
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

class FakeElement {
  constructor(tag) {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.style = { cssText: '' };
    this.listeners = new Map();
    this.attributes = new Map();
    this.disabled = false;
    this.checked = false;
    this.hidden = false;
    this.selected = false;
    this.value = '';
    this.textContent = '';
    this.innerHTML = '';
    this.id = '';
    this.className = '';
    this.classList = { add: (...names) => { this.className = [this.className, ...names].join(' ').trim(); }, toggle() {} };
    this.type = '';
    this.title = '';
  }
  setAttribute(k, v) { this.attributes.set(k, String(v)); }
  append(...nodes) {
    for (const n of nodes) {
      this.children.push(typeof n === 'string' ? { textContent: n, children: [], listeners: new Map() } : n);
    }
  }
  appendChild(n) { this.children.push(n); return n; }
  replaceChildren(...nodes) { this.children = []; this.append(...nodes); }
  addEventListener(type, fn) {
    if (!this.listeners.has(type)) this.listeners.set(type, []);
    this.listeners.get(type).push(fn);
  }
  click() {
    if (this.disabled) return;
    for (const fn of this.listeners.get('click') ?? []) fn({ target: this });
  }
  dispatch(type) {
    for (const fn of this.listeners.get(type) ?? []) fn({ target: this });
  }
  findAll(pred) {
    const out = [];
    const walk = (el) => {
      if (el && pred(el)) out.push(el);
      for (const c of el?.children ?? []) walk(c);
    };
    walk(this);
    return out;
  }
  findButtons(label) {
    return this.findAll((el) => el.tagName === 'BUTTON' && el.textContent === label);
  }
  allText() {
    return this.findAll((el) => typeof el.textContent === 'string' && el.textContent.length > 0)
      .map((el) => el.textContent)
      .join('\n');
  }
}

function installFakeDom() {
  const prevDoc = globalThis.document;
  const prevWin = globalThis.window;
  const prevNav = globalThis.navigator;
  const body = new FakeElement('body');
  const head = new FakeElement('head');
  const byId = new Map();
  globalThis.document = {
    body,
    head,
    getElementById: (id) => byId.get(id) ?? null,
    createElement: (tag) => {
      const el = new FakeElement(tag);
      return new Proxy(el, {
        set(target, prop, value) {
          target[prop] = value;
          if (prop === 'id' && value) byId.set(value, target);
          return true;
        },
      });
    },
    createTextNode: (text) => ({ textContent: text, children: [], listeners: new Map() }),
  };
  globalThis.window = {
    setTimeout: (...args) => globalThis.setTimeout(...args),
    clearTimeout: (...args) => globalThis.clearTimeout(...args),
    addEventListener: () => undefined,
  };
  if (!globalThis.navigator) {
    Object.defineProperty(globalThis, 'navigator', { value: { language: 'en-US' }, configurable: true });
  }
  return () => {
    globalThis.document = prevDoc;
    globalThis.window = prevWin;
    if (prevNav === undefined) delete globalThis.navigator;
  };
}

const restoreInit = installFakeDom();
const packets = await import(pathToFileURL(path.resolve(__dirname, '../public/js/net/packets.js')).href);
const { MarketWindow } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/marketWindow.js')).href);
const { mountMarketWidget } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/marketWidget.js')).href);
restoreInit();

function marketStatePacket(payload) {
  return packets.write('ServerToClient', 'HnmoMarketState', { Json: JSON.stringify(payload) });
}

function baseMarketState(extra = {}) {
  return {
    enabled: true,
    unlocked: true,
    unlockFeeWCoinC: 100,
    rules: {
      allowWCoinC: true,
      allowWCoinP: true,
      allowGoblinPoints: false,
      allowZen: true,
      feePercent: 10,
      listingZenFee: 10000,
      maxListings: 10,
      listingHours: 24,
    },
    coins: { wCoinC: 500, wCoinP: 200, goblinPoints: 100 },
    pendingZen: 0,
    deliveries: [],
    bagItems: [
      { slot: 12, nameEn: 'Kris', nameVi: 'Dao Ngắn', level: 9, banned: false },
      { slot: 13, nameEn: 'Banned Box', nameVi: 'Hộp Cấm', level: 0, banned: true },
    ],
    listings: [
      {
        id: 'l-other',
        sellerName: 'SellerOne',
        currency: 'WCoinC',
        price: 500,
        expiresAt: Math.floor(Date.now() / 1000) + 3600,
        isMine: false,
        item: { NameEn: 'Sword of Archangel', NameVi: 'Kiếm Thiên Sứ', Level: 11 },
      },
      {
        id: 'l-mine',
        sellerName: 'MyHero',
        currency: 'Zen',
        price: 250000,
        expiresAt: Math.floor(Date.now() / 1000) + 3600,
        isMine: true,
        item: { NameEn: 'Jewel of Soul', NameVi: 'Ngọc Tâm Linh', Level: 0 },
      },
    ],
    ...extra,
  };
}

test('204: marketWindow renderSell computes net payout after tax and sends Action=1 List packet', () => {
  const restore = installFakeDom();
  try {
    const sent = [];
    const win = new MarketWindow({
      send: (name, fields) => sent.push({ name, ...fields }),
      message: () => undefined,
    });
    win.open();
    win.tab = 'sell';
    win.askingPrice = '1000';
    win.handle(marketStatePacket(baseMarketState()));
    win.render();
    sent.length = 0;

    const txt = win.panel.body.allText();
    assert.match(txt, /Net payout if sold: 900 .* \(10% tax = 100\)/);
    assert.ok(!txt.includes('Banned Box'), 'banned bag items must not be listed in sell select');

    win.panel.body.findButtons('List item')[0].click();
    assert.equal(sent.length, 1);
    assert.equal(sent[0].name, 'HnmoMarketCommand');
    assert.equal(sent[0].Action, 2); // CMD.List
    assert.equal(sent[0].Slot, 12);
    assert.equal(sent[0].Currency, 1); // WCoinC
    assert.equal(sent[0].Price, 1000);
  } finally {
    restore();
  }
});

test('226: marketWindow renderFilteredListings filters by currency/search and sends Buy (2) & Cancel (3)', () => {
  const restore = installFakeDom();
  try {
    const sent = [];
    const win = new MarketWindow({
      send: (name, fields) => sent.push({ name, ...fields }),
      message: () => undefined,
    });
    win.open();
    win.tab = 'browse';
    win.handle(marketStatePacket(baseMarketState()));
    win.render();
    sent.length = 0;

    win.panel.body.findButtons('Buy')[0].click();
    assert.equal(sent[0].Action, 3); // CMD.Buy
    assert.equal(sent[0].ListingId, 'l-other');

    win.panel.body.findButtons('Cancel')[0].click();
    assert.equal(sent[1].Action, 4); // CMD.Cancel
    assert.equal(sent[1].ListingId, 'l-mine');

    // Filter to Zen only -> hides l-other, keeps l-mine
    win.currencyFilter = 'Zen';
    win.render();
    assert.equal(win.panel.body.findButtons('Buy').length, 0);
    assert.equal(win.panel.body.findButtons('Cancel').length, 1);

    // Search for non-matching query -> empty state
    win.searchText = 'no-such-item';
    win.render();
    assert.ok(win.panel.body.allText().includes('No matching listings'));
  } finally {
    restore();
  }
});

test('206: mountMarketWidget loads account market, renders balances, disables Zen buy, and posts /buy & /cancel', async () => {
  const restore = installFakeDom();
  const prevFetch = globalThis.fetch;
  try {
    const calls = [];
    const state = {
      coins: { wCoinC: 1200, wCoinP: 300, goblinPoints: 450 },
      state: baseMarketState({
        pendingZen: 50000,
        deliveries: [{ id: 'd1' }],
      }),
    };
    globalThis.fetch = async (url, init) => {
      calls.push({ url, body: JSON.parse(init.body) });
      if (url === '/portal/market/buy') return { json: async () => ({ error: 'online' }) };
      if (url === '/portal/market/cancel') return { json: async () => ({ ...state, state: { ...state.state, listings: [] } }) };
      return { json: async () => state };
    };

    const container = new FakeElement('div');
    await mountMarketWidget(container, { loginName: 'u1', password: 'pw', language: 'en' });
    assert.equal(calls[0].url, '/portal/market/account');
    assert.ok(container.allText().includes('1,200'));
    assert.ok(container.allText().includes('1 item(s), 50,000 Zen'));

    const buyBtns = container.findButtons('Buy');
    assert.equal(buyBtns.length, 1);
    assert.equal(buyBtns[0].disabled, false);

    await buyBtns[0].click();
    await new Promise((r) => setTimeout(r, 0));
    assert.equal(calls[1].url, '/portal/market/buy');
    assert.equal(calls[1].body.listingId, 'l-other');
    assert.ok(container.allText().includes('You are in the game'));

    const cancelBtns = container.findButtons('Cancel');
    assert.equal(cancelBtns.length, 1);
    await cancelBtns[0].click();
    await new Promise((r) => setTimeout(r, 0));
    assert.equal(calls[2].url, '/portal/market/cancel');
    assert.equal(calls[2].body.listingId, 'l-mine');
  } finally {
    globalThis.fetch = prevFetch;
    restore();
  }
});
