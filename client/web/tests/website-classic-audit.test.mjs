import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');
const jsDir = path.resolve(__dirname, '../public/js');
const load = (file, query = '') => import(`${pathToFileURL(path.join(jsDir, file)).href}${query}`);

const readSrc = (rel) => fs.readFileSync(path.join(repoRoot, rel), 'utf8');

class FakeClassList {
  #set = new Set();
  add(...tokens) { for (const t of tokens) if (t) this.#set.add(t); }
  remove(...tokens) { for (const t of tokens) this.#set.delete(t); }
  toggle(t, force) {
    if (force === undefined) {
      if (this.#set.has(t)) { this.#set.delete(t); return false; }
      this.#set.add(t); return true;
    }
    if (force) this.#set.add(t); else this.#set.delete(t);
    return Boolean(force);
  }
  contains(t) { return this.#set.has(t); }
  toString() { return [...this.#set].join(' '); }
}

class FakeNode {
  constructor(nodeType, tagName = '') {
    this.nodeType = nodeType;
    this.tagName = tagName.toUpperCase();
    this.parentNode = null;
    this.childNodes = [];
    this.dataset = {};
    this.style = {};
    this.classList = new FakeClassList();
    this.attributes = new Map();
    this.listeners = new Map();
    this.hidden = false;
    this.disabled = false;
    this.open = true;
    this.type = '';
    this.id = '';
    this.value = '';
    this._text = '';
    this._className = '';
  }
  get className() { return this._className || this.classList.toString(); }
  set className(val) {
    this._className = String(val || '');
    this.classList = new FakeClassList();
    for (const tok of this._className.split(/\s+/).filter(Boolean)) this.classList.add(tok);
  }
  get parentElement() { return this.parentNode && this.parentNode.nodeType === 1 ? this.parentNode : null; }
  get isConnected() {
    let cur = this;
    while (cur.parentNode) cur = cur.parentNode;
    return cur.nodeType === 9 || cur.tagName === 'HTML';
  }
  get children() { return this.childNodes.filter(c => c.nodeType === 1); }
  get lastElementChild() { const ch = this.children; return ch.length ? ch[ch.length - 1] : null; }
  get nextSibling() {
    if (!this.parentNode) return null;
    const idx = this.parentNode.childNodes.indexOf(this);
    return idx >= 0 && idx + 1 < this.parentNode.childNodes.length ? this.parentNode.childNodes[idx + 1] : null;
  }
  get textContent() { return this._text; }
  set textContent(v) { this._text = String(v ?? ''); this.childNodes = []; }
  setAttribute(k, v) {
    this.attributes.set(k, String(v));
    if (k === 'id') this.id = String(v);
    if (k === 'class') this.className = String(v);
  }
  getAttribute(k) { return this.attributes.get(k) ?? null; }
  append(...nodes) {
    for (const n of nodes) {
      const node = typeof n === 'string' ? new FakeNode(3) : n;
      if (typeof n === 'string') node._text = n;
      if (node.parentNode) node.parentNode.removeChild(node);
      node.parentNode = this;
      this.childNodes.push(node);
    }
  }
  prepend(...nodes) {
    const resolved = nodes.map(n => {
      const node = typeof n === 'string' ? new FakeNode(3) : n;
      if (typeof n === 'string') node._text = n;
      if (node.parentNode) node.parentNode.removeChild(node);
      node.parentNode = this;
      return node;
    });
    this.childNodes.unshift(...resolved);
  }
  replaceChildren(...nodes) {
    for (const c of this.childNodes) c.parentNode = null;
    this.childNodes = [];
    this.append(...nodes);
  }
  removeChild(node) {
    const idx = this.childNodes.indexOf(node);
    if (idx >= 0) { this.childNodes.splice(idx, 1); node.parentNode = null; }
  }
  remove() { this.parentNode?.removeChild(this); }
  before(...nodes) {
    if (!this.parentNode) return;
    const idx = this.parentNode.childNodes.indexOf(this);
    for (const n of nodes) {
      if (n.parentNode) n.parentNode.removeChild(n);
      n.parentNode = this.parentNode;
      this.parentNode.childNodes.splice(idx, 0, n);
    }
  }
  after(...nodes) {
    if (!this.parentNode) return;
    let idx = this.parentNode.childNodes.indexOf(this);
    for (const n of nodes) {
      if (n.parentNode) n.parentNode.removeChild(n);
      n.parentNode = this.parentNode;
      this.parentNode.childNodes.splice(++idx, 0, n);
    }
  }
  contains(target) {
    if (target === this) return true;
    return this.childNodes.some(c => c.contains(target));
  }
  addEventListener(type, fn) {
    if (!this.listeners.has(type)) this.listeners.set(type, []);
    this.listeners.get(type).push(fn);
  }
  dispatchEvent(ev) {
    for (const fn of this.listeners.get(ev.type) ?? []) fn(ev);
    return true;
  }
  click() { this.dispatchEvent({ type: 'click', target: this }); }
  matches(sel) {
    return sel.split(',').some(part => {
      const s = part.trim();
      if (s === 'body > main') return this.tagName === 'MAIN' && this.parentElement?.tagName === 'BODY';
      if (s === '.website-navigation') return this.classList.contains('website-navigation');
      if (s === 'section[id]') return this.tagName === 'SECTION' && Boolean(this.id);
      if (s === '[data-theme-label]') return 'themeLabel' in this.dataset;
      if (s.startsWith('.')) return this.classList.contains(s.slice(1));
      if (s.startsWith('#')) return this.id === s.slice(1);
      return this.tagName.toLowerCase() === s.toLowerCase();
    });
  }
  querySelectorAll(sel) {
    const out = [];
    const walk = (root) => {
      for (const c of root.childNodes) {
        if (c.nodeType === 1) {
          if (c.matches(sel)) out.push(c);
          walk(c);
        }
      }
    };
    walk(this);
    return out;
  }
  querySelector(sel) { return this.querySelectorAll(sel)[0] ?? null; }
}

test('Bug 1: website.ts has no seasonFeedRefreshers.push inside setInterval and updates Hero Play links', () => {
  const src = readSrc('client/web/src/website.ts');
  const setIntervalMatches = [...src.matchAll(/setInterval\s*\([\s\S]*?\},\s*[^)]+\);/g)];
  assert.ok(setIntervalMatches.length >= 2, 'Expected setInterval blocks in website.ts');
  for (const m of setIntervalMatches) {
    assert.equal(
      m[0].includes('seasonFeedRefreshers.push'),
      false,
      `Found unbounded seasonFeedRefreshers.push inside setInterval:\n${m[0]}`,
    );
  }
  assert.match(src, /function renderHeroSeason[\s\S]*?a\[data-enter-game\][\s\S]*?appendSeasonToUrl\(["']\/account\.html\?play=1["'],\s*targetSeason\)/);
});

test('Bug 2: website-themes.css includes parchment contrast block, surface tokens, and preserves secondary/realm/history button contrast', () => {
  const css = readSrc('client/web/public/website-themes.css');
  assert.match(css, /\.world-card,\s*\.coin,\s*\.reset-card,\s*\.safety-box,\s*\.help-box/);
  assert.match(css, /:root\[data-website-theme="parchment"\]\s*\{--ok:#1f6f36;/);
  assert.match(css, /:root\[data-website-theme="parchment"\]\s+body\[data-website-page="home"\]\s+\.world-card\s+header/);

  const accountBtnMatch = /:root\[data-website-theme\]\s+body\[data-website-page="account"\]\s+([^{]+)\{/.exec(css);
  assert.ok(accountBtnMatch, 'Expected account button theme rule in website-themes.css');
  const selector = accountBtnMatch[1];
  for (const excluded of ['.secondary', '#accountVipRealms', '#accountHistoryTabs', '#accountRealmSwitcher', '.play-realm-card']) {
    assert.equal(
      selector.includes(excluded),
      true,
      `Expected account button theme selector to exclude ${excluded}, got: ${selector}`,
    );
  }

  const dashCss = readSrc('client/web/public/account-dashboard.css');
  assert.match(dashCss, /\.account-history-tabs\s+button\s*\{/);
  assert.match(dashCss, /\.account-history-tabs\s+button\[aria-selected="true"\]/);
});

test('Bug 3: jade website theme places section#arena explicitly in column 2 (adventure)', async () => {
  const prevGlobals = {
    document: globalThis.document,
    HTMLElement: globalThis.HTMLElement,
    MutationObserver: globalThis.MutationObserver,
  };
  const html = new FakeNode(1, 'html');
  html.dataset.websiteTheme = 'jade';
  html.lang = 'en';
  const body = new FakeNode(1, 'body');
  body.dataset.websitePage = 'home';
  const header = new FakeNode(1, 'header');
  const nav = new FakeNode(1, 'details');
  nav.className = 'website-navigation';
  header.append(nav);
  const main = new FakeNode(1, 'main');
  const hero = new FakeNode(1, 'section');
  hero.className = 'hero';
  const realm = new FakeNode(1, 'section'); realm.id = 'realm';
  const missions = new FakeNode(1, 'section'); missions.id = 'missions';
  const arena = new FakeNode(1, 'section'); arena.id = 'arena';
  const news = new FakeNode(1, 'section'); news.id = 'news';
  main.append(hero, realm, missions, arena, news);
  html.append(body);
  body.append(header, main);
  const doc = {
    nodeType: 9,
    documentElement: html,
    body,
    createElement: (tag) => new FakeNode(1, tag),
    createComment: (t) => { const c = new FakeNode(8); c._text = t; return c; },
    querySelector: (sel) => html.querySelector(sel),
    querySelectorAll: (sel) => html.querySelectorAll(sel),
  };
  globalThis.HTMLElement = FakeNode;
  globalThis.document = doc;
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
  try {
    const layoutMod = await load('websiteThemeLayout.js', `?case=${Date.now()}`);
    layoutMod.mountWebsiteThemeLayout();
    const columns = main.querySelectorAll('.theme-sanctuary-column');
    assert.equal(columns.length, 3);
    assert.equal(columns[0].contains(realm), true, 'Expected #realm in jade col 0');
    assert.equal(columns[1].contains(missions), true, 'Expected #missions in jade col 1');
    assert.equal(columns[1].contains(arena), true, 'Expected #arena in jade col 1 (adventure), not fallback col 2');
    assert.equal(columns[2].contains(news), true, 'Expected #news in jade col 2');
  } finally {
    globalThis.document = prevGlobals.document;
    globalThis.HTMLElement = prevGlobals.HTMLElement;
    globalThis.MutationObserver = prevGlobals.MutationObserver;
  }
});

test('Bug 4: AccountVip scopes storage per realm, resets across realm switches, and accountPage hides VIP when vipEnabled=false', async () => {
  const prevGlobals = {
    document: globalThis.document,
    sessionStorage: globalThis.sessionStorage,
    localStorage: globalThis.localStorage,
    location: globalThis.location,
  };
  const store = new Map();
  globalThis.sessionStorage = {
    getItem: (k) => store.get(k) ?? null,
    setItem: (k, v) => { store.set(k, String(v)); },
    removeItem: (k) => { store.delete(k); },
  };
  globalThis.localStorage = { getItem: () => null, setItem() {}, removeItem() {} };
  globalThis.location = new URL('https://host.test/account.html?season=s6');
  globalThis.document = {
    createElement: (tag) => new FakeNode(1, tag),
  };

  try {
    const { AccountVip } = await load('accountVip.js', `?case=${Date.now()}`);
    const sent = [];
    const vip = new AccountVip({
      language: () => 'en',
      accountKey: () => 'ann',
      realm: () => new URL(globalThis.location.href).searchParams.get('season') ?? 's6',
      request: async (path, body = {}) => {
        sent.push({ path, body });
        const season = new URL(globalThis.location.href).searchParams.get('season') ?? 's6';
        return {
          enabled: true,
          realm: season,
          active: null,
          offers: [{ levelId: 1, nameEn: 'Bronze', nameVi: 'Dong', days: 7, price: 100, coinType: 'WCoinC', offerToken: 'a'.repeat(64), experiencePercent: 5, zenPercent: 5, dailyCoins: 10, dailyCoinType: 'GoblinPoints' }],
          pending: { operationId: '22222222-2222-4222-8222-222222222222', levelId: 1, days: 7, offerToken: 'a'.repeat(64), realm: 's6' },
          status: 'Pending',
          daily: { available: false, claimed: false },
        };
      },
      changed() {},
      error() {},
    });

    await vip.open();
    assert.ok(store.has('hnmo.vip.operation.ANN'), `Expected s6 operation storage key hnmo.vip.operation.ANN, keys=${[...store.keys()].join(',')}`);
    assert.equal(store.has('hnmo.vip.operation.classic.ANN'), false, 'Expected Classic realm storage key not to inherit s6 pending op');

    globalThis.location = new URL('https://host.test/account.html?season=classic');
    vip.reset();
    sent.length = 0;
    await vip.open();
    assert.equal(sent[0].body.realm, undefined, 'After reset() on realm switch, /portal/account/vip/state must not send previous s6 realm');
    assert.equal(sent[0].body.operationId, undefined, 'Pending s6 operation must not replay against Classic');
  } finally {
    globalThis.document = prevGlobals.document;
    globalThis.sessionStorage = prevGlobals.sessionStorage;
    globalThis.localStorage = prevGlobals.localStorage;
    globalThis.location = prevGlobals.location;
  }

  const pageSrc = readSrc('client/web/src/accountPage.ts');
  assert.match(pageSrc, /new AccountVip\([\s\S]*?realm:\s*\(\)\s*=>\s*getWebsitePortalSeason\(\)/, 'Expected accountPage to pass getWebsitePortalSeason to AccountVip');
  assert.match(pageSrc, /setWebsitePortalSeason\(id\);[\s\S]*?vip\.reset\(\);/, 'Expected accountRealmSwitcher click to call vip.reset()');
  assert.match(pageSrc, /vipEnabled\s*===\s*false/, 'Expected vipEnabled === false guard in accountPage.ts');
  assert.doesNotMatch(
    pageSrc,
    /const vipTab = document\.querySelector<HTMLElement>\('\[data-account-tab="vip"[\s\S]*?\n\s*void loadDashboardRealms\(\);\s*\n\s*translate\(\);/,
    'Expected VIP visibility to be filtered inside navigation/sections rather than only hiding vipTab before translate() rebuilds #accountNav and drawer',
  );
  assert.match(pageSrc, /function visibleAccountSections\(\)|filter\([\s\S]*?vipEnabled\s*===\s*false/, 'Expected section list filtering for desktop nav + mobile drawer + hash routing');
});

test('Bug 5 & 6: ?season= propagation in all 12 TS modules and bridge /website/mounts & /topup/* specs', async () => {
  for (const rel of [
    'client/web/src/accountStoredItemHistory.ts',
    'client/web/src/websiteInformation.ts',
    'client/web/src/topupPage.ts',
    'client/web/src/websiteServerGuide.ts',
    'client/web/src/websiteClassGuide.ts',
    'client/web/src/websiteEventGuide.ts',
    'client/web/src/websiteItemGuide.ts',
    'client/web/src/websiteCombatGuide.ts',
    'client/web/src/websiteItemHistory.ts',
    'client/web/src/websiteJewelHistory.ts',
    'client/web/src/websitePvpHistory.ts',
  ]) {
    const src = readSrc(rel);
    assert.match(src, /appendRequestedSeason|parseLaunchSeason/, `Expected season forwarding in ${rel}`);
  }

  const infoSrc = readSrc('client/web/src/websiteInformation.ts');
  assert.match(infoSrc, /appendRequestedSeason\(\s*['"]\/website\/content['"]\s*\)/);

  const storedSrc = readSrc('client/web/src/accountStoredItemHistory.ts');
  assert.match(storedSrc, /appendRequestedSeason\(/);

  const topupSrc = readSrc('client/web/src/topupPage.ts');
  assert.match(topupSrc, /appendRequestedSeason\(\s*['"]\/topup\/info['"]\s*\)/);
  assert.match(topupSrc, /appendRequestedSeason\(\s*['"]\/topup\/pending['"]\s*\)/);
  assert.match(topupSrc, /appendRequestedSeason\(\s*['"]\/topup\/status\?t=['"]/);

  const itemsSrc = readSrc('client/web/src/game/items.ts');
  assert.match(itemsSrc, /appendSeasonToUrl\(\s*['"]\/website\/items['"]\s*,\s*season\s*\)/);
});
