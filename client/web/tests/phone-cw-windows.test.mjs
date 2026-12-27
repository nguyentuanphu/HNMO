import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const testsDir = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(testsDir, '..');
const js = path.join(webRoot, 'public/js');
const load = (file) => import(pathToFileURL(path.join(js, file)).href);

const { write } = await load('net/packets.js');
const { BugReportWindow } = await load('ui/bugReportWindow.js');
const { ArenaWindow } = await load('ui/arenaWindow.js');
const { EscrowWindow } = await load('ui/escrowWindow.js');
const { mountEventAlertsWidget, EventAlertsWindow } = await load('ui/eventAlertsWidget.js');
const { CatchupBanner } = await load('ui/catchupBanner.js');
const { isClassicExcludedMenuEvent } = await load('ui/mobileHud.js');
const { windowIcon } = await load('ui/touchArt.js');
const { setLanguage, currentLanguage } = await load('i18n.js');

function makeMockDom(options = {}) {
  const prev = {
    document: globalThis.document,
    window: globalThis.window,
    fetch: globalThis.fetch,
    Text: globalThis.Text,
    Element: globalThis.Element,
    Document: globalThis.Document,
    DocumentFragment: globalThis.DocumentFragment,
    NodeFilter: globalThis.NodeFilter,
    MutationObserver: globalThis.MutationObserver,
    innerWidth: globalThis.innerWidth,
    innerHeight: globalThis.innerHeight,
    devicePixelRatio: globalThis.devicePixelRatio,
    screen: globalThis.screen,
  };

  class MockText {
    constructor(data = '') {
      this.nodeType = 3;
      this.textContent = String(data);
    }
  }
  class MockElement {}
  class MockDocument {}
  class MockDocumentFragment {}

  globalThis.Text = MockText;
  globalThis.Element = MockElement;
  globalThis.Document = MockDocument;
  globalThis.DocumentFragment = MockDocumentFragment;
  globalThis.NodeFilter = { SHOW_TEXT: 4, SHOW_ELEMENT: 1 };
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
  globalThis.innerWidth = 390;
  globalThis.innerHeight = 844;
  globalThis.devicePixelRatio = 2;
  globalThis.screen = { width: 390, height: 844 };

  const defaultFetch = async (url) => {
    const s = String(url);
    if (s.includes('/data/lang/')) return new Response(JSON.stringify({ texts: {} }), { status: 200 });
    if (s.includes('/website/event-alerts')) {
      return new Response(JSON.stringify({
        off: false,
        leadTimeMinutes: 5,
        categories: ['blood_castle', 'devil_square', 'chaos_castle', 'world_boss', 'invasion', 'arena'],
        vapidPublicKey: 'BElDemoPublicKeyForUiCheck0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ',
      }), { status: 200 });
    }
    return new Response('', { status: 404 });
  };
  globalThis.fetch = options.fetch ?? defaultFetch;
  let domAlive = true;

  const makeEl = (tag = 'div') => {
    const attrs = {};
    const classSet = new Set();
    const syncClass = (el) => { el._className = [...classSet].join(' '); };
    const el = {
      tagName: tag.toUpperCase(),
      id: '',
      _className: '',
      get className() { return this._className; },
      set className(v) {
        classSet.clear();
        for (const c of String(v ?? '').split(/\s+/).filter(Boolean)) classSet.add(c);
        this._className = [...classSet].join(' ');
      },
      classList: {
        add(...names) { for (const n of names) classSet.add(n); syncClass(el); },
        remove(...names) { for (const n of names) classSet.delete(n); syncClass(el); },
        contains(n) { return classSet.has(n); },
        toggle(n, force) {
          const on = force === undefined ? !classSet.has(n) : Boolean(force);
          if (on) classSet.add(n);
          else classSet.delete(n);
          syncClass(el);
          return on;
        },
      },
      hidden: false,
      disabled: false,
      type: '',
      title: '',
      value: '',
      placeholder: '',
      rows: 0,
      maxLength: 0,
      checked: false,
      selected: false,
      _textContent: '',
      get textContent() {
        if (this.children.length === 0) return this._textContent;
        return this._textContent + this.children.map((c) => (typeof c === 'string' ? c : c.textContent ?? '')).join('');
      },
      set textContent(v) {
        this._textContent = String(v ?? '');
        this.children = [];
      },
      _innerHTML: '',
      get innerHTML() { return this._innerHTML; },
      set innerHTML(v) { this._innerHTML = String(v); if (v === '') this.children = []; },
      style: { cssText: '' },
      dataset: {},
      children: [],
      listeners: {},
      parentNode: null,
      get isConnected() {
        if (!domAlive) return false;
        let p = this;
        while (p) {
          if (p === doc.head) return false;
          if (p === doc.body || p === doc.documentElement) return true;
          p = p.parentNode;
        }
        return false;
      },
      append(...nodes) {
        for (const n of nodes) {
          if (typeof n === 'string') this.children.push(new MockText(n));
          else if (n) { n.parentNode = this; this.children.push(n); }
        }
      },
      appendChild(n) { this.append(n); return n; },
      replaceChildren(...nodes) { this.children = []; this._textContent = ''; this.append(...nodes); },
      remove() {
        if (!this.parentNode) return;
        this.parentNode.children = this.parentNode.children.filter((c) => c !== this);
        this.parentNode = null;
      },
      contains(target) {
        if (target === this) return true;
        return this.children.some((c) => typeof c === 'object' && c?.contains?.(target));
      },
      setAttribute(k, v) { attrs[k] = String(v); if (k === 'id') this.id = String(v); },
      getAttribute(k) { return k === 'id' ? (this.id || attrs[k] || null) : (attrs[k] ?? null); },
      removeAttribute(k) { delete attrs[k]; },
      focus() {},
      addEventListener(ev, fn) { (this.listeners[ev] ||= []).push(fn); },
      removeEventListener(ev, fn) { if (this.listeners[ev]) this.listeners[ev] = this.listeners[ev].filter((f) => f !== fn); },
      dispatchEvent(ev) { for (const fn of (this.listeners[ev.type] ?? [])) fn(ev); return true; },
      querySelector(sel) { return this.querySelectorAll(sel)[0] ?? null; },
      querySelectorAll(sel) {
        const parts = sel.split(',').map((s) => s.trim()).filter(Boolean);
        const matchesPart = (node, part) => {
          const clean = part.replace(/:not\([^)]*\)/g, '').trim();
          const mustNotHidden = part.includes(':not([hidden])');
          if (mustNotHidden && node.hidden) return false;
          if (!clean) return false;
          if (clean.startsWith('#')) return node.id === clean.slice(1);
          if (clean.startsWith('.')) return node.classList?.contains(clean.slice(1));
          return node.tagName === clean.toUpperCase();
        };
        const out = [];
        const walk = (n) => {
          for (const c of (n.children ?? [])) {
            if (typeof c !== 'object' || c.nodeType === 3) continue;
            if (parts.some((p) => matchesPart(c, p))) out.push(c);
            walk(c);
          }
        };
        walk(this);
        return out;
      },
    };
    return el;
  };

  const head = makeEl('head');
  Object.defineProperty(head, 'isConnected', { get: () => false });
  const doc = {
    body: makeEl('body'),
    head,
    documentElement: makeEl('html'),
    activeElement: null,
    createElement: (tag) => makeEl(tag),
    createTextNode: (text) => new MockText(text),
    getElementById(id) {
      return this.body.querySelector(`#${id}`) ?? this.head.querySelector(`#${id}`);
    },
    querySelector(sel) { return this.body.querySelector(sel) ?? this.head.querySelector(sel); },
    querySelectorAll(sel) { return [...this.head.querySelectorAll(sel), ...this.body.querySelectorAll(sel)]; },
    createTreeWalker: () => ({ nextNode: () => null }),
  };

  globalThis.document = doc;
  const winListeners = {};
  globalThis.window = {
    innerWidth: 390,
    innerHeight: 844,
    setInterval: () => 1,
    clearInterval: () => {},
    matchMedia: () => ({ matches: false }),
    addEventListener(ev, fn) { (winListeners[ev] ||= []).push(fn); },
    removeEventListener(ev, fn) { if (winListeners[ev]) winListeners[ev] = winListeners[ev].filter((f) => f !== fn); },
    dispatchEvent(ev) { for (const fn of (winListeners[ev.type] ?? [])) fn(ev); return true; },
  };

  return async () => {
    domAlive = false;
    await new Promise((r) => setTimeout(r, 10));
    globalThis.document = prev.document;
    globalThis.window = prev.window;
    globalThis.fetch = prev.fetch;
    globalThis.Text = prev.Text;
    globalThis.Element = prev.Element;
    globalThis.Document = prev.Document;
    globalThis.DocumentFragment = prev.DocumentFragment;
    globalThis.NodeFilter = prev.NodeFilter;
    globalThis.MutationObserver = prev.MutationObserver;
    globalThis.innerWidth = prev.innerWidth;
    globalThis.innerHeight = prev.innerHeight;
    globalThis.devicePixelRatio = prev.devicePixelRatio;
    globalThis.screen = prev.screen;
  };
}

