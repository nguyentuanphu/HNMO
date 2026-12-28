import test from 'node:test';
import assert from 'node:assert/strict';

function makeStorage() {
  const map = new Map();
  return {
    getItem: (k) => (map.has(k) ? map.get(k) : null),
    setItem: (k, v) => map.set(k, String(v)),
    removeItem: (k) => map.delete(k),
    clear: () => map.clear(),
  };
}

function makeFakeDom() {
  class FakeClassList {
    constructor(el) { this.el = el; }
    _set() { return new Set(String(this.el.className || '').split(/\s+/).filter(Boolean)); }
    add(...cls) { const s = this._set(); cls.forEach((c) => s.add(c)); this.el.className = [...s].join(' '); }
    remove(...cls) { const s = this._set(); cls.forEach((c) => s.delete(c)); this.el.className = [...s].join(' '); }
    toggle(c, force) { const s = this._set(); const on = force ?? !s.has(c); if (on) s.add(c); else s.delete(c); this.el.className = [...s].join(' '); return on; }
    contains(c) { return this._set().has(c); }
  }
  class FakeElement {
    constructor(tag) {
      this.tagName = tag.toUpperCase();
      this.children = [];
      this.className = '';
      this.classList = new FakeClassList(this);
      this.style = { paddingTop: '4px', paddingRight: '8px', paddingLeft: '8px' };
      this.dataset = {};
      this.attributes = new Map();
      this.listeners = new Map();
      this.parentElement = null;
      this.id = '';
      this.type = '';
      this.disabled = false;
      this.hidden = false;
      this.clientWidth = 100;
      this.clientHeight = 32;
      this.offsetParent = {};
      this._textContent = '';
      this.tHead = null;
      this.tBodies = [];
    }
    get rows() { return this.children; }
    get cells() { return this.children; }
    get textContent() {
      if (this.children.length === 0) return this._textContent;
      return this._textContent + this.children.map((c) => (typeof c === 'string' ? c : c.textContent)).join('');
    }
    set textContent(v) {
      this.children = [];
      this._textContent = String(v ?? '');
    }
    appendChild(child) {
      if (typeof child === 'string') { this.children.push(child); return child; }
      child.parentElement = this;
      this.children.push(child);
      return child;
    }
    append(...nodes) { for (const n of nodes) this.appendChild(n); }
    replaceChildren(...nodes) { this.children = []; this.append(...nodes); }
    setAttribute(k, v) { this.attributes.set(k, String(v)); if (k === 'id') this.id = String(v); }
    getAttribute(k) { return this.attributes.get(k) ?? null; }
    addEventListener(type, fn) {
      if (!this.listeners.has(type)) this.listeners.set(type, []);
      this.listeners.get(type).push(fn);
    }
    click() { for (const fn of this.listeners.get('click') ?? []) fn({ target: this, preventDefault() {}, stopPropagation() {} }); }
    insertRow() { const tr = new FakeElement('tr'); this.children.push(tr); return tr; }
    insertCell() { const td = new FakeElement('td'); this.children.push(td); return td; }
    createTHead() { const thead = new FakeElement('thead'); this.tHead = thead; this.children.push(thead); return thead; }
    createTBody() { const tbody = new FakeElement('tbody'); this.tBodies.push(tbody); this.children.push(tbody); return tbody; }
    _matches(sel) {
      if (sel.startsWith('.')) return this.classList.contains(sel.slice(1).replace(':scope > ', ''));
      if (sel.startsWith('#')) return this.id === sel.slice(1);
      if (sel === '[data-s9-fit]') return this.dataset.s9Fit !== undefined;
      if (sel.includes('.s9-caption-words')) return this.classList.contains('s9-caption-words');
      return this.tagName === sel.toUpperCase();
    }
    querySelectorAll(sel) {
      const out = [];
      const visit = (node) => {
        for (const c of node.children) {
          if (typeof c === 'string') continue;
          if (c._matches(sel)) out.push(c);
          visit(c);
        }
      };
      visit(this);
      return out;
    }
    querySelector(sel) { return this.querySelectorAll(sel)[0] ?? null; }
    remove() {}
    focus() {}
  }
  const createElement = (tag) => {
    const el = new FakeElement(tag);
    if (tag.toLowerCase() === 'canvas') {
      el.getContext = () => ({
        font: '',
        measureText: (text) => ({ width: String(text).length * 9 }),
      });
    }
    if (tag.toLowerCase() === 'table') {
      const tbody = new FakeElement('tbody');
      el.tBodies.push(tbody);
      el.appendChild(tbody);
    }
    return el;
  };
  const body = new FakeElement('body');
  const doc = {
    body,
    documentElement: { lang: 'en', style: {} },
    fonts: { status: 'loaded' },
    createElement,
    getElementById: (id) => body.querySelector(`#${id}`),
    querySelectorAll: (sel) => body.querySelectorAll(sel),
    querySelector: (sel) => body.querySelector(sel),
    addEventListener: () => {},
    removeEventListener: () => {},
  };
  return { doc, FakeElement };
}

