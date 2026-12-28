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
    appendChild(el) { children.push(el); return el; },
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

test('parseHnmoDeepLink, normalizeOriginUrl, and LAN HTTP allowlist enforce private/LAN ranges strictly', async () => {
  const { parseHnmoDeepLink, normalizeOriginUrl, isPrivateOrLanHostname, isAllowedNativeServerOrigin } = await import('../public/js/mobileBridge.js');

  assert.equal(normalizeOriginUrl('192.168.1.50:8080'), 'http://192.168.1.50:8080');
  assert.equal(normalizeOriginUrl('nas.local:8080'), 'http://nas.local:8080');
  assert.equal(normalizeOriginUrl('play.hnmo.au'), 'https://play.hnmo.au');
  assert.equal(normalizeOriginUrl('javascript:alert(1)'), undefined);
  assert.equal(isPrivateOrLanHostname('10.1.2.3'), true);
  assert.equal(isPrivateOrLanHostname('172.16.0.1'), true);
  assert.equal(isPrivateOrLanHostname('172.31.255.254'), true);
  assert.equal(isPrivateOrLanHostname('172.15.255.255'), false);
  assert.equal(isPrivateOrLanHostname('172.32.0.1'), false);
  assert.equal(isPrivateOrLanHostname('100.64.0.1'), true);
  assert.equal(isPrivateOrLanHostname('100.127.255.254'), true);
  assert.equal(isPrivateOrLanHostname('100.63.255.255'), false);
  assert.equal(isPrivateOrLanHostname('100.128.0.1'), false);
  assert.equal(isPrivateOrLanHostname('myserver.local'), true);
  assert.equal(isPrivateOrLanHostname('app.hnmo.local'), false);
  assert.equal(isAllowedNativeServerOrigin('http://192.168.1.50:8080'), true);
  assert.equal(isAllowedNativeServerOrigin('http://public.example:8080'), false);
  assert.equal(isAllowedNativeServerOrigin('https://public.example'), true);
  // Strict IPv4 octet check (no leading zeros, no '+' prefix)
  assert.equal(isPrivateOrLanHostname('010.1.2.3'), false);
  assert.equal(isPrivateOrLanHostname('192.168.01.1'), false);
  assert.equal(isPrivateOrLanHostname('+10.0.0.1'), false);
  assert.equal(isAllowedNativeServerOrigin('http://010.1.2.3:8080'), false);
  assert.equal(isAllowedNativeServerOrigin('http://012.0.0.1:8080'), false);
  assert.equal(isAllowedNativeServerOrigin('http://192.168.01.1:8080'), false);
  assert.equal(isAllowedNativeServerOrigin('http://+10.0.0.1:8080'), false);
  assert.equal(normalizeOriginUrl('http://010.1.2.3:8080'), undefined);
  assert.equal(normalizeOriginUrl('http://192.168.01.1:8080'), undefined);
  assert.equal(normalizeOriginUrl('http://+10.0.0.1:8080'), undefined);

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

  const hashOnlySeason = parseHnmoDeepLink('https://play.hnmo.au/index.html#season=classic');
  assert.equal(hashOnlySeason?.action, 'join');
  assert.equal(hashOnlySeason?.serverUrl, 'https://play.hnmo.au');
  assert.equal(hashOnlySeason?.season, 'classic');
  assert.equal(hashOnlySeason?.ticket, undefined);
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
  for (const extra of [
    'rml-blood_castle_time',
    'rml-chaos_castle_time',
    'rml-duel_window',
    'rml-chat_input',
    'rml-siege_warfare',
    'rml-crywolf',
  ]) {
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
    const betaNotice = makeNode('p', { id: 'paymentsBetaNotice', hidden: false });
    const storeNotice = makeNode('section', { id: 'storeModeTopupNotice', hidden: true });
    const sheet = makeNode('div', { id: 'mobileHudSheet', hidden: false });
    const stage = makeNode('div', { id: 'stage', display: 'block' });
    const byIdMap = new Map([
      ['topup', topupBox],
      ['paymentsBetaNotice', betaNotice],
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
    assert.equal(betaNotice.hidden, true);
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

test('MobileBridge enforces https-only external scheme allowlist, requires confirmation for cross-origin hnmo://join, and keeps season=classic without ticket', async () => {
  const { MobileBridge } = await import('../public/js/mobileBridge.js');

  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevNavDesc = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  const prevGetComputedStyle = globalThis.getComputedStyle;
  const prevCustomEvent = globalThis.CustomEvent;
  const prevEvent = globalThis.Event;

  try {
    const externalOpened = [];
    const assignedUrls = [];
    const storage = new Map();
    const docEl = makeNode('html');
    const head = makeNode('head');
    const body = makeNode('body');
    const docListeners = new Map();
    const winListeners = new Map();
    let confirmAnswer = false;
    const confirmPrompts = [];

    globalThis.Event = class FakeEvent { constructor(type) { this.type = type; } };
    globalThis.CustomEvent = class FakeCustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } };
    globalThis.getComputedStyle = (el) => el.style;
    Object.defineProperty(globalThis, 'navigator', {
      configurable: true,
      writable: true,
      value: { userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0)', maxTouchPoints: 5 },
    });

    globalThis.document = {
      readyState: 'complete',
      documentElement: docEl,
      head,
      body,
      activeElement: null,
      hidden: false,
      createElement: (tag) => makeNode(tag),
      getElementById: () => null,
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
      dispatchEvent() { return true; },
    };

    globalThis.window = {
      location: {
        href: 'https://play.hnmo.au/index.html',
        origin: 'https://play.hnmo.au',
        pathname: '/index.html',
        hash: '',
        assign(u) { assignedUrls.push(String(u)); },
      },
      screen: { width: 844, height: 390 },
      innerWidth: 844,
      innerHeight: 390,
      history: { length: 1 },
      localStorage: {
        getItem: (k) => (storage.has(k) ? storage.get(k) : null),
        setItem: (k, v) => storage.set(k, String(v)),
        removeItem: (k) => storage.delete(k),
      },
      HNMONative: {
        platform: 'ios',
        isTablet: false,
        storeMode: false,
        openExternalBrowser: (url) => externalOpened.push(url),
        setKeepAwake: () => {},
        setOrientationMode: () => {},
        getSafeAreaInsets: () => ({ top: 0, right: 0, bottom: 0, left: 0 }),
      },
      confirm: (msg) => {
        confirmPrompts.push(String(msg));
        return confirmAnswer;
      },
      open: () => null,
      addEventListener(type, fn) {
        if (!winListeners.has(type)) winListeners.set(type, []);
        winListeners.get(type).push(fn);
      },
      removeEventListener(type, fn) {
        const arr = winListeners.get(type);
        if (arr) winListeners.set(type, arr.filter((f) => f !== fn));
      },
      dispatchEvent(ev) {
        for (const fn of winListeners.get(ev.type) ?? []) fn(ev);
        return true;
      },
      setInterval: () => 1,
      clearInterval: () => {},
      setTimeout,
    };

    const bridge = new MobileBridge();
    const uninstall = bridge.install();

    // 1. openExternalUrl allows https: ONLY
    for (const bad of [
      'javascript:alert(1)',
      'file:///etc/passwd',
      'intent://scan/#Intent;scheme=zxing;end',
      'tel:+61400000000',
      'http://checkout.stripe.com/pay',
      'data:text/html,<script>alert(1)</script>',
      'customscheme://evil',
    ]) {
      await bridge.openExternalUrl(bad);
    }
    assert.deepEqual(externalOpened, []);

    await bridge.openExternalUrl('https://checkout.stripe.com/c/pay/cs_test');
    assert.deepEqual(externalOpened, ['https://checkout.stripe.com/c/pay/cs_test']);

    // 2. Unconfirmed cross-origin hnmo://join?url= MUST NOT navigate or persist pendingJoin
    confirmAnswer = false;
    globalThis.window.dispatchEvent(new globalThis.CustomEvent('hnmo-deep-link', {
      detail: { url: 'hnmo://join?url=https://evil.example&season=classic' },
    }));
    assert.equal(confirmPrompts.length, 1);
    assert.deepEqual(assignedUrls, []);
    assert.equal(storage.has('hnmo.pendingJoin'), false);

    // 3. Public http:// hnmo://join?url= is rejected in native mode; LAN http:// confirms with unencrypted note and navigates
    for (const badHttp of [
      'hnmo://join?url=http://public.example:8080&season=classic',
      'hnmo://join?url=http://172.32.0.1:8080&season=classic',
      'hnmo://join?url=http://100.63.0.1:8080&season=classic',
    ]) {
      globalThis.window.dispatchEvent(new globalThis.CustomEvent('hnmo-deep-link', { detail: { url: badHttp } }));
    }
    await new Promise((resolve) => setTimeout(resolve, 10));
    assert.deepEqual(assignedUrls, []);

    confirmAnswer = true;
    globalThis.window.dispatchEvent(new globalThis.CustomEvent('hnmo-deep-link', {
      detail: { url: 'hnmo://join?url=http://192.168.1.50:8080&season=classic' },
    }));
    await new Promise((resolve) => setTimeout(resolve, 10));
    assert.match(confirmPrompts.at(-1) ?? '', /LAN connection, not encrypted/i);
    assert.deepEqual(assignedUrls, ['http://192.168.1.50:8080/index.html#season=classic']);

    // 4. Same-origin hnmo://join with season=classic and NO ticket keeps #season=classic
    assignedUrls.length = 0;
    globalThis.window.dispatchEvent(new globalThis.CustomEvent('hnmo-deep-link', {
      detail: { url: 'hnmo://join?url=https://play.hnmo.au&season=classic' },
    }));
    await new Promise((resolve) => setTimeout(resolve, 10));
    assert.deepEqual(assignedUrls, ['https://play.hnmo.au/index.html#season=classic']);

    uninstall();
  } finally {
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    if (prevNavDesc) Object.defineProperty(globalThis, 'navigator', prevNavDesc);
    globalThis.getComputedStyle = prevGetComputedStyle;
    globalThis.CustomEvent = prevCustomEvent;
    globalThis.Event = prevEvent;
  }
});

test('main.ts readTicketFromHash and initLogin preselect Classic on #season=classic and ?season=classic without ticket', async () => {
  const mainSrc = fs.readFileSync(path.join(webRoot, 'src/main.ts'), 'utf8');
  assert.match(mainSrc, /readTicketFromHash[\s\S]{0,600}season/);
  assert.match(mainSrc, /function initLogin\b[\s\S]{0,4000}preferredSeason/);
  assert.match(mainSrc, /dataset\.preferredSeason/);

  const { parseLaunchSeason, readLaunchParamsFromUrl, appendSeasonToUrl } = await import('../public/js/launchSeason.js');
  assert.equal(parseLaunchSeason('CLASSIC'), 'classic');
  assert.equal(parseLaunchSeason('evil'), undefined);
  assert.deepEqual(readLaunchParamsFromUrl('#season=classic', ''), {
    account: '',
    ticket: '',
    go: undefined,
    season: 'classic',
    resume: false,
  });
  assert.deepEqual(readLaunchParamsFromUrl('', '?season=classic'), {
    account: '',
    ticket: '',
    go: undefined,
    season: 'classic',
    resume: false,
  });
  assert.equal(appendSeasonToUrl('/account.html?play=1', 'classic'), '/account.html?play=1&season=classic');
});

test('MobileBridge uses hnmoNativeChannel WebMessageListener safely on top frame and skips passive HUD docs (M1/M2)', async () => {
  const { MobileBridge } = await import('../public/js/mobileBridge.js');
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevNavDesc = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  const prevGetComputedStyle = globalThis.getComputedStyle;
  const prevCustomEvent = globalThis.CustomEvent;
  const prevEvent = globalThis.Event;
  const prevKeyboardEvent = globalThis.KeyboardEvent;

  try {
    const docEl = makeNode('html');
    const head = makeNode('head');
    const body = makeNode('body');
    const posted = [];
    let passiveDocList = [];
    let activeDialogMock = null;
    const winListeners = new Map();
    const storage = new Map();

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
      getElementById: () => null,
      querySelector: () => activeDialogMock,
      querySelectorAll: (sel) => (sel === '.rml-document' ? passiveDocList : []),
      addEventListener() {},
      removeEventListener() {},
      dispatchEvent: () => true,
    };

    const topWin = {
      location: { href: 'https://play.hnmo.au/index.html', origin: 'https://play.hnmo.au', pathname: '/index.html', assign() {} },
      screen: { width: 844, height: 390 },
      innerWidth: 844,
      innerHeight: 390,
      history: { length: 1 },
      localStorage: {
        getItem: (k) => (storage.has(k) ? storage.get(k) : null),
        setItem: (k, v) => storage.set(k, String(v)),
        removeItem: (k) => storage.delete(k),
      },
      hnmoNativeChannel: {
        postMessage: (msg) => posted.push(JSON.parse(msg)),
        onmessage: null,
      },
      open: () => null,
      addEventListener(type, fn) {
        if (!winListeners.has(type)) winListeners.set(type, []);
        winListeners.get(type).push(fn);
      },
      removeEventListener(type, fn) {
        const arr = winListeners.get(type);
        if (arr) winListeners.set(type, arr.filter((f) => f !== fn));
      },
      dispatchEvent: () => true,
      setInterval: () => 1,
      clearInterval() {},
      setTimeout,
    };
    topWin.self = topWin;
    topWin.top = topWin;
    globalThis.window = topWin;

    const bridge = new MobileBridge();
    const uninstall = bridge.install();
    assert.equal(bridge.isNative, true);
    assert.equal(bridge.platform, 'android');

    // WebMessageListener safe-area push updates CSS custom properties
    assert.equal(typeof topWin.hnmoNativeChannel.onmessage, 'function');
    topWin.hnmoNativeChannel.onmessage({ data: JSON.stringify({ top: 44, right: 0, bottom: 20, left: 0 }) });
    assert.equal(docEl.style.getPropertyValue('--hnmo-safe-top'), '44px');
    assert.equal(docEl.style.getPropertyValue('--hnmo-safe-bottom'), '20px');

    posted.length = 0;
    bridge.haptic('tap');
    await bridge.openExternalUrl('https://checkout.stripe.com/c/pay/test');
    bridge.returnToServerPicker();
    assert.deepEqual(posted, [
      { action: 'haptic', kind: 'tap' },
      { action: 'openExternalBrowser', url: 'https://checkout.stripe.com/c/pay/test' },
      { action: 'goToLauncher' },
    ]);

    // Framed (iframe) page must never post to hnmoNativeChannel
    posted.length = 0;
    topWin.top = { foreignParent: true };
    bridge.haptic('success');
    await bridge.openExternalUrl('https://checkout.stripe.com/c/pay/test2');
    bridge.returnToServerPicker();
    assert.deepEqual(posted, []);
    topWin.top = topWin;

    // M2: dataset.passive === 'true' docs and rml-siege_warfare / rml-crywolf do not count as closable modals
    const customPassive = makeNode('div');
    customPassive.dataset = { passive: 'true' };
    const siegePassive = makeNode('div');
    siegePassive.classList.add('rml-document', 'rml-siege_warfare');
    const crywolfPassive = makeNode('div');
    crywolfPassive.classList.add('rml-document', 'rml-crywolf');
    passiveDocList = [customPassive, siegePassive, crywolfPassive];
    const escapeEvents = [];
    globalThis.document.dispatchEvent = (ev) => { escapeEvents.push(ev.type); return true; };

    // Expect handleBackButton NOT to stop at passive docs (on /index.html it returns to launcher instead of dispatching Escape)
    posted.length = 0;
    bridge.handleBackButton();
    assert.equal(escapeEvents.length, 0);
    assert.deepEqual(posted, [{ action: 'goToLauncher' }]);

    // And double-back on /launcher.html exits via hnmoNativeChannel
    topWin.location.pathname = '/launcher.html';
    posted.length = 0;
    assert.equal(bridge.handleBackButton(), true);
    assert.equal(bridge.handleBackButton(), true);
    assert.deepEqual(posted, [{ action: 'exitApp' }]);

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

test('MobileBridge gates haptics (navigator.vibrate), external link interception, and orientation lock strictly to native shell', async () => {
  const { MobileBridge } = await import('../public/js/mobileBridge.js');
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevNavDesc = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  const prevScreenDesc = Object.getOwnPropertyDescriptor(globalThis, 'screen');
  const prevGetComputedStyle = globalThis.getComputedStyle;
  const prevEvent = globalThis.Event;
  const prevCustomEvent = globalThis.CustomEvent;

  try {
    const vibrateCalls = [];
    const orientationLocks = [];
    const docListeners = [];
    const origOpen = () => null;
    const origWebSocket = class PlainWebSocket {};
    const origFetch = async () => new Response('ok', { status: 200 });
    const docEl = makeNode('html');
    const head = makeNode('head');
    const body = makeNode('body');

    globalThis.Event = class FakeEvent { constructor(type) { this.type = type; } };
    globalThis.CustomEvent = class FakeCustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } };
    globalThis.getComputedStyle = (el) => el.style;
    Object.defineProperty(globalThis, 'navigator', {
      configurable: true,
      writable: true,
      value: {
        userAgent: 'Mozilla/5.0 (Linux; Android 14)',
        maxTouchPoints: 5,
        vibrate: (ms) => { vibrateCalls.push(ms); return true; },
      },
    });
    Object.defineProperty(globalThis, 'screen', {
      configurable: true,
      writable: true,
      value: {
        width: 844,
        height: 390,
        orientation: {
          lock: async (mode) => { orientationLocks.push(mode); },
          unlock: () => {},
        },
      },
    });
    globalThis.document = {
      readyState: 'complete',
      documentElement: docEl,
      head,
      body,
      activeElement: null,
      hidden: false,
      createElement: (tag) => makeNode(tag),
      getElementById: () => null,
      querySelector: () => null,
      querySelectorAll: () => [],
      addEventListener(type, fn, opts) {
        docListeners.push({ type, capture: Boolean(typeof opts === 'object' ? opts?.capture : opts) });
      },
      removeEventListener() {},
      dispatchEvent: () => true,
    };

    const webWin = {
      location: { href: 'https://play.hnmo.au/index.html', origin: 'https://play.hnmo.au', pathname: '/index.html', assign() {} },
      screen: globalThis.screen,
      innerWidth: 844,
      innerHeight: 390,
      history: { length: 1 },
      open: origOpen,
      WebSocket: origWebSocket,
      fetch: origFetch,
      addEventListener() {},
      removeEventListener() {},
      dispatchEvent: () => true,
      setInterval: () => 1,
      clearInterval() {},
      setTimeout,
    };
    webWin.self = webWin;
    webWin.top = webWin;
    globalThis.window = webWin;

    const bridge = new MobileBridge();
    assert.equal(bridge.isNative, false);
    const uninstall = bridge.install();

    bridge.haptic('crit');
    assert.deepEqual(vibrateCalls, []);
    assert.deepEqual(orientationLocks, []);
    assert.equal(webWin.open, origOpen);
    assert.equal(webWin.WebSocket, origWebSocket);
    assert.equal(webWin.fetch, origFetch);
    assert.equal(docListeners.some((l) => l.type === 'click'), false);
    assert.equal(docListeners.some((l) => l.type === 'pointerdown'), false);
    assert.equal(docEl.classList.contains('hnmo-native'), false);

    uninstall();
  } finally {
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    if (prevNavDesc) Object.defineProperty(globalThis, 'navigator', prevNavDesc);
    if (prevScreenDesc) Object.defineProperty(globalThis, 'screen', prevScreenDesc);
    globalThis.getComputedStyle = prevGetComputedStyle;
    globalThis.Event = prevEvent;
    globalThis.CustomEvent = prevCustomEvent;
  }
});

test('MobileBridge blocks public ws:// WebSocket and public http:// fetch/XHR/EventSource in native shell while allowing LAN ws:// and wss://', async () => {
  const { MobileBridge, isAllowedNativeNetworkUrl } = await import('../public/js/mobileBridge.js');
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevNavDesc = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  const prevGetComputedStyle = globalThis.getComputedStyle;
  const prevEvent = globalThis.Event;
  const prevCustomEvent = globalThis.CustomEvent;

  try {
    // Pure policy assertions
    assert.equal(isAllowedNativeNetworkUrl('wss://play.hnmo.au/relay', 'https://play.hnmo.au/index.html'), true);
    assert.equal(isAllowedNativeNetworkUrl('ws://192.168.1.50:8080/relay', 'http://192.168.1.50:8080/index.html'), true);
    assert.equal(isAllowedNativeNetworkUrl('ws://10.0.0.5:8080/relay', 'http://10.0.0.5:8080/index.html'), true);
    assert.equal(isAllowedNativeNetworkUrl('ws://172.16.0.1:8080/relay', 'http://172.16.0.1:8080/index.html'), true);
    assert.equal(isAllowedNativeNetworkUrl('ws://100.64.10.5:8080/relay', 'http://100.64.10.5:8080/index.html'), true);
    assert.equal(isAllowedNativeNetworkUrl('ws://myserver.local:8080/relay', 'http://myserver.local:8080/index.html'), true);
    assert.equal(isAllowedNativeNetworkUrl('ws://localhost:8081/relay', 'http://localhost:8081/index.html'), true);
    for (const badNetUrl of [
      'ws://evil.example/relay',
      'ws://8.8.8.8:8080/relay',
      'ws://172.32.0.1:8080/relay',
      'ws://100.63.0.1:8080/relay',
      'ws://012.0.0.1:8080/relay',
      'ws://192.168.01.1:8080/relay',
      'ws://+10.0.0.1:8080/relay',
      'http://evil.example/api',
      'http://8.8.8.8/api',
    ]) {
      assert.equal(isAllowedNativeNetworkUrl(badNetUrl, 'http://192.168.1.50:8080/index.html'), false, `expected blocked: ${badNetUrl}`);
    }

    const wsOpened = [];
    const fetchCalls = [];
    const xhrOpened = [];
    const esOpened = [];

    class FakeWebSocket {
      static CONNECTING = 0;
      static OPEN = 1;
      static CLOSING = 2;
      static CLOSED = 3;
      constructor(url, protocols) {
        wsOpened.push({ url: String(url), protocols });
      }
    }
    class FakeXHR {
      open(method, url) {
        xhrOpened.push({ method, url: String(url) });
      }
    }
    class FakeEventSource {
      constructor(url) {
        esOpened.push(String(url));
      }
    }
    const fakeFetch = async (input) => {
      fetchCalls.push(String(input));
      return new Response('ok', { status: 200 });
    };

    const docEl = makeNode('html');
    const head = makeNode('head');
    const body = makeNode('body');
    globalThis.Event = class FakeEvent { constructor(type) { this.type = type; } };
    globalThis.CustomEvent = class FakeCustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } };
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
      getElementById: () => null,
      querySelector: () => null,
      querySelectorAll: () => [],
      addEventListener() {},
      removeEventListener() {},
      dispatchEvent: () => true,
    };

    const nativeWin = {
      location: { href: 'http://192.168.1.50:8080/index.html', origin: 'http://192.168.1.50:8080', pathname: '/index.html', assign() {} },
      screen: { width: 844, height: 390 },
      innerWidth: 844,
      innerHeight: 390,
      history: { length: 1 },
      HNMONative: { platform: 'android', isTablet: false, storeMode: false },
      WebSocket: FakeWebSocket,
      XMLHttpRequest: FakeXHR,
      EventSource: FakeEventSource,
      fetch: fakeFetch,
      addEventListener() {},
      removeEventListener() {},
      dispatchEvent: () => true,
      setInterval: () => 1,
      clearInterval() {},
      setTimeout,
    };
    nativeWin.self = nativeWin;
    nativeWin.top = nativeWin;
    globalThis.window = nativeWin;

    const bridge = new MobileBridge();
    const uninstall = bridge.install();

    for (const blockedWs of ['ws://public.example/relay', 'ws://8.8.8.8:8080/ws', 'ws://172.32.0.1/ws', 'ws://012.0.0.1/ws']) {
      assert.throws(() => new nativeWin.WebSocket(blockedWs), /SecurityError|Blocked insecure/i);
    }
    assert.notEqual(nativeWin.WebSocket.prototype, FakeWebSocket.prototype);
    assert.notEqual(nativeWin.WebSocket.prototype.constructor, FakeWebSocket);
    assert.notEqual(Object.getPrototypeOf(nativeWin.WebSocket), FakeWebSocket);
    assert.throws(
      () => new (Object.getPrototypeOf(nativeWin.WebSocket))('ws://public.example/relay'),
      TypeError,
    );
    assert.throws(
      () => new nativeWin.WebSocket.prototype.constructor('ws://public.example/relay'),
      /SecurityError|Blocked insecure/i,
    );
    assert.throws(
      () => new (Object.getPrototypeOf(nativeWin.WebSocket.prototype).constructor)('ws://public.example/relay'),
      /SecurityError|Blocked insecure/i,
    );
    assert.notEqual(nativeWin.EventSource.prototype, FakeEventSource.prototype);
    assert.notEqual(nativeWin.EventSource.prototype.constructor, FakeEventSource);
    assert.notEqual(Object.getPrototypeOf(nativeWin.EventSource), FakeEventSource);
    assert.throws(
      () => new (Object.getPrototypeOf(nativeWin.EventSource))('http://public.example/events'),
      TypeError,
    );
    assert.throws(
      () => new nativeWin.EventSource.prototype.constructor('http://public.example/events'),
      /SecurityError|Blocked insecure/i,
    );
    assert.throws(
      () => new (Object.getPrototypeOf(nativeWin.EventSource.prototype).constructor)('http://public.example/events'),
      /SecurityError|Blocked insecure/i,
    );
    assert.throws(() => {
      const xhr = new nativeWin.XMLHttpRequest();
      xhr.open('GET', 'http://public.example/data');
    }, /SecurityError|Blocked insecure/i);
    assert.throws(() => new nativeWin.EventSource('http://public.example/events'), /SecurityError|Blocked insecure/i);
    await assert.rejects(() => nativeWin.fetch('http://public.example/api'), /SecurityError|Blocked insecure/i);
    assert.deepEqual(wsOpened, []);
    assert.deepEqual(xhrOpened, []);
    assert.deepEqual(esOpened, []);
    assert.deepEqual(fetchCalls, []);

    const okWss = new nativeWin.WebSocket('wss://play.hnmo.au/relay');
    assert.equal(okWss instanceof FakeWebSocket, true);
    assert.equal(okWss instanceof nativeWin.WebSocket, true);
    assert.throws(() => new okWss.constructor('ws://public.example/relay'), /SecurityError|Blocked insecure/i);
    assert.throws(
      () => new (Object.getPrototypeOf(Object.getPrototypeOf(okWss)).constructor)('ws://public.example/relay'),
      /SecurityError|Blocked insecure/i,
    );
    const okLanWs = new nativeWin.WebSocket('ws://192.168.1.50:8080/relay');
    assert.equal(okLanWs instanceof FakeWebSocket, true);
    const okLanEs = new nativeWin.EventSource('http://192.168.1.50:8080/events');
    assert.equal(okLanEs instanceof FakeEventSource, true);
    assert.equal(okLanEs instanceof nativeWin.EventSource, true);
    assert.throws(() => new okLanEs.constructor('http://public.example/events'), /SecurityError|Blocked insecure/i);
    const xhr = new nativeWin.XMLHttpRequest();
    xhr.open('GET', 'http://192.168.1.50:8080/data/seasons.json');
    await nativeWin.fetch('http://192.168.1.50:8080/health');
    assert.equal(wsOpened.length, 2);
    assert.equal(esOpened.length, 1);
    assert.equal(xhrOpened.length, 1);
    assert.equal(fetchCalls.length, 1);

    uninstall();
    assert.equal(nativeWin.WebSocket, FakeWebSocket);
    assert.equal(nativeWin.EventSource, FakeEventSource);
    assert.equal(nativeWin.fetch, fakeFetch);
    assert.equal(FakeWebSocket.prototype.constructor, FakeWebSocket);
    assert.equal(FakeEventSource.prototype.constructor, FakeEventSource);
  } finally {
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    if (prevNavDesc) Object.defineProperty(globalThis, 'navigator', prevNavDesc);
    globalThis.getComputedStyle = prevGetComputedStyle;
    globalThis.Event = prevEvent;
    globalThis.CustomEvent = prevCustomEvent;
  }
});