function collectNodes(root, predicate, out = []) {
  for (const child of (root.children ?? [])) {
    if (typeof child !== 'object' || child.nodeType === 3) continue;
    if (predicate(child)) out.push(child);
    collectNodes(child, predicate, out);
  }
  return out;
}

test('BugReportWindow wraps category/send row on narrow screens and updates open panel on language change', async () => {
  const prevLang = currentLanguage();
  const restore = makeMockDom();
  try {
    await setLanguage('en');
    const bugBtn = document.createElement('button');
    bugBtn.id = 'hnmoBugButton';
    document.body.append(bugBtn);

    const win = new BugReportWindow({
      send: () => {},
      message: () => {},
      details: () => ({ fps: 60 }),
    });
    win.open();
    win.handle(write('ServerToClient', 'HnmoBugReportState', {
      Json: JSON.stringify({
        state: {
          left: 2,
          maxLength: 500,
          categories: ['display', 'connection', 'other'],
          reward: '100 WCoins',
          mine: [{ id: 'BR-42', category: 'connection', text: 'Lag spike on Devias gate', status: 'Confirmed', reply: 'Fixed in patch.', sent: '2026-12-26', reward: 100 }],
        },
      }),
    }));

    const panel = document.getElementById('hnmo-bug-panel');
    const select = panel.querySelector('#bug-category');
    assert.equal(select.style.maxWidth, '100%');
    const sendBtn = panel.querySelector('#bug-send');
    assert.equal(sendBtn.parentNode.style.flexWrap, 'wrap');

    const textArea = panel.querySelector('#bug-text');
    textArea.value = 'My draft survives';
    textArea.dispatchEvent({ type: 'input' });

    await setLanguage('vi');
    assert.equal(panel.querySelector('.hnmo-panel-title').textContent, 'Báo lỗi');
    assert.equal(bugBtn.title, 'Báo lỗi (Alt+B)');
    assert.equal(panel.querySelector('#bug-send').textContent, 'Gửi');
    assert.equal(panel.querySelector('#bug-text').value, 'My draft survives');
  } finally {
    await setLanguage(prevLang);
    await restore();
  }
});

