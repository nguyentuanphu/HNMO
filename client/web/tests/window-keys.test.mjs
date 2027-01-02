// The keys which open windows in the game. src/game/windowKeys.ts holds the list of the HNMO and Season 9 windows, the
// same as the desktop's (client/src/source/UI/Hnmo/HnmoShortcuts.h); the game's own windows ask for a plain letter.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs, { readFileSync, readdirSync } from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { OLD_WINDOW_KEYS, WINDOW_KEYS, installWindowKeys, isPlainKey, isTyping, windowForKey } from '../public/js/game/windowKeys.js';

const read = (path) => readFileSync(new URL(path, import.meta.url), 'utf8').replaceAll('\r\n', '\n');
const main = read('../src/main.ts');
const sources = readdirSync(new URL('../src/', import.meta.url), { recursive: true })
  .map((name) => name.replaceAll('\\', '/')).filter((name) => name.endsWith('.ts') && name !== 'game/windowKeys.ts');

/** The press of 'Shift+T' as the browser reports it. */
function press(name) {
  const [key, ...held] = name.split('+').reverse();
  const shiftKey = held.includes('Shift');
  return {
    key: key.length === 1 && !shiftKey ? key.toLowerCase() : key, code: key.length === 1 ? `Key${key}` : key,
    shiftKey, altKey: held.includes('Alt'), ctrlKey: held.includes('Ctrl'), metaKey: false,
  };
}

test('no key opens two windows, and none is a key of the game itself', () => {
  const keys = WINDOW_KEYS.map(({ key }) => key);
  assert.equal(new Set(keys).size, keys.length);
  assert.equal(new Set(WINDOW_KEYS.map(({ name }) => name)).size, keys.length);
  // Letters of the game's own windows and potions, the auto play's tabs and the switches of the settings.
  const own = ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'I', 'M', 'P', 'Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X', 'Z', 'Shift+Z', 'Alt+Z', 'Shift+L', 'Alt+P', 'Alt+O', 'Alt+W', 'Alt+R'];
  assert.deepEqual(keys.filter((key) => own.includes(key)), []);
  for (const old of Object.keys(OLD_WINDOW_KEYS)) assert.ok(!keys.includes(old), old);
});

