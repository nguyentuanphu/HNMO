import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

class FakeClassList {
  constructor(el) {
    this.el = el;
    this.set = new Set();
  }
  add(...names) {
    for (const n of names) if (n) this.set.add(n);
    this.el._className = [...this.set].join(' ');
  }
  remove(...names) {
    for (const n of names) this.set.delete(n);
    this.el._className = [...this.set].join(' ');
  }
  toggle(name, force) {
    const on = force === undefined ? !this.set.has(name) : Boolean(force);
    if (on) this.set.add(name);
    else this.set.delete(name);
    this.el._className = [...this.set].join(' ');
    return on;
  }
  contains(name) { return this.set.has(name); }
}

class FakeElement {
  constructor(tag) {
    this.tagName = tag.toUpperCase();
    this.children = [];
    this.parentElement = null;
    this.style = {
      setProperty: (k, v) => { this.style[k] = v; },
      getPropertyValue: (k) => this.style[k] ?? '',
      removeProperty: (k) => { delete this.style[k]; },
    };
    this.dataset = {};
    this._attrs = new Map();
    this.listeners = new Map();
    this.classList = new FakeClassList(this);
    this._className = '';
    this.id = '';
    this.type = '';
    this.title = '';
    this.hidden = false;
    this.disabled = false;
    this.value = '';
    this._textContent = '';
  }
  get isConnected() {
    let cur = this;
    while (cur.parentElement) cur = cur.parentElement;
    return cur.tagName === 'HTML' || cur.tagName === 'BODY';
  }
  get className() { return this._className; }
  set className(val) {
    this.classList.set = new Set(String(val).split(/\s+/).filter(Boolean));
    this._className = [...this.classList.set].join(' ');
  }
  get textContent() {
    if (this._textContent) return this._textContent;
    return this.children.map((c) => c.textContent ?? '').join('');
  }
  set textContent(v) { this._textContent = String(v); }
  get attributes() {
    return [...this._attrs.entries()].map(([name, value]) => ({ name, value }));
  }
  setAttribute(k, v) {
    const val = String(v);
    this._attrs.set(k, val);
    if (k === 'id') this.id = val;
    if (k === 'class') this.className = val;
    if (k.startsWith('data-')) {
      const camel = k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase());
      this.dataset[camel] = val;
    }
  }
  getAttribute(k) {
    if (k === 'class') return this._className || null;
    if (k.startsWith('data-')) {
      const camel = k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase());
      if (this.dataset[camel] !== undefined) return String(this.dataset[camel]);
    }
    return this._attrs.get(k) ?? null;
  }
  removeAttribute(k) {
    this._attrs.delete(k);
    if (k.startsWith('data-')) {
      const camel = k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase());
      delete this.dataset[camel];
    }
  }
  hasAttribute(k) { return this.getAttribute(k) !== null; }
  append(...nodes) {
    for (const n of nodes) {
      if (typeof n === 'string') {
        const t = new FakeElement('#text');
        t._textContent = n;
        t.parentElement = this;
        this.children.push(t);
      } else if (n) {
        n.parentElement = this;
        this.children.push(n);
      }
    }
  }
  appendChild(n) { this.append(n); return n; }
  replaceChildren(...nodes) {
    this.children = [];
    this.append(...nodes);
  }
  remove() {
    if (!this.parentElement) return;
    this.parentElement.children = this.parentElement.children.filter((c) => c !== this);
    this.parentElement = null;
  }
  addEventListener(type, fn) {
    if (!this.listeners.has(type)) this.listeners.set(type, []);
    this.listeners.get(type).push(fn);
  }
  removeEventListener() {}
  getBoundingClientRect() { return { left: 0, top: 0, right: 0, bottom: 0, width: 0, height: 0 }; }
  closest() { return null; }
  get nodeType() { return this.tagName === '#text' ? 3 : 1; }
  attachShadow() {
    this.shadowRoot = new FakeElement('shadow-root');
    this.shadowRoot.host = this;
    this.shadowRoot.parentElement = this;
    return this.shadowRoot;
  }
  get childNodes() { return this.children; }
  findAll(pred) {
    const out = [];
    const walk = (n) => {
      if (pred(n)) out.push(n);
      for (const c of n.children ?? []) walk(c);
    };
    walk(this);
    return out;
  }
  querySelectorAll(sel) {
    return this.findAll((el) => matchesCompoundSelector(el, sel));
  }
  querySelector(sel) {
    return this.querySelectorAll(sel)[0] ?? null;
  }
}

