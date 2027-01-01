import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import esbuild from 'esbuild';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const srcRoot = path.join(webRoot, 'src');
const dataRoots = [
  path.resolve(webRoot, 'public/data'),
  path.resolve(webRoot, '../../client/src/bin/Data'),
];
const threeModuleUrl = pathToFileURL(path.join(webRoot, 'node_modules/three/build/three.module.js')).href;

const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-web-cov256-'));
let compileNonce = 0;

test.after(() => {
  fs.rmSync(tempDir, { recursive: true, force: true });
});

function findDataFile(root, relative) {
  let current = root;
  for (const part of relative.split('/').filter(Boolean)) {
    if (!fs.existsSync(current)) return null;
    const match = fs.readdirSync(current).find((entry) => entry.toLowerCase() === part.toLowerCase());
    if (!match) return null;
    current = path.join(current, match);
  }
  return current;
}

function makeDataFetch() {
  return async (input) => {
    const rawUrl = typeof input === 'string' ? input : input.url;
    const { pathname } = new URL(rawUrl, 'http://localhost');
    if (pathname.startsWith('/data/')) {
      const file = dataRoots.map((root) => findDataFile(root, pathname.slice('/data/'.length))).find(Boolean);
      if (file) return new Response(fs.readFileSync(file));
    }
    return new Response('Not found', { status: 404 });
  };
}

/**
 * Compiles a real TypeScript module under client/web/src in memory with esbuild,
 * optionally transforming its source or overriding imported modules in memory.
 */
async function compileSrcModule(relPath, { transform, overrides } = {}) {
  const absEntry = path.resolve(srcRoot, relPath);
  const rawSource = fs.readFileSync(absEntry, 'utf8');
  const contents = transform ? transform(rawSource) : rawSource;

  const tsResolverPlugin = {
    name: 'hnmo-src-resolver',
    setup(build) {
      build.onResolve({ filter: /^three$/ }, () => ({
        path: threeModuleUrl,
        external: true,
      }));
      build.onResolve({ filter: /\.js$/ }, (args) => {
        if (!args.path.startsWith('.')) return null;
        const baseDir = args.importer && !args.importer.startsWith('<')
          ? path.dirname(args.importer)
          : path.dirname(absEntry);
        const candidateTs = path.resolve(baseDir, args.path.replace(/\.js$/, '.ts'));
        if (overrides?.has(candidateTs)) {
          return { path: candidateTs, namespace: 'hnmo-virtual' };
        }
        if (fs.existsSync(candidateTs)) {
          return { path: candidateTs };
        }
        return null;
      });
      build.onLoad({ filter: /.*/, namespace: 'hnmo-virtual' }, (args) => ({
        contents: overrides.get(args.path),
        loader: 'ts',
        resolveDir: path.dirname(args.path),
      }));
    },
  };

  const result = await esbuild.build({
    stdin: {
      contents,
      resolveDir: path.dirname(absEntry),
      loader: 'ts',
    },
    bundle: true,
    format: 'esm',
    platform: 'node',
    target: 'es2022',
    write: false,
    plugins: [tsResolverPlugin],
    logLevel: 'silent',
  });

  const outPath = path.join(tempDir, `mod-${++compileNonce}.mjs`);
  fs.writeFileSync(outPath, result.outputFiles[0].text, 'utf8');
  return import(`${pathToFileURL(outPath).href}?n=${compileNonce}`);
}