test('eventAlertsWidget honors getLanguage callback, wraps action buttons, and guards EventAlertsWindow against stale async mount', async () => {
  const prevLang = currentLanguage();
  let lang = 'vi';
  let calls = 0;
  const resolvers = [];
  const restore = makeMockDom({
    fetch: (url) => {
      const s = String(url);
      if (s.includes('/data/lang/')) return Promise.resolve(new Response(JSON.stringify({ texts: {} }), { status: 200 }));
      if (s.includes('/website/event-alerts')) {
        calls++;
        return new Promise((resolve) => resolvers.push(resolve));
      }
      return Promise.resolve(new Response('', { status: 404 }));
    },
  });
  try {
    await setLanguage('en');
    const host = document.createElement('div');
    document.body.append(host);
    const mountPromise = mountEventAlertsWidget(host, () => lang);
    assert.equal(calls, 1);
    assert.match(host.textContent, /Đang tải…/);
    resolvers[0](new Response(JSON.stringify({
      off: false,
      leadTimeMinutes: 5,
      categories: ['blood_castle', 'world_boss'],
      vapidPublicKey: 'BElDemoKey123',
    }), { status: 200 }));
    const widget = await mountPromise;
    assert.match(host.textContent, /Huyết Lâu/);
    assert.match(host.textContent, /Boss Thế Giới/);
    const buttons = collectNodes(host, (n) => n.tagName === 'BUTTON');
    assert.equal(buttons.length, 2);
    assert.equal(buttons[0].parentNode.style.flexWrap, 'wrap');

    lang = 'en';
    widget.refreshLanguage();
    assert.match(host.textContent, /Blood Castle/);

    // EventAlertsWindow: shows loading immediately (never blank), updates loading language safely,
    // awaits mount completion deterministically, and ignores stale earlier async mounts
    const modal = new EventAlertsWindow();
    modal.open();
    const firstMount = modal.ready;
    const panel = document.getElementById('hnmo-event-alerts-panel');
    assert.match(panel.textContent, /Loading…/);
    modal.open();
    const secondMount = modal.ready;
    assert.ok(secondMount && typeof secondMount.then === 'function');
    await setLanguage('vi');
    assert.match(panel.textContent, /Đang tải…/);
    assert.doesNotMatch(panel.textContent, /tắt|turned off/i);
    await setLanguage('en');
    assert.match(panel.textContent, /Loading…/);
    resolvers[2](new Response(JSON.stringify({
      off: false,
      leadTimeMinutes: 10,
      categories: ['world_boss'],
      vapidPublicKey: 'BElNewKey',
    }), { status: 200 }));
    await secondMount;
    resolvers[1](new Response(JSON.stringify({
      off: false,
      leadTimeMinutes: 99,
      categories: ['invasion'],
      vapidPublicKey: 'BElStaleKey',
    }), { status: 200 }));
    await firstMount;
    assert.match(panel.textContent, /10 min/);
    assert.doesNotMatch(panel.textContent, /99 min/);
  } finally {
    await setLanguage(prevLang);
    await restore();
  }
});