function installGlobals() {
  const { doc, FakeElement } = makeFakeDom();
  const storage = makeStorage();
  const session = makeStorage();
  globalThis.document = doc;
  globalThis.localStorage = storage;
  globalThis.sessionStorage = session;
  globalThis.HTMLElement = FakeElement;
  globalThis.getComputedStyle = () => ({
    fontWeight: '400',
    fontFamily: 'sans-serif',
    textAlign: 'center',
    getPropertyValue: () => '8',
  });
  globalThis.window = {
    innerWidth: 1280,
    innerHeight: 720,
    setInterval: () => 1,
    clearInterval: () => {},
    setTimeout: () => 1,
    clearTimeout: () => {},
    matchMedia: () => ({ matches: false }),
    addEventListener: () => {},
    removeEventListener: () => {},
  };
  return { doc, storage };
}

installGlobals();

const { skillIconSprite } = await import('../public/js/game/skills.js');
const { loadSettings } = await import('../public/js/ui/settingsWindow.js');
const { fitSeasonNineTexts } = await import('../public/js/ui/seasonNineLayout.js');
const { AutoPlay } = await import('../public/js/game/autoPlay.js');
const { ArenaWindow } = await import('../public/js/ui/arenaWindow.js');
const { RankingWindow } = await import('../public/js/ui/rankingWindow.js');
const { ItemStacks } = await import('../public/js/ui/itemStacks.js');
const { AccountTransactionHistory } = await import('../public/js/accountHistory.js');

test('284 skillIconSprite resolves base, pet, summoner, master, and empty icons', () => {
  assert.equal(skillIconSprite(0, true), '');
  assert.equal(skillIconSprite(1, true), 'skill-icon-skill1-lit-0-0');
  assert.equal(skillIconSprite(1, false), 'skill-icon-skill1-grey-0-0');
  assert.equal(skillIconSprite(120, true), 'skill-icon-command-lit-0-0');
  assert.equal(skillIconSprite(76, true), 'skill-icon-command-lit-4-0');
  assert.equal(skillIconSprite(214, true), 'skill-icon-skill2-lit-0-3');
  assert.equal(skillIconSprite(238, false), 'skill-icon-skill2-grey-3-8');
});

test('280 loadSettings parses valid overrides, falls back on invalid/corrupt values', () => {
  const { storage } = installGlobals();
  const def = loadSettings();
  assert.equal(def.uiSize, 100);
  assert.equal(def.plainScreens, false);

  storage.setItem('hnmo.settings', JSON.stringify({
    quality: { renderScale: 0.75, fpsCap: 30, viewDistance: 8, effects: false },
    textSize: 2,
    uiSize: 125,
    showFps: true,
    textureQuality: 'uncompressed',
    wakeLock: true,
    hudMode: 'touch',
    plainScreens: true,
    groundNames: true,
  }));
  const loaded = loadSettings();
  assert.equal(loaded.quality.renderScale, 0.75);
  assert.equal(loaded.quality.fpsCap, 30);
  assert.equal(loaded.quality.effects, false);
  assert.equal(loaded.uiSize, 125);
  assert.equal(loaded.plainScreens, true);
  assert.equal(loaded.groundNames, true);

  storage.setItem('hnmo.settings', '{bad-json');
  assert.equal(loadSettings().uiSize, 100);
});