/** Lightweight DOM & browser global sandbox for unit testing real UI/page modules. */
function createDomSandbox({ autoCreateIds = false, search = '', hash = '' } = {}) {
  const byId = new Map();
  const storageMap = new Map();
  const sessionMap = new Map();

  class FakeClassList {
    constructor(el) { this.el = el; this.set = new Set(); }
    _syncFromString(str) {
      this.set = new Set(String(str || '').split(/\s+/).filter(Boolean));
    }
    _syncToString() {
      this.el._className = [...this.set].join(' ');
    }
    add(...names) { for (const n of names) if (n) this.set.add(n); this._syncToString(); }
    remove(...names) { for (const n of names) this.set.delete(n); this._syncToString(); }
    toggle(name, force) {
      const has = this.set.has(name);
      const next = force !== undefined ? Boolean(force) : !has;
      if (next) this.set.add(name);
      else this.set.delete(name);
      this._syncToString();
      return next;
    }
    contains(name) { return this.set.has(name); }
  }

  function matchSimpleSelector(el, sel) {
    const trimmed = sel.trim();
    if (!trimmed) return false;
    // Split chained selectors like input[data-cfg-num], #id, .cls, tag#id.cls
    let rest = trimmed;
    const tagMatch = /^([a-zA-Z0-9_-]+)/.exec(rest);
    if (tagMatch) {
      if (el.tagName !== tagMatch[1].toUpperCase()) return false;
      rest = rest.slice(tagMatch[0].length);
    }
    while (rest.length > 0) {
      if (rest[0] === '#') {
        const m = /^#([a-zA-Z0-9_-]+)/.exec(rest);
        if (!m || el.id !== m[1]) return false;
        rest = rest.slice(m[0].length);
      } else if (rest[0] === '.') {
        const m = /^\.([a-zA-Z0-9_-]+)/.exec(rest);
        if (!m || !el.classList.contains(m[1])) return false;
        rest = rest.slice(m[0].length);
      } else if (rest[0] === '[') {
        const m = /^\[([a-zA-Z0-9_-]+)(?:=(?:"([^"]*)"|'([^']*)'|([^\]]*)))?\]/.exec(rest);
        if (!m) return false;
        const attrName = m[1];
        const expected = m[2] ?? m[3] ?? m[4];
        const actual = el.getAttribute(attrName);
        if (actual === null) return false;
        if (expected !== undefined && actual !== expected) return false;
        rest = rest.slice(m[0].length);
      } else {
        return false;
      }
    }
    return true;
  }

  function matchSelector(el, selector) {
    return selector.split(',').some((part) => {
      const tokens = part.trim().split(/\s+/).filter(Boolean);
      if (tokens.length === 0) return false;
      if (!matchSimpleSelector(el, tokens[tokens.length - 1])) return false;
      let cur = el.parentElement;
      for (let i = tokens.length - 2; i >= 0; i--) {
        while (cur && !matchSimpleSelector(cur, tokens[i])) cur = cur.parentElement;
        if (!cur) return false;
        cur = cur.parentElement;
      }
      return true;
    });
  }

  class FakeElement {
    constructor(tagName) {
      this.tagName = String(tagName).toUpperCase();
      this._id = '';
      this._className = '';
      this.classList = new FakeClassList(this);
      this.attributes = new Map();
      this.dataset = new Proxy({}, {
        get: (_, prop) => {
          const attr = `data-${String(prop).replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`)}`;
          return this.attributes.get(attr);
        },
        set: (_, prop, value) => {
          const attr = `data-${String(prop).replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`)}`;
          this.attributes.set(attr, String(value));
          return true;
        },
        deleteProperty: (_, prop) => {
          const attr = `data-${String(prop).replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`)}`;
          this.attributes.delete(attr);
          return true;
        },
      });
      this.style = {
        _props: new Map(),
        setProperty: (k, v) => { this.style._props.set(k, String(v)); this.style[k] = String(v); },
        removeProperty: (k) => { this.style._props.delete(k); delete this.style[k]; },
        getPropertyValue: (k) => this.style._props.get(k) ?? '',
      };
      this.children = [];
      this.childNodes = this.children;
      this.parentElement = null;
      this.parentNode = null;
      this.listeners = new Map();
      this._text = '';
      this._innerHTML = '';
      this.value = '';
      this.type = '';
      this.name = '';
      this.placeholder = '';
      this.title = '';
      this.href = '';
      this.src = '';
      this.alt = '';
      this.min = '';
      this.max = '';
      this.maxLength = 524288;
      this.checked = false;
      this.disabled = false;
      this.hidden = false;
      this.selected = false;
      this.focused = false;
      this.scrollTop = 0;
      this.scrollLeft = 0;
      this.clientWidth = 1280;
      this.clientHeight = 720;
      this.offsetWidth = 1280;
      this.offsetHeight = 720;
      this.elements = {
        namedItem: (name) => this.querySelector(`[name="${name}"]`) ?? this.querySelector(`#${name}`) ?? null,
      };
    }

    get id() { return this._id; }
    set id(val) {
      if (this._id && byId.get(this._id) === this) byId.delete(this._id);
      this._id = String(val);
      this.attributes.set('id', this._id);
      if (this._id) byId.set(this._id, this);
    }

    get className() { return this._className; }
    set className(val) {
      this._className = String(val ?? '');
      this.classList._syncFromString(this._className);
      this.attributes.set('class', this._className);
    }

    get childElementCount() { return this.children.length; }
    get firstChild() { return this.children[0] ?? null; }
    get firstElementChild() { return this.children[0] ?? null; }
    get options() { return this.querySelectorAll('option'); }

    get textContent() {
      if (this.children.length === 0) return this._text;
      return this._text + this.children.map((c) => c.textContent).join('');
    }
    set textContent(v) {
      this.children.length = 0;
      this._text = String(v ?? '');
    }

    get innerHTML() { return this._innerHTML; }
    set innerHTML(v) {
      this._innerHTML = String(v ?? '');
      this.children.length = 0;
      this._text = '';
    }

    setAttribute(name, value) {
      const k = String(name);
      const v = String(value);
      this.attributes.set(k, v);
      if (k === 'id') this.id = v;
      else if (k === 'class') this.className = v;
      else if (k === 'type') this.type = v;
      else if (k === 'name') this.name = v;
      else if (k === 'value') this.value = v;
      else if (k === 'min') this.min = v;
      else if (k === 'max') this.max = v;
      else if (k === 'disabled') this.disabled = true;
      else if (k === 'hidden') this.hidden = true;
      else if (k === 'checked') this.checked = true;
    }
    getAttribute(name) {
      const k = String(name);
      if (k === 'id' && this._id) return this._id;
      if (k === 'class' && this._className) return this._className;
      if (k === 'type' && this.type) return this.type;
      if (k === 'name' && this.name) return this.name;
      return this.attributes.has(k) ? this.attributes.get(k) : null;
    }
    hasAttribute(name) { return this.getAttribute(name) !== null; }
    removeAttribute(name) {
      const k = String(name);
      this.attributes.delete(k);
      if (k === 'disabled') this.disabled = false;
      if (k === 'hidden') this.hidden = false;
      if (k === 'checked') this.checked = false;
    }

    append(...nodes) {
      for (const n of nodes) {
        if (typeof n === 'string') {
          this._text += n;
        } else if (n) {
          n.parentElement = this;
          n.parentNode = this;
          this.children.push(n);
        }
      }
    }
    appendChild(node) { this.append(node); return node; }
    prepend(...nodes) {
      for (let i = nodes.length - 1; i >= 0; i--) {
        const n = nodes[i];
        if (typeof n !== 'string' && n) {
          n.parentElement = this;
          n.parentNode = this;
          this.children.unshift(n);
        }
      }
    }
    replaceChildren(...nodes) {
      this.children.length = 0;
      this._text = '';
      this.append(...nodes);
    }
    remove() {
      if (!this.parentElement) return;
      const idx = this.parentElement.children.indexOf(this);
      if (idx >= 0) this.parentElement.children.splice(idx, 1);
      this.parentElement = null;
      this.parentNode = null;
    }
    contains(other) {
      if (other === this) return true;
      return this.children.some((c) => c.contains?.(other));
    }
    closest(selector) {
      let cur = this;
      while (cur) {
        if (matchSelector(cur, selector)) return cur;
        cur = cur.parentElement;
      }
      return null;
    }
    querySelectorAll(selector) {
      const out = [];
      const walk = (node) => {
        for (const child of node.children) {
          if (matchSelector(child, selector)) out.push(child);
          walk(child);
        }
      };
      walk(this);
      return out;
    }
    querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
    addEventListener(type, fn) {
      const list = this.listeners.get(type) ?? [];
      list.push(fn);
      this.listeners.set(type, list);
    }
    removeEventListener(type, fn) {
      const list = this.listeners.get(type);
      if (!list) return;
      this.listeners.set(type, list.filter((f) => f !== fn));
    }
    dispatchEvent(event) {
      const ev = { target: this, currentTarget: this, preventDefault() {}, stopPropagation() {}, ...event };
      for (const fn of [...(this.listeners.get(ev.type) ?? [])]) fn(ev);
      return true;
    }
    click() { this.dispatchEvent({ type: 'click' }); }
    focus() { this.focused = true; doc.activeElement = this; }
    blur() { this.focused = false; if (doc.activeElement === this) doc.activeElement = doc.body; }
    getBoundingClientRect() { return { left: 0, top: 0, right: this.clientWidth, bottom: this.clientHeight, width: this.clientWidth, height: this.clientHeight }; }
    getContext(kind) {
      if (kind === '2d') {
        return {
          clearRect() {}, fillRect() {}, strokeRect() {}, beginPath() {}, closePath() {},
          arc() {}, moveTo() {}, lineTo() {}, fill() {}, stroke() {}, save() {}, restore() {},
          translate() {}, rotate() {}, scale() {}, drawImage() {}, fillText() {},
          measureText: (t) => ({ width: String(t).length * 6 }),
          createLinearGradient: () => ({ addColorStop() {} }),
          fillStyle: '', strokeStyle: '', lineWidth: 1, font: '', textAlign: '', textBaseline: '', globalAlpha: 1,
        };
      }
      return null;
    }
  }

  const docListeners = new Map();
  const doc = {
    hidden: false,
    title: '',
    body: new FakeElement('body'),
    head: new FakeElement('head'),
    documentElement: new FakeElement('html'),
    activeElement: null,
    createElement: (tag) => new FakeElement(tag),
    createTextNode: (text) => ({ textContent: String(text), children: [], parentElement: null }),
    createTreeWalker: () => ({ nextNode: () => null }),
    getElementById: (id) => {
      if (byId.has(id)) return byId.get(id);
      if (autoCreateIds) {
        const el = new FakeElement(id === 'view' || id.toLowerCase().includes('canvas') ? 'canvas' : id.toLowerCase().includes('form') ? 'form' : 'div');
        el.id = id;
        doc.body.append(el);
        return el;
      }
      return null;
    },
    querySelector: (sel) => doc.body.querySelector(sel),
    querySelectorAll: (sel) => doc.body.querySelectorAll(sel),
    addEventListener: (type, fn) => {
      const list = docListeners.get(type) ?? [];
      list.push(fn);
      docListeners.set(type, list);
    },
    removeEventListener: (type, fn) => {
      const list = docListeners.get(type);
      if (list) docListeners.set(type, list.filter((f) => f !== fn));
    },
    dispatchEvent: (ev) => {
      for (const fn of [...(docListeners.get(ev.type) ?? [])]) fn(ev);
      return true;
    },
  };
  doc.documentElement.lang = 'en';
  doc.activeElement = doc.body;

  const makeStorage = (backing) => ({
    getItem: (k) => (backing.has(k) ? backing.get(k) : null),
    setItem: (k, v) => { backing.set(k, String(v)); },
    removeItem: (k) => { backing.delete(k); },
    clear: () => { backing.clear(); },
  });

  const winListeners = new Map();
  const localStorage = makeStorage(storageMap);
  const sessionStorage = makeStorage(sessionMap);
  const loc = {
    protocol: 'https:',
    host: 'game.example.test',
    hostname: 'game.example.test',
    port: '',
    origin: 'https://game.example.test',
    pathname: '/index.html',
    href: `https://game.example.test/index.html${search}${hash}`,
    search,
    hash,
  };
  const win = {
    innerWidth: 1280,
    innerHeight: 720,
    devicePixelRatio: 1,
    location: loc,
    localStorage,
    sessionStorage,
    document: doc,
    matchMedia: () => ({ matches: false, addEventListener() {}, removeEventListener() {} }),
    addEventListener: (type, fn) => {
      const list = winListeners.get(type) ?? [];
      list.push(fn);
      winListeners.set(type, list);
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

  return { doc, win, localStorage, sessionStorage, loc, FakeElement, byId };
}

async function withBrowserGlobals(opts, fn) {
  const env = createDomSandbox(opts);
  const keys = [
    'document', 'window', 'localStorage', 'sessionStorage', 'location',
    'navigator', 'HTMLElement', 'HTMLInputElement', 'HTMLSelectElement',
    'HTMLButtonElement', 'HTMLCanvasElement', 'Element', 'Document',
    'DocumentFragment', 'Text', 'NodeFilter', 'MutationObserver',
    'BroadcastChannel', 'Option', 'CustomEvent', 'Event',
    'requestAnimationFrame', 'cancelAnimationFrame', 'setInterval', 'clearInterval',
    'setTimeout', 'fetch', 'FormData', 'Image', 'AbortSignal',
  ];
  const prev = new Map();
  for (const k of keys) prev.set(k, Object.getOwnPropertyDescriptor(globalThis, k));
  const rawSetTimeout = globalThis.setTimeout;
  const rawSetInterval = globalThis.setInterval;
  const rawClearInterval = globalThis.clearInterval;

  const fetchFn = opts?.fetch ?? (async () => new Response('Not found', { status: 404 }));
  const nav = { language: 'en-US', languages: ['en-US'], maxTouchPoints: 0, userAgent: 'Mozilla/5.0 (NodeTest)' };
  env.win.navigator = nav;
  env.win.fetch = fetchFn;
  env.win.open = () => null;
  const setGlobal = (k, value) => Object.defineProperty(globalThis, k, { configurable: true, writable: true, value });
  setGlobal('document', env.doc);
  setGlobal('window', env.win);
  setGlobal('localStorage', env.localStorage);
  setGlobal('sessionStorage', env.sessionStorage);
  setGlobal('location', env.loc);
  setGlobal('navigator', nav);
  setGlobal('HTMLElement', env.FakeElement);
  setGlobal('HTMLInputElement', env.FakeElement);
  setGlobal('HTMLSelectElement', env.FakeElement);
  setGlobal('HTMLButtonElement', env.FakeElement);
  setGlobal('HTMLCanvasElement', env.FakeElement);
  setGlobal('Element', env.FakeElement);
  setGlobal('Document', class FakeDocument {});
  setGlobal('DocumentFragment', class FakeDocumentFragment {});
  setGlobal('Text', class FakeText {});
  setGlobal('NodeFilter', { SHOW_TEXT: 4, SHOW_ELEMENT: 1 });
  setGlobal('MutationObserver', class FakeMutationObserver { observe() {} disconnect() {} });
  setGlobal('BroadcastChannel', class FakeBroadcastChannel {
    constructor(name) { this.name = name; }
    postMessage() {}
    close() {}
    addEventListener() {}
    removeEventListener() {}
  });
  setGlobal('Option', class FakeOption extends env.FakeElement {
    constructor(text = '', value = '') { super('option'); this.textContent = text; this.value = value; }
  });
  setGlobal('CustomEvent', class FakeCustomEvent {
    constructor(type, init = {}) { this.type = type; this.detail = init.detail; }
  });
  setGlobal('Event', class FakeEvent {
    constructor(type) { this.type = type; }
  });
  setGlobal('requestAnimationFrame', () => 0);
  setGlobal('cancelAnimationFrame', () => {});
  setGlobal('setInterval', () => 0);
  setGlobal('clearInterval', () => {});
  setGlobal('setTimeout', (...args) => {
    const t = rawSetTimeout(...args);
    t?.unref?.();
    return t;
  });
  setGlobal('fetch', fetchFn);
  setGlobal('FormData', class FakeFormData {
    constructor(form) { this.form = form; }
    get(name) { return this.form?.elements?.namedItem?.(name)?.value ?? ''; }
  });
  setGlobal('Image', class FakeImage {
    set src(_) {}
    decode() { return Promise.resolve(); }
  });
  setGlobal('AbortSignal', { timeout: () => new AbortController().signal });

  const keepAlive = rawSetInterval(() => {}, 60_000);
  try {
    return await fn(env);
  } finally {
    rawClearInterval(keepAlive);
    for (const [k, desc] of prev.entries()) {
      if (desc) Object.defineProperty(globalThis, k, desc);
      else delete globalThis[k];
    }
  }
}

// ---------------------------------------------------------------------------
// 256. client/web/src/game/itemTooltip.ts :: computeStats
// ---------------------------------------------------------------------------
test('256. itemTooltip.ts :: computeStats computes damage, magicPower, blockRate clamping, and stat requirements across seasons', async () => {
  await withBrowserGlobals({ fetch: makeDataFetch() }, async () => {
    const mod = await compileSrcModule('game/itemTooltip.ts', {
      transform: (src) => `${src}\nexport { computeStats, loadItemCatalog, itemDefinition };\nexport { setSeason } from '../dataRoot.js';`,
    });
    const { setSeason, loadItemCatalog, itemDefinition } = mod;

    const baseAttr = (overrides = {}) => ({
      name: 'Test Item',
      level: 36,
      durability: 40,
      magicDurability: 0,
      damageMin: 20,
      damageMax: 30,
      blockRate: 10,
      defense: 15,
      magicDefense: 8,
      attackSpeed: 20,
      walkSpeed: 0,
      magicPower: 61,
      attackType: 0,
      twoHanded: false,
      requirements: { level: 50, strength: 80, dexterity: 40, energy: 30, vitality: 0, leadership: 0 },
      classes: [1, 1, 0, 0, 0, 0, 0],
      resistances: [0, 0, 0, 0, 0, 0, 0],
      ...overrides,
    });
    const baseItem = (overrides = {}) => ({
      group: 0, number: 0, level: 0, durability: 40, luck: false, skill: false, guardian: false,
      optionLevel: 0, optionType: 0, excellent: 0, ancientSet: 0, ancientBonus: 0,
      harmony: 0, sockets: [], socketBonus: 0, length: 0, width: 1, height: 2,
      ...overrides,
    });

    for (const season of ['s6', 's9', 'arena', 'classic']) {
      setSeason(season);
      await Promise.all([loadItemCatalog(), mod.loadTooltipData()]);

      const swordDef = itemDefinition(0, 0);
      const attr = baseAttr({ magicPower: 0, blockRate: 0, defense: 0, magicDefense: 0 });
      const normal0 = mod.computeStats(baseItem({ level: 0 }), swordDef, attr, false);
      const normal9 = mod.computeStats(baseItem({ level: 9 }), swordDef, attr, false);
      const exc9 = mod.computeStats(baseItem({ level: 9, excellent: 1 }), swordDef, attr, true);
      const anc9 = mod.computeStats(baseItem({ level: 9, ancientSet: 1 }), swordDef, attr, false);

      assert.equal(normal0.damageMin, 20, `${season} +0 min damage`);
      assert.equal(normal0.damageMax, 30, `${season} +0 max damage`);
      assert.ok(normal9.damageMin > normal0.damageMin, `${season} +9 raises damageMin`);
      assert.ok(exc9.damageMin > normal9.damageMin, `${season} excellent raises damageMin`);
      assert.ok(anc9.damageMin > normal9.damageMin, `${season} ancient raises damageMin`);
      assert.equal(normal9.require.level, 50, `${season} base required level preserved`);
      assert.ok(exc9.require.strength > normal9.require.strength, `${season} excellent dropLevelBonus raises required strength`);
      assert.ok(anc9.require.strength > exc9.require.strength, `${season} ancient dropLevelBonus (+30) exceeds excellent (+25)`);
    }

    // Magic power halving + per-level bonus, optionLevel strength bonus only when base strength > 0, and blockRate clamp to 255.
    setSeason('s6');
    await Promise.all([loadItemCatalog(), mod.loadTooltipData()]);
    const staffDef = { ...itemDefinition(5, 0), statProfile: 'weapon', excellentBonus: 12, excellentRaisesLevel: false };
    const zeroStrStats = mod.computeStats(
      baseItem({ group: 5, number: 0, level: 4, optionLevel: 3, optionType: 0, excellent: 1 }),
      staffDef,
      baseAttr({ magicPower: 61, blockRate: 280, requirements: { level: 50, strength: 0, dexterity: 20, energy: 100, vitality: 0, leadership: 0 } }),
      true,
    );
    assert.ok(zeroStrStats.magicPower >= Math.floor(61 / 2) + 8, 'magicPower includes halved base + perLevelAfterHalving * level');
    assert.equal(zeroStrStats.blockRate, 255, 'blockRate clamps at 255');
    assert.equal(zeroStrStats.require.strength, 0, 'zero base strength never gains strengthPerOptionLevel');

    const withStrNoOpt = mod.computeStats(
      baseItem({ group: 0, number: 0, level: 0, optionLevel: 0 }),
      itemDefinition(0, 0),
      baseAttr(),
      false,
    );
    const withStrOpt = mod.computeStats(
      baseItem({ group: 0, number: 0, level: 0, optionLevel: 3, optionType: 0 }),
      itemDefinition(0, 0),
      baseAttr(),
      false,
    );
    assert.ok(withStrOpt.require.strength > withStrNoOpt.require.strength, 'nonzero base strength gains strengthPerOptionLevel');
  });
});

// ---------------------------------------------------------------------------
// 257. client/web/src/main.ts :: renderSavedAccounts
// ---------------------------------------------------------------------------
test('257. main.ts :: renderSavedAccounts renders chips in EN/VI, populates login form, and deletes accounts', async () => {
  await withBrowserGlobals({ autoCreateIds: true, fetch: makeDataFetch() }, async (env) => {
    const mainMod = await compileMainModule();
    const { renderSavedAccounts, ui } = mainMod.__cov;

    // Ensure loginForm has expected named inputs.
    for (const name of ['username', 'password', 'host', 'port', 'relay']) {
      const inp = env.doc.createElement('input');
      inp.name = name;
      ui.loginForm.append(inp);
    }
    const container = env.doc.getElementById('savedAccounts');

    // Empty state hides container.
    env.localStorage.removeItem('hnmo.savedAccounts');
    renderSavedAccounts();
    assert.equal(container.hidden, true);
    assert.equal(container.children.length, 0);

    // Populate two synthetic accounts; second omits port to exercise :44406 fallback.
    env.localStorage.setItem('hnmo.savedAccounts', JSON.stringify([
      { username: 'testerOne', host: '10.0.0.1', port: '44407', relay: 'wss://relay.example/ws' },
      { username: 'testerTwo', host: '10.0.0.2', port: '', relay: 'wss://relay2.example/ws' },
    ]));

    await mainMod.__cov.setLanguage('en');
    renderSavedAccounts();
    assert.equal(container.hidden, false);
    assert.equal(container.querySelector('.saved-accounts-head').textContent, 'Saved accounts');
    const picks = container.querySelectorAll('.saved-account-pick');
    assert.equal(picks.length, 2);
    assert.equal(picks[0].textContent, 'testerOne:44407');
    assert.equal(picks[1].textContent, 'testerTwo:44406');

    // Clicking pick fills form inputs and focuses password.
    picks[0].click();
    assert.equal(ui.loginForm.elements.namedItem('username').value, 'testerOne');
    assert.equal(ui.loginForm.elements.namedItem('host').value, '10.0.0.1');
    assert.equal(ui.loginForm.elements.namedItem('port').value, '44407');
    assert.equal(ui.loginForm.elements.namedItem('relay').value, 'wss://relay.example/ws');
    assert.equal(ui.loginForm.elements.namedItem('password').focused, true);

    // Switch to Vietnamese and delete first account.
    await mainMod.__cov.setLanguage('vi');
    renderSavedAccounts();
    assert.equal(container.querySelector('.saved-accounts-head').textContent, 'Tài khoản đã lưu');

    const dels = container.querySelectorAll('.saved-account-del');
    assert.equal(dels[0].getAttribute('aria-label'), 'Remove testerOne');
    dels[0].click();
    assert.equal(container.querySelectorAll('.saved-account-pick').length, 1);
    assert.equal(container.querySelector('.saved-account-pick').textContent, 'testerTwo:44406');

    // Deleting last account hides container again.
    container.querySelector('.saved-account-del').click();
    assert.equal(container.hidden, true);
  });
});

// ---------------------------------------------------------------------------
// 258. client/web/src/render/effects/effectSystem.ts :: moveIce
// ---------------------------------------------------------------------------
test('258. effectSystem.ts :: moveIce handles crystal fade, hardened owner freeze/hide, dead owner, and orbit sparkles', async () => {
  await withBrowserGlobals({}, async () => {
    const { EffectSystem } = await compileSrcModule('render/effects/effectSystem.ts');
    const fx = new EffectSystem(new THREE.Group());
    await fx.ready.catch(() => {});

    const makeEffect = (overrides = {}) => ({
      type: 'ice',
      subType: 0,
      position: new THREE.Vector3(100, 200, 50),
      startPosition: new THREE.Vector3(),
      angle: new THREE.Vector3(),
      headAngle: new THREE.Vector3(),
      headTargetAngle: new THREE.Vector3(),
      direction: new THREE.Vector3(1, 2, 3),
      light: new THREE.Vector3(0.5, 0.5, 1),
      scale: 1,
      lifeTime: 20,
      gravity: 0,
      velocity: 1,
      blendMesh: 0,
      blendMeshLight: 1,
      blendMeshTexCoordU: 0,
      blendMeshTexCoordV: 0,
      hiddenMesh: -1,
      alpha: 0.03,
      renderType: 'normal',
      owner: null,
      target: null,
      callScale: 1,
      animationFrame: 5,
      counter: 0,
      kind: 0,
      skill: 0,
      pkKey: 0,
      distance: 0,
      model: null,
      extra: null,
      joint: null,
      self: { position: new THREE.Vector3(), angle: new THREE.Vector3() },
      live: true,
      ...overrides,
    });

    // SubType 0: emits negative ground light, stops velocity once animationFrame >= 5, fades alpha below 0 -> dead.
    const crystal = makeEffect({ subType: 0, animationFrame: 5, alpha: 0.03, velocity: 2 });
    fx.moveIce(crystal, 0.8);
    assert.equal(crystal.velocity, 0);
    assert.ok(crystal.alpha < 0);
    assert.equal(crystal.live, false);
    assert.equal(fx.terrainLights.length, 1);
    assert.ok(fx.terrainLights[0].r < 0 && fx.terrainLights[0].b < 0);

    // SubType 1 with dead owner -> immediately kills effect.
    const deadOwned = makeEffect({ subType: 1, owner: { position: new THREE.Vector3(), angle: new THREE.Vector3(), isLive: () => false } });
    fx.moveIce(deadOwned, 1);
    assert.equal(deadOwned.live, false);

    // SubType 1 with live hardened owner walking (action 15) -> hides mesh, clamps animationFrame, sheds fire3 sparkle.
    const ownerPos = new THREE.Vector3(500, 600, 10);
    const hardenedWalk = makeEffect({
      subType: 1,
      animationFrame: 8,
      owner: {
        position: ownerPos,
        angle: new THREE.Vector3(),
        playerModel: true,
        isLive: () => true,
        hasBuff: (b) => b === 57,
        currentAction: () => 15,
      },
    });
    fx.moveIce(hardenedWalk, 1);
    assert.equal(hardenedWalk.hiddenMesh, -2);
    assert.equal(hardenedWalk.animationFrame, 0);
    assert.equal(hardenedWalk.lifeTime, 10);
    assert.deepEqual(hardenedWalk.position.toArray(), ownerPos.toArray());
    assert.equal(hardenedWalk.direction.length(), 0);
    assert.equal(fx.census()['particle:fire3'], 1, 'subType 1 sheds orbiting fire3 sparkle');

    // SubType 2 with unhardened idle owner -> unhides/fades alpha without shedding fire3 sparkle.
    const unhardened = makeEffect({
      subType: 2,
      alpha: 0.5,
      owner: {
        position: ownerPos,
        angle: new THREE.Vector3(),
        isLive: () => true,
        hasBuff: () => false,
      },
    });
    fx.moveIce(unhardened, 1);
    assert.ok(Math.abs(unhardened.alpha - 0.45) < 1e-6);
    assert.equal(fx.census()['particle:fire3'], 1, 'subType 2 adds no fire3 particle');
  });
});

// ---------------------------------------------------------------------------
// 259. client/web/src/game/combatLook.ts :: receivedOtherAction
// ---------------------------------------------------------------------------
test('259. combatLook.ts :: receivedOtherAction maps male/female emotes, damage shock, holiday/rage actions, defense skill, and fallback', async () => {
  const mod = await compileSrcModule('game/combatLook.ts', {
    transform: (src) => `${src}\nexport { receivedOtherAction };`,
  });
  const { ServerAnimation, PlayerActions, MonsterActions, SKILL_BLOCKING, receivedOtherAction } = mod;

  // Male vs female emote differentiation.
  assert.equal(receivedOtherAction(ServerAnimation.SIT1, false), PlayerActions.SIT1);
  assert.equal(receivedOtherAction(ServerAnimation.SIT1, true), PlayerActions.SIT_FEMALE1);
  assert.equal(receivedOtherAction(ServerAnimation.CRY1, false), PlayerActions.CRY1);
  assert.equal(receivedOtherAction(ServerAnimation.CRY1, true), PlayerActions.CRY_FEMALE1);
  assert.equal(receivedOtherAction(ServerAnimation.AGAIN1, false), PlayerActions.AGAIN1);
  assert.equal(receivedOtherAction(ServerAnimation.AGAIN1, true), PlayerActions.AGAIN_FEMALE1);

  // Gender-neutral actions stay identical for male and female.
  for (const [srv, expected] of [
    [ServerAnimation.RESPECT1, PlayerActions.RESPECT1],
    [ServerAnimation.SCISSORS, PlayerActions.SCISSORS],
    [ServerAnimation.ROCK, PlayerActions.ROCK],
    [ServerAnimation.PAPER, PlayerActions.PAPER],
    [ServerAnimation.HUSTLE, PlayerActions.HUSTLE],
    [ServerAnimation.LOOK_AROUND, PlayerActions.LOOK_AROUND],
  ]) {
    assert.equal(receivedOtherAction(srv, false), expected);
    assert.equal(receivedOtherAction(srv, true), expected);
  }

  // Damage shock, grouped Santa emotes, Rage Fighter buff animations, blocking skill, and passthrough.
  assert.equal(receivedOtherAction(ServerAnimation.DAMAGE1, true), MonsterActions.SHOCK);
  assert.equal(receivedOtherAction(ServerAnimation.SANTA1_1, false), PlayerActions.SANTA_1);
  assert.equal(receivedOtherAction(ServerAnimation.SANTA1_3, true), PlayerActions.SANTA_1);
  assert.equal(receivedOtherAction(ServerAnimation.SANTA2_2, false), PlayerActions.SANTA_2);
  assert.equal(receivedOtherAction(ServerAnimation.RAGEBUFF_1, false), PlayerActions.SKILL_ATT_UP_OURFORCES);
  assert.equal(receivedOtherAction(ServerAnimation.RAGEBUFF_2, true), PlayerActions.SKILL_HP_UP_OURFORCES);
  assert.equal(receivedOtherAction(SKILL_BLOCKING, false), PlayerActions.DEFENSE1);
  assert.equal(receivedOtherAction(999, false), 999);
});

// ---------------------------------------------------------------------------
// 260. client/web/src/main.ts :: serverSelectGroups
// ---------------------------------------------------------------------------
test('260. main.ts :: serverSelectGroups groups all 4 seasons, pending realms, badges, rates, and EN/VI texts', async () => {
  await withBrowserGlobals({ autoCreateIds: true }, async () => {
    const mainMod = await compileMainModule();
    const { serverSelectGroups } = mainMod.__cov;

    const makeSource = (servers, realmStates = {}) => ({
      servers: () => servers,
      realm: (key) => ({ state: realmStates[key] ?? 'closed' }),
    });

    // Single season (s6 only) omits season badge and pending closed realms.
    const singleSource = makeSource([
      {
        id: 0,
        load: 35,
        season: 's6',
        connect: { host: '127.0.0.1', port: 55901 },
        meta: { worldLabel: 'Lorencia', experienceRate: 10, dropRate: 1, zenRate: 2, pvpEnabled: false },
      },
      {
        id: 1,
        load: 80,
        season: 's6',
        connect: { host: '127.0.0.1', port: 55902 },
        meta: { worldLabel: 'Lorencia', description: 'Sub-2 VIP', vipOnly: true, pvpEnabled: true },
      },
    ]);
    const singleEn = serverSelectGroups(singleSource, false);
    assert.equal(singleEn.length, 1);
    assert.equal(singleEn[0].label, 'Lorencia', 'single season omits world season badge');
    assert.match(singleEn[0].description, /EXP 10×/);
    assert.doesNotMatch(singleEn[0].description, /Drop 1×/, '1x drop rate is omitted');
    assert.match(singleEn[0].description, /Zen 2×/);
    assert.equal(singleEn[0].servers[0].name, 'Lorencia-1');
    assert.equal(singleEn[0].servers[0].nonPvp, true);
    assert.equal(singleEn[0].servers[1].name, 'Sub-2 VIP');
    assert.equal(singleEn[0].servers[1].vip, true);
    assert.equal(singleEn[0].servers[1].nonPvp, false);

    // Multi-season across s6, s9, classic, plus pending arena realm.
    const multiSource = makeSource([
      { id: 0, load: 10, season: 's6', connect: { host: '127.0.0.1', port: 55901 }, meta: { worldLabel: 'Alpha', worldText: 'Custom world note' } },
      { id: 20, load: 20, season: 's9', column: 's9', connect: { host: '127.0.0.1', port: 55921 }, meta: { worldLabel: 'Beta' } },
      { id: 40, load: 30, season: 'classic', column: 'classic', connect: { host: '127.0.0.1', port: 55941 }, meta: {} },
    ], { s9: 'open', classic: 'open', arena: 'loading' });

    const multiVi = serverSelectGroups(multiSource, true);
    assert.equal(multiVi.length, 4);
    assert.match(multiVi[0].label, /^Alpha \(/);
    assert.equal(multiVi[0].description, 'Custom world note');
    assert.match(multiVi[1].label, /^Beta \(/);
    assert.equal(multiVi[2].label, 'Classic 0.97d', 'among several seasons a world without a name says its season');
    const unnamed = makeSource([{ id: 0, load: 10, season: 's6', connect: { host: '127.0.0.1', port: 55901 }, meta: {} }]);
    assert.equal(serverSelectGroups(unnamed, true)[0].label, 'Thế giới 1', 'the only season keeps the default name');
    assert.equal(multiVi[3].servers.length, 0, 'loading arena realm emits empty-server status group');
    assert.match(multiVi[3].description, /Đang/);

    // Arena server directly populated in EN.
    const arenaSource = makeSource([
      { id: 5, load: 50, season: 's6', connect: { host: '127.0.0.1', port: 55905 }, meta: { worldLabel: 'Main' } },
      { id: 60, load: 15, season: 's6', column: 'arena', connect: { host: '127.0.0.1', port: 55961 }, meta: { worldLabel: 'Colosseum' } },
    ]);
    const arenaEn = serverSelectGroups(arenaSource, false);
    assert.equal(arenaEn.length, 2);
    assert.match(arenaEn[1].label, /^Colosseum \(Arena\)$/);
  });
});

// ---------------------------------------------------------------------------
// 261. client/web/src/render/effects/effectSystem.ts :: moveFire
// ---------------------------------------------------------------------------
test('261. effectSystem.ts :: moveFire handles falling Meteorite/Decay impact, Decay sprites, and Fire Ball flight', async () => {
  await withBrowserGlobals({}, async () => {
    const { EffectSystem } = await compileSrcModule('render/effects/effectSystem.ts');
    const fx = new EffectSystem(new THREE.Group(), { heightAt: () => 100 });
    await fx.ready.catch(() => {});

    const makeFire = (overrides = {}) => ({
      type: 'fireModel',
      subType: 0,
      position: new THREE.Vector3(200, 300, 150),
      startPosition: new THREE.Vector3(),
      angle: new THREE.Vector3(),
      headAngle: new THREE.Vector3(10, 20, 30),
      headTargetAngle: new THREE.Vector3(),
      direction: new THREE.Vector3(1, 1, -5),
      light: new THREE.Vector3(1, 0.5, 0.2),
      scale: 1,
      lifeTime: 30,
      gravity: 0,
      velocity: 1,
      blendMesh: 1,
      blendMeshLight: 0,
      blendMeshTexCoordU: 0,
      blendMeshTexCoordV: 0,
      hiddenMesh: -1,
      alpha: 1,
      renderType: 'normal',
      owner: null,
      target: null,
      callScale: 1,
      animationFrame: 0,
      counter: 0,
      kind: 0,
      skill: 0,
      pkKey: 0,
      distance: 0,
      model: null,
      extra: null,
      joint: null,
      self: { position: new THREE.Vector3(), angle: new THREE.Vector3() },
      live: true,
      ...overrides,
    });

    // Decay (subType 6) in flight above ground: creates 3 sprites (light + 2 shiny2), copies headAngle, emits green groundLight & 2 fire particles.
    const decayFlight = makeFire({ subType: 6, position: new THREE.Vector3(200, 300, 150) });
    fx.moveFire(decayFlight, 1.0);
    assert.deepEqual(decayFlight.angle.toArray(), [10, 20, 30]);
    assert.equal(fx.counts().sprites, 3);
    assert.equal(fx.census()['particle:fire'], 2);
    assert.ok(fx.terrainLights[0].g > fx.terrainLights[0].r, 'Decay light is green-dominant');

    // Decay (subType 6) hits ground (z < 100): clamps z=100, stops direction, spawns skillInferno + 15 smoke + 6 stones + explosion, dies.
    const decayImpact = makeFire({ subType: 6, position: new THREE.Vector3(200, 300, 90) });
    fx.moveFire(decayImpact, 1.0);
    assert.equal(decayImpact.position.z, 100);
    assert.equal(decayImpact.direction.length(), 0);
    assert.equal(decayImpact.live, false);
    assert.equal(fx.census()['effect:skillInferno'], 1);
    assert.equal(fx.census()['particle:smoke'], 15);
    assert.equal(fx.census()['particle:explosion'], 1);

    // Fire Ball (subType 1) reaching owner target: blendMeshLight = 0, sets lifeTime = 1, spawns fire particle and 2 stone debris.
    const fireball = makeFire({
      subType: 1,
      blendMeshLight: 0.9,
      position: new THREE.Vector3(200, 300, 150),
      owner: { position: new THREE.Vector3(210, 300, 150), angle: new THREE.Vector3() },
    });
    const beforeFx = fx.counts().effects;
    fx.moveFire(fireball, 1.0);
    assert.equal(fireball.blendMeshLight, 0);
    assert.equal(fireball.lifeTime, 1);
    assert.equal(fx.counts().effects - beforeFx, 2, 'subType 1 within target range spawns 2 stones');
  });
});

// ---------------------------------------------------------------------------
// 262. client/web/src/ui/arenaWindow.ts :: renderShop
// ---------------------------------------------------------------------------
test('262. arenaWindow.ts :: renderShop localizes EN/VI, groups categories, disables unaffordable items, and sends buy packets', async () => {
  await withBrowserGlobals({ fetch: makeDataFetch() }, async (env) => {
    const mod = await compileSrcModule('ui/arenaWindow.ts', {
      transform: (src) => `${src}\nexport { setLanguage } from '../i18n.js';`,
    });
    const { ArenaWindow, setLanguage } = mod;
    const sent = [];
    const win = new ArenaWindow({
      send: (name, fields) => sent.push({ name, fields }),
      message: () => {},
      realm: { confirm: async () => 'open' },
    });

    const shop = {
      points: 50,
      items: [
        { index: 2, Category: 'jewels', NameEn: 'Jewel of Bless', NameVi: 'Ngọc Ước Nguyện', Price: 40 },
        { index: 7, Category: 'charms', NameEn: 'Lucky Charm', NameVi: '', Price: 80 },
      ],
    };

    await setLanguage('en');
    const bodyEn = env.doc.createElement('div');
    win.renderShop(bodyEn, shop);
    assert.equal(bodyEn.querySelector('h3.hnmo-arena-head').textContent, 'Arena points shop');
    assert.match(bodyEn.querySelector('#arena-points').textContent, /You have 50 Arena points/);
    const captionsEn = bodyEn.querySelectorAll('p.hnmo-muted').map((p) => p.textContent);
    assert.deepEqual(captionsEn, ['Jewels', 'Charms']);
    const buttonsEn = bodyEn.querySelectorAll('button.hnmo-btn');
    assert.equal(buttonsEn.length, 2);
    assert.equal(buttonsEn[0].disabled, false, '40 <= 50 is affordable');
    assert.equal(buttonsEn[1].disabled, true, '80 > 50 is disabled');

    // Clicking affordable Buy disables button immediately and sends Action 4.
    buttonsEn[0].click();
    assert.equal(buttonsEn[0].disabled, true);
    assert.deepEqual(sent, [{ name: 'HnmoArenaTravelRequest', fields: { Action: 4, Index: 2 } }]);

    // Vietnamese localization & fallback to NameEn when NameVi is empty.
    await setLanguage('vi');
    const bodyVi = env.doc.createElement('div');
    win.renderShop(bodyVi, shop);
    assert.equal(bodyVi.querySelector('h3.hnmo-arena-head').textContent, 'Cửa hàng điểm Đấu trường');
    assert.match(bodyVi.querySelector('#arena-points').textContent, /Bạn có 50 điểm Đấu trường/);
    assert.deepEqual(bodyVi.querySelectorAll('p.hnmo-muted').map((p) => p.textContent), ['Ngọc', 'Bùa']);
    const namesVi = bodyVi.querySelectorAll('li span').map((s) => s.textContent);
    assert.match(namesVi[0], /^Ngọc Ước Nguyện · 40 điểm$/);
    assert.match(namesVi[1], /^Lucky Charm · 80 điểm$/);
  });
});

// ---------------------------------------------------------------------------
// 263. client/web/src/ui/autoPlayHnmoTabs.ts :: captureInputs
// ---------------------------------------------------------------------------
test('263. autoPlayHnmoTabs.ts :: captureInputs reads, floors, clamps enabled DOM inputs and skips disabled ones', async () => {
  await withBrowserGlobals({}, async (env) => {
    const mod = await compileSrcModule('ui/autoPlayHnmoTabs.ts', {
      transform: (src) => `${src}\nexport { initialAutoPlayConfig } from '../game/autoPlayConfig.js';\nexport { AutoPlayExtras } from '../game/autoPlayExtras.js';`,
    });
    const { AutoPlayHnmoTabs, initialAutoPlayConfig, AutoPlayExtras } = mod;

    const cfg = initialAutoPlayConfig();
    const extras = new AutoPlayExtras('Hero', { active: () => false });
    const tabs = new AutoPlayHnmoTabs({
      extras,
      config: () => cfg,
    });

    // Safe no-op when onePageEl is unset.
    tabs.captureInputs();

    const root = env.doc.createElement('div');
    const addInput = (attrs, props = {}) => {
      const el = env.doc.createElement('input');
      for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, v);
      Object.assign(el, props);
      root.append(el);
      return el;
    };

    // data-cfg-num inputs: clamping + disabled ignore + decimal floor
    addInput({ 'data-cfg-num': 'maxSecondsAway', min: '5', max: '120' }, { value: '999' });
    addInput({ 'data-cfg-num': 'skillInterval1', min: '0', max: '60' }, { value: '12.9' });
    addInput({ 'data-cfg-num': 'potionThreshold', min: '10', max: '90' }, { value: '2', disabled: false });
    addInput({ 'data-cfg-num': 'healThreshold', min: '0', max: '100' }, { value: '77', disabled: true });

    // extraItemInput
    addInput({ id: 'hnmo-extra-item-input' }, { value: 'Jewel of Soul' });

    // data-uap-key checkbox + number
    addInput({ 'data-uap-key': 'bossFocus', type: 'checkbox' }, { checked: true });
    addInput({ 'data-uap-key': 'autoPotionHpPercent', min: '10', max: '95' }, { type: 'number', value: '55.8' });

    // data-extras-num using data-min / data-max
    addInput({ 'data-extras-num': 'autoRepairDurabilityPercent', 'data-min': '5', 'data-max': '80' }, { value: '2' });

    // #uap-target-priority select
    const sel = env.doc.createElement('select');
    sel.id = 'uap-target-priority';
    sel.value = 'nearest';
    root.append(sel);

    tabs.onePageEl = root;
    tabs.captureInputs();

    assert.equal(cfg.maxSecondsAway, 120, 'clamped to max');
    assert.equal(cfg.skillIntervals[1], 12, 'floored integer');
    assert.equal(cfg.potionThreshold, 10, 'clamped to min');
    assert.notEqual(cfg.healThreshold, 77, 'disabled cfg input ignored');
    assert.equal(tabs.extraItemInput, 'Jewel of Soul');

    const draft = tabs.currentDraft();
    assert.equal(draft.bossFocus, true);
    assert.equal(draft.autoPotionHpPercent, 55);
    assert.equal(draft.autoRepairDurabilityPercent, 5);
    assert.equal(draft.targetPriority, 'nearest');
  });
});

// ---------------------------------------------------------------------------
// 264. client/web/src/ui/autoPlayWindows.ts :: toggleCheck
// ---------------------------------------------------------------------------
test('264. autoPlayWindows.ts :: toggleCheck flips booleans, enforces pick mutual exclusion, guards combo, and updates skill conditions', async () => {
  await withBrowserGlobals({ fetch: makeDataFetch() }, async () => {
    const { AutoPlaySettingsWindow } = await compileSrcModule('ui/autoPlayWindows.ts');
    const { SkillActivation } = await compileSrcModule('game/autoPlayConfig.ts');

    const messages = [];
    const win = new AutoPlaySettingsWindow({
      classIndex: 1,
      skills: () => ({ skills: [] }),
      config: () => ({}),
      onSave: () => {},
      onMessage: (m) => messages.push(m),
    });

    // Basic boolean toggles.
    const beforePotion = win.staged.useHealPotion;
    win.toggleCheck('potion');
    assert.equal(win.staged.useHealPotion, !beforePotion);
    win.toggleCheck('repair');
    assert.equal(win.staged.repairItem, true);

    // pick_all and pick_selected are mutually exclusive.
    win.staged.pickAllItems = false;
    win.staged.pickSelectItems = true;
    win.toggleCheck('pick_all');
    assert.equal(win.staged.pickAllItems, true);
    assert.equal(win.staged.pickSelectItems, false);
    win.toggleCheck('pick_selected');
    assert.equal(win.staged.pickSelectItems, true);
    assert.equal(win.staged.pickAllItems, false);

    // Combo requires 3 selected skills (> 0).
    win.selectedSkills[0] = 41;
    win.selectedSkills[1] = -1;
    win.selectedSkills[2] = 43;
    win.toggleCheck('combo');
    assert.equal(win.staged.useCombo, false);
    assert.equal(messages.length, 1);

    win.selectedSkills[1] = 42;
    win.toggleCheck('combo');
    assert.equal(win.staged.useCombo, true);

    // Skill condition vs delay toggles + ensures defaults when enabling condition.
    win.staged.skillConditions[1] = 0;
    win.toggleCheck('skill2_condition');
    assert.ok((win.staged.skillConditions[1] & SkillActivation.ON_CONDITION) !== 0);
    assert.ok((win.staged.skillConditions[1] & SkillActivation.ON_MOBS_NEARBY) !== 0, 'ensureConditionDefaults sets pre-condition');
    assert.ok((win.staged.skillConditions[1] & SkillActivation.ON_MORE_THAN_TWO_MOBS) !== 0, 'ensureConditionDefaults sets sub-condition');

    win.toggleCheck('skill2_delay');
    assert.ok((win.staged.skillConditions[1] & SkillActivation.ON_TIMER) !== 0);
    assert.equal(win.staged.skillConditions[1] & SkillActivation.ON_CONDITION, 0, 'delay clears condition bit');

    // Unknown key is a safe no-op.
    const snap = JSON.stringify(win.staged);
    win.toggleCheck('nonexistent_key');
    assert.equal(JSON.stringify(win.staged), snap);
  });
});

// ---------------------------------------------------------------------------
// 265. client/web/src/ui/marketWindow.ts :: renderBrowse
// ---------------------------------------------------------------------------
test('265. marketWindow.ts :: renderBrowse filters listings by search/currency, localizes EN/VI, and sends Buy/Cancel commands', async () => {
  await withBrowserGlobals({ fetch: makeDataFetch() }, async (env) => {
    const mod = await compileSrcModule('ui/marketWindow.ts', {
      transform: (src) => `${src}\nexport { setLanguage } from '../i18n.js';`,
    });
    const { MarketWindow, setLanguage } = mod;
    const sent = [];
    const win = new MarketWindow({
      send: (name, fields) => sent.push({ name, fields }),
      message: () => {},
    });

    const payload = {
      v: 1,
      enabled: true,
      allowWebsite: true,
      now: Date.now(),
      rules: { allowZen: true, allowWCoinC: true, allowWCoinP: true, allowGoblinPoints: true, feePercent: 5, listingZenFee: 1000, maxListings: 10 },
      listings: [
        {
          id: 'L1',
          sellerName: 'MerchantA',
          isMine: false,
          currency: 'WCoinC',
          price: 250,
          expiresAt: Date.now() + 3600_000,
          item: { NameEn: 'Dragon Sword', NameVi: 'Kiếm Rồng', Level: 9, Skill: true, Luck: true, OptionLevel: 2, ExcellentOptions: 1 },
        },
        {
          id: 'L2',
          sellerName: 'MySeller',
          isMine: true,
          currency: 'Zen',
          price: 50000,
          expiresAt: Date.now() + 3600_000,
          item: { NameEn: 'Jewel of Chaos', NameVi: 'Ngọc Hỗn Nguyên', Level: 0 },
        },
      ],
      deliveries: [],
      pendingZen: 0,
      bagItems: [],
    };

    await setLanguage('en');
    const body = env.doc.createElement('div');
    win.renderBrowse(body, payload);

    assert.equal(body.querySelectorAll('.hnmo-card').length, 2);
    assert.match(body.querySelector('.hnmo-card strong').textContent, /Dragon Sword \+9 \[Skill\] \[Luck\] \+8 \[Exc\]/);

    // Filter by currency -> Zen only -> shows L2 with Cancel button.
    const select = body.querySelector('select.hnmo-select');
    select.value = 'Zen';
    select.dispatchEvent({ type: 'change' });
    let cards = body.querySelectorAll('.hnmo-card');
    assert.equal(cards.length, 1);
    cards[0].querySelector('button.hnmo-btn').click();
    assert.deepEqual(sent[0], { name: 'HnmoMarketCommand', fields: { Action: 4, Slot: 0, Currency: 0, Price: 0, ListingId: 'L2' } });

    // Reset currency to ALL and search by Vietnamese name while in EN.
    select.value = 'ALL';
    select.dispatchEvent({ type: 'change' });
    const searchInput = body.querySelector('input.hnmo-input');
    searchInput.value = 'kiếm rồng';
    searchInput.dispatchEvent({ type: 'input' });
    cards = body.querySelectorAll('.hnmo-card');
    assert.equal(cards.length, 1);
    cards[0].querySelector('button.hnmo-btn').click();
    assert.deepEqual(sent[1], { name: 'HnmoMarketCommand', fields: { Action: 3, Slot: 0, Currency: 0, Price: 0, ListingId: 'L1' } });

    // No match shows localized empty message in VI.
    await setLanguage('vi');
    const bodyVi = env.doc.createElement('div');
    win.renderBrowse(bodyVi, payload);
    const searchVi = bodyVi.querySelector('input.hnmo-input');
    searchVi.value = 'nonexistent_item_xyz';
    searchVi.dispatchEvent({ type: 'input' });
    assert.equal(bodyVi.querySelector('p.hnmo-muted').textContent, 'Không có vật phẩm nào phù hợp.');
  });
});

// ---------------------------------------------------------------------------
// 266. client/web/src/ui/mobileHud.ts :: openMacroEditor
// ---------------------------------------------------------------------------
test('266. mobileHud.ts :: openMacroEditor renders macro rows, trims/falls back on save, persists to localStorage, and closes sheet', async () => {
  await withBrowserGlobals({ fetch: makeDataFetch() }, async (env) => {
    const mod = await compileSrcModule('ui/mobileHud.ts', {
      transform: (src) => `${src}\nexport { setLanguage } from '../i18n.js';`,
    });
    const { MobileHud, setLanguage } = mod;

    const chatStub = { onChange: () => () => {}, getMessages: () => [], entries: [] };
    const hud = new MobileHud({
      chat: chatStub,
      stickMove() {},
      walkToCell() {},
      fight() {},
      cycleTarget: () => null,
      pickNearest: () => false,
      toggleAutoPlay() {},
      openAutoSettings() {},
      openBag() {},
      openCharacter() {},
      openParty() {},
      openWarp() {},
      openFullMap() {},
      openRanking() {},
      openGuide() {},
      openTimetable() {},
      openCashShop() {},
      openSettings() {},
      sendCommand() {},
      triggerAutoBuff() {},
      toggleHidePlayers: () => false,
      toggleBatterySaver: () => false,
      toggleWakeLock: () => false,
      sellJunk() {},
      repairAll() {},
    });

    await setLanguage('en');
    hud.openMacroEditor();
    assert.equal(hud.sheet.hidden, false);
    assert.equal(hud.sheet.querySelector('.mh-sheet-head strong').textContent, 'Edit Chat Macros');
    const rows = hud.sheet.querySelectorAll('.mh-macro-row');
    assert.equal(rows.length, 5);

    // Edit row 0 with extra whitespace; blank out row 1 label & text to test fallbacks (`M2` and previous text).
    const row0Inputs = rows[0].querySelectorAll('input');
    row0Inputs[0].value = '  Boss  ';
    row0Inputs[1].value = '  Gather at gate!  ';
    const row1Inputs = rows[1].querySelectorAll('input');
    const prevRow1Text = row1Inputs[1].value;
    row1Inputs[0].value = '   ';
    row1Inputs[1].value = '   ';

    hud.sheet.querySelector('#mobileMacroSaveBtn').click();
    assert.equal(hud.sheet.hidden, true);

    const saved = JSON.parse(env.localStorage.getItem('hnmo.chatMacros'));
    assert.equal(saved[0].label, 'Boss');
    assert.equal(saved[0].text, 'Gather at gate!');
    assert.equal(saved[1].label, 'M2');
    assert.equal(saved[1].text, prevRow1Text);

    // Vietnamese UI check.
    await setLanguage('vi');
    hud.openMacroEditor();
    assert.equal(hud.sheet.querySelector('.mh-sheet-head strong').textContent, 'Sửa câu mẫu chat');
    assert.equal(hud.sheet.querySelector('#mobileMacroSaveBtn').textContent, 'Lưu');
  });
});

// ---------------------------------------------------------------------------
// 267. client/web/src/website.ts :: raceTable
// ---------------------------------------------------------------------------
test('267. website.ts :: raceTable renders empty notice, formats EN/VI values, and toggles preview/expanded rows', async () => {
  await withBrowserGlobals({ autoCreateIds: true }, async () => {
    const mod = await compileSrcModule('website.ts', {
      transform: (src) => `${src}\nexport { raceTable, expandedRaces, PREVIEW_ROWS }; export const __setLang = (l) => { language = l; };`,
    });

    // Empty table returns muted notice.
    mod.__setLang('en');
    const emptyEl = mod.raceTable('race-empty', 'LevelReached', []);
    assert.equal(emptyEl.tagName, 'P');
    assert.equal(emptyEl.className, 'muted');
    assert.ok(emptyEl.textContent.length > 0);

    // 7 lines (> PREVIEW_ROWS = 5) shows 5 visible + 2 hidden rows and a working Show more/less toggle.
    const lines = Array.from({ length: 7 }, (_, i) => ({ rank: i + 1, name: `Player${i + 1}`, value: 400 - i, cls: 0 }));
    const wrap = mod.raceTable('race-1:0', 'LevelReached', lines);
    const rows = wrap.querySelectorAll('tr');
    // 1 header row + 7 data rows
    assert.equal(rows.length, 8);
    assert.match(rows[1].querySelectorAll('td')[2].textContent, /^level 400$/);
    assert.equal(rows[5].hidden, false);
    assert.equal(rows[6].hidden, true);
    assert.equal(rows[7].hidden, true);

    const btn = wrap.querySelector('button.table-more');
    assert.ok(btn);
    assert.equal(btn.getAttribute('aria-expanded'), 'false');
    btn.click();
    assert.equal(btn.getAttribute('aria-expanded'), 'true');
    assert.equal(rows[6].hidden, false);
    assert.equal(mod.expandedRaces.has('race-1:0'), true);

    // Re-rendering with same raceKey remembers expanded state; VI formats "cấp ..."
    mod.__setLang('vi');
    const wrapVi = mod.raceTable('race-1:0', 'LevelReached', lines);
    assert.equal(wrapVi.querySelectorAll('tr')[6].hidden, false);
    assert.match(wrapVi.querySelectorAll('tr')[1].querySelectorAll('td')[2].textContent, /^cấp 400$/);

    // Let website.ts top-level background fetches settle before globals are restored.
    await new Promise((r) => setTimeout(r, 25));
  });
});

// ---------------------------------------------------------------------------
// 268. client/web/src/game/characterCalc.ts :: calculateMagicDamage
// ---------------------------------------------------------------------------
test('268. characterCalc.ts :: calculateMagicDamage computes base energy, staff/wing durability, MG left hand rules, and rings', async () => {
  const mod = await compileSrcModule('game/characterCalc.ts', {
    transform: (src) => `${src}\nexport { calculateMagicDamage };`,
  });
  const { BaseClass, Slot, calculateMagicDamage } = mod;

  const emptyEquip = () => Array(12).fill(null);
  const hero = (overrides = {}) => ({
    classIndex: BaseClass.WIZARD,
    classLevel: 3,
    level: 400,
    strength: 300,
    agility: 300,
    vitality: 200,
    energy: 900,
    leadership: 0,
    ...overrides,
  });
  const wornItem = ({ type = 5 * 512 + 0, weaponKind = 'staff', level = 9, durability = 100, baseDurability = 100, raisesWizardry = false, options = [] }) => ({
    level,
    durability,
    excellent: 0,
    ancient: 0,
    values: {
      type,
      weaponKind,
      tags: [],
      baseDurability,
      raisesWizardry,
      classes: [1, 1, 1, 1, 1, 1, 1],
      require: { level: 1, strength: 0, dexterity: 0, energy: 0, vitality: 0, leadership: 0 },
      harmony: { strength: 0, dexterity: 0 },
      options,
    },
  });

  // Unarmed: min = trunc(900/9) = 100, max = trunc(900/4) = 225.
  assert.deepEqual(calculateMagicDamage(hero(), emptyEquip()), { min: 100, max: 225 });

  // Staff with improveMagic + improveMagicLevel + improveMagicPercent, plus wing and rings.
  const eq = emptyEquip();
  eq[Slot.RIGHT] = wornItem({
    options: [
      { effect: 'improveMagic', value: 100 },
      { effect: 'improveMagicLevel', value: 10 },
      { effect: 'improveMagicPercent', value: 10 },
    ],
  });
  eq[Slot.WING] = wornItem({ weaponKind: null, options: [{ effect: 'improveMagic', value: 50 }] });
  eq[Slot.RING_RIGHT] = wornItem({ weaponKind: null, options: [{ effect: 'improveMagicPercent', value: 20 }] });
  const wizardDmg = calculateMagicDamage(hero(), eq);
  // Base 100..225 + wing 50 -> 150..275; + right 100 -> 250..375; + level 10 -> 260..385; +10% -> 286..423; +20% ring -> 343..507
  assert.deepEqual(wizardDmg, { min: 343, max: 507 });

  // Magic Gladiator (BaseClass.DARK) left-hand weapon does NOT add improveMagic/improveDamage flat value, only raiseByLevel.
  const mgEq = emptyEquip();
  mgEq[Slot.LEFT] = wornItem({
    weaponKind: 'sword',
    raisesWizardry: true,
    options: [
      { effect: 'improveDamage', value: 100 },
      { effect: 'improveMagicPercent', value: 10 },
    ],
  });
  const mgDmg = calculateMagicDamage(hero({ classIndex: BaseClass.DARK }), mgEq);
  assert.deepEqual(mgDmg, { min: 110, max: 247 }, 'MG left hand skips flat optionOf, applies improveMagicPercent');

  // Broken weapon (durability 0) contributes nothing.
  const brokenEq = emptyEquip();
  brokenEq[Slot.RIGHT] = wornItem({ durability: 0, options: [{ effect: 'improveMagic', value: 500 }] });
  assert.deepEqual(calculateMagicDamage(hero(), brokenEq), { min: 100, max: 225 });
});

// ---------------------------------------------------------------------------
// 269. client/web/src/main.ts :: loadMapNow
// ---------------------------------------------------------------------------
test('269. main.ts :: loadMapNow replaces worldGroup, sets sky/ground visibility per map, and disposes old sparkles', async () => {
  await withBrowserGlobals({ autoCreateIds: true }, async () => {
    const worldStubCalls = { loaded: [], created: [], resting: [] };
    const createdWorlds = new Map();
    const overrides = new Map();

    // Virtual wrapper around world.ts preserving real drawsGround/skyColor/objectMatrix while stubbing asset fetching.
    const realWorldSrc = fs.readFileSync(path.join(srcRoot, 'world.ts'), 'utf8');
    const virtualWorldSrc = realWorldSrc
      .replace(/export async function loadWorldData\([\s\S]*?^}/m, `
export async function loadWorldData(mapNumber: number): Promise<WorldData> {
  globalThis.__worldStub.loaded.push(mapNumber);
  return {
    mapNumber,
    worldNumber: mapNumber + 1,
    dir: 'World' + (mapNumber + 1),
    mapping: { version: 0, mapNumber, layer1: new Uint8Array(256 * 256), layer2: new Uint8Array(256 * 256), alpha: new Float32Array(256 * 256) },
    flags: new Uint16Array(256 * 256),
    heights: new Float32Array(256 * 256),
    objects: [],
    light: new Float32Array(256 * 256 * 3),
  };
}`)
      .replace(/export async function restingBones\([\s\S]*?^}/m, `
export async function restingBones(data: Pick<WorldData, 'worldNumber' | 'dir'>, types: readonly number[]): Promise<Map<number, THREE.Matrix4[]>> {
  globalThis.__worldStub.resting.push({ worldNumber: data.worldNumber, types: [...types] });
  return new Map();
}`)
      .replace(/export async function createWorld\([\s\S]*?^}/m, `
export async function createWorld(data: WorldData, _fog: TerrainFog, onProgress?: (progress: number) => void): Promise<World> {
  globalThis.__worldStub.created.push(data.mapNumber);
  onProgress?.(0.5);
  const group = new THREE.Group();
  group.name = 'world-' + data.mapNumber;
  const terrain = new THREE.Mesh();
  globalThis.__createdWorlds.set(data.mapNumber, { group, terrain });
  return { group, terrain, indoorFade: null };
}`);
    overrides.set(path.join(srcRoot, 'world.ts'), virtualWorldSrc);

    globalThis.__worldStub = worldStubCalls;
    globalThis.__createdWorlds = createdWorlds;
    try {
      const mainMod = await compileMainModule({ overrides });
      const { loadMapNow, state, ui, root, FOG } = mainMod.__cov;

      ui.login.hidden = false;
      let oldDisposed = false;
      const prevGroup = new THREE.Group();
      root.add(prevGroup);
      state.worldGroup = prevGroup;
      state.autoPlaySparkles = { dispose: () => { oldDisposed = true; } };

      // Map 0 (Lorencia): ground visible, default dark sky, removes old worldGroup, disposes old sparkles.
      await loadMapNow(0);
      assert.equal(oldDisposed, true);
      assert.equal(root.children.includes(prevGroup), false);
      assert.equal(state.mapNumber, 0);
      assert.equal(state.world.terrain.visible, true);
      assert.equal(root.children.includes(state.worldGroup), true);
      assert.equal(FOG.color.getHex(), 0x0a0d14);

      // Map 10 (Icarus): ground hidden, Icarus blue sky.
      await loadMapNow(10);
      assert.equal(state.mapNumber, 10);
      assert.equal(state.world.terrain.visible, false, 'Icarus hides ground mesh');
      assert.ok(FOG.color.b > FOG.color.r, 'Icarus sets blue sky color');
      assert.deepEqual(worldStubCalls.loaded, [0, 10]);
      assert.deepEqual(worldStubCalls.created, [0, 10]);
    } finally {
      delete globalThis.__worldStub;
      delete globalThis.__createdWorlds;
    }
  });
});

// ---------------------------------------------------------------------------
// 270. client/web/src/render/effects/effectSystem.ts :: moveIceSmall
// ---------------------------------------------------------------------------
test('270. effectSystem.ts :: moveIceSmall handles subType 13 tumble/damp, subType 0 bounce, subType 1 rise, and subType 2 spin', async () => {
  await withBrowserGlobals({}, async () => {
    const { EffectSystem } = await compileSrcModule('render/effects/effectSystem.ts');
    const fx = new EffectSystem(new THREE.Group(), { heightAt: () => 50 });
    await fx.ready.catch(() => {});

    const makeShard = (overrides = {}) => ({
      type: 'iceSmall',
      subType: 0,
      position: new THREE.Vector3(100, 200, 40),
      startPosition: new THREE.Vector3(),
      angle: new THREE.Vector3(0, 0, 0),
      headAngle: new THREE.Vector3(10, 10, 5),
      headTargetAngle: new THREE.Vector3(),
      direction: new THREE.Vector3(10, 0, -2),
      light: new THREE.Vector3(1, 1, 1),
      scale: 2,
      lifeTime: 20,
      gravity: -10,
      velocity: 1,
      blendMesh: 0,
      blendMeshLight: 1,
      blendMeshTexCoordU: 0,
      blendMeshTexCoordV: 0,
      hiddenMesh: -1,
      alpha: 1,
      renderType: 'normal',
      owner: null,
      target: null,
      callScale: 1,
      animationFrame: 0,
      counter: 0,
      kind: 0,
      skill: 0,
      pkKey: 0,
      distance: 0,
      model: null,
      extra: null,
      joint: null,
      self: { position: new THREE.Vector3(), angle: new THREE.Vector3() },
      live: true,
      ...overrides,
    });

    // SubType 13: tumbling + ground hit damps headAngle x/y and fades alpha.
    const tumble = makeShard({ subType: 13, position: new THREE.Vector3(100, 200, 48), gravity: 2, lifeTime: 4, headAngle: new THREE.Vector3(10, 20, 0) });
    fx.moveIceSmall(tumble);
    assert.equal(tumble.position.z, 50);
    assert.ok(Math.abs(tumble.headAngle.x - 6) < 1e-6);
    assert.ok(Math.abs(tumble.headAngle.y - 12) < 1e-6);
    assert.ok(Math.abs(tumble.alpha - 0.9) < 1e-6);

    // SubType 0 bouncing below height=50: clamps z=50, reverses & halves gravity, reduces lifeTime by 4, scales direction by 0.9.
    const bounce = makeShard({ subType: 0, position: new THREE.Vector3(100, 200, 40), gravity: -10, lifeTime: 20, scale: 2, direction: new THREE.Vector3(10, 0, 0) });
    fx.moveIceSmall(bounce);
    assert.equal(bounce.position.z, 50);
    assert.equal(bounce.gravity, 6.5); // (-10 - 3) * -0.5
    assert.equal(bounce.lifeTime, 16);
    assert.equal(bounce.angle.x, -256);
    assert.ok(Math.abs(bounce.direction.x - 9) < 1e-6);

    // SubType 1 floats upward (+0.5 gravity) without spinning angle.z.
    const floatUp = makeShard({ subType: 1, position: new THREE.Vector3(100, 200, 80), gravity: 2, angle: new THREE.Vector3(0, 0, 90) });
    fx.moveIceSmall(floatUp);
    assert.equal(floatUp.gravity, 2.5);
    assert.equal(floatUp.angle.z, 90);

    // SubType 2 (Twister) spins angle.z by +20 and increases gravity by +0.5.
    const twister = makeShard({ subType: 2, position: new THREE.Vector3(100, 200, 80), gravity: 1, angle: new THREE.Vector3(0, 0, 15) });
    fx.moveIceSmall(twister);
    assert.equal(twister.gravity, 1.5);
    assert.equal(twister.angle.z, 35);
  });
});

async function compileMainModule({ overrides } = {}) {
  const mod = await compileSrcModule('main.ts', {
    overrides,
    transform: (src) => {
      const markerRe = /\r?\nrequestAnimationFrame\(frame\);\r?\n}/;
      assert.match(src, markerRe, 'main.ts end-of-startGame marker found');
      const injected = `
(globalThis as Record<string, unknown>).__covMainTemp = {
  loadMapNow,
  serverSelectGroups,
  renderSavedAccounts,
  state,
  ui,
  root,
  FOG,
  setLanguage,
};
requestAnimationFrame(frame);
}`;
      return `${src.replace(markerRe, `\n${injected}`)}\nexport { startGame };`;
    },
  });
  const fakeRenderer = {
    outputColorSpace: '',
    domElement: globalThis.document.createElement('canvas'),
    extensions: { has: () => false },
    capabilities: { isWebGL2: true, maxTextures: 16 },
    shadowMap: { enabled: false },
    info: { render: { calls: 0, triangles: 0 }, memory: { geometries: 0, textures: 0 } },
    getPixelRatio: () => 1,
    setPixelRatio() {},
    setSize() {},
    render() {},
    getContext: () => ({}),
    dispose() {},
  };
  mod.startGame(fakeRenderer);
  const __cov = globalThis.__covMainTemp;
  delete globalThis.__covMainTemp;
  return { ...mod, __cov };
}