test('ArenaWindow updates language live, wraps shop rows, and wraps #arena-scoreboard on narrow viewports', async () => {
  const prevLang = currentLanguage();
  const restore = makeMockDom();
  try {
    await setLanguage('en');
    const win = new ArenaWindow({
      send: () => {},
      message: () => {},
      realm: {
        view: () => ({ state: 'active', stale: false }),
        subscribe: () => () => {},
        watch: () => () => {},
        retry: () => {},
        confirm: async () => 'open',
      },
      home: () => ({ name: 'Season 6', host: '127.0.0.1', port: 44406 }),
      travel: () => {},
    });
    win.open();
    win.handle(write('ServerToClient', 'HnmoArenaTravelState', {
      Json: JSON.stringify({
        inArena: false,
        account: 'demo',
        ticket: '',
        shop: {
          points: 45,
          items: [
            { index: 0, Category: 'jewels', NameEn: 'Jewel of Soul Bundle', NameVi: 'Gói Ngọc Tâm Linh', Price: 15 },
            { index: 1, Category: 'consumables', NameEn: 'Quick Recovery Charm', NameVi: 'Bùa Hồi Phục Nhanh', Price: 25 },
          ],
        },
      }),
    }));

    const panel = document.getElementById('hnmo-arena-panel');
    const shopItems = panel.querySelectorAll('li');
    assert.equal(shopItems.length, 2);
    assert.equal(shopItems[0].style.flexWrap, 'wrap');
    assert.match(shopItems[0].textContent, /Jewel of Soul Bundle/);
    assert.match(panel.textContent, /Consumables/);

    await setLanguage('vi');
    assert.equal(panel.querySelector('.hnmo-panel-title').textContent, 'Đấu trường');
    assert.match(panel.textContent, /server nhà/);
    assert.doesNotMatch(panel.textContent, /máy chủ nhà/);
    assert.match(panel.textContent, /Gói Ngọc Tâm Linh/);
    assert.match(panel.textContent, /Vật phẩm tiêu hao/);
    assert.doesNotMatch(panel.textContent, /\bconsumables\b/i);
    assert.match(panel.textContent, /Mua/);

    // Waiting guild war state in Vietnamese translates both days ("Sat, Sun") and nextSydney ("Sat 20:00")
    win.handle(write('ServerToClient', 'HnmoArenaTravelState', {
      Json: JSON.stringify({
        inArena: true,
        account: 'demo',
        ticket: '',
        guildWar: {
          days: 'Sat, Sun',
          times: '21:00',
          nextSydney: 'Sat 20:00',
          secondsToStart: 125,
          signupOpen: false,
          signedUp: false,
          minMembers: 5,
          captureSeconds: 5,
          waiting: 0,
          guilds: [],
          running: false,
          side: 0,
          ended: false,
          winner: 0,
        },
      }),
    }));
    assert.match(panel.textContent, /Thứ Bảy, Chủ Nhật/);
    assert.match(panel.textContent, /Lần tới: Thứ Bảy 20:00/);
    assert.doesNotMatch(panel.textContent, /\b(Sat|Sun|Saturday|Sunday)\b/);

    // Enter active guild war state with full English day ("Saturday") to check VI translation & #arena-scoreboard wrapping
    win.handle(write('ServerToClient', 'HnmoArenaTravelState', {
      Json: JSON.stringify({
        inArena: true,
        account: 'demo',
        ticket: '',
        guildWar: {
          days: 'Saturday',
          times: '20:00',
          secondsToStart: 0,
          signupOpen: false,
          signedUp: false,
          minMembers: 3,
          captureSeconds: 10,
          waiting: 0,
          guilds: [],
          running: true,
          side: 1,
          guildA: 'Dragons',
          guildB: 'Phoenix',
          scoreA: 12,
          scoreB: 9,
          secondsLeft: 320,
          flags: [{ x: 100, y: 120, owner: 1, taking: 2, seconds: 5 }],
          ended: false,
          winner: 0,
        },
      }),
    }));
    assert.match(panel.textContent, /Thứ Bảy/);
    assert.doesNotMatch(panel.textContent, /\bSaturday\b/);
    const scoreboard = document.getElementById('arena-scoreboard');
    assert.ok(scoreboard, 'expected #arena-scoreboard');
    assert.match(scoreboard.style.cssText, /white-space:\s*normal/);
    assert.match(scoreboard.style.cssText, /max-width:\s*calc\(100vw - 16px\)/);
  } finally {
    await setLanguage(prevLang);
    await restore();
  }
});

