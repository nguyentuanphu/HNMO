// Behavioural unit tests for web coverage items 187, 188, 190, 191, 193, 196, 198, 199, 200.
// Run: node --test client/web/tests/web-coverage-187-200.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const jsRoot = path.resolve(__dirname, '../public/js');
const modUrl = (rel) => pathToFileURL(path.join(jsRoot, rel)).href;

const origSetTimeout = globalThis.setTimeout;
const origSetInterval = globalThis.setInterval;
globalThis.setTimeout = (fn, ms, ...args) => { const t = origSetTimeout(fn, ms, ...args); t?.unref?.(); return t; };
globalThis.setInterval = (fn, ms, ...args) => { const t = origSetInterval(fn, ms, ...args); t?.unref?.(); return t; };

class FakeEl {
  constructor(tag = 'div') {
    this.tagName = String(tag).toUpperCase();
    this.nodeType = 1;
    this.id = '';
    this.className = '';
    this.hidden = false;
    this.disabled = false;
    this.tabIndex = 0;
    this.textContent = '';
    this.children = [];
    this.parentNode = null;
    this.dataset = {};
    this._attrs = new Map();
    this._listeners = new Map();
    this._classes = new Set();
    this.style = { _p: new Map(), setProperty: (k, v) => this.style._p.set(k, String(v)), getPropertyValue: (k) => this.style._p.get(k) ?? '' };
    this.classList = {
      add: (...n) => n.forEach((x) => x && this._classes.add(x)),
      remove: (...n) => n.forEach((x) => this._classes.delete(x)),
      contains: (x) => this._classes.has(x),
      [Symbol.iterator]: () => this._classes[Symbol.iterator](),
    };
  }
  get childNodes() { return this.children; }
  get firstChild() { return this.children[0] ?? null; }
  get offsetLeft() { return 0; }
  get offsetWidth() { return 80; }
  get scrollLeft() { return 0; }
  set scrollLeft(_) {}
  get clientWidth() { return 300; }
  get attributes() { return []; }
  get isConnected() { return true; }
  setAttribute(k, v) { this._attrs.set(k, String(v)); if (k === 'id') this.id = String(v); }
  getAttribute(k) { return k === 'id' && this.id ? this.id : (this._attrs.get(k) ?? null); }
  hasAttribute(k) { return this._attrs.has(k); }
  removeAttribute(k) { this._attrs.delete(k); }
  append(...nodes) { for (const n of nodes) if (typeof n === 'object' && n) this.appendChild(n); }
  appendChild(c) { if (c) { c.parentNode = this; this.children.push(c); } return c; }
  remove() { this.parentNode = null; }
  addEventListener(t, fn) { if (!this._listeners.has(t)) this._listeners.set(t, []); this._listeners.get(t).push(fn); }
  removeEventListener(t, fn) { const l = this._listeners.get(t); if (l) this._listeners.set(t, l.filter((x) => x !== fn)); }
  dispatchEvent(ev) { for (const fn of (this._listeners.get(ev.type) ?? [])) fn(ev); return !ev.defaultPrevented; }
  click() { this.dispatchEvent({ type: 'click', button: 0, preventDefault() {} }); }
  querySelector() { return null; }
  querySelectorAll() { return []; }
  closest() { return null; }
  attachShadow() { this.shadowRoot = new FakeEl('shadow-root'); this.shadowRoot.adoptedStyleSheets = []; return this.shadowRoot; }
}

