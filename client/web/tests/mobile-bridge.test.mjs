import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

function makeNode(tag, opts = {}) {
  const classes = new Set();
  const listeners = new Map();
  const attrs = new Map();
  const children = [];
  const node = {
    tagName: tag.toUpperCase(),
    id: opts.id ?? '',
    hidden: Boolean(opts.hidden),
    textContent: opts.textContent ?? '',
    className: '',
    children,
    style: {
      values: new Map(),
      display: opts.display ?? 'block',
      visibility: opts.visibility ?? 'visible',
      setProperty(k, v) { this.values.set(k, String(v)); },
      getPropertyValue(k) { return this.values.get(k) ?? ''; },
    },
    classList: {
      add(...names) { for (const n of names) classes.add(n); },
      remove(...names) { for (const n of names) classes.delete(n); },
      contains(n) { return classes.has(n); },
      toggle(n, force) {
        const next = force === undefined ? !classes.has(n) : Boolean(force);
        if (next) classes.add(n);
        else classes.delete(n);
        return next;
      },
      [Symbol.iterator]() { return classes[Symbol.iterator](); },
    },
    setAttribute(k, v) { attrs.set(k, String(v)); },
    getAttribute(k) { return attrs.get(k) ?? null; },
    append(...els) { children.push(...els); },
    remove() { node.removed = true; },
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    removeEventListener(type, fn) {
      const arr = listeners.get(type);
      if (arr) listeners.set(type, arr.filter((f) => f !== fn));
    },
    dispatchEvent(ev) {
      for (const fn of listeners.get(ev.type) ?? []) fn(ev);
      return true;
    },
    matches(sel) {
      return sel.split(',').some((s) => s.trim() === node.tagName.toLowerCase());
    },
    blur() { node.blurred = true; },
  };
  return node;
}

test('parseHnmoDeepLink and normalizeOriginUrl parse hnmo:// and HTTPS Universal Links cleanly', async () => {
  const { parseHnmoDeepLink, normalizeOriginUrl } = await import('../public/js/mobileBridge.js');

  assert.equal(normalizeOriginUrl('192.168.1.50:8080'), 'http://192.168.1.50:8080');
  assert.equal(normalizeOriginUrl('play.hnmo.au'), 'https://play.hnmo.au');
  assert.equal(normalizeOriginUrl('javascript:alert(1)'), undefined);

  const join = parseHnmoDeepLink('hnmo://join?url=https://play.hnmo.au&season=s9&ticket=tk1&user=hero&serverId=2');
  assert.deepEqual(join, {
    rawUrl: 'hnmo://join?url=https://play.hnmo.au&season=s9&ticket=tk1&user=hero&serverId=2',
    action: 'join',
    serverUrl: 'https://play.hnmo.au',
    host: undefined,
    port: undefined,
    name: undefined,
    season: 's9',
    serverId: '2',
    user: 'hero',
    ticket: 'tk1',
  });

  const universal = parseHnmoDeepLink('https://play.hnmo.au/index.html?season=classic#ticket=tk2&account=knight');
  assert.equal(universal?.action, 'ticket');
  assert.equal(universal?.serverUrl, 'https://play.hnmo.au');
  assert.equal(universal?.season, 'classic');
  assert.equal(universal?.ticket, 'tk2');
  assert.equal(universal?.user, 'knight');
});

test('PERSISTENT_HUD_DOCS mirrors passive/HUD docs in main.ts (and rml.ts when present) and keeps Google auth in-WebView', async () => {
  const { PERSISTENT_HUD_DOCS, isExternalRoutingHost } = await import('../public/js/mobileBridge.js');
  const mainSrc = fs.readFileSync(path.join(webRoot, 'src/main.ts'), 'utf8');
  const mainMatch = mainSrc.match(/const PERSISTENT_HUD_DOCS = new Set\(\[([\s\S]*?)\]\);/);
  assert.ok(mainMatch, 'expected PERSISTENT_HUD_DOCS set in main.ts');
  for (const m of mainMatch[1].matchAll(/'([^']+)'/g)) {
    assert.ok(PERSISTENT_HUD_DOCS.has(m[1]), `PERSISTENT_HUD_DOCS missing ${m[1]}`);
  }
  const rmlSrc = fs.readFileSync(path.join(webRoot, 'src/ui/rml.ts'), 'utf8');
  const rmlMatch = rmlSrc.match(/const PASSIVE_DOCUMENTS = new Set\(\[([\s\S]*?)\]\);/);
  if (rmlMatch) {
    for (const m of rmlMatch[1].matchAll(/'([^']+)'/g)) {
      assert.ok(PERSISTENT_HUD_DOCS.has(`rml-${m[1]}`), `PERSISTENT_HUD_DOCS missing rml-${m[1]}`);
    }
  }
  for (const extra of ['rml-blood_castle_time', 'rml-chaos_castle_time', 'rml-duel_window', 'rml-chat_input']) {
    assert.ok(PERSISTENT_HUD_DOCS.has(extra), `expected ${extra} in PERSISTENT_HUD_DOCS`);
  }

  assert.equal(isExternalRoutingHost('accounts.google.com'), false);
  assert.equal(isExternalRoutingHost('checkout.stripe.com'), true);
  assert.equal(isExternalRoutingHost('pay.payos.vn'), true);
  assert.equal(isExternalRoutingHost('discord.gg'), true);
  assert.equal(isExternalRoutingHost('zalo.me'), true);
});