test('Phone HUD, #touchMore, windowFold, and gameArt expose Catch-up & Event alerts cleanly across realms and narrow viewports', () => {
  const mobileHudSrc = fs.readFileSync(path.join(webRoot, 'src/ui/mobileHud.ts'), 'utf8');
  const touchControlsSrc = fs.readFileSync(path.join(webRoot, 'src/ui/touchControls.ts'), 'utf8');
  const windowFoldSrc = fs.readFileSync(path.join(webRoot, 'src/ui/windowFold.ts'), 'utf8');
  const gameArtSrc = fs.readFileSync(path.join(webRoot, 'src/ui/gameArt.ts'), 'utf8');

  assert.match(mobileHudSrc, /event:\s*'hnmo-catchup-open'/);
  assert.match(mobileHudSrc, /event:\s*'hnmo-event-alerts-open'/);
  assert.match(touchControlsSrc, /event:\s*'hnmo-catchup-open'/);
  assert.match(touchControlsSrc, /event:\s*'hnmo-event-alerts-open'/);
  assert.match(windowFoldSrc, /\{\s*selector:\s*'#hnmo-catchup-panel',\s*opener:\s*'hnmo-catchup-open'\s*\}/);
  assert.match(windowFoldSrc, /\{\s*selector:\s*'#hnmo-event-alerts-panel',\s*opener:\s*'hnmo-event-alerts-open'\s*\}/);

  assert.equal(isClassicExcludedMenuEvent('hnmo-catchup-open'), false);
  assert.equal(isClassicExcludedMenuEvent('hnmo-event-alerts-open'), false);
  assert.equal(isClassicExcludedMenuEvent('hnmo-bug-report-open'), false);
  assert.equal(isClassicExcludedMenuEvent('hnmo-arena-open'), false);

  assert.equal(windowIcon({ event: 'hnmo-bug-report-open' }), 'guide');
  assert.equal(windowIcon({ event: 'hnmo-catchup-open' }), 'reset');
  assert.equal(windowIcon({ event: 'hnmo-event-alerts-open' }), 'missions');
  assert.equal(windowIcon({ event: 'hnmo-arena-open' }), 'boss');
  assert.doesNotMatch(mobileHudSrc, /icon:\s*'(?:BUG|CAP|ALR)'/);
  assert.doesNotMatch(touchControlsSrc, /label:\s*'(?:Bug|Cap|Alr)'/);

  const narrow = gameArtSrc.split('@media (max-width: 480px) {')[1].split('\n}')[0];
  assert.match(narrow, /:is\(\.hnmo-panel, \.hnmo-modal\) :is\(\.hnmo-btn, \.hnmo-tab\)\s*\{[^}]*max-width:\s*100%[^}]*white-space:\s*normal/);
});