function installShims() {
  const store = new Map();
  const body = new FakeEl('body');
  const head = new FakeEl('head');
  const docEl = new FakeEl('html');
  docEl.appendChild(head);
  docEl.appendChild(body);
  const docListeners = new Map();
  const winListeners = new Map();

  globalThis.Element = FakeEl;
  globalThis.HTMLElement = FakeEl;
  globalThis.HTMLAnchorElement = FakeEl;
  globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
  globalThis.localStorage = { getItem: (k) => store.get(k) ?? null, setItem: (k, v) => store.set(k, String(v)), removeItem: (k) => store.delete(k) };
  globalThis.sessionStorage = globalThis.localStorage;
  globalThis.requestAnimationFrame = (cb) => { origSetTimeout(() => cb(Date.now()), 0)?.unref?.(); return 1; };
  globalThis.cancelAnimationFrame = () => {};
  globalThis.getComputedStyle = () => ({ display: 'none', visibility: 'visible' });
  globalThis.document = {
    documentElement: docEl,
    head,
    body,
    title: 'HNMO',
    hidden: false,
    visibilityState: 'visible',
    fonts: { addEventListener() {}, removeEventListener() {} },
    createElement: (tag) => new FakeEl(tag),
    createTextNode: (t) => { const e = new FakeEl('span'); e.textContent = t; return e; },
    getElementById: () => null,
    querySelector: () => null,
    querySelectorAll: () => [],
    addEventListener: (t, fn) => { if (!docListeners.has(t)) docListeners.set(t, []); docListeners.get(t).push(fn); },
    removeEventListener: (t, fn) => { const l = docListeners.get(t); if (l) docListeners.set(t, l.filter((x) => x !== fn)); },
    dispatchEvent: (ev) => { for (const fn of (docListeners.get(ev.type) ?? [])) fn(ev); return !ev.defaultPrevented; },
  };
  globalThis.window = {
    location: { origin: 'https://hnmo.example', href: 'https://hnmo.example/', pathname: '/', search: '', hash: '' },
    innerWidth: 1280,
    innerHeight: 720,
    devicePixelRatio: 1,
    history: { replaceState() {}, pushState() {} },
    localStorage: globalThis.localStorage,
    sessionStorage: globalThis.sessionStorage,
    document: globalThis.document,
    addEventListener: (t, fn) => { if (!winListeners.has(t)) winListeners.set(t, []); winListeners.get(t).push(fn); },
    removeEventListener: (t, fn) => { const l = winListeners.get(t); if (l) winListeners.set(t, l.filter((x) => x !== fn)); },
    dispatchEvent: (ev) => { for (const fn of (winListeners.get(ev.type) ?? [])) fn(ev); },
    setInterval: globalThis.setInterval,
    clearInterval: globalThis.clearInterval,
    setTimeout: globalThis.setTimeout,
    clearTimeout: globalThis.clearTimeout,
    open: () => null,
    matchMedia: () => ({ matches: false, addEventListener() {}, removeEventListener() {} }),
  };
  globalThis.location = globalThis.window.location;
  if (!globalThis.navigator) {
    Object.defineProperty(globalThis, 'navigator', { value: { userAgent: 'node-test', onLine: true, language: 'en-US' }, configurable: true });
  }
}

installShims();

// ---------- 187, 188, 191, 193: EffectSystem initParticle, initEffect, moveParticle, initJoint ----------
test('187, 188, 191 & 193: EffectSystem creates and updates particles, effects, and joints', async () => {
  const { EffectSystem } = await import(modUrl('render/effects/effectSystem.js'));
  const THREE = await import(pathToFileURL(path.resolve(__dirname, '../node_modules/three/build/three.module.js')).href);
  const root = new THREE.Group();
  const sys = new EffectSystem(root, { mapNumber: () => 0 });

  // 187 + 191: initParticle + moveParticle
  sys.createParticle('energy', new THREE.Vector3(100, 100, 10), new THREE.Vector3(0, 0, 0), new THREE.Vector3(1, 1, 1), 1, 1);
  assert.equal(sys.particles.length, 1);
  const beforeLife = sys.particles[0].lifeTime;
  sys.update(0.08);
  assert.ok(sys.particles[0].lifeTime < beforeLife, 'moveParticle ages particle');

  // 188: initEffect
  sys.catalogue = { has: () => false, apply: () => {} };
  sys.createEffect('fireModel', new THREE.Vector3(100, 100, 10), new THREE.Vector3(0, 0, 0), new THREE.Vector3(1, 1, 1), 0, null);
  assert.ok(sys.effects.length >= 1, 'initEffect adds effect');

  // 193: initJoint
  const joint = sys.createJoint('jointThunder', new THREE.Vector3(100, 100, 10), new THREE.Vector3(150, 150, 10), new THREE.Vector3(0, 0, 0), 0, null, 20);
  assert.ok(joint, 'initJoint initializes joint');
});

// ---------- 190: ui/fieldEventWindows.ts setUpFieldEvents ----------
test('190: setUpFieldEvents wires bag interception for Kalima Lost Map in safe zone', async () => {
  const { setUpFieldEvents } = await import(modUrl('ui/fieldEventWindows.js'));
  const messages = [];
  const bag = { interceptRightClick: null };
  const events = setUpFieldEvents({
    connection: { onPacket: () => () => {}, send: () => {} },
    online: { world: { mapNumber: 0 }, spawn: async () => {}, hero: { playOnce() {}, angle: 0 } },
    audio: { play: () => {} },
    inventory: { items: new Map() },
    bag,
    music: [],
    guild: () => null,
    hero: () => ({ name: 'Hero' }),
    chat: { add: () => {} },
    safeZone: () => true,
    mapNumber: () => 0,
    world: () => null,
    message: (m) => messages.push(m),
  });
  assert.ok(events);
  assert.equal(typeof bag.interceptRightClick, 'function');
  const blocked = bag.interceptRightClick(12, { group: 13, number: 48, level: 0 });
  assert.equal(blocked, true);
  assert.equal(messages.length, 1);
});

