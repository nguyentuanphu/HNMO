import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const srcRoot = path.resolve(here, '../src');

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
    this.attrs = new Map();
    this.listeners = new Map();
    this.classList = new FakeClassList(this);
    this._className = '';
    this.id = '';
    this.type = '';
    this.title = '';
    this.hidden = false;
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
  setAttribute(k, v) {
    const val = String(v);
    this.attrs.set(k, val);
    if (k === 'id') this.id = val;
    if (k === 'class') this.className = val;
  }
  getAttribute(k) {
    if (k === 'class') return this._className || null;
    return this.attrs.get(k) ?? null;
  }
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
  click() {
    for (const fn of this.listeners.get('click') ?? []) {
      fn({ stopPropagation() {}, preventDefault() {} });
    }
  }
  findAll(pred) {
    const out = [];
    const walk = (n) => {
      if (pred(n)) out.push(n);
      for (const c of n.children ?? []) walk(c);
    };
    walk(this);
    return out;
  }
  querySelector(sel) {
    return this.querySelectorAll(sel)[0] ?? null;
  }
  querySelectorAll(sel) {
    return this.findAll((el) => matchesSelectorList(el, sel));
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
  for (const idm of idMatches) if (el.id !== idm.slice(1)) return false;
  rest = rest.replace(/#[a-zA-Z0-9_-]+/g, '');
  const clsMatches = rest.match(/\.[a-zA-Z0-9_-]+/g) ?? [];
  for (const cm of clsMatches) if (!el.classList.contains(cm.slice(1))) return false;
  rest = rest.replace(/\.[a-zA-Z0-9_-]+/g, '');
  const attrRegex = /\[([a-zA-Z0-9_-]+)\]/g;
  let am;
  while ((am = attrRegex.exec(rest)) !== null) {
    const attrName = am[1];
    const actual = attrName === 'hidden' ? (el.hidden ? '' : null) : el.getAttribute(attrName);
    if (actual === null) return false;
  }
  return true;
}

function matchesSelectorList(el, selector) {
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

function installLobbyDomEnv(language = 'en') {
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevLocalStorage = globalThis.localStorage;
  const prevMutationObserver = globalThis.MutationObserver;
  const prevKeyboardEvent = globalThis.KeyboardEvent;
  const prevCustomEvent = globalThis.CustomEvent;
  const prevNavigator = globalThis.navigator;

  const docEl = new FakeElement('html');
  docEl.lang = language;
  const head = new FakeElement('head');
  const body = new FakeElement('body');
  docEl.append(head, body);

  const canvas = new FakeElement('canvas');
  canvas.id = 'view';
  const login = new FakeElement('div');
  login.id = 'login';
  const servers = new FakeElement('div');
  servers.id = 'servers';
  servers.hidden = true;
  const characters = new FakeElement('div');
  characters.id = 'characters';
  characters.hidden = true;
  login.append(servers, characters);
  const loading = new FakeElement('div');
  loading.id = 'loading';
  const hud = new FakeElement('div');
  hud.id = 'hud';
  hud.hidden = true;
  body.append(canvas, login, loading, hud);

  const storage = new Map();
  if (language === 'vi') storage.set('hnmo.language', 'vi');

  const winListeners = new Map();
  globalThis.localStorage = {
    getItem: (k) => storage.get(k) ?? null,
    setItem: (k, v) => { storage.set(k, String(v)); },
    removeItem: (k) => { storage.delete(k); },
  };
  globalThis.MutationObserver = class {
    observe() {}
    disconnect() {}
  };
  globalThis.KeyboardEvent = class { constructor(type, init = {}) { this.type = type; Object.assign(this, init); } };
  globalThis.CustomEvent = class { constructor(type, init = {}) { this.type = type; Object.assign(this, init); } };
  Object.defineProperty(globalThis, 'navigator', {
    value: { userAgent: 'Safari/18.0', standalone: false },
    configurable: true,
  });

  const doc = {
    head,
    body,
    documentElement: docEl,
    createElement: (tag) => new FakeElement(tag),
    getElementById: (id) => docEl.findAll((el) => el.id === id)[0] ?? null,
    querySelector: (sel) => docEl.querySelector(sel),
    querySelectorAll: (sel) => docEl.querySelectorAll(sel),
  };
  globalThis.document = doc;
  globalThis.window = {
    innerWidth: 1280,
    innerHeight: 800,
    screen: { width: 1280, height: 800 },
    matchMedia: () => ({ matches: false, addEventListener() {}, removeEventListener() {} }),
    addEventListener: (type, fn) => {
      if (!winListeners.has(type)) winListeners.set(type, []);
      winListeners.get(type).push(fn);
    },
    removeEventListener: (type, fn) => {
      const list = winListeners.get(type);
      if (list) winListeners.set(type, list.filter((f) => f !== fn));
    },
    dispatchEvent: (ev) => {
      for (const fn of [...(winListeners.get(ev.type) ?? [])]) fn(ev);
      return true;
    },
  };

  return {
    doc,
    body,
    canvas,
    login,
    servers,
    characters,
    loading,
    hud,
    storage,
    restore() {
      for (const el of [...head.children]) el.remove();
      globalThis.window = prevWindow;
      globalThis.document = prevDocument;
      globalThis.localStorage = prevLocalStorage;
      globalThis.MutationObserver = prevMutationObserver;
      globalThis.KeyboardEvent = prevKeyboardEvent;
      globalThis.CustomEvent = prevCustomEvent;
      Object.defineProperty(globalThis, 'navigator', { value: prevNavigator, configurable: true });
    },
  };
}

function makeBeforeInstallPromptEvent() {
  let defaultPrevented = false;
  let promptCalls = 0;
  return {
    type: 'beforeinstallprompt',
    preventDefault() { defaultPrevented = true; },
    get defaultPrevented() { return defaultPrevented; },
    get promptCalls() { return promptCalls; },
    async prompt() { promptCalls++; },
  };
}

test('installAutoErrorReports skips webgl auto-report when onContextLost returns false and reports otherwise', async () => {
  const prevWindow = globalThis.window;
  const prevNav = globalThis.navigator;
  const listeners = new Map();
  globalThis.window = {
    addEventListener: (type, fn) => {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    localStorage: { getItem: () => null, setItem() {}, removeItem() {} },
    sessionStorage: { getItem: () => '[]', setItem() {}, removeItem() {} },
  };
  Object.defineProperty(globalThis, 'navigator', { value: { userAgent: 'Version/18.0 Safari/605.1.15' }, configurable: true });

  const { installAutoErrorReports, setPreAuthAutoErrorSender } = await import('../public/js/autoErrors.js');
  const sent = [];
  let suppress = true;
  try {
    setPreAuthAutoErrorSender((json) => sent.push(JSON.parse(json)));
    installAutoErrorReports(() => (suppress ? false : undefined));
    const webglListeners = listeners.get('webglcontextlost') ?? [];
    assert.equal(webglListeners.length, 1);

    webglListeners[0]({ type: 'webglcontextlost' });
    assert.equal(sent.length, 0, 'suppressed startup context-loss must not send duplicate webgl error report');

    suppress = false;
    webglListeners[0]({ type: 'webglcontextlost' });
    assert.equal(sent.length, 1, 'runtime context-loss must report when not suppressed');
    assert.equal(sent[0].kind, 'webgl');
  } finally {
    setPreAuthAutoErrorSender(null);
    globalThis.window = prevWindow;
    Object.defineProperty(globalThis, 'navigator', { value: prevNav, configurable: true });
  }
});

test('beforeinstallprompt is captured early and #touchInstall waits until lobby, clears #quickPlay, and hides on world loading/gameplay', async () => {
  const env = installLobbyDomEnv('en');
  try {
    const { installTouchControls, LOBBY_STATE_EVENT } = await import('../public/js/ui/touchControls.js');
    installTouchControls({ canvas: env.canvas, zoom: () => {}, rotate: () => {}, cast: () => {}, fight: () => false });
    const notify = () => globalThis.window.dispatchEvent(new Event(LOBBY_STATE_EVENT));

    // 1. Login screen: beforeinstallprompt captured cleanly, banner stays unmounted over #loading.
    const promptEv = makeBeforeInstallPromptEvent();
    globalThis.window.dispatchEvent(promptEv);
    assert.equal(promptEv.defaultPrevented, true, 'beforeinstallprompt must still be captured early');
    assert.equal(env.doc.getElementById('touchInstall'), null, 'must not show on login screen');

    // 2. World 74 loading: stage-pending + loading-bar -> banner stays unmounted (must not cover LoadingProgress).
    env.servers.hidden = false;
    env.body.classList.add('stage-pending', 'loading-bar');
    notify();
    assert.equal(env.doc.getElementById('touchInstall'), null, 'must not show while World 74 loading bar is open');

    // 3. World 74 400ms linger: stage-world added while loading-bar still open -> still waits.
    env.body.classList.remove('stage-pending');
    env.body.classList.add('stage-world');
    notify();
    assert.equal(env.doc.getElementById('touchInstall'), null, 'must wait until loading-bar closes');

    // 4. Server-select lobby reached: loading-bar closes -> #touchInstall appears cleanly!
    env.body.classList.remove('loading-bar');
    notify();
    let hint = env.doc.getElementById('touchInstall');
    assert.ok(hint, 'must show once player reaches 3D lobby');
    assert.match(hint.textContent, /Put HNMO on your home screen/);
    assert.equal(hint.classList.contains('corner'), false);

    // 5. Quick Play button at bottom-center shifts #touchInstall to corner so they do not collide.
    const qp = env.doc.createElement('button');
    qp.id = 'quickPlay';
    env.servers.append(qp);
    notify();
    assert.equal(hint.classList.contains('corner'), true);

    // 6. Character-select lobby across all 4 seasons (s6, s9, arena, classic): stays cleanly centered when #quickPlay closes.
    qp.remove();
    env.servers.hidden = true;
    env.characters.hidden = false;
    env.body.classList.add('character-stage');
    for (const seasonCls of ['hnmo-season-s6', 'hnmo-season-s9', 'hnmo-season-arena', 'hnmo-classic-realm']) {
      env.body.classList.add(seasonCls);
      notify();
      hint = env.doc.getElementById('touchInstall');
      assert.ok(hint, `expected #touchInstall in character lobby (${seasonCls})`);
      assert.equal(hint.classList.contains('corner'), false);
      env.body.classList.remove(seasonCls);
    }

    // 7. Create/Delete dialog hides banner temporarily, then returns when dialog closes.
    env.body.classList.add('stage-dialog');
    notify();
    assert.equal(env.doc.getElementById('touchInstall'), null);
    env.body.classList.remove('stage-dialog');
    notify();
    assert.ok(env.doc.getElementById('touchInstall'));

    // 8. Entering game world loading screen hides banner immediately.
    env.body.classList.remove('stage-world', 'character-stage');
    env.characters.hidden = true;
    env.body.classList.add('loading-bar');
    const loadingScreen = env.doc.createElement('div');
    loadingScreen.className = 'loading-screen';
    env.body.append(loadingScreen);
    notify();
    assert.equal(env.doc.getElementById('touchInstall'), null, 'must hide during game world loading');

    // 9. Entering world gameplay keeps banner hidden.
    loadingScreen.remove();
    env.body.classList.remove('loading-bar');
    env.body.classList.add('ready');
    env.hud.hidden = false;
    notify();
    assert.equal(env.doc.getElementById('touchInstall'), null, 'must not overlap in-world HUD');
  } finally {
    env.restore();
  }
});

test('Vietnamese localization, Install/Close persistence, appinstalled cleanup, and plain-screens fallback', async () => {
  const env = installLobbyDomEnv('vi');
  try {
    const { installTouchControls, LOBBY_STATE_EVENT } = await import('../public/js/ui/touchControls.js');
    installTouchControls({ canvas: env.canvas, zoom: () => {}, rotate: () => {}, cast: () => {}, fight: () => false });
    const notify = () => globalThis.window.dispatchEvent(new Event(LOBBY_STATE_EVENT));

    // Plain screens fallback: hidden while #loading is visible, shown once #loading fades out.
    const promptEv = makeBeforeInstallPromptEvent();
    globalThis.window.dispatchEvent(promptEv);
    env.servers.hidden = false;
    env.loading.style.opacity = '1';
    notify();
    assert.equal(env.doc.getElementById('touchInstall'), null, 'plain-screens lobby waits for #loading to fade/hide');

    env.loading.style.opacity = '0';
    notify();
    const hint = env.doc.getElementById('touchInstall');
    assert.ok(hint);
    assert.match(hint.textContent, /Cài HNMO lên màn hình chính/);
    const buttons = hint.querySelectorAll('button');
    assert.equal(buttons[0].textContent, 'Cài');
    assert.equal(buttons[1].textContent, 'Đóng');

    // Clicking Install invokes deferred prompt and permanently dismisses the banner.
    buttons[0].click();
    assert.equal(promptEv.promptCalls, 1);
    assert.equal(env.doc.getElementById('touchInstall'), null);
    assert.equal(env.storage.get('hnmo.installHintDismissed'), '1');

    // Re-entering lobby after dismissal stays dismissed.
    env.body.classList.add('stage-world');
    notify();
    assert.equal(env.doc.getElementById('touchInstall'), null);
  } finally {
    env.restore();
  }
});

test('beforeinstallprompt while already in lobby shows immediately; Close and appinstalled clear the banner', async () => {
  const env = installLobbyDomEnv('en');
  try {
    const { installTouchControls } = await import('../public/js/ui/touchControls.js');
    installTouchControls({ canvas: env.canvas, zoom: () => {}, rotate: () => {}, cast: () => {}, fight: () => false });

    env.body.classList.add('stage-world');
    const promptEv = makeBeforeInstallPromptEvent();
    globalThis.window.dispatchEvent(promptEv);

    const hint = env.doc.getElementById('touchInstall');
    assert.ok(hint, 'must mount immediately when already in lobby');
    const closeBtn = hint.querySelectorAll('button')[1];
    assert.equal(closeBtn.textContent, 'Close');
    closeBtn.click();
    assert.equal(env.doc.getElementById('touchInstall'), null);
    assert.equal(env.storage.get('hnmo.installHintDismissed'), '1');
  } finally {
    env.restore();
  }

  // appinstalled clears a captured prompt before it even mounts in the lobby.
  const env2 = installLobbyDomEnv('en');
  try {
    const { installTouchControls, LOBBY_STATE_EVENT } = await import('../public/js/ui/touchControls.js');
    installTouchControls({ canvas: env2.canvas, zoom: () => {}, rotate: () => {}, cast: () => {}, fight: () => false });

    globalThis.window.dispatchEvent(makeBeforeInstallPromptEvent());
    assert.equal(env2.doc.getElementById('touchInstall'), null);
    globalThis.window.dispatchEvent(new Event('appinstalled'));
    env2.body.classList.add('stage-world');
    globalThis.window.dispatchEvent(new Event(LOBBY_STATE_EVENT));
    assert.equal(env2.doc.getElementById('touchInstall'), null, 'appinstalled must prevent deferred prompt from mounting later');
  } finally {
    env2.restore();
  }
});

test('main.ts, loadingProgress.ts, and loadingScreen.ts wire WebGL suppression and lobby state notifications', () => {
  const mainSrc = fs.readFileSync(path.join(srcRoot, 'main.ts'), 'utf8');
  const progressSrc = fs.readFileSync(path.join(srcRoot, 'ui/loadingProgress.ts'), 'utf8');
  const screenSrc = fs.readFileSync(path.join(srcRoot, 'ui/loadingScreen.ts'), 'utf8');

  assert.match(mainSrc, /if \(!webglStarted \|\| isWebGLContextLostSuppressed\(\)\) return false;/);
  assert.match(progressSrc, /dispatchEvent\(new Event\('hnmo-lobby-state'\)\)/);
  assert.match(screenSrc, /dispatchEvent\(new Event\('hnmo-lobby-state'\)\)/);
});