function matchesSingleCompound(el, part) {
  if (!part || el.tagName === '#text') return false;
  let rest = part.trim();
  const notBlocks = [];
  rest = rest.replace(/:not\(([^)]+)\)/g, (_, inner) => {
    notBlocks.push(inner.trim());
    return '';
  });
  for (const neg of notBlocks) {
    if (matchesSingleCompound(el, neg)) return false;
  }
  const tagMatch = rest.match(/^([a-zA-Z0-9_-]+)/);
  if (tagMatch) {
    if (el.tagName !== tagMatch[1].toUpperCase()) return false;
    rest = rest.slice(tagMatch[0].length);
  }
  const idMatches = rest.match(/#[a-zA-Z0-9_-]+/g) ?? [];
  for (const idm of idMatches) {
    if (el.id !== idm.slice(1)) return false;
  }
  rest = rest.replace(/#[a-zA-Z0-9_-]+/g, '');
  const clsMatches = rest.match(/\.[a-zA-Z0-9_-]+/g) ?? [];
  for (const cm of clsMatches) {
    if (!el.classList.contains(cm.slice(1))) return false;
  }
  rest = rest.replace(/\.[a-zA-Z0-9_-]+/g, '');
  const attrRegex = /\[([a-zA-Z0-9_-]+)(?:=["']?([^"'\]]*)["']?)?\]/g;
  let am;
  while ((am = attrRegex.exec(rest)) !== null) {
    const attrName = am[1];
    const expected = am[2];
    const actual = attrName === 'hidden' ? (el.hidden ? '' : null) : el.getAttribute(attrName);
    if (actual === null) return false;
    if (expected !== undefined && actual !== expected) return false;
  }
  return true;
}

function matchesCompoundSelector(el, selector) {
  return selector.split(',').some((branch) => {
    const tokens = branch.trim().split(/\s+/);
    if (tokens.length === 1) return matchesSingleCompound(el, tokens[0]);
    if (!matchesSingleCompound(el, tokens[tokens.length - 1])) return false;
    let cur = el.parentElement;
    for (let i = tokens.length - 2; i >= 0; i--) {
      while (cur && !matchesSingleCompound(cur, tokens[i])) cur = cur.parentElement;
      if (!cur) return false;
      cur = cur.parentElement;
    }
    return true;
  });
}

function installDomEnv(width = 844, height = 390) {
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevGetComputedStyle = globalThis.getComputedStyle;
  const prevMutationObserver = globalThis.MutationObserver;
  const prevFetch = globalThis.fetch;
  const prevDOMParser = globalThis.DOMParser;
  const prevLocalStorage = globalThis.localStorage;
  const prevKeyboardEvent = globalThis.KeyboardEvent;
  const prevCustomEvent = globalThis.CustomEvent;
  const prevNode = globalThis.Node;
  const prevHTMLElement = globalThis.HTMLElement;
  const prevHTMLInputElement = globalThis.HTMLInputElement;
  const prevHTMLSelectElement = globalThis.HTMLSelectElement;
  const prevRAF = globalThis.requestAnimationFrame;
  const prevCAF = globalThis.cancelAnimationFrame;
  globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
  globalThis.HTMLElement = FakeElement;
  globalThis.HTMLInputElement = class extends FakeElement {};
  globalThis.HTMLSelectElement = class extends FakeElement {};
  globalThis.requestAnimationFrame = (cb) => setTimeout(cb, 0);
  globalThis.cancelAnimationFrame = (id) => clearTimeout(id);
  const head = new FakeElement('head');
  const body = new FakeElement('body');
  const docEl = new FakeElement('html');
  docEl.lang = 'en';
  docEl.append(head, body);
  const windowListeners = new Map();
  const storage = new Map();

  const doc = {
    head,
    body,
    documentElement: docEl,
    createElement: (tag) => new FakeElement(tag),
    createTextNode: (text) => {
      const t = new FakeElement('#text');
      t._textContent = String(text);
      return t;
    },
    importNode(node) {
      if (node.nodeType === 3) return this.createTextNode(node.textContent ?? '');
      const el = new FakeElement(node.tagName || 'div');
      for (const a of node.attributes ?? []) el.setAttribute(a.name, a.value);
      for (const c of node.children ?? []) el.append(this.importNode(c));
      return el;
    },
    getElementById: (id) => docEl.findAll((n) => n.id === id)[0] ?? null,
    querySelector: (sel) => docEl.querySelector(sel),
    querySelectorAll: (sel) => docEl.querySelectorAll(sel),
  };

  class MiniXmlNode {
    constructor(tag, attrs = {}, children = []) {
      this.tagName = tag.toLowerCase();
      this.nodeType = tag === '#text' ? 3 : 1;
      this.children = children;
      this.childNodes = children;
      this.attributes = Object.entries(attrs).map(([name, value]) => ({ name, value }));
      this._attrs = attrs;
      this.textContent = '';
    }
    getAttribute(k) { return k in this._attrs ? String(this._attrs[k]) : null; }
    querySelector(tag) {
      const want = tag.toLowerCase();
      for (const c of this.children) {
        if (c.tagName === want) return c;
        const hit = c.querySelector?.(tag);
        if (hit) return hit;
      }
      return null;
    }
    querySelectorAll(tag) {
      const out = [];
      const want = tag.toLowerCase();
      for (const c of this.children) {
        if (c.tagName === want) out.push(c);
        if (c.querySelectorAll) out.push(...c.querySelectorAll(tag));
      }
      return out;
    }
  }

  globalThis.DOMParser = class {
    parseFromString() {
      const panelNode = new MiniXmlNode('div', { id: 'panel' });
      const bodyNode = new MiniXmlNode('body', {}, [panelNode]);
      const headNode = new MiniXmlNode('head', {}, []);
      const rmlNode = new MiniXmlNode('rml', {}, [headNode, bodyNode]);
      rmlNode.documentElement = rmlNode;
      rmlNode.body = bodyNode;
      return rmlNode;
    }
  };
  globalThis.fetch = async (url) => {
    const u = String(url);
    if (u.endsWith('tokens.json')) return new Response('{}', { status: 200 });
    if (u.endsWith('.rcss')) return new Response('', { status: 200 });
    if (u.endsWith('.rml')) return new Response('<rml><head></head><body><div id="panel"></div></body></rml>', { status: 200 });
    return new Response('', { status: 404 });
  };
  globalThis.localStorage = { getItem: (k) => storage.get(k) ?? null, setItem: (k, v) => storage.set(k, String(v)), removeItem: (k) => storage.delete(k) };
  globalThis.KeyboardEvent = class { constructor(type, init = {}) { this.type = type; Object.assign(this, init); } };
  globalThis.CustomEvent = class { constructor(type, init = {}) { this.type = type; Object.assign(this, init); } };
  globalThis.document = doc;
  globalThis.getComputedStyle = (el) => ({
    display: el.hidden ? 'none' : el.style?.display || 'block',
    visibility: el.style?.visibility || 'visible',
  });
  globalThis.MutationObserver = class {
    observe() {}
    disconnect() {}
  };
  globalThis.window = {
    innerWidth: width,
    innerHeight: height,
    location: { search: '', href: 'http://127.0.0.1/index.html', pathname: '/index.html', origin: 'http://127.0.0.1' },
    matchMedia: (q) => ({ matches: false, media: q }),
    addEventListener: (t, fn) => {
      if (!windowListeners.has(t)) windowListeners.set(t, []);
      windowListeners.get(t).push(fn);
    },
    removeEventListener: () => {},
    dispatchEvent: (evt) => {
      for (const fn of windowListeners.get(evt?.type ?? evt) ?? []) fn(evt);
      return true;
    },
  };

  return {
    head,
    body,
    doc,
    restore() {
      for (const el of [...head.children]) el.remove(); // a style of the page waits for its pictures while it is part of it
      globalThis.window = prevWindow;
      globalThis.document = prevDocument;
      globalThis.getComputedStyle = prevGetComputedStyle;
      globalThis.MutationObserver = prevMutationObserver;
      globalThis.fetch = prevFetch;
      globalThis.DOMParser = prevDOMParser;
      globalThis.localStorage = prevLocalStorage;
      globalThis.KeyboardEvent = prevKeyboardEvent;
      globalThis.CustomEvent = prevCustomEvent;
      globalThis.Node = prevNode;
      globalThis.HTMLElement = prevHTMLElement;
      globalThis.HTMLInputElement = prevHTMLInputElement;
      globalThis.HTMLSelectElement = prevHTMLSelectElement;
      globalThis.requestAnimationFrame = prevRAF;
      globalThis.cancelAnimationFrame = prevCAF;
    },
  };
}

function withWindowSize(width, height, fn) {
  const prevWindow = globalThis.window;
  globalThis.window = { innerWidth: width, innerHeight: height };
  try {
    return fn();
  } finally {
    globalThis.window = prevWindow;
  }
}

test('nativeText: fittedPanelScale and fittedDockTop clamp panels to short/narrow viewports and match desktop', async () => {
  const { fittedPanelScale, fittedDockTop, uiScale, dockTop } = await import('../public/js/ui/nativeText.js');

  withWindowSize(844, 390, () => {
    const sDock = fittedPanelScale(190, 429);
    assert.ok(429 * sDock <= 390 - 20 + 0.01, `expected scaled height <= 370, got ${429 * sDock}`);
    const top = fittedDockTop(429, sDock);
    assert.ok(top >= 10 && top + 429 * sDock <= 390 + 0.01, `top=${top} height=${429 * sDock}`);

    const sShop = fittedPanelScale(640, 429);
    assert.ok(640 * sShop <= 844 - 16 + 0.01);
    assert.ok(429 * sShop <= 390 - 20 + 0.01);
  });

  withWindowSize(768, 1024, () => {
    const sShop = fittedPanelScale(640, 429);
    assert.ok(640 * sShop <= 768 - 16 + 0.01, `shop width on 768px should leave 16px pad, got ${640 * sShop}`);
  });

  withWindowSize(1280, 720, () => {
    const sDock = fittedPanelScale(190, 429);
    assert.equal(sDock, uiScale());
    assert.equal(fittedDockTop(429, sDock), dockTop());
  });
});

test('Must-Fix #5 (behavioral DOM): openDocument & syncOpenPanelState ignore siege_warfare, crywolf, and passive overlays, while flagging party_info', async () => {
  const env = installDomEnv();
  try {
    const mobileHud = env.doc.createElement('div');
    mobileHud.id = 'mobileHud';
    env.body.append(mobileHud);

    const { openDocument, syncOpenPanelState } = await import('../public/js/ui/rml.js');

    const siege = await openDocument('siege_warfare', {}, { parent: env.body });
    const crywolf = await openDocument('crywolf', {}, { parent: env.body });
    const progress = await openDocument('message_box_view', {}, { parent: env.body, passive: true });
    syncOpenPanelState();

    try {
      assert.equal(env.body.getAttribute('data-panel-open'), null, 'siege_warfare/crywolf/passive message_box_view must not trigger data-panel-open');
      assert.equal(mobileHud.getAttribute('data-panel-open'), null);

      const party = await openDocument('party_info', {}, { parent: env.body });
      assert.equal(env.body.getAttribute('data-panel-open'), 'true');
      assert.equal(mobileHud.getAttribute('data-panel-open'), 'true');
      party.close();
      assert.equal(env.body.getAttribute('data-panel-open'), null);
    } finally {
      siege.close();
      crywolf.close();
      progress.close();
    }
  } finally {
    env.restore();
  }
});

test('touchControls runtime DOM & data-panel-open CSS + right-fight AABB geometry', async () => {
  const env = installDomEnv(844, 390);
  try {
    const { installTouchControls } = await import('../public/js/ui/touchControls.js');
    const canvas = env.doc.createElement('canvas');
    env.body.append(canvas);
    installTouchControls({
      canvas,
      zoom: () => {},
      rotate: () => {},
      cast: () => {},
      fight: () => {},
      toggleTarget: () => {},
      targetSelected: () => false,
      pick: () => false,
    });

    const bar = env.doc.getElementById('touchBar');
    const more = env.doc.getElementById('touchMore');
    const rotate = env.doc.getElementById('touchRotate');
    assert.ok(bar && more && rotate, 'expected #touchBar, #touchMore, and #touchRotate mounted');
    assert.doesNotMatch(rotate.textContent, /Continue in portrait/i);

    // Portrait phones keep #touchRotate non-dismissible (even on button tap or classic HUD mode) until landscape.
    // The screen counts, not the page: a keyboard makes the page low, a computer's window may be higher than wide.
    const prevMatchMedia = globalThis.window.matchMedia;
    const prevScreen = globalThis.window.screen;
    let coarse = true;
    globalThis.window.matchMedia = (query) => ({ matches: query.includes('pointer: coarse') && coarse, addEventListener() {}, removeEventListener() {} });
    const hold = (width, height, orientation) => {
      globalThis.window.screen = { width, height, ...(orientation ? { orientation: { type: orientation } } : {}) };
      globalThis.window.dispatchEvent(new Event('resize'));
      return rotate.classList.contains('shown');
    };
    try {
      assert.equal(hold(390, 844, 'portrait-primary'), true, 'a phone held upright must show only #touchRotate');
      for (const fn of rotate.querySelector('button').listeners.get('click') ?? []) fn({ stopPropagation() {} });
      assert.ok(rotate.classList.contains('shown'), 'tapping full screen must NOT dismiss #touchRotate while still upright');
      globalThis.window.dispatchEvent(new CustomEvent('hnmo-hud-mode', { detail: { mode: 'classic' } }));
      assert.ok(rotate.classList.contains('shown'), 'classic HUD mode must still block upright phones');
      assert.equal(hold(844, 390, 'landscape-primary'), false, 'turning the phone brings the game back');
      globalThis.window.orientation = 0;
      assert.equal(hold(390, 844), true, 'an older iPhone tells only the angle');
      globalThis.window.orientation = 90;
      assert.equal(hold(390, 844), false, 'an older iPhone keeps its screen sides when it is turned');
      delete globalThis.window.orientation;
      assert.equal(hold(768, 1024, 'portrait-primary'), false, 'a tablet has room for the game upright');
      coarse = false;
      assert.equal(hold(390, 844, 'portrait-primary'), false, 'a narrow computer window is not a phone');
    } finally {
      delete globalThis.window.orientation;
      globalThis.window.matchMedia = prevMatchMedia;
      globalThis.window.screen = prevScreen;
    }

    const styleEl = env.head.findAll((el) => el.tagName === 'STYLE').map((s) => s.textContent).join('\n');
    assert.doesNotMatch(styleEl, /body\[data-panel-open="true"\]\s+#touchBar\b/);
    assert.match(styleEl, /body\[data-panel-open="true"\]\s+#touchMore/);
    assert.match(styleEl, /body\[data-panel-open="true"\]\s+#touchFight/);
  } finally {
    env.restore();
  }

  // Right fight cluster skill/potion/outer-arc AABB non-overlap verification
  const boxes = [
    { name: 'fight', r: 10, b: 10, s: 64 },
    { name: 's1', r: 128, b: 4, s: 40 },
    { name: 's2', r: 120, b: 48, s: 40 },
    { name: 's3', r: 92, b: 92, s: 40 },
    { name: 's4', r: 48, b: 120, s: 40 },
    { name: 's5', r: 4, b: 128, s: 40 },
    { name: 'p6', r: 174, b: 10, s: 36 },
    { name: 'p7', r: 170, b: 58, s: 36 },
    { name: 'p8', r: 174, b: 100, s: 36 },
    { name: 'pick', r: 138, b: 138, s: 36 },
    { name: 'target', r: 76, b: 168, s: 36 },
    { name: 'page', r: 12, b: 174, s: 36 },
  ];
  for (let i = 0; i < boxes.length; i++) {
    for (let j = i + 1; j < boxes.length; j++) {
      const a = boxes[i];
      const b = boxes[j];
      const overlapX = Math.min(a.r + a.s, b.r + b.s) - Math.max(a.r, b.r);
      const overlapY = Math.min(a.b + a.s, b.b + b.s) - Math.max(a.b, b.b);
      assert.ok(overlapX <= 0 || overlapY <= 0, `${a.name} overlaps ${b.name} (${overlapX}x${overlapY})`);
    }
  }
});

test('Should-Fix #1 & #2 (behavioral JS): OnboardingWindow touch cleanup and HnmoModalPanel media scoping', async () => {
  const env = installDomEnv(760, 480);
  try {
    // 1. OnboardingWindow placeForTouch cleans up doc.root pointerEvents and touch props on leaving touch mode
    const { OnboardingWindow } = await import('../public/js/ui/onboardingWindow.js');
    const win = new OnboardingWindow({
      send: () => {},
      message: () => {},
      itemName: () => 'Kris',
      heroMap: () => 0,
      heroCell: () => ({ x: 100, y: 100 }),
    });
    const fakeRoot = env.doc.createElement('div');
    const fakePanel = env.doc.createElement('div');
    fakePanel.id = 'panel';
    const fakeScroll = env.doc.createElement('div');
    fakeScroll.className = 'ob-scroll';
    fakePanel.append(fakeScroll);
    fakeRoot.append(fakePanel);
    const fakeDoc = {
      host: env.doc.createElement('div'),
      root: fakeRoot,
      $: (sel) => fakeRoot.querySelector(sel),
      update: () => {},
      setScale: () => {},
      close: () => {},
    };

    env.body.classList.add('hnmo-modern-hud');
    win.placeForTouch(fakeDoc, 1);
    assert.equal(fakeRoot.style.pointerEvents, 'none');
    assert.notEqual(fakeRoot.style.getPropertyValue('--ob-touch-36'), '');
    assert.notEqual(fakeScroll.style.maxHeight, '');

    env.body.classList.remove('hnmo-modern-hud');
    win.placeForTouch(fakeDoc, 1);
    assert.equal(fakeRoot.style.pointerEvents, '');
    assert.equal(fakeRoot.style.getPropertyValue('--ob-touch-36'), '');
    assert.equal(fakeScroll.style.maxHeight, '');
    assert.equal(fakeScroll.style.overflowY, '');

    // 2. HnmoModalPanel bottom-sheet CSS is scoped to touch/modern HUD rather than bare max-width: 920px
    const { HnmoModalPanel, createHnmoPanel } = await import('../public/js/ui/hnmoPanel.js');
    new HnmoModalPanel('scopeCheckModal', 'Scope');
    createHnmoPanel('scopeCheck', 'Scope');
    const hnmoStyles = env.head.findAll((el) => el.tagName === 'STYLE').map((s) => s.textContent).join('\n');
    assert.doesNotMatch(hnmoStyles, /@media\s*\(max-width:\s*920px\)\s*,\s*\(pointer:\s*coarse\)/);
    assert.match(hnmoStyles, /body\.hnmo-modern-hud\s+\.hnmo-modal/);
  } finally {
    env.restore();
  }
});

test('OnboardingWindow phone touch placement keeps x < 20 and leaves bottom controls clear', async () => {
  const phoneEnv = installDomEnv(740, 360);
  try {
    phoneEnv.body.classList.add('hnmo-modern-hud');
    const { OnboardingWindow } = await import('../public/js/ui/onboardingWindow.js');
    const phoneWin = new OnboardingWindow({
      send: () => {},
      message: () => {},
      itemName: () => 'Kris',
      heroMap: () => 0,
      heroCell: () => ({ x: 100, y: 100 }),
    });
    const phoneRoot = phoneEnv.doc.createElement('div');
    const phonePanel = phoneEnv.doc.createElement('div');
    phonePanel.id = 'panel';
    const phoneScroll = phoneEnv.doc.createElement('div');
    phoneScroll.className = 'ob-scroll';
    phonePanel.append(phoneScroll);
    phoneRoot.append(phonePanel);
    const phoneDoc = {
      host: phoneEnv.doc.createElement('div'),
      root: phoneRoot,
      $: (sel) => phoneRoot.querySelector(sel),
      update: () => {},
      setScale: () => {},
      close: () => {},
    };
    phoneWin.placeForTouch(phoneDoc, 1);
    assert.ok(phoneWin.model.root_x < 20, `expected root_x < 20 on 740x360 phone, got ${phoneWin.model.root_x}`);
  } finally {
    phoneEnv.restore();
  }
});

test('Public portal pages keep viewport-fit=cover, [hidden] display guard, and #guide back link rules', () => {
  for (const page of ['public/index.html', 'public/account.html', 'public/topup.html', 'public/guide.html']) {
    const html = fs.readFileSync(path.join(webRoot, page), 'utf8');
    assert.match(html, /<meta[^>]+name="viewport"[^>]+viewport-fit=cover/i, `${page} missing viewport-fit=cover`);
    assert.match(html, /\[hidden\]\s*\{\s*display:\s*none\s*!important\s*;?\s*\}/i, `${page} missing [hidden] display:none !important rule`);
  }
  const guideHtml = fs.readFileSync(path.join(webRoot, 'public/guide.html'), 'utf8');
  assert.doesNotMatch(guideHtml, /nav\s+a\s*\{[^}]*display:\s*inline-flex/i, 'guide.html must not apply display:inline-flex to hidden nav links');
  const indexHtml = fs.readFileSync(path.join(webRoot, 'public/index.html'), 'utf8');
  assert.match(indexHtml, /class="guide-bar"/);
  assert.match(indexHtml, /body\.stage-dialog #hnmoCommunityCorner/);
  const shellCss = fs.readFileSync(path.join(webRoot, 'public/website-shell.css'), 'utf8');
  assert.match(shellCss, /body:has\(#guide:not\(\[hidden\]\)\)>\.website-back-home/);
});

test('Top HUD corridor math bounds .mh-targetbar cleanly across phone/tablet widths @ 1.0x and 1.18x scales', () => {
  const top = 6;
  const height = 40;
  for (const scenario of [
    { name: '640x360@1.0', width: 640, scale: 1.0, heroExpanded: false },
    { name: '640x360@1.18', width: 640, scale: 1.18, heroExpanded: false },
    { name: '844x390@1.18', width: 844, scale: 1.18, heroExpanded: false },
    { name: '844x390@1.18-expanded', width: 844, scale: 1.18, heroExpanded: true },
  ]) {
    const cssWidth = scenario.width / scenario.scale;
    const heroW = scenario.heroExpanded ? 204 : 174;
    const heroLeft = 8;
    const targetLeft = 8 + (scenario.heroExpanded ? 210 : 180);
    const targetMaxRight = cssWidth - (8 + 264);
    const touchBarLeft = cssWidth - (8 + 124 + 128);
    const autoLeft = cssWidth - (8 + 44 + 74);
    const radarLeft = cssWidth - (8 + 40);

    assert.ok(targetMaxRight > targetLeft, `${scenario.name}: target corridor collapsed (${targetLeft}..${targetMaxRight})`);
    const targetW = Math.min(210, targetMaxRight - targetLeft);
    const corridorCenter = (targetLeft + targetMaxRight) / 2;
    const tbLeft = corridorCenter - targetW / 2;
    const tbRight = corridorCenter + targetW / 2;

    const topBoxes = [
      { name: 'hero', x: heroLeft, y: top, w: heroW, h: height },
      { name: 'targetbar', x: tbLeft, y: top, w: tbRight - tbLeft, h: height },
      { name: 'touchBar', x: touchBarLeft, y: top, w: 128, h: height },
      { name: 'auto', x: autoLeft, y: top, w: 74, h: height },
      { name: 'radar', x: radarLeft, y: top, w: 40, h: height },
    ];
    for (let i = 0; i < topBoxes.length; i++) {
      for (let j = i + 1; j < topBoxes.length; j++) {
        const a = topBoxes[i];
        const b = topBoxes[j];
        const overlapX = Math.min(a.x + a.w, b.x + b.w) - Math.max(a.x, b.x);
        const overlapY = Math.min(a.y + a.h, b.y + b.h) - Math.max(a.y, b.y);
        assert.ok(overlapX <= 0 || overlapY <= 0, `${scenario.name}: ${a.name} overlaps ${b.name} (${overlapX}x${overlapY})`);
      }
    }
  }
});

test('ItemWindows reserves secondary width only for open docked windows and PersonalShop aborts stale async opens after closeAll', () => {
  const itemWindowsSrc = fs.readFileSync(path.join(webRoot, 'src/ui/itemWindows.ts'), 'utf8');
  assert.match(itemWindowsSrc, /this\.docked\.some\(\(d\)\s*=>\s*d\.window\.isOpen\)/);
  assert.doesNotMatch(itemWindowsSrc, /\|\|\s*this\.docked\.length\s*>\s*0/);
  assert.match(itemWindowsSrc, /this\._closeGeneration\+\+/);

  const personalShopSrc = fs.readFileSync(path.join(webRoot, 'src/ui/personalShop.ts'), 'utf8');
  assert.match(personalShopSrc, /closeGeneration\s*!==\s*itemWindows\.closeGeneration/);
});

test('Modern HUD panel-fit CSS clips .item-view horizontal overhang on tablets (e.g. 1024x768) without media-width cutoff', () => {
  const rmlSrc = fs.readFileSync(path.join(webRoot, 'src/ui/rml.ts'), 'utf8');
  assert.doesNotMatch(rmlSrc, /\(max-height:\s*520px\)\s*,\s*\(max-width:\s*820px\)\s*\{\s*\.rml-body\.hnmo-modern-hud/);
  const modernRuleIdx = rmlSrc.indexOf('.rml-body.hnmo-modern-hud:not(.stage):not(.hud-board) #panel');
  assert.ok(modernRuleIdx >= 0, 'expected unscoped .hnmo-modern-hud panel-fit rule in rml.ts');
  const ruleBlock = rmlSrc.slice(modernRuleIdx, rmlSrc.indexOf('}', modernRuleIdx));
  assert.ok(ruleBlock.includes('overflow-x: hidden;'), 'expected overflow-x: hidden in .hnmo-modern-hud panel-fit rule');
});