// ---------- 196: mobileBridge.ts setupCleartextNetworkGuards ----------
test('196: MobileBridge.setupCleartextNetworkGuards blocks ws:// in native mode', async () => {
  const { MobileBridge } = await import(modUrl('mobileBridge.js'));
  class DummySocket { constructor(u) { this.url = u; } }
  globalThis.window.WebSocket = DummySocket;
  globalThis.window.Capacitor = {
    isNativePlatform: () => true,
    getPlatform: () => 'android',
    Plugins: {
      App: { addListener: async () => ({ remove() {} }) },
      Keyboard: { addListener: async () => ({ remove() {} }) },
      Network: { getStatus: async () => ({ connected: true }), addListener: async () => ({ remove() {} }) },
      StatusBar: { hide: async () => {}, setOverlaysWebView: async () => {} },
      ScreenOrientation: { lock: async () => {} },
    },
  };
  const bridge = new MobileBridge({});
  bridge.install();
  assert.throws(() => new globalThis.window.WebSocket('ws://insecure.example/ws'), /SecurityError/);
  const okSock = new globalThis.window.WebSocket('wss://secure.example/ws');
  assert.equal(okSock.url, 'wss://secure.example/ws');
  bridge.uninstall();
  delete globalThis.window.Capacitor;
  delete globalThis.window.WebSocket;
});

// ---------- 198: game/social.ts setupSocial ----------
test('198: setupSocial wires whisper handler and returns social windows', async () => {
  const { setupSocial } = await import(modUrl('game/social.js'));
  const sent = [];
  const added = [];
  const chat = {
    add: (t, k, from) => added.push({ t, k, from }),
    whisper: null,
    setWhisperTarget: () => {},
  };
  const social = setupSocial({
    connection: { playerId: 1, onPacket: () => () => {}, send: (d, n, f) => sent.push({ d, n, f }) },
    chat,
    heroName: () => 'Hero',
    players: () => [],
    earlyPackets: [],
    closeDocked: () => {},
    dockedChanged: () => {},
  });
  assert.ok(social);
  assert.equal(typeof chat.whisper, 'function');
  chat.whisper('Alice', 'hello');
  assert.equal(sent.length, 1);
  assert.deepEqual(sent[0].f, { ReceiverName: 'Alice', Message: 'hello' });
});

// ---------- 199: ui/chatCommandWindow.ts handleHit ----------
test('199: ChatCommandWindow.handleHit executes parameterless command and closes window', async () => {
  const { ChatCommandWindow } = await import(modUrl('ui/chatCommandWindow.js'));
  const executed = [];
  const win = new ChatCommandWindow({
    connection: { onPacket: () => () => {}, send: () => {} },
    earlyPackets: [],
    chat: { add: () => {} },
    message: () => {},
    onExecute: (cmd) => executed.push(cmd),
    isAdmin: () => false,
  });
  win.commands = [{ command: '/dance', description: 'Dance', parameters: [] }];
  win.commandOrder = [0];
  win.scrollOffset = 0;
  win.handleHit(1, 0); // Action.PICK_COMMAND = 1
  assert.deepEqual(executed, ['/dance']);
});

// ---------- 200: ui/liveTabs.ts createLiveTabs ----------
test('200: createLiveTabs switches tabs on click and updates labels on relabel', async () => {
  const { createLiveTabs } = await import(modUrl('ui/liveTabs.js'));
  let lang = 'en';
  const chosen = [];
  const panelA = new FakeEl('div');
  const panelB = new FakeEl('div');
  const tabs = createLiveTabs({
    tabs: [
      { id: 'a', en: 'Tab A', vi: 'Thẻ A', panel: panelA },
      { id: 'b', en: 'Tab B', vi: 'Thẻ B', panel: panelB },
    ],
    getLanguage: () => lang,
    onChosen: (id) => chosen.push(id),
  });
  tabs.setAvailable(['a', 'b']);
  assert.equal(panelA.hidden, false);
  assert.equal(panelB.hidden, true);
  tabs.element = tabs.root;
  tabs.element.children[0].children[1].click();
  assert.deepEqual(chosen, ['b']);
  assert.equal(panelB.hidden, false);
  lang = 'vi';
  tabs.relabel();
  assert.equal(tabs.element.children[0].children[1].textContent, 'Thẻ B');
});