test('285 fitSeasonNineTexts sets captions from data-hint and fits long labels', () => {
  const { doc } = installGlobals();
  const root = doc.createElement('div');
  const shortBtn = doc.createElement('button');
  shortBtn.dataset.s9Fit = '14';
  shortBtn.clientWidth = 120;
  shortBtn.setAttribute('data-hint', 'Bag');
  const shortWords = doc.createElement('span');
  shortWords.className = 's9-caption-words';
  shortBtn.appendChild(shortWords);

  const longBtn = doc.createElement('button');
  longBtn.dataset.s9Fit = '16';
  longBtn.clientWidth = 80;
  longBtn.clientHeight = 40;
  longBtn.setAttribute('data-hint', 'Character Status Panel');
  const longWords = doc.createElement('span');
  longWords.className = 's9-caption-words';
  longBtn.appendChild(longWords);

  root.append(shortBtn, longBtn);
  fitSeasonNineTexts(root);

  assert.equal(shortWords.textContent, 'Bag');
  assert.equal(shortBtn.style.whiteSpace, 'nowrap');
  assert.equal(longWords.textContent, 'Character Status Panel');
  assert.equal(longBtn.style.whiteSpace, 'normal');
});

test('275 AutoPlay obtainItem prioritizes rare drops, skips out-of-range, and backs off after repeated requests', () => {
  const picked = [];
  const drops = [
    { id: 1, cell: { x: 102, y: 100 }, kind: 'item', zen: 0, item: { group: 14, number: 13, ancientSet: 0, excellent: 0 } },
    { id: 2, cell: { x: 104, y: 100 }, kind: 'item', zen: 0, item: { group: 14, number: 14, ancientSet: 0, excellent: 1 } },
    { id: 3, cell: { x: 140, y: 100 }, kind: 'item', zen: 0, item: { group: 14, number: 15, ancientSet: 0, excellent: 0 } },
  ];
  const world = {
    hero: () => ({ cell: { x: 100, y: 100 }, hp: 100, maxHp: 100, mp: 100, maxMp: 100, buffs: new Set(), dead: false }),
    monsters: () => [],
    drops: () => drops,
    pickingUp: () => false,
    moving: () => false,
    attacking: () => false,
    casting: () => false,
    inSafeZone: () => false,
    isJewel: () => false,
    isPotion: () => false,
    isEventTicket: () => false,
    itemName: () => 'Jewel',
    pickUp: (id) => picked.push(id),
    attack: () => {},
    cast: () => {},
    moveTo: () => {},
    usePotion: () => false,
    repairAll: () => false,
  };
  let rareCalls = 0;
  const ap = new AutoPlay({ onPacket: () => {} }, world);
  ap.setUltimateHooks({ prioritizeRareDrops: true, onRareDropPicked: () => { rareCalls++; } });
  ap.config = { obtainingRange: 8, pickAllItems: true, pickJewels: false, pickZen: false, pickExcellent: false, pickAncient: false, pickExtra: false, extraNames: [] };
  ap.obtainingDistance = 8;

  assert.equal(ap.obtainItem(1000), false);
  assert.deepEqual(picked, [2]);
  assert.equal(rareCalls, 1);
  // Drop 2 is cooling down, so next call picks drop 1 (within range, not drop 3 at distance 40).
  assert.equal(ap.obtainItem(1100), false);
  assert.deepEqual(picked, [2, 1]);
});