test('LanOriginPolicy Kotlin twin vectors match TypeScript isPrivateOrLanHostname and isAllowedNativeNetworkUrl', async () => {
  const { isPrivateOrLanHostname, isAllowedNativeNetworkUrl } = await import('../public/js/mobileBridge.js');
  const lanPolicyKtPath = path.resolve(webRoot, '../../mobile/android/app/src/main/java/au/hnmo/mobile/LanOriginPolicy.kt');
  const lanPolicyTestKtPath = path.resolve(webRoot, '../../mobile/android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt');
  const ktPolicy = fs.readFileSync(lanPolicyKtPath, 'utf8');
  const ktTests = fs.readFileSync(lanPolicyTestKtPath, 'utf8');
  assert.match(ktPolicy, /STRICT_IPV4_OCTET\s*=\s*Regex\("\^\(0\|\[1-9\]\[0-9\]\{0,2\}\)\$"\)/);

  const allowedHosts = [
    '10.0.0.1',
    '10.255.255.254',
    '172.16.0.1',
    '172.31.255.254',
    '192.168.0.1',
    '192.168.1.50',
    '100.64.0.1',
    '100.127.255.254',
    'myserver.local',
    'nas.local',
    'localhost',
    '127.0.0.1',
    '::1',
    '[::1]',
  ];
  for (const host of allowedHosts) {
    assert.ok(ktTests.includes(`"${host}"`), `LanOriginPolicyTest.kt missing allowed vector ${host}`);
    const authority = host.includes(':') && !host.startsWith('[') ? `[${host}]` : host;
    assert.equal(isPrivateOrLanHostname(host), true, `TS twin expected private/LAN true: ${host}`);
    assert.equal(isAllowedNativeNetworkUrl(`http://${authority}:8080/health`, 'https://app.hnmo.local/'), true);
    assert.equal(isAllowedNativeNetworkUrl(`ws://${authority}:8080/relay`, 'https://app.hnmo.local/'), true);
  }

  const refusedHosts = [
    '',
    'play.hnmo.au',
    'public.example',
    '8.8.8.8',
    '172.15.255.255',
    '172.32.0.1',
    '100.63.255.255',
    '100.128.0.1',
    '11.0.0.1',
    '192.169.1.1',
    'app.hnmo.local',
    '010.1.2.3',
    '012.0.0.1',
    '192.168.01.1',
    '+10.0.0.1',
    '256.0.0.1',
  ];
  for (const host of refusedHosts) {
    assert.ok(ktTests.includes(`"${host}"`), `LanOriginPolicyTest.kt missing refused vector ${host}`);
    assert.equal(isPrivateOrLanHostname(host), false, `TS twin expected private/LAN false: ${host}`);
    if (host) {
      assert.equal(isAllowedNativeNetworkUrl(`http://${host}:8080/api`, 'http://192.168.1.50:8080/'), false, `http rejected: ${host}`);
      assert.equal(isAllowedNativeNetworkUrl(`ws://${host}:8080/relay`, 'http://192.168.1.50:8080/'), false, `ws rejected: ${host}`);
      if (!host.startsWith('+') && host !== '256.0.0.1' && !['010.1.2.3', '012.0.0.1', '192.168.01.1'].includes(host)) {
        assert.equal(isAllowedNativeNetworkUrl(`https://${host}/health`, 'https://app.hnmo.local/'), true, `https allowed: ${host}`);
        assert.equal(isAllowedNativeNetworkUrl(`wss://${host}/relay`, 'https://app.hnmo.local/'), true, `wss allowed: ${host}`);
      } else {
        assert.equal(isAllowedNativeNetworkUrl(`https://${host}/health`, 'https://app.hnmo.local/'), false, `ambiguous/invalid IPv4 rejected even on https: ${host}`);
        assert.equal(isAllowedNativeNetworkUrl(`wss://${host}/relay`, 'https://app.hnmo.local/'), false, `ambiguous/invalid IPv4 rejected even on wss: ${host}`);
      }
    }
  }
  assert.equal(isAllowedNativeNetworkUrl('http://user:pass@192.168.1.50:8080/api', 'http://192.168.1.50:8080/'), false);
});