test('MobileBridge enforces storeMode, wraps native window.open cleanly, and syncs byte-for-byte with mobile/', async () => {
  const canonicalSrc = fs.readFileSync(path.join(webRoot, 'src/mobileBridge.ts'), 'utf8');
  const mirrorSrc = fs.readFileSync(path.resolve(webRoot, '../../mobile/src/mobileBridge.ts'), 'utf8');
  assert.equal(mirrorSrc, canonicalSrc);

  const { MobileBridge } = await import('../public/js/mobileBridge.js');

  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevNavDesc = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  const prevGetComputedStyle = globalThis.getComputedStyle;
  const prevCustomEvent = globalThis.CustomEvent;
  const prevEvent = globalThis.Event;
  const prevKeyboardEvent = globalThis.KeyboardEvent;

  try {
    const externalOpened = [];
    const dispatchedEvents = [];
    const docEl = makeNode('html');
    const head = makeNode('head');
    const body = makeNode('body');
    const topupBox = makeNode('div', { id: 'topup', hidden: false });
    const storeNotice = makeNode('section', { id: 'storeModeTopupNotice', hidden: true });
    const sheet = makeNode('div', { id: 'mobileHudSheet', hidden: false });
    const stage = makeNode('div', { id: 'stage', display: 'block' });
    const byIdMap = new Map([
      ['topup', topupBox],
      ['storeModeTopupNotice', storeNotice],
      ['mobileHudSheet', sheet],
      ['stage', stage],
    ]);

    const origOpenCalls = [];
    const listeners = new Map();
    const docListeners = new Map();

    globalThis.Event = class FakeEvent { constructor(type) { this.type = type; } };
    globalThis.CustomEvent = class FakeCustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } };
    globalThis.KeyboardEvent = class FakeKeyboardEvent { constructor(type, init) { this.type = type; Object.assign(this, init); } };
    globalThis.getComputedStyle = (el) => el.style;
    Object.defineProperty(globalThis, 'navigator', {
      configurable: true,
      writable: true,
      value: { userAgent: 'Mozilla/5.0 (Linux; Android 14)', maxTouchPoints: 5 },
    });

    globalThis.document = {
      readyState: 'complete',
      documentElement: docEl,
      head,
      body,
      activeElement: null,
      hidden: false,
      createElement: (tag) => makeNode(tag),
      getElementById: (id) => byIdMap.get(id) ?? null,
      querySelector: () => null,
      querySelectorAll: () => [],
      addEventListener(type, fn) {
        if (!docListeners.has(type)) docListeners.set(type, []);
        docListeners.get(type).push(fn);
      },
      removeEventListener(type, fn) {
        const arr = docListeners.get(type);
        if (arr) docListeners.set(type, arr.filter((f) => f !== fn));
      },
      dispatchEvent(ev) {
        dispatchedEvents.push(ev.type);
        for (const fn of docListeners.get(ev.type) ?? []) fn(ev);
        return true;
      },
    };

    globalThis.window = {
      location: { href: 'https://play.hnmo.au/index.html', origin: 'https://play.hnmo.au', pathname: '/index.html', assign() {} },
      screen: { width: 844, height: 390 },
      innerWidth: 844,
      innerHeight: 390,
      history: { length: 1 },
      HNMONative: {
        platform: 'android',
        isTablet: false,
        storeMode: true,
        openExternalBrowser: (url) => externalOpened.push(url),
        setKeepAwake: () => {},
        setOrientationMode: () => {},
        getSafeAreaInsets: () => ({ top: 12, right: 34, bottom: 20, left: 34 }),
      },
      open: (url) => { origOpenCalls.push(String(url)); return {}; },
      addEventListener(type, fn) {
        if (!listeners.has(type)) listeners.set(type, []);
        listeners.get(type).push(fn);
      },
      removeEventListener(type, fn) {
        const arr = listeners.get(type);
        if (arr) listeners.set(type, arr.filter((f) => f !== fn));
      },
      dispatchEvent(ev) {
        dispatchedEvents.push(ev.type);
        for (const fn of listeners.get(ev.type) ?? []) fn(ev);
        return true;
      },
      setInterval: () => 1,
      clearInterval: () => {},
      setTimeout,
    };

    const bridge = new MobileBridge();
    const uninstall = bridge.install();

    assert.equal(docEl.classList.contains('hnmo-mobile-shell'), true);
    assert.equal(docEl.classList.contains('hnmo-native'), true);
    assert.equal(docEl.classList.contains('hnmo-phone'), true);
    assert.equal(docEl.classList.contains('hnmo-store-mode'), true);
    assert.equal(docEl.style.getPropertyValue('--hnmo-safe-left'), '34px');
    assert.equal(topupBox.hidden, true);
    assert.equal(storeNotice.hidden, false);

    // Discord window.open routes to native external browser; Google auth stays in WebView
    const extResult = globalThis.window.open('https://discord.gg/hnmo', '_blank');
    assert.equal(extResult, null);
    assert.deepEqual(externalOpened, ['https://discord.gg/hnmo']);

    globalThis.window.open('https://accounts.google.com/o/oauth2/v2/auth', '_blank');
    assert.deepEqual(origOpenCalls, ['https://accounts.google.com/o/oauth2/v2/auth']);

    // Back button closes #mobileHudSheet first, then dispatches Escape on stage
    assert.equal(bridge.handleBackButton(), true);
    assert.equal(sheet.hidden, true);
    assert.equal(bridge.handleBackButton(), true);
    assert.ok(dispatchedEvents.includes('keydown'));

    uninstall();
  } finally {
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    if (prevNavDesc) Object.defineProperty(globalThis, 'navigator', prevNavDesc);
    globalThis.getComputedStyle = prevGetComputedStyle;
    globalThis.CustomEvent = prevCustomEvent;
    globalThis.Event = prevEvent;
    globalThis.KeyboardEvent = prevKeyboardEvent;
  }
});