test('271 ArenaWindow renderTeam renders active battle score, sides, and queue button', () => {
  installGlobals();
  const sent = [];
  const arena = new ArenaWindow({
    send: (name, fields) => sent.push([name, fields]),
    realm: { watch: () => () => {}, subscribe: () => () => {} },
    homeServers: () => [],
  });
  const body = globalThis.document.createElement('div');
  arena.renderTeam(body, {
    queued: false,
    waiting: 2,
    size: 5,
    minSize: 3,
    killsToWin: 30,
    minutes: 5,
    running: true,
    side: 1,
    scoreA: 12,
    scoreB: 9,
    secondsLeft: 125,
    ended: false,
    winner: 0,
    teamA: [{ name: 'KnightA', kills: 7 }],
    teamB: [{ name: 'WizardB', kills: 5 }],
  });
  assert.match(body.textContent, /Team battle 1v1/);
  assert.match(body.textContent, /12 : 9/);
  assert.match(body.textContent, /KnightA \(7\)/);

  const queueBody = globalThis.document.createElement('div');
  arena.renderTeam(queueBody, {
    queued: false,
    waiting: 0,
    size: 5,
    minSize: 3,
    killsToWin: 30,
    minutes: 5,
    running: false,
    side: 0,
    scoreA: 0,
    scoreB: 0,
    secondsLeft: 0,
    ended: false,
    winner: 0,
  });
  queueBody.querySelector('#arena-team-join').click();
  assert.deepEqual(sent, [['HnmoArenaTravelRequest', { Action: 5, Index: 0 }]]);
});

test('274 RankingWindow renderByClass renders class boards and empty note', () => {
  const { doc } = installGlobals();
  const ranking = new RankingWindow(() => {});
  const emptyParent = doc.createElement('div');
  ranking.renderByClass(emptyParent, []);
  assert.match(emptyParent.textContent, /No class leaderboards available/);

  const parent = doc.createElement('div');
  ranking.renderByClass(parent, [{
    className: 'DarkKnight',
    entries: [{ rank: 1, name: 'BladeHero', className: 'DarkKnight', resets: 3, level: 400, masterLevel: 50, online: true }],
  }]);
  assert.match(parent.textContent, /BladeHero/);
  assert.match(parent.textContent, /400/);
  assert.match(parent.textContent, /Online/);
});

test('279 ItemStacks renderPanel renders balance, unlocked tags, and unlock buttons', () => {
  installGlobals();
  const stacks = new ItemStacks({ send: () => {}, message: () => {} });
  stacks.state = {
    balance: 2500,
    coinType: 1,
    kinds: [
      { key: 'bless', name: 'Jewel of Bless', limit: 30, price: 0, free: true, unlocked: true, items: '14:13' },
      { key: 'soul', name: 'Jewel of Soul', limit: 30, price: 500, free: false, unlocked: false, items: '14:14' },
    ],
  };
  stacks.button.click();
  const text = stacks.panel.textContent;
  assert.match(text, /2,500/);
  assert.match(text, /Jewel of Bless \(30\)/);
  assert.match(text, /Free/);
  assert.match(text, /Unlock 500/);
});

test('278 & 282 AccountTransactionHistory describeLedgerEntry and renderLedger render ledger & bank requests', () => {
  const { doc } = installGlobals();
  const history = new AccountTransactionHistory({
    language: () => 'en',
    loginName: () => 'tester',
    request: async () => ({}),
    accountHistory: () => [
      { createdAt: '2026-12-28T01:00:00Z', amount: -100, coinType: 1, pending: false, vipPurchase: { nameEn: 'Gold VIP', days: 30 } },
      { createdAt: '2026-12-28T02:00:00Z', amount: 50, coinType: 1, pending: true, balanceChange: { action: 'MarketSale', otherCharacter: 'Buyer1' } },
    ],
    accountBankRequests: () => [
      { id: '1', code: 'HNMO123', amountVnd: 100000, coins: 1000, status: 'Credited', createdUtc: '2026-12-28T00:00:00Z', expiresUtc: '2026-12-28T01:00:00Z', doneUtc: '2026-12-28T00:05:00Z' },
    ],
    showCoinLedger: () => true,
  });
  const panel = doc.createElement('div');
  history.renderLedger(panel);
  const text = panel.textContent;
  assert.match(text, /VIP purchase: Gold VIP \(30d\)/);
  assert.match(text, /Market sale \(Buyer1\)/);
  assert.match(text, /HNMO123/);
  assert.match(text, /Credited/);
});