test('the desktop has the same windows on the same keys', () => {
  const desktop = [...read('../../src/source/UI/Hnmo/HnmoShortcuts.h').matchAll(/\{"(\w+)", "([^"]+)"\}/g)].map((found) => `${found[1]}: ${found[2]}`);
  const web = WINDOW_KEYS.filter(({ only }) => only !== 'web').map(({ name, key }) => `${name}: ${key}`);
  assert.deepEqual(desktop, web); // in the same order, too
  const group = ({ key }) => ['', 'Shift', 'Alt', 'Ctrl'].indexOf(key.includes('+') ? key.split('+')[0] : '');
  const groups = WINDOW_KEYS.map(group);
  assert.deepEqual(groups, [...groups].sort());
});

test('a window has the same names and seasons as in the desktop menu', () => {
  const rows = [...read('../../src/source/UI/Hnmo/HnmoWindowList.cpp').matchAll(/Entry<\w+>\("(\w+)", "\w+", "([^"]+)", "([^"]+)", (true|false)/g)];
  assert.ok(rows.length > 20);
  for (const [, name, en, vi, classic] of rows) {
    if (name === 'guide' || name === 'eventAlerts') continue; // F1 on the web / no key of its own on the desktop
    const entry = WINDOW_KEYS.find((window) => window.name === name);
    assert.ok(entry, `${name} has no key`);
    assert.deepEqual([entry.en, entry.vi, String(entry.classic)], [en, vi, classic], name);
  }
});

test('each press finds its window only, and a letter with Shift is no plain letter', () => {
  for (const { name, key, only } of WINDOW_KEYS) {
    assert.equal(windowForKey(press(key))?.entry.name, only === 'desktop' ? undefined : name, key);
    if (key.includes('+')) assert.ok(!isPlainKey(press(key), key.at(-1)), key);
  }
  assert.ok(isPlainKey(press('T'), 'T'));
  assert.equal(windowForKey({ ...press('Alt+G'), ctrlKey: true }), undefined); // AltGr
  assert.equal(windowForKey({ ...press('H'), metaKey: true }), undefined);
});

test('the old keys of the web game name the new one and open nothing', () => {
  const heard = [];
  const listeners = [];
  globalThis.window = { addEventListener: (_type, listener) => listeners.push(listener) };
  globalThis.Element = class {};
  const said = [];
  let vietnamese = true;
  installWindowKeys({
    toggle: Object.fromEntries(WINDOW_KEYS.map(({ name }) => [name, () => heard.push(name)])),
    offered: ({ name }) => name !== 'vip', bagOpen: () => bag, message: (text) => said.push(text), vietnamese: () => vietnamese,
  });
  let bag = false;
  const send = (key, extra = {}) => listeners[0]({ ...press(key), defaultPrevented: false, repeat: false, composedPath: () => [], target: null, preventDefault() {}, ...extra });
  send('F6');
  vietnamese = false;
  send('F6');
  send('Shift+R'); // the potion of R, also with Shift
  assert.deepEqual(said, ['Chợ: bấm Shift+T', 'Market: press Shift+T']);
  assert.deepEqual(heard, []);
  send('Shift+T');
  send('Shift+T', { repeat: true });
  send('Alt+U'); // not offered here
  send('K');
  bag = true;
  send('K'); // the bag's extension
  assert.deepEqual(heard, ['market', 'community']);
  // In a text field, also inside a window of the game, no key works.
  const field = new globalThis.Element();
  field.closest = (selector) => (selector.includes('input') ? field : null);
  send('Shift+T', { composedPath: () => [field] });
  assert.ok(isTyping({ composedPath: () => [field], target: null }));
  assert.deepEqual(heard, ['market', 'community']);
  delete globalThis.window;
  delete globalThis.Element;
});

test('the game opens every window of the list, and no other file listens to one of these keys', () => {
  const block = main.slice(main.indexOf('installWindowKeys({'), main.indexOf('offered: ({ name'));
  const elsewhere = { settings: '../src/ui/settingsWindow.ts' };
  for (const { name, key, only } of WINDOW_KEYS) {
    if (only === 'desktop') continue;
    if (elsewhere[name]) assert.ok(read(elsewhere[name]).includes(`isPlainKey(event, '${key}')`), name);
    else assert.match(block, new RegExp(`\\n +${name}: \\(\\) => `), name);
  }
  for (const name of sources) assert.ok(!/event\.key === 'F(?:6|7|8|9|10)'/.test(read(`../src/${name}`)), name);
});

test('no plain letter reacts with Shift held', () => {
  const loose = [];
  for (const name of sources) {
    if (!/^(?:main|game\/|ui\/)/.test(name)) continue;
    read(`../src/${name}`).split('\n').forEach((line, index) => {
      if (/event\.key\.toLowerCase\(\) [!=]== '[a-y]'/.test(line)) loose.push(`${name}:${index + 1}`);
    });
  }
  assert.deepEqual(loose, []);
  assert.match(read('../src/game/social.ts'), /event\.altKey \|\| event\.metaKey \|\| event\.shiftKey \|\| event\.repeat\) return;/);
});

test('the potions of Q, W, E and R work with and without Shift, and no window takes these presses', () => {
  assert.match(main, /if \(slot < 0 \|\| event\.altKey \|\| event\.metaKey\) return;/);
  for (const letter of ['Q', 'W', 'E', 'R']) {
    assert.equal(windowForKey(press(letter)), undefined);
    assert.equal(windowForKey(press(`Shift+${letter}`)), undefined);
  }
});

test('texts name the keys of the list', () => {
  const old = /\((?:Shift\+F6|F6|F7|F8|F9|F10|Shift\+R)\b|Shift\+F6|Shift\+R\b/;
  for (const name of sources) {
    read(`../src/${name}`).split('\n').forEach((line, index) => {
      if (/^\s*(?:\/\/|\*|\/\*)/.test(line)) return;
      assert.ok(!old.test(line), `${name}:${index + 1}: ${line.trim()}`);
    });
  }
  // The server's chat lines, the admin panel and the website's answers.
  const told = /\(F(?:6|7|8|9|10)\)|Shift\+F6|Shift\+R\b|(?:press|presses|with|bấm|nhấn|phím|bằng) F(?:6|7|8|9|10)\b/i;
  for (const folder of ['GameLogic/PlugIns', 'Web/AdminPanel']) {
    const root = new URL(`../../../server/src/${folder}/`, import.meta.url);
    for (const name of readdirSync(root, { recursive: true })) {
      if (/(?:^|[\\/])(?:bin|obj|wwwroot|node_modules)[\\/]/.test(name) || !/\.(?:cs|razor|resx)$/.test(name)) continue;
      assert.doesNotMatch(readFileSync(new URL(name.replaceAll('\\', '/'), root), 'utf8'), told, name);
    }
  }
  const muHelper = read('../../src/source/UI/MuHelper/MuHelperConfigWindow.cpp');
  assert.doesNotMatch(muHelper, told);
  const guide = read('../public/guide.html');
  assert.doesNotMatch(guide, /\bF(?:6|7|8|9|10)\b|Shift\+R\b/);
  assert.match(guide, /id="window-keys"/);
  assert.ok(!read('../src/giftBoxTexts.ts').includes('Alt+M'));
});

test('Classic opens no window it does not have, by key or by menu event', () => {
  assert.match(main, /return \(classic \|\| !realmFeatures\(\)\.isClassic\) && \(!season9 \|\| currentSeason\(\) === 's9'\);/);
  const lines = main.split('\n');
  for (const name of ['market', 'escrow', 'jewelBank', 'marriage', 'seasonPlan', 'leftovers', 'mountChain']) {
    assert.equal(WINDOW_KEYS.find((entry) => entry.name === name).classic, false);
    const uses = lines.flatMap((line, index) => line.includes(`${name}.open()`) ? [index] : []);
    assert.ok(uses.length >= 1, `${name}: no opener found`);
    for (const index of uses) {
      assert.ok(lines.slice(index - 5, index + 1).some((line) => line.includes('realmFeatures().isClassic')), `main.ts:${index + 1} opens ${name} without asking for Classic`);
    }
  }
});

function installBehavioralWindowEnv() {
  const keys = [
    'window', 'document', 'Element', 'HTMLElement', 'HTMLInputElement', 'HTMLSelectElement', 'HTMLCanvasElement',
    'ShadowRoot', 'Node', 'DOMParser', 'localStorage', 'getComputedStyle', 'matchMedia', 'requestAnimationFrame',
    'cancelAnimationFrame', 'devicePixelRatio', 'setInterval', 'clearInterval', 'setTimeout', 'clearTimeout', 'fetch',
    'MutationObserver',
  ];
  const prev = Object.fromEntries(keys.map((k) => [k, globalThis[k]]));
  const intervals = new Set();
  const timeouts = new Set();
  const windowListeners = new Map();
  const storage = new Map();
  const webRoot = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');

  class MiniClassList {
    constructor(el) { this.el = el; this.set = new Set(); }
    _syncFromString(str) { this.set = new Set(String(str || '').split(/\s+/).filter(Boolean)); }
    _syncToEl() { this.el._className = [...this.set].join(' '); }
    add(...tokens) { for (const t of tokens) if (t) this.set.add(t); this._syncToEl(); }
    remove(...tokens) { for (const t of tokens) this.set.delete(t); this._syncToEl(); }
    toggle(token, force) {
      const want = force === undefined ? !this.set.has(token) : Boolean(force);
      if (want) this.set.add(token); else this.set.delete(token);
      this._syncToEl();
      return want;
    }
    contains(token) { return this.set.has(token); }
    [Symbol.iterator]() { return this.set.values(); }
  }
  class MiniStyle {
    constructor() { this.props = new Map(); }
    setProperty(k, v) { this.props.set(k, String(v)); }
    getPropertyValue(k) { return this.props.get(k) ?? ''; }
    removeProperty(k) { this.props.delete(k); }
  }
  const styleProxy = (backing) => new Proxy(backing, {
    get: (target, prop) => (prop in target ? (typeof target[prop] === 'function' ? target[prop].bind(target) : target[prop]) : target.props.get(String(prop)) ?? ''),
    set: (target, prop, value) => { if (prop === 'props') target.props = value; else target.props.set(String(prop), String(value)); return true; },
  });
  class MiniNode {
    constructor() { this.childNodes = []; this.parentNode = null; this.parentElement = null; }
    get isConnected() { let cur = this; while (cur) { if (cur === docObj.body || cur === docObj.documentElement) return true; cur = cur.parentNode ?? cur.host ?? null; } return false; }
    append(...nodes) { for (const n of nodes) { const node = typeof n === 'string' ? new MiniText(n) : n; if (!node) continue; node.parentNode = this; node.parentElement = this instanceof MiniElement ? this : null; this.childNodes.push(node); } }
    prepend(...nodes) { for (const n of [...nodes].reverse()) { const node = typeof n === 'string' ? new MiniText(n) : n; if (!node) continue; node.parentNode = this; node.parentElement = this instanceof MiniElement ? this : null; this.childNodes.unshift(node); } }
    replaceChildren(...nodes) { this.childNodes = []; this.append(...nodes); }
    after(...nodes) {
      if (!this.parentNode) return;
      const idx = this.parentNode.childNodes.indexOf(this);
      const added = nodes.map((n) => (typeof n === 'string' ? new MiniText(n) : n)).filter(Boolean);
      for (const n of added) { n.parentNode = this.parentNode; n.parentElement = this.parentElement; }
      this.parentNode.childNodes.splice(idx + 1, 0, ...added);
    }
    replaceWith(...nodes) {
      if (!this.parentNode) return;
      const idx = this.parentNode.childNodes.indexOf(this);
      const added = nodes.map((n) => (typeof n === 'string' ? new MiniText(n) : n)).filter(Boolean);
      for (const n of added) { n.parentNode = this.parentNode; n.parentElement = this.parentElement; }
      this.parentNode.childNodes.splice(idx, 1, ...added);
      this.parentNode = null; this.parentElement = null;
    }
    remove() { if (!this.parentNode) return; const i = this.parentNode.childNodes.indexOf(this); if (i >= 0) this.parentNode.childNodes.splice(i, 1); this.parentNode = null; this.parentElement = null; }
    cloneNode(deep = false) {
      if (this instanceof MiniText) return new MiniText(this.nodeValue);
      const copy = new MiniElement(this.tagName);
      copy._className = this._className; copy.classList._syncFromString(this._className); copy.id = this.id;
      for (const [k, v] of this.attrs) copy.attrs.set(k, v);
      if (deep) copy.append(...this.childNodes.map((c) => c.cloneNode(true)));
      return copy;
    }
    getRootNode() { let cur = this; while (cur.parentNode) cur = cur.parentNode; return cur; }
    get textContent() { return this.childNodes.map((c) => (c instanceof MiniText ? c.nodeValue : c.textContent)).join(''); }
    set textContent(v) { this.childNodes = v ? [new MiniText(String(v))] : []; }
  }
  class MiniText extends MiniNode {
    constructor(v) { super(); this.nodeValue = String(v); this.nodeType = 3; }
    get textContent() { return this.nodeValue; }
    set textContent(v) { this.nodeValue = String(v); }
  }
  function matchesSimple(el, selector) {
    const s = selector.trim();
    if (!s) return false;
    if (s.includes(',')) return s.split(',').some((p) => matchesSimple(el, p));
    if (s.includes('>') || s.includes(' ')) return matchesSimple(el, s.split(/[\s>]+/).filter(Boolean).pop() ?? '');
    let rest = s;
    const tag = /^([a-zA-Z0-9_-]+)/.exec(rest);
    if (tag) { if (el.tagName.toLowerCase() !== tag[1].toLowerCase()) return false; rest = rest.slice(tag[1].length); }
    for (const m of rest.matchAll(/#([a-zA-Z0-9_-]+)/g)) if (el.id !== m[1]) return false;
    for (const m of rest.matchAll(/\.([a-zA-Z0-9_-]+)/g)) if (!el.classList.contains(m[1])) return false;
    for (const m of rest.matchAll(/\[([^\]=]+)(?:="([^"]*)")?\]/g)) {
      if (!el.hasAttribute(m[1])) return false;
      if (m[2] !== undefined && el.getAttribute(m[1]) !== m[2]) return false;
    }
    return true;
  }
  function collectAll(root, selector, out = []) {
    for (const ch of root.childNodes) if (ch instanceof MiniElement) { if (matchesSimple(ch, selector)) out.push(ch); collectAll(ch, selector, out); }
    return out;
  }
  class MiniElement extends MiniNode {
    constructor(tag) {
      super();
      this.nodeType = 1; this.tagName = tag.toUpperCase(); this._className = ''; this.classList = new MiniClassList(this);
      this.style = styleProxy(new MiniStyle()); this.dataset = {}; this.attrs = new Map(); this.listeners = new Map();
      this.id = ''; this.title = ''; this.hidden = false; this.shadowRoot = null;
      this.offsetWidth = 190; this.offsetHeight = 429; this.clientWidth = 190; this.clientHeight = 429; this.scrollHeight = 429; this.offsetLeft = 0; this.offsetTop = 0;
    }
    get className() { return this._className; }
    set className(v) { this._className = String(v || ''); this.classList._syncFromString(this._className); }
    get children() { return this.childNodes.filter((c) => c instanceof MiniElement); }
    get attributes() {
      const list = [...this.attrs.entries()].map(([name, value]) => ({ name, value }));
      if (this.id) list.push({ name: 'id', value: this.id });
      if (this._className) list.push({ name: 'class', value: this._className });
      return list;
    }
    setAttribute(k, v) { const val = String(v); this.attrs.set(k, val); if (k === 'id') this.id = val; else if (k === 'class') this.className = val; }
    getAttribute(k) { return k === 'id' ? (this.id || null) : k === 'class' ? (this._className || null) : (this.attrs.get(k) ?? null); }
    hasAttribute(k) { return k === 'id' ? Boolean(this.id) : k === 'class' ? Boolean(this._className) : this.attrs.has(k); }
    removeAttribute(k) { this.attrs.delete(k); if (k === 'id') this.id = ''; if (k === 'class') this.className = ''; }
    attachShadow() { this.shadowRoot = new MiniShadowRoot(this); return this.shadowRoot; }
    querySelector(sel) { return collectAll(this, sel)[0] ?? null; }
    querySelectorAll(sel) { return collectAll(this, sel); }
    getElementById(id) { return this.querySelector(`#${id}`); }
    addEventListener(type, fn) { const l = this.listeners.get(type) ?? []; l.push(fn); this.listeners.set(type, l); }
    removeEventListener(type, fn) { const l = this.listeners.get(type); if (l) { const i = l.indexOf(fn); if (i >= 0) l.splice(i, 1); } }
    getBoundingClientRect() { const l = parseFloat(this.style.left) || 0, t = parseFloat(this.style.top) || 0; return { left: l, top: t, width: this.offsetWidth, height: this.offsetHeight, right: l + this.offsetWidth, bottom: t + this.offsetHeight }; }
    closest(sel) { let cur = this; while (cur instanceof MiniElement) { if (matchesSimple(cur, sel)) return cur; cur = cur.parentElement; } return null; }
    contains(other) { let cur = other; while (cur) { if (cur === this) return true; cur = cur.parentNode; } return false; }
    matches(sel) { return matchesSimple(this, sel); }
    focus() {}
    blur() {}
  }
  class MiniShadowRoot extends MiniElement { constructor(host) { super('shadow-root'); this.host = host; } }
  class MiniCanvas extends MiniElement {
    constructor() { super('canvas'); this.width = 1; this.height = 1; }
    getContext() { return { clearRect() {}, drawImage() {}, fillRect() {}, measureText: (t) => ({ width: String(t ?? '').length * 6 }), font: '', textRendering: '' }; }
    toDataURL() { return 'data:image/png;base64,'; }
  }
  function parseHtml(html) {
    const doc = {
      head: new MiniElement('head'), body: new MiniElement('body'), documentElement: new MiniElement('html'),
      getElementById(id) { return this.body.getElementById(id) ?? this.head.getElementById(id); },
      querySelector(sel) { return this.body.querySelector(sel) ?? this.head.querySelector(sel); },
      querySelectorAll(sel) { return [...this.head.querySelectorAll(sel), ...this.body.querySelectorAll(sel)]; },
      importNode(node, deep) { return node.cloneNode(deep); },
    };
    const bodyMatch = /<body([^>]*)>([\s\S]*?)<\/body>/i.exec(html);
    for (const m of (bodyMatch?.[1] ?? '').matchAll(/(\w[\w-]*)="([^"]*)"/g)) doc.body.setAttribute(m[1], m[2]);
    const stack = [doc.body];
    for (const m of (bodyMatch?.[2] ?? html).matchAll(/<\/?([a-zA-Z0-9_-]+)([^>]*)>|([^<]+)/g)) {
      if (m[3]) { if (m[3].trim()) stack[stack.length - 1].append(new MiniText(m[3])); continue; }
      const tag = m[1].toLowerCase();
      if (m[0].startsWith('</')) { if (stack.length > 1) stack.pop(); continue; }
      if (tag === 'head' || tag === 'rml' || tag === 'link') continue;
      const el = new MiniElement(tag);
      for (const a of (m[2] ?? '').matchAll(/([\w:-]+)="([^"]*)"/g)) el.setAttribute(a[1], a[2]);
      stack[stack.length - 1].append(el);
      if (!m[0].endsWith('/>')) stack.push(el);
    }
    return doc;
  }
  const docObj = {
    head: new MiniElement('head'), documentElement: new MiniElement('html'), body: new MiniElement('body'), activeElement: null,
    fonts: { load: async () => [], addEventListener() {} },
    createElement(tag) { return tag.toLowerCase() === 'canvas' ? new MiniCanvas() : new MiniElement(tag.toLowerCase()); },
    importNode(node, deep) { return node.cloneNode(deep); },
    getElementById(id) { return this.body.getElementById(id); },
    querySelector(sel) { return this.body.querySelector(sel); },
    querySelectorAll(sel) { return this.body.querySelectorAll(sel); },
  };
  docObj.documentElement.append(docObj.head, docObj.body);
  const winObj = {
    innerWidth: 1280, innerHeight: 720, devicePixelRatio: 1,
    setInterval: (...args) => globalThis.setInterval(...args), clearInterval: (id) => globalThis.clearInterval(id),
    setTimeout: (...args) => globalThis.setTimeout(...args), clearTimeout: (id) => globalThis.clearTimeout(id),
    addEventListener(type, fn) { const s = windowListeners.get(type) ?? new Set(); s.add(fn); windowListeners.set(type, s); },
    removeEventListener(type, fn) { windowListeners.get(type)?.delete(fn); },
    dispatchEvent(event) { for (const fn of [...(windowListeners.get(event.type) ?? [])]) fn(event); return true; },
    matchMedia: (query) => ({ matches: false, media: query }),
  };
  Object.assign(globalThis, {
    Element: MiniElement, HTMLElement: MiniElement, HTMLInputElement: MiniElement, HTMLSelectElement: MiniElement,
    HTMLCanvasElement: MiniCanvas, ShadowRoot: MiniShadowRoot, Node: MiniNode,
    DOMParser: class { parseFromString(s) { return parseHtml(s); } },
    document: docObj, window: winObj, devicePixelRatio: 1,
    localStorage: { getItem: (k) => storage.get(k) ?? null, setItem: (k, v) => storage.set(k, String(v)), removeItem: (k) => storage.delete(k) },
    getComputedStyle: (el) => ({ fontFamily: 'sans-serif', lineHeight: '14px', fontWeight: '400', fontSize: '12px', display: el?.style?.display || 'block', visibility: 'visible', getPropertyValue: (k) => el?.style?.getPropertyValue?.(k) ?? '' }),
    matchMedia: winObj.matchMedia, requestAnimationFrame: () => 1, cancelAnimationFrame: () => {},
    MutationObserver: class { observe() {} disconnect() {} },
    setInterval: (...args) => { const id = prev.setInterval(...args); id?.unref?.(); intervals.add(id); return id; },
    clearInterval: (id) => { intervals.delete(id); prev.clearInterval(id); },
    setTimeout: (fn, ms, ...args) => {
      let id;
      id = prev.setTimeout((...cbArgs) => { timeouts.delete(id); fn(...cbArgs); }, ms, ...args);
      timeouts.add(id);
      return id;
    },
    clearTimeout: (id) => { timeouts.delete(id); prev.clearTimeout(id); },
    fetch: async (input) => {
      const url = String(input);
      if (url.endsWith('.rml')) return new Response('<rml><head></head><body><div id="panel"><div id="content_root"></div><div id="item_view"></div><div id="item_grid"></div><div class="entry-item-box"></div><div id="btn_exit"></div><div id="frame_corner_close"></div></div></body></rml>', { status: 200 });
      if (url.startsWith('/data/')) {
        const rel = url.replace(/^\/+/, '');
        for (const p of [path.join(webRoot, 'public', rel), path.resolve(webRoot, '..', 'src', 'bin', 'Data', rel.slice('data/'.length))]) {
          if (fs.existsSync(p)) return new Response(fs.readFileSync(p), { status: 200 });
        }
      }
      return new Response('', { status: 404 });
    },
  });
  return {
    webRoot,
    waitSettle: () => new Promise((r) => prev.setTimeout(r, 25)),
    cleanup() {
      for (const id of intervals) prev.clearInterval(id);
      for (const id of timeouts) prev.clearTimeout(id);
      intervals.clear(); timeouts.clear();
      Object.assign(globalThis, prev);
    },
  };
}

test('RightDockCoordinator closes NPC entry/siege/Kanturu/duel watch with CloseNpcRequest once only on player-opened transitions', async () => {
  const env = installBehavioralWindowEnv();
  const jsUrl = (rel) => pathToFileURL(path.resolve(env.webRoot, 'public/js', rel)).href;
  let kanturu = null;
  let setSeason = null;
  let parseSeason = null;
  try {
    ({ setSeason, parseSeason } = await import(jsUrl('dataRoot.js')));
    setSeason(parseSeason('s6'));
    const { RightDockCoordinator } = await import(jsUrl('ui/rightDockCoordinator.js'));
    const { Inventory, NpcWindow } = await import(jsUrl('game/inventory.js'));
    const { ItemWindows } = await import(jsUrl('ui/itemWindows.js'));
    const { Party } = await import(jsUrl('game/party.js'));
    const { PartyWindow } = await import(jsUrl('ui/partyWindow.js'));
    const { setUpEvents } = await import(jsUrl('ui/eventWindows.js'));
    const { setUpInstanceEvents } = await import(jsUrl('ui/instanceEventWindows.js'));
    const { KanturuGateway } = await import(jsUrl('ui/kanturuWindow.js'));
    const { setUpDuelAndGens } = await import(jsUrl('ui/duelAndGens.js'));
    const { CastleSiege } = await import(jsUrl('game/castleSiege.js'));
    const { GuardWindow, SeniorWindow, GatekeeperWindow, GateSwitchWindow, CatapultWindow } = await import(jsUrl('ui/castleSiegeWindows.js'));
    const { QuestWindows } = await import(jsUrl('ui/questWindows.js'));
    const { QuestLog } = await import(jsUrl('game/quests.js'));

    const listeners = [];
    const sent = [];
    const connection = {
      playerId: 1,
      onPacket(fn) { listeners.push(fn); return () => { const i = listeners.indexOf(fn); if (i >= 0) listeners.splice(i, 1); }; },
      send(group, name, fields) { sent.push({ group, name, fields }); },
      dispatch(bytes) { for (const fn of [...listeners]) fn(new Uint8Array(bytes)); },
    };
    const countPackets = (packetName) => sent.filter((p) => p.group === 'ClientToServer' && p.name === packetName).length;
    const clearPackets = () => { sent.length = 0; };
    const hasDoc = (cls) => Boolean(document.querySelector(`.${cls}`));
    const waitUntil = async (pred, label) => {
      for (let i = 0; i < 100; i++) {
        if (pred()) return;
        await Promise.resolve();
        await new Promise((r) => setTimeout(r, 2));
      }
      assert.ok(pred(), `Timed out waiting for ${label}`);
    };

    const inventory = new Inventory(connection, { money: 10000 });
    const itemWindows = new ItemWindows({ inventory, parent: document.body });
    const party = new Party(connection, () => 'Hero');
    let senior = null;
    const coordinator = new RightDockCoordinator({
      applyToItemWindows: (dockedRight, widthPx) => {
        itemWindows.dockedRight = dockedRight;
        itemWindows.dockedRightWidth = widthPx;
        itemWindows.placeAll();
      },
      leftColumnsWidth: () => itemWindows.leftColumnsWidth,
      closeExternal: (fromPlayer) => senior?.window.close(fromPlayer),
    });
    coordinator.register('inventory', { isOpen: () => itemWindows.bag.isOpen, close: () => itemWindows.closeAll() });
    coordinator.register('inventory_secondary', { isOpen: () => itemWindows.shop.isOpen || itemWindows.vault.isOpen, close: () => itemWindows.closeSecondary() });
    itemWindows.onWillOpen = (kind) => coordinator.willOpen(kind === 'bag' ? 'inventory' : kind === 'extension' ? 'inventory_extension' : 'inventory_secondary', kind !== 'secondary');

    const partyWindow = new PartyWindow({
      connection, party, heroName: 'Hero', mapName: () => 'Lorencia',
      onOpen: () => coordinator.willOpen('party', true),
      onToggle: (open) => coordinator.setOpen('party', open, partyWindow.dockedWidth),
    });
    coordinator.register('party', { slotOrder: 1, isOpen: () => partyWindow.isOpen, dockedWidth: () => partyWindow.dockedWidth, close: () => partyWindow.close(), place: () => partyWindow.place() });

    const audio = { play: () => {}, stop: () => {} };
    const events = setUpEvents({
      connection, heroName: 'Hero', hero: () => ({ level: 400, classIndex: 0, master: false }),
      mapNumber: () => 0, flags: () => null, safeZone: () => true, message: () => {}, audio,
      closeOthers: () => coordinator.willOpen('blood_castle_enter', false),
      dockRight: () => coordinator.rightOffsetFor('blood_castle_enter'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onEntryToggle: (open, w) => coordinator.setOpen('blood_castle_enter', open, w),
      bag: itemWindows.bag, inventory,
    });
    coordinator.register('blood_castle_enter', {
      slotOrder: 1, isOpen: () => events.entry.isOpen, dockedWidth: () => events.entry.dockedWidth,
      close: () => events.close(false), place: () => events.entry.place(),
    });

    const instanceEvents = setUpInstanceEvents({
      connection, events, heroName: 'Hero', hero: () => ({ level: 400, classIndex: 0, master: false }),
      heroCharacter: () => null, heroId: () => 1, characters: () => [], mapNumber: () => 0,
      message: () => {}, audio, sounds: { eventMusicState: null },
      closeOthers: (opening) => coordinator.willOpen(opening === 'doppelganger' ? 'doppelganger_enter' : opening === 'imperialGuardian' ? 'empire_guardian_enter' : 'cursed_temple_entry', false),
      dockRight: (w) => coordinator.rightOffsetFor(w === 'doppelganger' ? 'doppelganger_enter' : 'empire_guardian_enter'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onEntryToggle: (w, open, width) => coordinator.setOpen(w === 'doppelganger' ? 'doppelganger_enter' : 'empire_guardian_enter', open, width),
      bag: itemWindows.bag, inventory, online: {}, pickPlayer: () => null,
    });
    coordinator.register('cursed_temple_entry', { isOpen: () => instanceEvents.templeEntry.isOpen, close: (fromPlayer = false) => instanceEvents.templeEntry.close(fromPlayer) });
    coordinator.register('doppelganger_enter', { slotOrder: 1, isOpen: () => instanceEvents.doppelgangerEntry.isOpen, dockedWidth: () => instanceEvents.doppelgangerEntry.dockedWidth, close: (fromPlayer = false) => instanceEvents.doppelgangerEntry.close(fromPlayer), place: () => instanceEvents.doppelgangerEntry.place() });
    coordinator.register('empire_guardian_enter', { slotOrder: 1, isOpen: () => instanceEvents.imperialEntry.isOpen, dockedWidth: () => instanceEvents.imperialEntry.dockedWidth, close: (fromPlayer = false) => instanceEvents.imperialEntry.close(fromPlayer), place: () => instanceEvents.imperialEntry.place() });

    kanturu = new KanturuGateway({
      connection, ok: () => {}, messageBoxOpen: () => false, equipment: () => new Map(), tagsOf: () => [],
      hero: () => null, heroAlive: () => true, click: () => {},
      closeOthers: () => coordinator.willOpen('kanturu_enter', false),
    });
    coordinator.register('kanturu_enter', { isOpen: () => kanturu.isOpen, close: (fromPlayer = false) => kanturu.close(fromPlayer) });

    const duelAndGens = setUpDuelAndGens({
      connection, heroName: 'Hero', hero: () => ({ id: 1, cell: { x: 0, y: 0 }, group: {} }), players: () => [],
      level: () => 400, mapNumber: () => 0,
      chat: { add: () => {}, send: undefined }, buffs: { has: () => false, onChange: () => () => {} },
      quests: { gensInfluence: () => 0, gensAnswered: () => {} },
      camera: {}, canvas: document.createElement('canvas'), click: () => {}, sound: () => {}, duelBlocked: () => false,
      closeOthers: (opening, fromPlayer = false) => coordinator.willOpen(opening === 'gens' ? 'gens_ranking' : 'duel_watch', fromPlayer),
      dockRight: (w) => coordinator.rightOffsetFor(w === 'gens' ? 'gens_ranking' : 'duel_watch'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onDockedToggle: (w, open, width) => coordinator.setOpen(w === 'gens' ? 'gens_ranking' : 'duel_watch', open, width),
      earlyPackets: [],
    });
    coordinator.register('duel_watch', {
      slotOrder: 1, isOpen: () => duelAndGens.watchList.isOpen, dockedWidth: () => duelAndGens.watchList.dockedWidth,
      close: (fromPlayer = false) => { if (fromPlayer) duelAndGens.watchList.close(); else duelAndGens.watchList.hide(); },
      place: () => duelAndGens.watchList.place(),
    });
    coordinator.register('gens_ranking', { slotOrder: 1, isOpen: () => duelAndGens.gensWindow.isOpen, dockedWidth: () => duelAndGens.gensWindow.dockedWidth, close: () => duelAndGens.gensWindow.close(), place: () => duelAndGens.gensWindow.place() });

    const siege = new CastleSiege(connection, {
      mapNumber: () => 30, message: () => {}, notice: () => {}, ok: () => {}, progress: () => {}, clearProgress: () => {},
      object: () => null, setNoMove: () => {}, gateMoved: () => {}, catapultFired: () => {}, battleTerrain: () => {},
      open: () => {}, ownerMark: () => {}, taxRate: () => {},
    });
    let guard = null, gatekeeper = null, gateSwitch = null, catapult = null;
    const siegeOpts = {
      siege, dialogs: { ok: async () => true, isOpen: false }, click: () => {},
      closeNpc: () => { connection.send('ClientToServer', 'CloseNpcRequest', {}); },
      closeCrafting: () => { connection.send('ClientToServer', 'CraftingDialogCloseRequest', {}); },
      closeOthers: () => {
        coordinator.closeGroupA(['guard', 'gatekeeper', 'gate_switch', 'catapult'], false);
        for (const w of [guard, senior, gatekeeper, gateSwitch, catapult]) w?.window.close(false);
      },
      hero: () => ({ level: 400, classIndex: 0, money: 1000, guildStatus: 0, guildName: '', allianceName: '' }),
      bag: () => new Map(), openStore: () => false,
      dockRight: (w) => coordinator.rightOffsetFor(w === 'gateSwitch' ? 'gate_switch' : w),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onDockedToggle: (w, open, width) => coordinator.setOpen(w === 'gateSwitch' ? 'gate_switch' : w, open, width),
    };
    guard = new GuardWindow(siegeOpts);
    senior = new SeniorWindow(siegeOpts);
    gatekeeper = new GatekeeperWindow(siegeOpts);
    gateSwitch = new GateSwitchWindow(siegeOpts);
    catapult = new CatapultWindow(siegeOpts);
    coordinator.register('guard', { slotOrder: 1, isOpen: () => guard.isOpen, dockedWidth: () => guard.window.dockedWidth, close: (fromPlayer = false) => guard.window.close(fromPlayer) });
    coordinator.register('gatekeeper', { slotOrder: 1, isOpen: () => gatekeeper.isOpen, dockedWidth: () => gatekeeper.window.dockedWidth, close: (fromPlayer = false) => gatekeeper.window.close(fromPlayer) });
    coordinator.register('gate_switch', { slotOrder: 1, isOpen: () => gateSwitch.isOpen, dockedWidth: () => gateSwitch.window.dockedWidth, close: (fromPlayer = false) => gateSwitch.window.close(fromPlayer) });
    coordinator.register('catapult', { slotOrder: 1, isOpen: () => catapult.isOpen, dockedWidth: () => catapult.window.dockedWidth, close: (fromPlayer = false) => catapult.window.close(fromPlayer) });

    const quests = new QuestWindows({
      connection, hero: { name: 'Hero', baseClass: 0, level: () => 400, money: () => 0, bagItems: () => [] }, message: () => {},
      closeOthers: (opening, fromPlayer = false) => coordinator.willOpen(opening ?? 'npc_dialogue', fromPlayer),
      dockRight: (k) => coordinator.rightOffsetFor(k), dockTotalWidth: () => coordinator.totalRowWidth(),
      onDockedChange: (k, open, width) => coordinator.setOpen(k, open, width),
    });
    await waitUntil(() => Boolean(quests.log) || true, 'quests init');
    quests.log ??= new QuestLog(connection, { words: new Map(), dialogues: new Map(), progress: new Map(), legacy: [] }, quests.hero, quests);
    for (const k of ['my_quest', 'npc_dialogue', 'quest_progress', 'quest_progress_etc', 'npc_quest']) {
      coordinator.register(k, { slotOrder: k === 'my_quest' || k === 'quest_progress_etc' ? 10 : 1, isOpen: () => quests.isKindOpen(k), dockedWidth: () => quests.dockedWidthOf(k), close: () => quests.closeKind(k) });
    }

    // 1. Blood Castle: openEntry already sends 1 CloseNpcRequest; player-opened Bag/Party OR server-opened Shop keeps it at exactly 1 (never 2).
    clearPackets();
    connection.dispatch([0xc3, 4, 0x30, 6]);
    await waitUntil(() => events.entry.isOpen, 'blood_castle_enter open');
    assert.equal(countPackets('CloseNpcRequest'), 1, 'Blood Castle openEntry sends 1 CloseNpcRequest');
    await itemWindows.toggle(); // player opens Bag
    assert.equal(events.entry.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 1, 'player-opened Bag closes Blood Castle without sending a second CloseNpcRequest');
    itemWindows.closeAll();
    clearPackets();
    connection.dispatch([0xc3, 4, 0x30, 6]);
    await waitUntil(() => events.entry.isOpen, 'blood_castle_enter reopen');
    await partyWindow.open(); // player opens Party
    assert.equal(events.entry.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 1, 'player-opened Party closes Blood Castle without duplicate CloseNpcRequest');
    partyWindow.close();
    clearPackets();
    connection.dispatch([0xc3, 4, 0x30, 6]);
    await waitUntil(() => events.entry.isOpen, 'blood_castle_enter reopen 2');
    inventory.openWindow = NpcWindow.MERCHANT;
    await itemWindows.syncVault(); // server opens Shop
    assert.equal(events.entry.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 1, 'server-opened Shop closes Blood Castle with total CloseNpcRequest=1');
    inventory.openWindow = null;
    itemWindows.closeAll();

    // 2. Illusion Temple (`cursed_temple_entry`): Bag/Party (player) send exactly 1 CloseNpcRequest; Shop (server) sends 0.
    clearPackets();
    connection.dispatch([0xc3, 6, 0x30, 0x14, 0, 0]);
    await waitUntil(() => hasDoc('rml-cursed_temple_enter'), 'temple open');
    assert.equal(countPackets('CloseNpcRequest'), 0);
    await itemWindows.toggle();
    assert.equal(instanceEvents.templeEntry.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 1, 'player-opened Bag sends 1 CloseNpcRequest for Illusion Temple');
    coordinator.closeNpcWindows();
    assert.equal(countPackets('CloseNpcRequest'), 1, 'closeNpcWindows never sends a duplicate CloseNpcRequest');
    itemWindows.closeAll();
    clearPackets();
    connection.dispatch([0xc3, 6, 0x30, 0x14, 0, 0]);
    await waitUntil(() => hasDoc('rml-cursed_temple_enter'), 'temple reopen');
    inventory.openWindow = NpcWindow.MERCHANT;
    await itemWindows.syncVault();
    assert.equal(instanceEvents.templeEntry.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 0, 'server-opened Shop closes Illusion Temple silently');
    inventory.openWindow = null;
    itemWindows.closeAll();

    // 3. Kanturu (`kanturu_enter`): Bag (player) sends 1; Shop (server) sends 0.
    clearPackets();
    kanturu.talkedTo({ monsterNumber: 367 });
    connection.dispatch([0xc1, 12, 0xd1, 0x00, 1, 1, 1, 0, 0, 0, 0, 0]);
    await waitUntil(() => hasDoc('rml-kanturu_enter'), 'kanturu open');
    assert.equal(countPackets('CloseNpcRequest'), 0);
    await itemWindows.toggle();
    assert.equal(kanturu.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 1, 'player-opened Bag sends 1 CloseNpcRequest for Kanturu');
    itemWindows.closeAll();
    clearPackets();
    kanturu.talkedTo({ monsterNumber: 367 });
    connection.dispatch([0xc1, 12, 0xd1, 0x00, 1, 1, 1, 0, 0, 0, 0, 0]);
    await waitUntil(() => hasDoc('rml-kanturu_enter'), 'kanturu reopen');
    inventory.openWindow = NpcWindow.MERCHANT;
    await itemWindows.syncVault();
    assert.equal(kanturu.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 0, 'server-opened Shop closes Kanturu silently');
    inventory.openWindow = null;
    itemWindows.closeAll();

    // 4. Siege NPC windows (`guard`, `gatekeeper`, `gate_switch`, `catapult`), Duel Watch, and Doppelganger:
    // keep Bag open (`0`), send 1 CloseNpcRequest when player opens Party (or MyQuest), 0 when closed by server Shop/QuestDialogue.
    for (const entry of [
      { name: 'guard_window', open: () => { guard.open(); }, isOpen: () => guard.isOpen, isMounted: () => hasDoc('rml-guard_window') },
      { name: 'gateman', open: () => { gatekeeper.open(); }, isOpen: () => gatekeeper.isOpen, isMounted: () => hasDoc('rml-gateman') },
      { name: 'gate_switch', open: () => { gateSwitch.open(); }, isOpen: () => gateSwitch.isOpen, isMounted: () => hasDoc('rml-gate_switch') },
      { name: 'catapult', open: () => { catapult.open(); }, isOpen: () => catapult.isOpen, isMounted: () => hasDoc('rml-catapult') },
      { name: 'duel_watch', open: () => { connection.dispatch([0xc3, 4, 0x30, 0x21]); }, isOpen: () => duelAndGens.watchList.isOpen, isMounted: () => duelAndGens.watchList.isOpen },
      { name: 'doppelganger_enter', open: () => { connection.dispatch([0xc3, 6, 0x30, 0x23, 0, 0]); }, isOpen: () => instanceEvents.doppelgangerEntry.isOpen, isMounted: () => instanceEvents.doppelgangerEntry.isOpen },
    ]) {
      clearPackets();
      entry.open();
      await waitUntil(entry.isMounted, `${entry.name} open`);
      await itemWindows.toggle(); // player opens Bag: keeps coexisting NPC open beside Bag
      assert.equal(entry.isOpen(), true, `${entry.name} stays open beside Bag`);
      assert.equal(countPackets('CloseNpcRequest'), 0);
      await partyWindow.open(); // player opens Party: closes coexisting NPC with 1 CloseNpcRequest
      assert.equal(entry.isOpen(), false, `${entry.name} closed by player Party`);
      assert.equal(countPackets('CloseNpcRequest'), 1, `${entry.name} sends 1 CloseNpcRequest when closed by player Party`);
      partyWindow.close();
      assert.equal(countPackets('CloseNpcRequest'), 1, `${entry.name} never sends a second CloseNpcRequest`);

      clearPackets();
      entry.open();
      await waitUntil(entry.isMounted, `${entry.name} reopen`);
      inventory.openWindow = NpcWindow.MERCHANT;
      await itemWindows.syncVault(); // server opens Shop: closes silently
      assert.equal(entry.isOpen(), false, `${entry.name} closed by server Shop`);
      assert.equal(countPackets('CloseNpcRequest'), 0, `${entry.name} closes silently when server opens Shop`);
      inventory.openWindow = null;
      itemWindows.closeAll();
    }

    // Empire Guardian (`empire_guardian_enter`): intentionally never sends CloseNpcRequest even when closed by player.
    clearPackets();
    connection.dispatch([0xc3, 4, 0x30, 0x24]);
    await waitUntil(() => instanceEvents.imperialEntry.isOpen, 'imperial open');
    await partyWindow.open();
    assert.equal(instanceEvents.imperialEntry.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 0, 'CEmpireGuardianNPC never sends CloseNpcRequest');
    partyWindow.close();

    // 5. Castle Senior (`castle_window`): player-opened Bag/Party closes with CraftingDialogCloseRequest (1), server Shop closes silently (0).
    clearPackets();
    senior.open();
    await waitUntil(() => hasDoc('rml-castle_window'), 'castle_window open');
    await itemWindows.toggle();
    assert.equal(senior.isOpen, false);
    assert.equal(countPackets('CraftingDialogCloseRequest'), 1, 'player-opened Bag closes castle_window with CraftingDialogCloseRequest');
    itemWindows.closeAll();
    clearPackets();
    senior.open();
    await waitUntil(() => hasDoc('rml-castle_window'), 'castle_window reopen');
    inventory.openWindow = NpcWindow.MERCHANT;
    await itemWindows.syncVault();
    assert.equal(senior.isOpen, false);
    assert.equal(countPackets('CraftingDialogCloseRequest'), 0, 'server-opened Shop closes castle_window silently');
    inventory.openWindow = null;
    itemWindows.closeAll();

    // 6. QuestWindows: player toggleMyQuest (`T`) sends 1 CloseNpcRequest over open guard_window, while server openDialogue sends 0.
    clearPackets();
    guard.open();
    await waitUntil(() => hasDoc('rml-guard_window'), 'guard before my_quest');
    quests.toggleMyQuest();
    await waitUntil(() => quests.isMyQuestOpen, 'my_quest open');
    assert.equal(guard.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 1, 'player MyQuest sends 1 CloseNpcRequest');
    quests.closeAll();
    clearPackets();
    guard.open();
    await waitUntil(() => hasDoc('rml-guard_window'), 'guard before npc_dialogue');
    quests.openDialogue(0);
    await waitUntil(() => quests.isDialogueOpen, 'npc_dialogue open');
    assert.equal(guard.isOpen, false);
    assert.equal(countPackets('CloseNpcRequest'), 0, 'server NpcDialogue closes guard silently');
    quests.closeAll();

    // 7. Negative controls verifying failures prevented by `fromPlayer` + silent Blood Castle close:
    clearPackets();
    connection.dispatch([0xc3, 4, 0x30, 0x21]); // DuelWatch open
    await waitUntil(() => duelAndGens.watchList.isOpen, 'neg duel open');
    coordinator.willOpen('party', false); // broken caller without fromPlayer=true
    assert.equal(countPackets('CloseNpcRequest'), 0, 'negative control: ignoring fromPlayer drops CloseNpcRequest when player opens Party');

    clearPackets();
    connection.dispatch([0xc3, 4, 0x30, 6]); // Blood Castle open (sends 1 on open)
    await waitUntil(() => events.entry.isOpen, 'neg bc open');
    events.close(true); // broken close forwarding notify=true
    assert.equal(countPackets('CloseNpcRequest'), 2, 'negative control: unguarded events.close(true) sends duplicate CloseNpcRequest (2)');
  } finally {
    if (setSeason && parseSeason) setSeason(parseSeason('s6'));
    kanturu?.close(false);
    await env.waitSettle();
    env.cleanup();
  }
});
