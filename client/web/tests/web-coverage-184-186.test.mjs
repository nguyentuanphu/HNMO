// Behavioural unit tests for web coverage items 184 (mobileHud.ts :: buildDom) and 186 (settingsWindow.ts :: addExtras).
// Run: node --test client/web/tests/web-coverage-184-186.test.mjs (after npm run build).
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
    this.title = '';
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
      toggle: (x, f) => { const next = f === undefined ? !this._classes.has(x) : Boolean(f); if (next) this._classes.add(x); else this._classes.delete(x); return next; },
      [Symbol.iterator]: () => this._classes[Symbol.iterator](),
    };
    if (this.tagName === 'CANVAS') {
      this.width = 200;
      this.height = 200;
      this.getContext = () => ({ clearRect() {}, fillRect() {}, drawImage() {}, save() {}, restore() {}, transform() {}, beginPath() {}, arc() {}, stroke() {} });
    }
  }
  get childNodes() { return this.children; }
  get firstChild() { return this.children[0] ?? null; }
  get offsetWidth() { return 120; }
  get offsetHeight() { return 28; }
  get attributes() { return []; }
  get isConnected() { return true; }
  setAttribute(k, v) { this._attrs.set(k, String(v)); if (k === 'id') this.id = String(v); }
  getAttribute(k) { return k === 'id' && this.id ? this.id : (this._attrs.get(k) ?? null); }
  hasAttribute(k) { return this._attrs.has(k); }
  removeAttribute(k) { this._attrs.delete(k); }
  append(...nodes) { for (const n of nodes) if (typeof n === 'object' && n) this.appendChild(n); }
  appendChild(c) { if (c) { c.parentNode = this; this.children.push(c); } return c; }
  replaceChildren(...nodes) { this.children = []; this.append(...nodes); }
  prepend(...nodes) { for (const n of [...nodes].reverse()) if (typeof n === 'object' && n) { n.parentNode = this; this.children.unshift(n); } }
  after(...nodes) {
    if (!this.parentNode) return;
    const idx = this.parentNode.children.indexOf(this);
    if (idx < 0) return;
    const objs = nodes.filter((n) => typeof n === 'object' && n);
    objs.forEach((n) => { n.parentNode = this.parentNode; });
    this.parentNode.children.splice(idx + 1, 0, ...objs);
  }
  remove() { this.parentNode = null; }
  addEventListener(t, fn) { if (!this._listeners.has(t)) this._listeners.set(t, []); this._listeners.get(t).push(fn); }
  removeEventListener(t, fn) { const l = this._listeners.get(t); if (l) this._listeners.set(t, l.filter((x) => x !== fn)); }
  dispatchEvent(ev) { for (const fn of (this._listeners.get(ev.type) ?? [])) fn(ev); return !ev.defaultPrevented; }
  querySelector(sel) {
    if (sel.startsWith('#')) {
      for (const c of this.children) { if (c.id === sel.slice(1)) return c; const f = c.querySelector(sel); if (f) return f; }
    }
    return null;
  }
  querySelectorAll() { return []; }
  closest() { return null; }
  setPointerCapture() {}
  releasePointerCapture() {}
}

function installShims() {
  const store = new Map();
  const body = new FakeEl('body');
  const head = new FakeEl('head');
  const docEl = new FakeEl('html');
  docEl.appendChild(head);
  docEl.appendChild(body);
  globalThis.Element = FakeEl;
  globalThis.HTMLElement = FakeEl;
  globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
  globalThis.localStorage = { getItem: (k) => store.get(k) ?? null, setItem: (k, v) => store.set(k, String(v)), removeItem: (k) => store.delete(k) };
  globalThis.sessionStorage = globalThis.localStorage;
  globalThis.requestAnimationFrame = (cb) => { origSetTimeout(() => cb(Date.now()), 0)?.unref?.(); return 1; };
  globalThis.cancelAnimationFrame = () => {};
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
    addEventListener() {},
    removeEventListener() {},
    dispatchEvent() { return true; },
  };
  globalThis.window = {
    location: { origin: 'https://hnmo.example', href: 'https://hnmo.example/', pathname: '/', search: '', hash: '' },
    innerWidth: 1280,
    innerHeight: 720,
    devicePixelRatio: 1,
    localStorage: globalThis.localStorage,
    sessionStorage: globalThis.sessionStorage,
    document: globalThis.document,
    addEventListener() {},
    removeEventListener() {},
    dispatchEvent() { return true; },
    setInterval: globalThis.setInterval,
    clearInterval: globalThis.clearInterval,
    setTimeout: globalThis.setTimeout,
    clearTimeout: globalThis.clearTimeout,
    matchMedia: () => ({ matches: false, addEventListener() {}, removeEventListener() {} }),
  };
  if (!globalThis.navigator) {
    Object.defineProperty(globalThis, 'navigator', { value: { userAgent: 'node-test', onLine: true, language: 'en-US' }, configurable: true });
  }
}

installShims();

// ---------- 184: ui/mobileHud.ts MobileHud.buildDom ----------
test('184: MobileHud.buildDom builds minimap, quest tracker, thumbstick, and chat box', async () => {
  const { MobileHud } = await import(modUrl('ui/mobileHud.js'));
  const hud = new MobileHud({
    chat: { getMessages: () => [], onChange: () => () => {} },
    onMoveVector: () => {},
    onAction: () => {},
  });
  assert.ok(hud.root.querySelector('#mobileMiniMapCanvas'), 'minimap canvas created');
  assert.ok(hud.root.querySelector('#mobileQuestTracker'), 'quest tracker created');
  assert.ok(hud.root.querySelector('#mobileThumbstick'), 'thumbstick created');
  assert.ok(hud.root.querySelector('#mobileChatBox'), 'chat box created');
});

// ---------- 186: ui/settingsWindow.ts SettingsWindow.addExtras ----------
test('186: SettingsWindow.addExtras injects graphics quality and view distance controls', async () => {
  const { SettingsWindow } = await import(modUrl('ui/settingsWindow.js'));
  const target = {
    renderer: { domElement: new FakeEl('canvas'), getPixelRatio: () => 1, setPixelRatio() {}, shadowMap: { enabled: false } },
    scene: { fog: { near: 0, far: 1000 }, traverse() {} },
    camera: { far: 2000, updateProjectionMatrix() {} },
    setViewDistance: () => {},
  };
  const win = new SettingsWindow(target, {
    onChange: () => {},
    groundNamesState: () => false,
    setGroundNames: () => {},
  });
  const panels = [new FakeEl('div'), new FakeEl('div'), new FakeEl('div')];
  const doc = {
    root: {
      querySelectorAll: (sel) => (sel === '.option-tab-panel' ? panels : []),
      querySelector: () => null,
    },
    update: () => {},
  };
  win.addExtras(doc);
  assert.ok(panels[1].querySelector('#hnmo_low_spec'), 'low-spec row added');
  assert.ok(panels[1].querySelector('#hnmo_battery_saver'), 'battery saver row added');
  assert.ok(panels[1].querySelector('#hnmo_view_distance'), 'view distance row added');
  assert.ok(panels[1].querySelector('#hnmo_texture_quality'), 'texture quality row added');
});