test('EscrowWindow hides native file input, shows localized .hnmo-btn receipt trigger, and wraps card headers on narrow screens', async () => {
  const prevLang = currentLanguage();
  const restore = makeMockDom();
  try {
    await setLanguage('vi');
    const win = new EscrowWindow({ send: () => {}, message: () => {} });
    win.open('open');
    win.handlePacket(write('ServerToClient', 'HnmoEscrowState', {
      Json: JSON.stringify({
        enabled: true,
        accountLogin: 'buyer1',
        characterName: 'BuyerHero',
        prefillTarget: '',
        requiresPin: false,
        feePercent: 1,
        minFee: 1,
        maxFee: 0,
        feePayer: 'Split',
        allowedCurrencies: ['WCoinC'],
        highValueCoins: 1000,
        highValueZen: 1000000,
        highValueJewels: 50,
        cooldownHours: 24,
        directVndEnabled: true,
        directVndMaxReceiptBytes: 524288,
        reputation: { loginName: 'buyer1', completed: 1, cancelled: 0, disputesLost: 0, score: 100 },
        bagItems: [],
        jewelBalances: {},
        openContracts: [
          {
            contractId: 'DV-WRAP-1',
            mode: 'DirectVnd',
            status: 5,
            createdAtSydney: '2026-12-26 10:00 Sydney',
            expiresAtSydney: '2026-12-27 12:00 Sydney',
            sellerLogin: 'seller1',
            sellerCharacter: 'KnightPro',
            targetBuyer: '',
            acceptedByLogin: 'buyer1',
            acceptedByCharacter: 'BuyerHero',
            escrowedZen: 1000,
            items: [],
            escrowedJewels: [],
            priceCurrency: 'WCoinC',
            priceAmount: 500000,
            feePayer: 'Split',
            feeAmount: 10,
            buyerTotalDebit: 5,
            netSellerProceeds: 500000,
            directVnd: {
              bankBin: '970436',
              bankName: 'Vietcombank',
              bankAccountNumber: '0123456789',
              bankAccountName: 'NGUYEN VAN A',
              paymentReference: 'HNMO-WRAP1',
              sellerBondCoins: 200,
              serviceFeeCoins: 10,
              paymentDeadlineSydney: '2026-12-27 12:00 Sydney',
            },
          },
        ],
        historyContracts: [],
        owedDeliveries: [],
      }),
    }));

    const panel = document.getElementById('hnmo-escrow-panel');
    const fileInput = panel.querySelectorAll('input').find((el) => el.type === 'file');
    assert.ok(fileInput, 'expected file input element in DOM for change handling');
    assert.equal(fileInput.hidden, true, 'native browser file input must stay hidden so OS "Choose File" never shows');

    const buttons = panel.querySelectorAll('button');
    const receiptBtn = buttons.find((b) => b.textContent === 'Chọn ảnh biên lai');
    assert.ok(receiptBtn && receiptBtn.classList.contains('hnmo-btn'), 'expected localized .hnmo-btn receipt trigger');

    const deadlineSpan = collectNodes(panel, (n) => n.tagName === 'SPAN' && n.textContent.includes('Hạn CK'))[0];
    assert.ok(deadlineSpan, 'expected deadline span in contract card header');
    assert.match(deadlineSpan.parentNode.style.cssText, /flex-wrap:\s*wrap/);

    await setLanguage('en');
    const enBtn = panel.querySelectorAll('button').find((b) => b.textContent === 'Attach Receipt');
    assert.ok(enBtn, 'expected English receipt button label');
  } finally {
    await setLanguage(prevLang);
    await restore();
  }
});
