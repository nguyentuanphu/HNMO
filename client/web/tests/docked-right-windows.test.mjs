// Unit and integration tests for non-castle_window `dockedRight`, mutual-close (`workspace.rml`),
// and inventory/HUD right-edge clearance across s6, s9, arena, classic, desktop, and mobile viewports.
// Run: node --test client/web/tests/docked-right-windows.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const jsUrl = (rel) => pathToFileURL(path.resolve(webRoot, 'public/js', rel)).href;

// ---------- Lightweight Node DOM + micro-HTML DOMParser + Fetch harness ----------

function installTestEnv({ width = 1280, height = 720, coarse = false } = {}) {
  const prev = {
    window: globalThis.window,
    document: globalThis.document,
    Element: globalThis.Element,
    HTMLElement: globalThis.HTMLElement,
    HTMLInputElement: globalThis.HTMLInputElement,
    HTMLSelectElement: globalThis.HTMLSelectElement,
    HTMLCanvasElement: globalThis.HTMLCanvasElement,
    ShadowRoot: globalThis.ShadowRoot,
    Node: globalThis.Node,
    DOMParser: globalThis.DOMParser,
    localStorage: globalThis.localStorage,
    getComputedStyle: globalThis.getComputedStyle,
    matchMedia: globalThis.matchMedia,
    requestAnimationFrame: globalThis.requestAnimationFrame,
    cancelAnimationFrame: globalThis.cancelAnimationFrame,
    devicePixelRatio: globalThis.devicePixelRatio,
    setInterval: globalThis.setInterval,
    clearInterval: globalThis.clearInterval,
    setTimeout: globalThis.setTimeout,
    clearTimeout: globalThis.clearTimeout,
    fetch: globalThis.fetch,
    MutationObserver: globalThis.MutationObserver,
  };

  const intervals = new Set();
  const timeouts = new Set();
  const windowListeners = new Map();
  const storage = new Map();

  class FakeClassList {
    constructor(el) { this.el = el; this.set = new Set(); }
    _syncFromString(str) {
      this.set = new Set(String(str || '').split(/\s+/).filter(Boolean));
    }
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

  class FakeStyle {
    constructor() { this.props = new Map(); }
    setProperty(k, v) { this.props.set(k, String(v)); }
    getPropertyValue(k) { return this.props.get(k) ?? ''; }
    removeProperty(k) { this.props.delete(k); }
  }
  const styleProxy = (backing) => new Proxy(backing, {
    get(target, prop) {
      if (prop in target) return typeof target[prop] === 'function' ? target[prop].bind(target) : target[prop];
      return target.props.get(String(prop)) ?? '';
    },
    set(target, prop, value) {
      if (prop === 'props') { target.props = value; return true; }
      target.props.set(String(prop), String(value));
      return true;
    },
  });

  class FakeNode {
    constructor() {
      this.childNodes = [];
      this.parentNode = null;
      this.parentElement = null;
    }
    get isConnected() {
      let cur = this;
      while (cur) {
        if (cur === docObj.body || cur === docObj.documentElement) return true;
        cur = cur.parentNode ?? cur.host ?? null;
      }
      return false;
    }
    append(...nodes) {
      for (const n of nodes) {
        const node = typeof n === 'string' ? new FakeText(n) : n;
        if (!node) continue;
        node.parentNode = this;
        node.parentElement = this instanceof FakeElement ? this : null;
        this.childNodes.push(node);
      }
    }
    prepend(...nodes) {
      for (const n of [...nodes].reverse()) {
        const node = typeof n === 'string' ? new FakeText(n) : n;
        if (!node) continue;
        node.parentNode = this;
        node.parentElement = this instanceof FakeElement ? this : null;
        this.childNodes.unshift(node);
      }
    }
    replaceChildren(...nodes) {
      this.childNodes = [];
      this.append(...nodes);
    }
    after(...nodes) {
      if (!this.parentNode) return;
      const idx = this.parentNode.childNodes.indexOf(this);
      const added = nodes.map((n) => (typeof n === 'string' ? new FakeText(n) : n)).filter(Boolean);
      for (const n of added) { n.parentNode = this.parentNode; n.parentElement = this.parentElement; }
      this.parentNode.childNodes.splice(idx + 1, 0, ...added);
    }
    remove() {
      if (!this.parentNode) return;
      const i = this.parentNode.childNodes.indexOf(this);
      if (i >= 0) this.parentNode.childNodes.splice(i, 1);
      this.parentNode = null;
      this.parentElement = null;
    }
    replaceWith(...nodes) {
      if (!this.parentNode) return;
      const idx = this.parentNode.childNodes.indexOf(this);
      const added = nodes.map((n) => (typeof n === 'string' ? new FakeText(n) : n)).filter(Boolean);
      for (const n of added) { n.parentNode = this.parentNode; n.parentElement = this.parentElement; }
      this.parentNode.childNodes.splice(idx, 1, ...added);
      this.parentNode = null;
      this.parentElement = null;
    }
    cloneNode(deep = false) {
      if (this instanceof FakeText) return new FakeText(this.nodeValue);
      const copy = new FakeElement(this.tagName);
      copy._className = this._className;
      copy.classList._syncFromString(this._className);
      copy.id = this.id;
      for (const [k, v] of this.attrs) copy.attrs.set(k, v);
      if (deep) copy.append(...this.childNodes.map((c) => c.cloneNode(true)));
      return copy;
    }
    getRootNode() {
      let cur = this;
      while (cur.parentNode) cur = cur.parentNode;
      return cur;
    }
    get textContent() {
      return this.childNodes.map((c) => (c instanceof FakeText ? c.nodeValue : c.textContent)).join('');
    }
    set textContent(v) {
      this.childNodes = v ? [new FakeText(String(v))] : [];
    }
  }

  class FakeText extends FakeNode {
    constructor(val) { super(); this.nodeValue = String(val); this.nodeType = 3; }
    get textContent() { return this.nodeValue; }
    set textContent(v) { this.nodeValue = String(v); }
  }

  function matchesSimple(el, selector) {
    const s = selector.trim();
    if (!s) return false;
    if (s.includes(',')) return s.split(',').some((part) => matchesSimple(el, part));
    if (s.includes('>') || s.includes(' ')) {
      const last = s.split(/[\s>]+/).filter(Boolean).pop() ?? '';
      return matchesSimple(el, last);
    }
    let rest = s;
    const tagMatch = /^([a-zA-Z0-9_-]+)/.exec(rest);
    if (tagMatch) {
      if (el.tagName.toLowerCase() !== tagMatch[1].toLowerCase()) return false;
      rest = rest.slice(tagMatch[1].length);
    }
    for (const m of rest.matchAll(/#([a-zA-Z0-9_-]+)/g)) {
      if (el.id !== m[1]) return false;
    }
    for (const m of rest.matchAll(/\.([a-zA-Z0-9_-]+)/g)) {
      if (!el.classList.contains(m[1])) return false;
    }
    for (const m of rest.matchAll(/\[([^\]=]+)(?:="([^"]*)")?\]/g)) {
      if (!el.hasAttribute(m[1])) return false;
      if (m[2] !== undefined && el.getAttribute(m[1]) !== m[2]) return false;
    }
    return true;
  }

  function collectAll(root, selector, out = []) {
    for (const ch of root.childNodes) {
      if (ch instanceof FakeElement) {
        if (matchesSimple(ch, selector)) out.push(ch);
        collectAll(ch, selector, out);
      }
    }
    return out;
  }

  class FakeElement extends FakeNode {
    constructor(tag) {
      super();
      this.nodeType = 1;
      this.tagName = tag.toUpperCase();
      this._className = '';
      this.classList = new FakeClassList(this);
      this.style = styleProxy(new FakeStyle());
      this.dataset = {};
      this.attrs = new Map();
      this.listeners = new Map();
      this.id = '';
      this.title = '';
      this.hidden = false;
      this.innerHTML = '';
      this.shadowRoot = null;
      this.offsetWidth = 190;
      this.offsetHeight = 429;
      this.clientWidth = 190;
      this.clientHeight = 429;
      this.scrollHeight = 429;
    }
    get className() { return this._className; }
    set className(v) { this._className = String(v || ''); this.classList._syncFromString(this._className); }
    get children() { return this.childNodes.filter((c) => c instanceof FakeElement); }
    get attributes() {
      const list = [...this.attrs.entries()].map(([name, value]) => ({ name, value }));
      if (this.id) list.push({ name: 'id', value: this.id });
      if (this._className) list.push({ name: 'class', value: this._className });
      return list;
    }
    setAttribute(k, v) {
      const val = String(v);
      this.attrs.set(k, val);
      if (k === 'id') this.id = val;
      else if (k === 'class') this.className = val;
    }
    getAttribute(k) {
      if (k === 'id') return this.id || null;
      if (k === 'class') return this._className || null;
      return this.attrs.get(k) ?? null;
    }
    hasAttribute(k) { return k === 'id' ? Boolean(this.id) : k === 'class' ? Boolean(this._className) : this.attrs.has(k); }
    removeAttribute(k) { this.attrs.delete(k); if (k === 'id') this.id = ''; if (k === 'class') this.className = ''; }
    attachShadow() {
      const root = new FakeShadowRoot(this);
      this.shadowRoot = root;
      return root;
    }
    querySelector(sel) { return collectAll(this, sel)[0] ?? null; }
    querySelectorAll(sel) { return collectAll(this, sel); }
    getElementById(id) { return this.querySelector(`#${id}`); }
    addEventListener(type, fn) {
      const list = this.listeners.get(type) ?? [];
      list.push(fn);
      this.listeners.set(type, list);
    }
    removeEventListener(type, fn) {
      const list = this.listeners.get(type);
      if (!list) return;
      const idx = list.indexOf(fn);
      if (idx >= 0) list.splice(idx, 1);
    }
    getBoundingClientRect() {
      const left = parseFloat(this.style.left) || 0;
      const top = parseFloat(this.style.top) || 0;
      return { left, top, width: this.offsetWidth, height: this.offsetHeight, right: left + this.offsetWidth, bottom: top + this.offsetHeight };
    }
    closest(sel) {
      let cur = this;
      while (cur instanceof FakeElement) {
        if (matchesSimple(cur, sel)) return cur;
        cur = cur.parentElement;
      }
      return null;
    }
    contains(other) {
      let cur = other;
      while (cur) { if (cur === this) return true; cur = cur.parentNode; }
      return false;
    }
    matches(sel) { return matchesSimple(this, sel); }
    blur() {}
    focus() {}
  }

  class FakeShadowRoot extends FakeElement {
    constructor(host) { super('shadow-root'); this.host = host; this.activeElement = null; }
  }
  class FakeInputElement extends FakeElement {}
  class FakeSelectElement extends FakeElement {}
  class FakeCanvasElement extends FakeElement {
    constructor() { super('canvas'); this.width = 1; this.height = 1; }
    getContext() { return { clearRect() {}, drawImage() {}, fillRect() {}, measureText: (t) => ({ width: String(t ?? '').length * 6 }), font: '', textRendering: '' }; }
    toDataURL() { return 'data:image/png;base64,'; }
  }

  function parseHtml(html) {
    const doc = {
      head: new FakeElement('head'),
      body: new FakeElement('body'),
      documentElement: new FakeElement('html'),
      getElementById(id) { return this.body.getElementById(id) ?? this.head.getElementById(id); },
      querySelector(sel) { return this.body.querySelector(sel) ?? this.head.querySelector(sel); },
      querySelectorAll(sel) { return [...this.head.querySelectorAll(sel), ...this.body.querySelectorAll(sel)]; },
      importNode(node, deep) { return node.cloneNode(deep); },
    };
    const bodyMatch = /<body([^>]*)>([\s\S]*?)<\/body>/i.exec(html);
    const bodyAttrs = bodyMatch?.[1] ?? '';
    const inner = bodyMatch?.[2] ?? html;
    for (const m of bodyAttrs.matchAll(/(\w[\w-]*)="([^"]*)"/g)) doc.body.setAttribute(m[1], m[2]);
    const stack = [doc.body];
    const tokenRe = /<\/?([a-zA-Z0-9_-]+)([^>]*)>|([^<]+)/g;
    for (const m of inner.matchAll(tokenRe)) {
      if (m[3]) {
        const t = m[3].trim();
        if (t) stack[stack.length - 1].append(new FakeText(m[3]));
        continue;
      }
      const tag = m[1].toLowerCase();
      const full = m[0];
      if (full.startsWith('</')) {
        if (stack.length > 1) stack.pop();
        continue;
      }
      if (tag === 'head' || tag === 'rml' || tag === 'link') continue;
      const el = new FakeElement(tag);
      for (const a of (m[2] ?? '').matchAll(/([\w:-]+)="([^"]*)"/g)) el.setAttribute(a[1], a[2]);
      stack[stack.length - 1].append(el);
      if (!full.endsWith('/>')) stack.push(el);
    }
    return doc;
  }

  const docObj = {
    head: new FakeElement('head'),
    documentElement: new FakeElement('html'),
    body: new FakeElement('body'),
    activeElement: null,
    fonts: { load: async () => [], addEventListener() {} },
    createElement(tag) {
      const t = tag.toLowerCase();
      if (t === 'input') return new FakeInputElement(t);
      if (t === 'select') return new FakeSelectElement(t);
      if (t === 'canvas') return new FakeCanvasElement();
      return new FakeElement(t);
    },
    importNode(node, deep) { return node.cloneNode(deep); },
    getElementById(id) { return this.body.getElementById(id); },
    querySelector(sel) { return this.body.querySelector(sel); },
    querySelectorAll(sel) { return this.body.querySelectorAll(sel); },
  };
  docObj.documentElement.append(docObj.head, docObj.body);

  const winObj = {
    innerWidth: width,
    innerHeight: height,
    devicePixelRatio: 1,
    setInterval: (...args) => globalThis.setInterval(...args),
    clearInterval: (id) => globalThis.clearInterval(id),
    setTimeout: (...args) => globalThis.setTimeout(...args),
    clearTimeout: (id) => globalThis.clearTimeout(id),
    addEventListener(type, fn) {
      const set = windowListeners.get(type) ?? new Set();
      set.add(fn);
      windowListeners.set(type, set);
    },
    removeEventListener(type, fn) { windowListeners.get(type)?.delete(fn); },
    dispatchEvent(event) {
      for (const fn of [...(windowListeners.get(event.type) ?? [])]) fn(event);
      return true;
    },
    matchMedia(query) {
      const isCoarse = coarse && (query.includes('pointer: coarse') || query.includes('max-height: 520px') && winObj.innerHeight <= 520);
      return { matches: isCoarse, media: query };
    },
  };

  let asyncRmlGate = null;
  globalThis.Element = FakeElement;
  globalThis.HTMLElement = FakeElement;
  globalThis.HTMLInputElement = FakeInputElement;
  globalThis.HTMLSelectElement = FakeSelectElement;
  globalThis.HTMLCanvasElement = FakeCanvasElement;
  globalThis.ShadowRoot = FakeShadowRoot;
  globalThis.Node = FakeNode;
  globalThis.DOMParser = class { parseFromString(str) { return parseHtml(str); } };
  globalThis.document = docObj;
  globalThis.window = winObj;
  globalThis.devicePixelRatio = 1;
  globalThis.localStorage = {
    getItem: (k) => storage.get(k) ?? null,
    setItem: (k, v) => storage.set(k, String(v)),
    removeItem: (k) => storage.delete(k),
  };
  globalThis.getComputedStyle = (el) => ({
    fontFamily: 'sans-serif',
    lineHeight: '14px',
    fontWeight: '400',
    fontSize: '12px',
    display: el?.style?.display || 'block',
    visibility: 'visible',
    getPropertyValue: (k) => el?.style?.getPropertyValue?.(k) ?? '',
  });
  globalThis.matchMedia = winObj.matchMedia;
  globalThis.requestAnimationFrame = () => 1;
  globalThis.cancelAnimationFrame = () => {};
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
  globalThis.setInterval = (...args) => {
    const id = prev.setInterval(...args);
    id?.unref?.();
    intervals.add(id);
    return id;
  };
  globalThis.clearInterval = (id) => {
    intervals.delete(id);
    prev.clearInterval(id);
  };
  globalThis.setTimeout = (...args) => {
    const id = prev.setTimeout(...args);
    timeouts.add(id);
    return id;
  };
  globalThis.clearTimeout = (id) => {
    timeouts.delete(id);
    prev.clearTimeout(id);
  };
  globalThis.fetch = async (input) => {
    const url = String(input);
    if (asyncRmlGate && url.endsWith('.rml')) await asyncRmlGate(url);
    if (url.endsWith('.rml')) {
      const rml = '<rml><head></head><body><div id="panel"><div id="content_root"></div><div id="item_view"></div><div id="item_grid"></div><div class="entry-item-box"></div><div id="btn_exit"></div><div id="frame_corner_close"></div></div></body></rml>';
      return new Response(rml, { status: 200 });
    }
    if (url.startsWith('/data/')) {
      const rel = url.replace(/^\/+/, '');
      const candidates = [
        path.join(webRoot, 'public', rel),
        path.resolve(webRoot, '..', 'src', 'bin', 'Data', rel.slice('data/'.length)),
      ];
      for (const localPath of candidates) {
        if (fs.existsSync(localPath)) return new Response(fs.readFileSync(localPath), { status: 200 });
      }
      return new Response('', { status: 404 });
    }
    return new Response('', { status: 404 });
  };

  return {
    window: winObj,
    document: docObj,
    setAsyncRmlGate(fn) { asyncRmlGate = fn; },
    setViewport(w, h, isCoarse = coarse) {
      winObj.innerWidth = w;
      winObj.innerHeight = h;
      coarse = isCoarse;
      winObj.dispatchEvent({ type: 'resize' });
    },
    pressEscape() {
      winObj.dispatchEvent({
        type: 'keydown',
        key: 'Escape',
        code: 'Escape',
        shiftKey: false,
        altKey: false,
        ctrlKey: false,
        metaKey: false,
        repeat: false,
        defaultPrevented: false,
        composedPath: () => [],
        target: null,
        preventDefault() {},
        stopImmediatePropagation() {},
      });
    },
    cleanup() {
      for (const id of intervals) prev.clearInterval(id);
      for (const id of timeouts) prev.clearTimeout(id);
      intervals.clear();
      timeouts.clear();
      Object.assign(globalThis, prev);
    },
  };
}

function makeConnection() {
  const listeners = [];
  const sent = [];
  return {
    sent,
    playerId: 1,
    closed: false,
    onPacket(fn) { listeners.push(fn); return () => { const i = listeners.indexOf(fn); if (i >= 0) listeners.splice(i, 1); }; },
    send(group, name, fields) { sent.push({ group, name, fields }); },
    emit(bytes) { for (const fn of [...listeners]) fn(bytes); },
  };
}

function makeStats() {
  return {
    level: 400,
    resets: 10,
    levelUpPoints: 0,
    strength: 1000,
    agility: 1000,
    vitality: 1000,
    energy: 1000,
    leadership: 500,
    life: 5000,
    maxLife: 5000,
    mana: 2000,
    maxMana: 2000,
    shield: 1000,
    maxShield: 1000,
    ability: 500,
    maxAbility: 500,
    attackSpeed: 100,
    magicSpeed: 100,
    heroState: 3,
    master: false,
    usedFruitPoints: 0,
    maxFruitPoints: 100,
    usedNegativeFruitPoints: 0,
    maxNegativeFruitPoints: 100,
    onChange: () => () => {},
  };
}

// ---------- 1. Negative control & RightDockCoordinator state/mutual-close suite ----------

test('negative control: ad-hoc boolean dockedRight overwrites drift and miss non-character windows while RightDockCoordinator prevents drift', async () => {
  const { RightDockCoordinator } = await import(jsUrl('ui/rightDockCoordinator.js'));

  // Negative control reproducing pre-fix main.ts behavior: ad-hoc `dockedRight = open ? 1 : 0` + missing closeOthers/non-char tracking.
  const brokenItemWindows = { dockedRight: 0, bagOpen: false, columnsWidth() { return this.dockedRight * 190 + (this.bagOpen ? 190 : 0); } };
  const brokenOnToggle = (open) => { brokenItemWindows.dockedRight = open ? 1 : 0; };
  // 1) Command opens (`dockedRight = 1`), Character opens WITHOUT closing Command -> user closes Character -> `dockedRight` becomes 0 even though Command is STILL open!
  brokenOnToggle(true); // command
  brokenOnToggle(true); // character opens alongside stale command
  brokenOnToggle(false); // character closes
  assert.equal(brokenItemWindows.dockedRight, 0, 'negative control: naive boolean overwrite corrupts dockedRight to 0 while command remains open');
  // 2) MuHelper / MyQuest / Guard / Gens / DuelWatch / EventEntry / ItemEntry NEVER updated dockedRight at all.
  assert.equal(brokenItemWindows.columnsWidth(), 0, 'negative control: pre-fix non-character windows reported 0 right clearance');

  // Fixed RightDockCoordinator: idempotent tracking + mutual-close parity.
  let syncedRight = 0;
  let syncedWidthFn = () => 0;
  let invBag = false;
  const openState = new Map();
  const externalCloseCalls = [];
  const coordinator = new RightDockCoordinator({
    applyToItemWindows: (dockedRight, widthPx) => { syncedRight = dockedRight; syncedWidthFn = widthPx; },
    leftColumnsWidth: () => (invBag ? 190 : 0),
    closeExternal: (fromPlayer) => { externalCloseCalls.push(fromPlayer); },
  });
  const npcCloseCalls = [];
  for (const id of ['character', 'pet', 'party', 'command', 'guild_info', 'guild_make', 'my_quest', 'mu_helper', 'guard', 'gens_ranking', 'duel_watch', 'blood_castle_enter', 'cursed_temple_entry', 'doppelganger_enter']) {
    coordinator.register(id, {
      slotOrder: id === 'character' ? 0 : (id === 'my_quest' || id === 'pet') ? 10 : 1,
      isOpen: () => openState.get(id) ?? false,
      dockedWidth: () => (id === 'mu_helper' ? 280 : 190),
      close: (fromPlayer = false) => {
        if (openState.get(id)) {
          if (id === 'cursed_temple_entry' || id === 'duel_watch') npcCloseCalls.push({ id, fromPlayer });
          openState.set(id, false);
          coordinator.setOpen(id, false);
        }
      },
    });
  }
  coordinator.register('inventory', { isOpen: () => invBag, close: () => { invBag = false; } });

  // Desktop workspace.rml:76-77: opening inventory keeps character, pet, and guild_make open while closing guild_info, party, command, mu_helper, my_quest; opening pet closes inventory (workspace.rml:74).
  openState.set('character', true);
  coordinator.setOpen('character', true, 190);
  openState.set('pet', true);
  coordinator.setOpen('pet', true, 190);
  coordinator.willOpen('inventory');
  assert.equal(openState.get('character'), true, 'inventory keeps character open');
  assert.equal(openState.get('pet'), true, 'inventory keeps pet open per workspace.rml:76-77');
  assert.equal(coordinator.rightOffsetFor('pet'), 190);
  assert.equal(coordinator.rightOccupiedWidth(), 380);
  invBag = true;
  coordinator.willOpen('pet');
  assert.equal(invBag, false, 'opening pet closes inventory per workspace.rml:74');
  openState.set('character', false);
  openState.set('pet', false);
  coordinator.closeGroupA();
  openState.set('guild_info', true);
  coordinator.setOpen('guild_info', true, 190);
  coordinator.willOpen('inventory');
  assert.equal(openState.get('guild_info'), false, 'inventory closes guild_info per workspace.rml:77');
  openState.set('guild_make', true);
  coordinator.setOpen('guild_make', true, 190);
  coordinator.willOpen('inventory');
  assert.equal(openState.get('guild_make'), true, 'inventory keeps guild_make open per workspace.rml:76-77');
  openState.set('guild_make', false);
  coordinator.closeGroupA();

  // Case: inventory + my_quest -> my_quest closes inventory, sets dockedRight = 1 (`190px`); then party closes my_quest (`dockedRight = 1` for party); close party -> `0`.
  invBag = true;
  coordinator.willOpen('my_quest');
  assert.equal(invBag, false, 'my_quest closes inventory per workspace.rml');
  openState.set('my_quest', true);
  coordinator.setOpen('my_quest', true, 190);
  assert.equal(syncedRight, 1);
  assert.equal(syncedWidthFn(), 190);

  coordinator.willOpen('party');
  assert.equal(openState.get('my_quest'), false);
  openState.set('party', true);
  coordinator.setOpen('party', true, 190);
  assert.equal(syncedRight, 1);
  assert.equal(syncedWidthFn(), 190);

  // Double-close and stale deletes cannot drive dockedRight negative.
  openState.set('party', false);
  coordinator.setOpen('party', false);
  coordinator.setOpen('party', false);
  coordinator.closeGroupA();
  assert.equal(coordinator.openRightCount, 0);
  assert.equal(syncedRight, 0);
  assert.equal(syncedWidthFn(), 0);

  // T10 #1: KEEP_ON_OPEN.character keeps inventory_secondary open; party closes it; closeNpcWindows closes it cleanly.
  let secOpen = true;
  let secCloseCalls = 0;
  coordinator.register('inventory_secondary', { isOpen: () => secOpen, close: () => { secCloseCalls++; secOpen = false; } });
  invBag = true;
  coordinator.willOpen('character');
  assert.equal(secOpen, true, 'Character keeps inventory_secondary open matching workspace.rml');
  assert.equal(secCloseCalls, 0);
  coordinator.closeNpcWindows();
  assert.equal(secOpen, false, 'closeNpcWindows invokes real inventory_secondary.close');
  assert.equal(secCloseCalls, 1);
  assert.equal(invBag, true, 'closeNpcWindows leaves bag intact');
  secOpen = true;
  coordinator.willOpen('party', true);
  assert.equal(secOpen, false, 'Opening party closes inventory_secondary');
  assert.equal(invBag, false, 'Opening party closes bag');

  // fromPlayer & Blood Castle / Illusion Temple / external castle_window close rules (`cae05d645` + `docked-windows-layout.spec.ts`):
  externalCloseCalls.length = 0;
  npcCloseCalls.length = 0;
  openState.set('blood_castle_enter', true);
  coordinator.setOpen('blood_castle_enter', true, 190);
  openState.set('cursed_temple_entry', true);
  coordinator.setOpen('cursed_temple_entry', true, 0);
  coordinator.willOpen('inventory', true);
  assert.equal(openState.get('blood_castle_enter'), false, 'inventory closes blood_castle_enter cleanly');
  assert.equal(openState.get('cursed_temple_entry'), false, 'inventory closes cursed_temple_entry cleanly');
  assert.deepEqual(npcCloseCalls, [{ id: 'cursed_temple_entry', fromPlayer: true }], 'player-opened inventory passes fromPlayer=true to cursed_temple_entry');
  assert.equal(externalCloseCalls.at(-1), true, 'player-opened inventory closes external castle_window with fromPlayer=true');
  npcCloseCalls.length = 0;
  externalCloseCalls.length = 0;
  openState.set('duel_watch', true);
  coordinator.setOpen('duel_watch', true, 190);
  coordinator.willOpen('inventory_secondary', false);
  assert.deepEqual(npcCloseCalls, [{ id: 'duel_watch', fromPlayer: false }], 'server-opened shop/mix closes duel_watch silently with fromPlayer=false');
  assert.equal(externalCloseCalls.at(-1), false, 'server-opened secondary closes external castle_window with fromPlayer=false');
});

// ---------- 2. Live compiled UI classes across all 7 non-castle_window groups + existing docked windows ----------

test('all 7 non-castle_window right-docked groups shift ItemWindows and BuffStrip/PartyList cleanly and never corrupt dockedRight', async () => {
  const env = installTestEnv({ width: 1280, height: 720 });
  let setSeason = null;
  let parseSeason = null;
  let setTheme = null;
  try {
    ({ setSeason, parseSeason } = await import(jsUrl('dataRoot.js')));
    ({ setTheme } = await import(jsUrl('ui/rml.js')));
    const { Inventory, NpcWindow } = await import(jsUrl('game/inventory.js'));
    const { ItemWindows } = await import(jsUrl('ui/itemWindows.js'));
    const { ChaosMachine } = await import(jsUrl('ui/mixWindow.js'));
    const { RightDockCoordinator } = await import(jsUrl('ui/rightDockCoordinator.js'));
    const { BuffStrip } = await import(jsUrl('ui/buffStrip.js'));
    const { PartyList } = await import(jsUrl('ui/partyList.js'));
    const { Party } = await import(jsUrl('game/party.js'));
    const { CharacterWindow } = await import(jsUrl('ui/characterWindow.js'));
    const { PartyWindow } = await import(jsUrl('ui/partyWindow.js'));
    const { CommandWindow } = await import(jsUrl('ui/commandWindow.js'));
    const { ChatCommandWindow } = await import(jsUrl('ui/chatCommandWindow.js'));
    const { GuildInfoWindow, GuildMakeWindow } = await import(jsUrl('ui/guildWindows.js'));
    const { Guild } = await import(jsUrl('game/guild.js'));
    const { PetInfoWindow } = await import(jsUrl('ui/petInfoWindow.js'));
    const { QuestWindows } = await import(jsUrl('ui/questWindows.js'));
    const { QuestLog } = await import(jsUrl('game/quests.js'));
    const { GuardWindow, GatekeeperWindow, GateSwitchWindow, CatapultWindow, SeniorWindow } = await import(jsUrl('ui/castleSiegeWindows.js'));
    const { CastleSiege } = await import(jsUrl('game/castleSiege.js'));
    const { GensRankingWindow } = await import(jsUrl('ui/gensWindow.js'));
    const { Gens } = await import(jsUrl('game/gens.js'));
    const { DuelWatchWindow } = await import(jsUrl('ui/duelWindows.js'));
    const { Duel } = await import(jsUrl('game/duel.js'));
    const { EventEntryWindow } = await import(jsUrl('ui/eventWindows.js'));
    const { ItemEntryWindow } = await import(jsUrl('ui/instanceEventWindows.js'));
    const { AutoPlaySettingsWindow } = await import(jsUrl('ui/autoPlayWindows.js'));
    const { initialAutoPlayConfig } = await import(jsUrl('game/autoPlayConfig.js'));

    // Ensure SeniorWindow remains free of our coordinator hook options in source (AD boundary check).
    const siegeSrc = fs.readFileSync(path.join(webRoot, 'src/ui/castleSiegeWindows.ts'), 'utf8');
    const seniorMatch = /export class SeniorWindow[\s\S]*?new DockedWindow\([^\)]+\{([\s\S]*?)\}\)/.exec(siegeSrc);
    assert.ok(seniorMatch, 'SeniorWindow exists in castleSiegeWindows.ts');
    assert.doesNotMatch(seniorMatch[1], /onDockedToggle|dockRight|onToggle/, 'SeniorWindow (castle_window) must stay untouched');

    setSeason(parseSeason('s6'));
    const conn = makeConnection();
    const stats = makeStats();
    const inventory = new Inventory(conn);
    const itemWindows = new ItemWindows({ inventory, parent: env.document.body });

    let buffStrip = null;
    let partyList = null;
    const coordinator = new RightDockCoordinator({
      applyToItemWindows: (dockedRight, widthPx) => {
        itemWindows.dockedRight = dockedRight;
        itemWindows.dockedRightWidth = widthPx;
        itemWindows.placeAll();
      },
      leftColumnsWidth: () => itemWindows.leftColumnsWidth,
    });
    itemWindows.onPlaced = () => {
      buffStrip?.place();
      partyList?.place();
    };
    itemWindows.onWillOpen = (kind) => {
      coordinator.willOpen(kind === 'bag' ? 'inventory' : kind === 'extension' ? 'inventory_extension' : 'inventory_secondary');
    };
    itemWindows.onBagToggle = () => coordinator.repositionRightDocked();

    buffStrip = new BuffStrip({ active: () => [], secondsLeft: () => 0, tooltip: () => {}, cancel: () => {}, skillName: () => '', dockedRight: () => itemWindows.columnsWidth });
    const party = new Party(conn, { confirm: async () => false, message: () => {}, nameOf: () => 'P' });
    const partyFeed = {
      members: [{ name: 'Hero', number: 0, map: 0, x: 100, y: 100, life: 100, maxLife: 100, healthStep: 10 }],
      get count() { return this.members.length; },
      canLeave: () => false,
      onChange: () => () => {},
    };
    partyList = new PartyList(partyFeed, { heroName: 'Hero', inSight: () => true, dockedRight: () => itemWindows.columnsWidth });
    await buffStrip.open();
    await partyList.refresh();

    coordinator.register('inventory', { isOpen: () => itemWindows.bag.isOpen, close: () => itemWindows.closeAll() });
    coordinator.register('inventory_extension', { isOpen: () => itemWindows.extension.isOpen, close: () => { if (itemWindows.extension.isOpen) { itemWindows.extension.close(); itemWindows.placeAll(); } } });
    coordinator.register('inventory_secondary', {
      isOpen: () => itemWindows.vault.isOpen || itemWindows.shop.isOpen || itemWindows.trade.isOpen || itemWindows.docked.some((d) => d.window.isOpen),
      close: () => { itemWindows.closeSecondary(); },
    });

    let lastMixMsg = '';
    const chaosMachine = new ChaosMachine({
      connection: conn, inventory, itemWindows, message: (t) => { lastMixMsg = t; }, confirm: async () => true, level: () => 400,
    });

    const characterWindow = new CharacterWindow({
      connection: conn, stats, inventory, classIndex: 0, name: 'Hero',
      dockRight: () => coordinator.rightOffsetFor('character'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onOpen: () => coordinator.willOpen('character'),
      onToggle: (open) => { if (!open) petInfoWindow.close(); coordinator.setOpen('character', open, characterWindow.dockedWidth); },
    });
    const petInfoWindow = new PetInfoWindow({
      connection: conn, earlyPackets: [], inventory, stats,
      dockRight: () => coordinator.rightOffsetFor('pet'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onOpen: () => { coordinator.willOpen('pet'); if (!characterWindow.isOpen) void characterWindow.open(); },
      onToggle: (open) => coordinator.setOpen('pet', open, petInfoWindow.dockedWidth),
    });
    const partyWindow = new PartyWindow({
      connection: conn, party, heroName: 'Hero', mapName: () => 'Lorencia',
      onOpen: () => coordinator.willOpen('party'),
      onToggle: (open) => coordinator.setOpen('party', open, partyWindow.dockedWidth),
    });
    const commandWindow = new CommandWindow({
      hero: () => ({ cell: { x: 0, y: 0 } }), playerAt: () => null, allowed: () => true,
      actions: { trade() {}, purchase() {}, party() {}, whisper() {}, guild() {}, alliance() {}, rival() {}, rivalOff() {}, addFriend() {}, follow() {}, duel() {} },
      onOpen: () => coordinator.willOpen('command'),
      onToggle: (open) => coordinator.setOpen('command', open, commandWindow.dockedWidth),
    });
    const chatCommandWindow = new ChatCommandWindow({
      connection: conn, earlyPackets: [], heroName: 'Hero', heroCell: () => ({ x: 0, y: 0 }), mapNumber: () => 0,
      onExecute: () => {}, message: () => {},
      onOpen: () => coordinator.willOpen('command_list'),
      onToggle: (open) => coordinator.setOpen('command_list', open, chatCommandWindow.dockedWidth),
    });
    const guild = new Guild(conn, { confirm: async () => false, message: () => {}, nameOf: () => '', heroId: () => 1 });
    const guildWindow = new GuildInfoWindow({
      guild, heroName: 'Hero', heroId: () => 1, onMessage: () => {},
      dockRight: () => coordinator.rightOffsetFor('guild_info'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onOpen: () => coordinator.willOpen('guild_info'),
      onToggle: (open) => coordinator.setOpen('guild_info', open, guildWindow.dockedWidth),
    });
    const guildMakeWindow = new GuildMakeWindow({
      guild,
      dockRight: () => coordinator.rightOffsetFor('guild_make'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onOpen: () => coordinator.willOpen('guild_make'),
      onToggle: (open) => coordinator.setOpen('guild_make', open, guildMakeWindow.dockedWidth),
    });
    const quests = new QuestWindows({
      connection: conn, hero: { name: 'Hero', baseClass: 0, level: () => 400, money: () => 0, bagItems: () => [] }, message: () => {},
      closeOthers: (opening) => coordinator.willOpen(opening ?? 'npc_dialogue'),
      dockRight: (kind) => coordinator.rightOffsetFor(kind),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onDockedChange: (kind, open, w) => coordinator.setOpen(kind, open, w),
    });
    // Install a clean QuestLog instance if offline BMD loading didn't populate one.
    for (let i = 0; i < 20 && !quests.log; i++) await new Promise((r) => setTimeout(r, 5));
    quests.log ??= new QuestLog(conn, { words: new Map(), dialogues: new Map(), progress: new Map(), legacy: [] }, quests.hero, quests);

    const siege = new CastleSiege(conn, {
      mapNumber: () => 30, message: () => {}, notice: () => {}, ok: () => {}, progress: () => {}, clearProgress: () => {},
      object: () => null, setNoMove: () => {}, gateMoved: () => {}, catapultFired: () => {}, battleTerrain: () => {},
      open: () => {}, ownerMark: () => {}, taxRate: () => {},
    });
    const siegeOpts = {
      siege, dialogs: { ok: async () => true, isOpen: false }, click: () => {}, closeNpc: () => {}, closeCrafting: () => {},
      closeOthers: () => coordinator.closeGroupA(), hero: () => ({ level: 400, classIndex: 0, money: 1000, guildStatus: 0, guildName: '', allianceName: '' }),
      bag: () => new Map(), openStore: () => false,
      dockRight: (which) => coordinator.rightOffsetFor(which === 'gateSwitch' ? 'gate_switch' : which),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onDockedToggle: (which, open, w) => coordinator.setOpen(which === 'gateSwitch' ? 'gate_switch' : which, open, w),
    };
    const guardWindow = new GuardWindow(siegeOpts);
    const gatekeeperWindow = new GatekeeperWindow(siegeOpts);
    const gateSwitchWindow = new GateSwitchWindow(siegeOpts);
    const catapultWindow = new CatapultWindow(siegeOpts);

    const gens = new Gens(conn);
    const gensWindow = new GensRankingWindow({
      gens, send: () => {}, message: () => {}, click: () => {},
      closeOthers: () => coordinator.willOpen('gens_ranking'),
      dockRight: () => coordinator.rightOffsetFor('gens_ranking'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open, w) => coordinator.setOpen('gens_ranking', open, w),
    });
    const duel = new Duel(conn, { id: () => 1, name: 'Hero', level: () => 400, map: () => 0 });
    const duelWatch = new DuelWatchWindow({
      duel, closeNpc: () => {}, click: () => {},
      closeOthers: () => coordinator.willOpen('duel_watch'),
      dockRight: () => coordinator.rightOffsetFor('duel_watch'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open, w) => coordinator.setOpen('duel_watch', open, w),
    });
    const eventEntry = new EventEntryWindow({
      hero: () => ({ level: 400, classIndex: 0, master: false }), enter: () => {}, onClose: () => {}, click: () => {},
      closeOthers: () => coordinator.willOpen('blood_castle_enter'),
      dockRight: () => coordinator.rightOffsetFor('blood_castle_enter'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open, w) => coordinator.setOpen('blood_castle_enter', open, w),
    });
    const doppelgangerEntry = new ItemEntryWindow({
      document: 'doppelganger_enter', item: { group: 14, number: 111 }, texts: () => [], enterLocked: () => false,
      enter: () => {}, onClose: () => {}, click: () => {},
      closeOthers: () => coordinator.willOpen('doppelganger_enter'),
      dockRight: () => coordinator.rightOffsetFor('doppelganger_enter'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open, w) => coordinator.setOpen('doppelganger_enter', open, w),
    });
    const imperialEntry = new ItemEntryWindow({
      document: 'empire_guardian_enter', item: { group: 14, number: 102 }, texts: () => [], enterLocked: () => false,
      enter: () => {}, onClose: () => {}, click: () => {},
      closeOthers: () => coordinator.willOpen('empire_guardian_enter'),
      dockRight: () => coordinator.rightOffsetFor('empire_guardian_enter'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open, w) => coordinator.setOpen('empire_guardian_enter', open, w),
    });
    const skillsList = { skillAt: () => 0, skills: new Map() };
    const muHelperWindow = new AutoPlaySettingsWindow({
      skills: skillsList, classIndex: 0, config: () => initialAutoPlayConfig(), onSave: () => {},
      dockRight: () => coordinator.rightOffsetFor('mu_helper'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onBeforeOpen: () => coordinator.willOpen('mu_helper'),
      onToggle: (open, w) => coordinator.setOpen('mu_helper', open, w),
    });

    // Register all real windows with coordinator.
    coordinator.register('character', { slotOrder: 0, isOpen: () => characterWindow.isOpen, dockedWidth: () => characterWindow.dockedWidth, close: () => characterWindow.close(), place: () => characterWindow.place() });
    coordinator.register('pet', { slotOrder: 10, isOpen: () => petInfoWindow.isOpen, dockedWidth: () => petInfoWindow.dockedWidth, close: () => petInfoWindow.close(), place: () => petInfoWindow.place() });
    coordinator.register('party', { slotOrder: 1, isOpen: () => partyWindow.isOpen, dockedWidth: () => partyWindow.dockedWidth, close: () => partyWindow.close(), place: () => partyWindow.place() });
    coordinator.register('command', { slotOrder: 1, isOpen: () => commandWindow.isOpen, dockedWidth: () => commandWindow.dockedWidth, close: () => commandWindow.close(), place: () => commandWindow.place() });
    coordinator.register('command_list', { slotOrder: 1, isOpen: () => chatCommandWindow.isOpen, dockedWidth: () => chatCommandWindow.dockedWidth, close: () => chatCommandWindow.close(), place: () => chatCommandWindow.place() });
    coordinator.register('guild_info', { slotOrder: 1, isOpen: () => guildWindow.isOpen, dockedWidth: () => guildWindow.dockedWidth, close: () => guildWindow.close(), place: () => guildWindow.place() });
    coordinator.register('guild_make', { slotOrder: 1, isOpen: () => guildMakeWindow.isOpen, dockedWidth: () => guildMakeWindow.dockedWidth, close: () => guildMakeWindow.close(), place: () => guildMakeWindow.place() });
    for (const k of ['my_quest', 'npc_dialogue', 'quest_progress', 'quest_progress_etc', 'npc_quest']) {
      coordinator.register(k, { slotOrder: k === 'my_quest' || k === 'quest_progress_etc' ? 10 : 1, isOpen: () => quests.isKindOpen(k), dockedWidth: () => quests.dockedWidthOf(k), close: () => quests.closeKind(k), place: () => quests.place() });
    }
    coordinator.register('guard', { slotOrder: 1, isOpen: () => guardWindow.isOpen, dockedWidth: () => guardWindow.window.dockedWidth, close: () => guardWindow.window.close(false), place: () => guardWindow.window.refresh() });
    coordinator.register('gatekeeper', { slotOrder: 1, isOpen: () => gatekeeperWindow.isOpen, dockedWidth: () => gatekeeperWindow.window.dockedWidth, close: () => gatekeeperWindow.window.close(false), place: () => gatekeeperWindow.window.refresh() });
    coordinator.register('gate_switch', { slotOrder: 1, isOpen: () => gateSwitchWindow.isOpen, dockedWidth: () => gateSwitchWindow.window.dockedWidth, close: () => gateSwitchWindow.window.close(false), place: () => gateSwitchWindow.window.refresh() });
    coordinator.register('catapult', { slotOrder: 1, isOpen: () => catapultWindow.isOpen, dockedWidth: () => catapultWindow.window.dockedWidth, close: () => catapultWindow.window.close(false), place: () => catapultWindow.window.refresh() });
    coordinator.register('gens_ranking', { slotOrder: 1, isOpen: () => gensWindow.isOpen, dockedWidth: () => gensWindow.dockedWidth, close: () => gensWindow.close(), place: () => gensWindow.place() });
    coordinator.register('duel_watch', { slotOrder: 1, isOpen: () => duelWatch.isOpen, dockedWidth: () => duelWatch.dockedWidth, close: () => duelWatch.hide(), place: () => duelWatch.place() });
    coordinator.register('blood_castle_enter', { slotOrder: 1, isOpen: () => eventEntry.isOpen, dockedWidth: () => eventEntry.dockedWidth, close: () => eventEntry.close(false), place: () => eventEntry.place() });
    coordinator.register('doppelganger_enter', { slotOrder: 1, isOpen: () => doppelgangerEntry.isOpen, dockedWidth: () => doppelgangerEntry.dockedWidth, close: () => doppelgangerEntry.close(false), place: () => doppelgangerEntry.place() });
    coordinator.register('empire_guardian_enter', { slotOrder: 1, isOpen: () => imperialEntry.isOpen, dockedWidth: () => imperialEntry.dockedWidth, close: () => imperialEntry.close(false), place: () => imperialEntry.place() });
    coordinator.register('mu_helper', { slotOrder: 1, isOpen: () => muHelperWindow.isOpen, dockedWidth: () => muHelperWindow.dockedWidth, close: () => muHelperWindow.close(), place: () => muHelperWindow.place() });

    const waitUntil = async (pred, label = 'condition') => {
      for (let i = 0; i < 100; i++) {
        if (pred()) return;
        await new Promise((r) => setTimeout(r, 5));
      }
      assert.ok(pred(), `Timed out waiting for ${label}`);
    };

    // Every single right-docked window shifts BuffStrip/PartyList & ItemWindows left by its exact width and restores to 0 on close.
    const cases = [
      { name: 'my_quest_info', width: 190, coexistsBag: false, open: async () => { quests.toggleMyQuest(); await waitUntil(() => quests.isMyQuestOpen, 'my_quest_info open'); }, close: () => quests.closeAll() },
      { name: 'npc_dialogue', width: 190, coexistsBag: true, open: async () => { quests.openDialogue(0); await waitUntil(() => quests.isDialogueOpen, 'npc_dialogue open'); }, close: () => quests.closeAll() },
      { name: 'quest_progress', width: 190, coexistsBag: true, open: () => quests.showProgress(1, false), close: () => quests.closeAll() },
      { name: 'quest_progress_etc', width: 190, coexistsBag: true, open: () => quests.showProgress(1, true), close: () => quests.closeAll() },
      { name: 'npc_quest', width: 190, coexistsBag: true, open: async () => { quests.showLegacyQuest(); await waitUntil(() => quests.isKindOpen('npc_quest'), 'npc_quest open'); }, close: () => quests.closeAll() },
      { name: 'guard_window', width: 190, coexistsBag: true, open: async () => { guardWindow.open(); await waitUntil(() => Boolean(guardWindow.window.document), 'guard_window open'); }, close: () => guardWindow.window.close() },
      { name: 'gateman', width: 190, coexistsBag: true, open: async () => { gatekeeperWindow.open(); await waitUntil(() => Boolean(gatekeeperWindow.window.document), 'gateman open'); }, close: () => gatekeeperWindow.window.close() },
      { name: 'gate_switch', width: 190, coexistsBag: true, open: async () => { gateSwitchWindow.open(); await waitUntil(() => Boolean(gateSwitchWindow.window.document), 'gate_switch open'); }, close: () => gateSwitchWindow.window.close() },
      { name: 'catapult', width: 190, coexistsBag: true, open: async () => { catapultWindow.open(); await waitUntil(() => Boolean(catapultWindow.window.document), 'catapult open'); }, close: () => catapultWindow.window.close() },
      { name: 'gens_ranking', width: 190, coexistsBag: false, open: () => gensWindow.open(), close: () => gensWindow.close() },
      { name: 'duel_watch', width: 190, coexistsBag: true, open: () => duelWatch.open(), close: () => duelWatch.hide() },
      { name: 'blood_castle_enter', width: 190, coexistsBag: false, open: () => eventEntry.open('bloodCastle'), close: () => eventEntry.close(false) },
      { name: 'devil_square_enter', width: 190, coexistsBag: false, open: () => eventEntry.open('devilSquare'), close: () => eventEntry.close(false) },
      { name: 'doppelganger_enter', width: 190, coexistsBag: true, open: () => doppelgangerEntry.open(), close: () => doppelgangerEntry.close(false) },
      { name: 'empire_guardian_enter', width: 190, coexistsBag: true, open: () => imperialEntry.open(), close: () => imperialEntry.close(false) },
      { name: 'mu_helper_config', width: 280, coexistsBag: false, open: () => muHelperWindow.open(), close: () => muHelperWindow.close() },
      { name: 'character_info', width: 190, coexistsBag: true, open: () => characterWindow.open(), close: () => characterWindow.close() },
      { name: 'party_info', width: 190, coexistsBag: false, open: () => partyWindow.open(), close: () => partyWindow.close() },
      { name: 'command_window', width: 190, coexistsBag: false, open: () => commandWindow.open(), close: () => commandWindow.close() },
      { name: 'chat_command', width: 190, coexistsBag: false, open: () => chatCommandWindow.open(), close: () => chatCommandWindow.close() },
      { name: 'guild_info', width: 190, coexistsBag: false, open: () => guildWindow.open(), close: () => guildWindow.close() },
      { name: 'guild_make', width: 190, coexistsBag: true, open: () => guildMakeWindow.open(), close: () => guildMakeWindow.close() },
    ];

    for (const c of cases) {
      await c.open();
      assert.equal(itemWindows.dockedRight, 1, `${c.name} should set itemWindows.dockedRight = 1`);
      assert.equal(itemWindows.dockedRightWidth(), c.width, `${c.name} should report width ${c.width}`);
      assert.equal(itemWindows.columnsWidth, c.width, `${c.name} columnsWidth`);
      const uiWidth = 1280 / (720 / 480);
      const buffWorldRight = parseFloat(buffStrip.doc.root.style.getPropertyValue('--world-right'));
      const partyWorldRight = parseFloat(partyList.doc.root.style.getPropertyValue('--world-right'));
      assert.ok(Math.abs(buffWorldRight - (uiWidth - c.width)) < 0.01, `${c.name} BuffStrip --world-right clearance`);
      assert.ok(Math.abs(partyWorldRight - (uiWidth - c.width)) < 0.01, `${c.name} PartyList --world-right clearance`);

      if (c.coexistsBag) {
        // Opening inventory keeps coexisting right window open and shifts bag left cleanly!
        await itemWindows.toggle();
        assert.equal(itemWindows.bag.isOpen, true, `${c.name} allows bag beside it`);
        assert.equal(itemWindows.columnsWidth, c.width + 190, `${c.name} + bag columnsWidth`);
        const scale = 720 / 480; // 1.5 at 1280x720
        assert.equal(parseFloat(itemWindows.bag.panel.style.left), 1280 - (c.width + 190) * scale, `${c.name} shifts bag left cleanly`);
        c.close();
        assert.equal(itemWindows.dockedRight, 0, `${c.name} close restores dockedRight = 0`);
        assert.equal(parseFloat(itemWindows.bag.panel.style.left), 1280 - 190 * scale, `${c.name} close restores bag to column 0`);
        itemWindows.closeAll();
      } else {
        // Even if bag was opened directly, right window shifts bag cleanly and restores on close!
        await itemWindows.bag.open(env.document.body);
        itemWindows.placeAll();
        const scale = 720 / 480;
        assert.equal(parseFloat(itemWindows.bag.panel.style.left), 1280 - (c.width + 190) * scale, `${c.name} + forced bag shifts bag left cleanly`);
        c.close();
        assert.equal(itemWindows.dockedRight, 0, `${c.name} close restores dockedRight = 0`);
        assert.equal(parseFloat(itemWindows.bag.panel.style.left), 1280 - 190 * scale, `${c.name} close returns bag to right edge`);
        itemWindows.closeAll();
      }
      assert.equal(coordinator.openRightCount, 0);
      assert.equal(itemWindows.columnsWidth, 0);
    }

    // Simultaneous sequence 1: inventory + my_quest_info -> party -> Escape/close.
    await itemWindows.toggle();
    assert.equal(itemWindows.bag.isOpen, true);
    quests.toggleMyQuest();
    await waitUntil(() => quests.isMyQuestOpen, 'seq1 my_quest_info open');
    assert.equal(itemWindows.bag.isOpen, false, 'my_quest closes inventory per workspace.rml');
    assert.equal(itemWindows.dockedRight, 1);
    assert.equal(quests.isMyQuestOpen, true);
    await partyWindow.open();
    assert.equal(quests.isMyQuestOpen, false, 'party closes my_quest per HideAllGroupA');
    assert.equal(itemWindows.dockedRight, 1);
    assert.equal(partyWindow.isOpen, true);
    env.pressEscape();
    assert.equal(partyWindow.isOpen, false);
    assert.equal(itemWindows.dockedRight, 0);
    assert.equal(itemWindows.columnsWidth, 0);

    // Simultaneous sequence 2: inventory + character -> my_quest beside character -> party -> close.
    await characterWindow.open();
    await itemWindows.toggle();
    assert.equal(characterWindow.isOpen, true);
    assert.equal(itemWindows.bag.isOpen, true);
    assert.equal(itemWindows.columnsWidth, 380);
    quests.toggleMyQuest();
    await waitUntil(() => quests.isMyQuestOpen, 'seq2 my_quest_info open');
    assert.equal(itemWindows.bag.isOpen, false);
    assert.equal(characterWindow.isOpen, true, 'character stays open beside my_quest');
    assert.equal(quests.isMyQuestOpen, true);
    assert.equal(itemWindows.columnsWidth, 380, 'character + my_quest combined clearance');
    await partyWindow.open();
    assert.equal(characterWindow.isOpen, false);
    assert.equal(quests.isMyQuestOpen, false);
    assert.equal(itemWindows.dockedRight, 1);
    assert.equal(itemWindows.columnsWidth, 190);
    partyWindow.close();
    assert.equal(itemWindows.dockedRight, 0);
    assert.equal(itemWindows.columnsWidth, 0);

    // Simultaneous sequence 3: inventory + mu_helper (including detail pane 280->560) -> Escape/close.
    await itemWindows.toggle();
    await muHelperWindow.open();
    assert.equal(itemWindows.bag.isOpen, false, 'mu_helper HideAllGroupA closes inventory');
    assert.equal(itemWindows.dockedRight, 1);
    assert.equal(itemWindows.dockedRightWidth(), 280);
    muHelperWindow.configModel.muhelper_button('potion_setting');
    assert.equal(itemWindows.dockedRightWidth(), 560, 'mu_helper_detail expands dockedRightWidth to 560');
    env.pressEscape(); // closes detail first
    assert.equal(muHelperWindow.isOpen, true);
    assert.equal(itemWindows.dockedRightWidth(), 280, 'closing mu_helper_detail shrinks dockedRightWidth back to 280');
    env.pressEscape(); // closes mu_helper_config
    assert.equal(muHelperWindow.isOpen, false);
    assert.equal(itemWindows.dockedRight, 0);
    assert.equal(itemWindows.columnsWidth, 0);

    // Zone switch (`closeNpcWindows`) closes NPC/entry/quest windows without corrupting character/inventory.
    await characterWindow.open();
    await itemWindows.toggle();
    assert.equal(itemWindows.columnsWidth, 380);
    coordinator.closeNpcWindows();
    assert.equal(characterWindow.isOpen, true);
    assert.equal(itemWindows.bag.isOpen, true);
    assert.equal(itemWindows.dockedRight, 1);

    // Extension opens -> closes character & my_quest per workspace.rml.
    await itemWindows.toggleExtension();
    assert.equal(characterWindow.isOpen, false, 'inventory_extension closes character');
    assert.equal(itemWindows.dockedRight, 0);
    assert.equal(itemWindows.columnsWidth, 380, 'bag + extension stay open at col 0/1');
    itemWindows.closeAll();
    assert.equal(itemWindows.dockedRight, 0);
    assert.equal(itemWindows.columnsWidth, 0);

    // PetInfoWindow coexistence with CharacterWindow in S6, S9 (`canvasDp` true & false), and mobile respects dockRight & dockTotalWidth.
    await petInfoWindow.open();
    await waitUntil(() => characterWindow.isOpen && petInfoWindow.isOpen, 'pet + character open');
    assert.equal(characterWindow.isOpen, true);
    assert.equal(petInfoWindow.isOpen, true);
    assert.equal(itemWindows.columnsWidth, 380);
    {
      const scale = 720 / 480;
      const charLeft = parseFloat(characterWindow.doc.$('#panel').style.left);
      const petLeft = parseFloat(petInfoWindow.doc.$('#panel').style.left);
      assert.equal(charLeft, 1280 - 190 * scale);
      assert.equal(petLeft, 1280 - 380 * scale, 'S6 pet docks cleanly at slot 10 left of character');
    }
    // Verify frame.canvasDp = true vs false + variable S9 widths on PetInfoWindow + CharacterWindow:
    setSeason(parseSeason('s9'));
    characterWindow.doc.seasonNine = { width: 260, height: 429, top: 8, canvasDp: true };
    petInfoWindow.doc.seasonNine = { width: 416, height: 672, top: 8, canvasDp: false };
    assert.equal(characterWindow.dockedWidth, 260, 'canvasDp:true reports width directly in ref px');
    assert.equal(petInfoWindow.dockedWidth, 260, 'canvasDp:false converts canvas units via SEASON_NINE_UNIT');
    coordinator.refreshWidth('character', characterWindow.dockedWidth);
    coordinator.refreshWidth('pet', petInfoWindow.dockedWidth);
    assert.equal(itemWindows.columnsWidth, 520, 'S9 combined character + pet clearance');
    assert.ok(parseFloat(petInfoWindow.doc.$('#panel').style.left) < parseFloat(characterWindow.doc.$('#panel').style.left), 'S9 pet sits cleanly left of character');
    // Mobile viewports (390x844 portrait & 844x390 landscape): never clip negative left.
    for (const mvp of [{ w: 390, h: 844, coarse: true }, { w: 844, h: 390, coarse: true }]) {
      env.setViewport(mvp.w, mvp.h, mvp.coarse);
      const pL = parseFloat(petInfoWindow.doc.$('#panel').style.left);
      const cL = parseFloat(characterWindow.doc.$('#panel').style.left);
      assert.ok(pL >= -0.5 && pL < cL, `${mvp.w}x${mvp.h}: S9 pet (${pL}) stays on-screen left of character (${cL})`);
    }
    env.setViewport(1280, 720, false);
    setSeason(parseSeason('s6'));
    characterWindow.close();
    assert.equal(petInfoWindow.isOpen, false);
    assert.equal(itemWindows.dockedRight, 0);
    // Desktop workspace.rml:74 vs 76-77: opening pet closes inventory, whereas opening inventory over pet + character keeps BOTH open side-by-side!
    await itemWindows.toggle();
    assert.equal(itemWindows.bag.isOpen, true);
    await petInfoWindow.open();
    await waitUntil(() => characterWindow.isOpen && petInfoWindow.isOpen, 'pet re-open over bag');
    assert.equal(itemWindows.bag.isOpen, false, 'opening pet closes bag per workspace.rml:74');
    await itemWindows.toggle();
    assert.equal(itemWindows.bag.isOpen, true, 'inventory opens beside pet + character');
    assert.equal(petInfoWindow.isOpen, true, 'inventory keeps petInfoWindow open per workspace.rml:76-77');
    assert.equal(characterWindow.isOpen, true, 'inventory keeps characterWindow open');
    assert.equal(itemWindows.dockedRight, 1);
    assert.equal(itemWindows.dockedRightWidth(), 380);
    assert.equal(itemWindows.columnsWidth, 570, 'character (190) + pet (190) + bag (190)');
    {
      const cLeft = parseFloat(characterWindow.doc.$('#panel').style.left);
      const pLeft = parseFloat(petInfoWindow.doc.$('#panel').style.left);
      const bLeft = parseFloat(itemWindows.bag.panel.style.left);
      assert.ok(bLeft >= 0 && bLeft < pLeft && pLeft < cLeft, `bag (${bLeft}) < pet (${pLeft}) < char (${cLeft})`);
    }
    petInfoWindow.close();
    assert.equal(petInfoWindow.isOpen, false);
    assert.equal(itemWindows.bag.isOpen, true);
    assert.equal(characterWindow.isOpen, true);
    assert.equal(itemWindows.dockedRightWidth(), 190);
    assert.equal(itemWindows.columnsWidth, 380);
    await petInfoWindow.open();
    await waitUntil(() => petInfoWindow.isOpen, 'pet open before extension');
    await itemWindows.toggle();
    assert.equal(itemWindows.bag.isOpen, true);
    assert.equal(petInfoWindow.isOpen, true);
    await itemWindows.toggleExtension();
    assert.equal(characterWindow.isOpen, false, 'inventory_extension closes character');
    assert.equal(petInfoWindow.isOpen, false, 'closing character via extension closes pet');
    assert.equal(itemWindows.dockedRight, 0);
    itemWindows.closeAll();
    assert.equal(itemWindows.columnsWidth, 0);

    // Desktop workspace.rml:76-77: inventory closes guild_info while keeping guild_make open beside bag!
    await guildWindow.open();
    assert.equal(guildWindow.isOpen, true);
    await itemWindows.toggle();
    assert.equal(guildWindow.isOpen, false, 'inventory closes guild_info per workspace.rml:77');
    assert.equal(itemWindows.bag.isOpen, true);
    assert.equal(itemWindows.dockedRight, 0);
    assert.equal(itemWindows.columnsWidth, 190);
    itemWindows.closeAll();
    await guildMakeWindow.open();
    assert.equal(guildMakeWindow.isOpen, true);
    await itemWindows.toggle();
    assert.equal(guildMakeWindow.isOpen, true, 'inventory keeps guild_make open per workspace.rml:76-77');
    assert.equal(itemWindows.bag.isOpen, true);
    assert.equal(itemWindows.dockedRight, 1);
    assert.equal(itemWindows.columnsWidth, 380);
    {
      const gLeft = parseFloat(guildMakeWindow.doc.$('#panel').style.left);
      const bLeft = parseFloat(itemWindows.bag.panel.style.left);
      assert.ok(bLeft >= 0 && bLeft < gLeft, `bag (${bLeft}) < guild_make (${gLeft})`);
    }
    guildMakeWindow.close();
    itemWindows.closeAll();
    assert.equal(itemWindows.dockedRight, 0);

    // T10 #1 live: Character keeps Vault/Shop + Bag open (3 columns), while closeNpcWindows closes Vault/Shop cleanly (and guards non-empty Mix).
    inventory.openWindow = NpcWindow.VAULT;
    await itemWindows.syncVault();
    assert.equal(itemWindows.vault.isOpen, true);
    assert.equal(itemWindows.bag.isOpen, true);
    await characterWindow.open();
    assert.equal(itemWindows.vault.isOpen, true, 'Character keeps vault open per workspace.rml');
    assert.equal(itemWindows.bag.isOpen, true, 'Character keeps bag open beside vault');
    assert.equal(itemWindows.dockedRight, 1);
    assert.equal(itemWindows.columnsWidth, 570, 'character (190) + bag (190) + vault (190)');
    {
      const cLeft = parseFloat(characterWindow.doc.$('#panel').style.left);
      const bLeft = parseFloat(itemWindows.bag.panel.style.left);
      const vLeft = parseFloat(itemWindows.vault.panel.style.left);
      assert.ok(vLeft >= 0 && vLeft < bLeft && bLeft < cLeft, `vault (${vLeft}) < bag (${bLeft}) < char (${cLeft})`);
    }
    coordinator.closeNpcWindows();
    assert.equal(itemWindows.vault.isOpen, false, 'closeNpcWindows closes vault on zone warp');
    assert.equal(itemWindows.bag.isOpen, true, 'closeNpcWindows leaves bag open');
    assert.equal(characterWindow.isOpen, true, 'closeNpcWindows leaves character open');
    assert.equal(itemWindows.columnsWidth, 380);
    // Opening Merchant over Character keeps Merchant + Bag when Party opens -> Party closes ALL THREE!
    inventory.openWindow = NpcWindow.MERCHANT;
    await itemWindows.syncVault();
    assert.equal(itemWindows.shop.isOpen, true);
    assert.equal(characterWindow.isOpen, false, 'Opening merchant shop calls HideAllGroupA closing Character');
    await characterWindow.open();
    assert.equal(itemWindows.shop.isOpen, true);
    await partyWindow.open();
    assert.equal(itemWindows.shop.isOpen, false, 'Party closes shop');
    assert.equal(itemWindows.bag.isOpen, false, 'Party closes bag');
    assert.equal(characterWindow.isOpen, false, 'Party closes character');
    partyWindow.close();
    // ChaosMachine (`mix`) with an item in mix grid must refuse close on closeNpcWindows; empty mix closes cleanly.
    await itemWindows.toggle();
    await chaosMachine.window.open(env.document.body);
    inventory.mix.set(0, { group: 14, number: 13, level: 0, width: 1, height: 1 });
    coordinator.closeNpcWindows();
    assert.equal(chaosMachine.isOpen, true, 'non-empty mix refuses close on zone switch');
    assert.ok(lastMixMsg.length > 0);
    inventory.mix.clear();
    coordinator.closeNpcWindows();
    assert.equal(chaosMachine.isOpen, false, 'empty mix closes cleanly on zone switch');
    itemWindows.closeAll();
    assert.equal(itemWindows.columnsWidth, 0);

    // Async open race 1: start opening DuelWatch while RML fetch is paused, then open Party -> DuelWatch aborts cleanly!
    setTheme('classic');
    let releaseFetch = null;
    try {
      let paused = false;
      env.setAsyncRmlGate((url) => {
        if (paused || !url.endsWith('/duel_watch.rml')) return undefined;
        paused = true;
        return new Promise((resolve) => { releaseFetch = resolve; });
      });
      const duelOpen = duelWatch.open();
      assert.ok(releaseFetch, 'async race 1 actually paused duel_watch.rml fetch');
      assert.equal(itemWindows.dockedRight, 0);
      await partyWindow.open(); // calls willOpen('party') which calls duelWatch.hide() BEFORE duel_watch finishes loading!
      releaseFetch();
      releaseFetch = null;
      await duelOpen;
      assert.equal(duelWatch.isOpen, false, 'cancelled async open must not mount DuelWatch');
      assert.equal(partyWindow.isOpen, true);
      assert.equal(itemWindows.dockedRight, 1);
      partyWindow.close();
      assert.equal(itemWindows.dockedRight, 0);
    } finally {
      env.setAsyncRmlGate(null);
      releaseFetch?.();
    }

    // Async open race 2 (T10 #3): ItemEntryWindow & DuelWatch rapid close-then-reopen mid-fetch does NOT drop reopen or skip closeOthers!
    setTheme('classic');
    let releaseFirstEntry = null;
    try {
      let paused = false;
      env.setAsyncRmlGate((url) => {
        if (paused || !url.endsWith('/doppelganger_enter.rml')) return undefined;
        paused = true;
        return new Promise((resolve) => { releaseFirstEntry = resolve; });
      });
      const firstEntryOpen = doppelgangerEntry.open();
      assert.ok(releaseFirstEntry, 'async race 2 entry actually paused doppelganger_enter.rml fetch');
      await partyWindow.open(); // mid-fetch: calls close(false) on doppelgangerEntry and opens partyWindow
      assert.equal(partyWindow.isOpen, true);
      env.setAsyncRmlGate(null);
      const reopenEntry = doppelgangerEntry.open(); // user immediately re-opens doppelganger BEFORE first fetch settles!
      releaseFirstEntry();
      releaseFirstEntry = null;
      await Promise.all([firstEntryOpen, reopenEntry]);
      assert.equal(doppelgangerEntry.isOpen, true, 'rapid re-open mid-fetch must mount doppelgangerEntry cleanly');
      assert.equal(partyWindow.isOpen, false, 'rapid re-open must re-invoke closeOthers to close party');
      assert.equal(itemWindows.dockedRight, 1);
      doppelgangerEntry.close(false);
      assert.equal(itemWindows.dockedRight, 0);
    } finally {
      env.setAsyncRmlGate(null);
      releaseFirstEntry?.();
    }

    setTheme('classic');
    let releaseFirstDuel = null;
    try {
      let paused = false;
      env.setAsyncRmlGate((url) => {
        if (paused || !url.endsWith('/themes/classic/duel_watch.rml')) return undefined;
        paused = true;
        return new Promise((resolve) => { releaseFirstDuel = resolve; });
      });
      const firstDuelOpen = duelWatch.open();
      assert.ok(releaseFirstDuel, 'async race 2 duel actually paused duel_watch.rml fetch');
      await partyWindow.open();
      assert.equal(partyWindow.isOpen, true);
      env.setAsyncRmlGate(null);
      const reopenDuel = duelWatch.open();
      releaseFirstDuel();
      releaseFirstDuel = null;
      await Promise.all([firstDuelOpen, reopenDuel]);
      assert.equal(duelWatch.isOpen, true, 'rapid re-open mid-fetch must mount DuelWatch cleanly');
      assert.equal(partyWindow.isOpen, false, 'rapid DuelWatch re-open must close party');
      assert.equal(itemWindows.dockedRight, 1);
      duelWatch.hide();
      assert.equal(itemWindows.dockedRight, 0);
    } finally {
      env.setAsyncRmlGate(null);
      releaseFirstDuel?.();
      setTheme('legacy');
    }

    // Viewport & Season 9 frame geometry sweep: s6, s9, arena, classic at 1280x720, 1024x768, 390x844, 844x390.
    for (const season of ['s6', 's9', 'arena', 'classic']) {
      setSeason(parseSeason(season));
      for (const vp of [
        { w: 1280, h: 720, coarse: false },
        { w: 1024, h: 768, coarse: false },
        { w: 390, h: 844, coarse: true },
        { w: 844, h: 390, coarse: true },
      ]) {
        env.setViewport(vp.w, vp.h, vp.coarse);
        gatekeeperWindow.open();
        await waitUntil(() => Boolean(gatekeeperWindow.window.document), `${season} ${vp.w}x${vp.h} gatekeeper open`);
        // Inject Season 9 frame box metadata on S9 to verify variable frame widths (416 canvas units = 260 ref px).
        if (season === 's9' && gatekeeperWindow.window.document) {
          gatekeeperWindow.window.document.seasonNine = { width: 416, height: 672, top: 8 };
          gatekeeperWindow.window.refresh();
          coordinator.refreshWidth('gatekeeper', gatekeeperWindow.window.dockedWidth);
        }
        await itemWindows.toggle();
        if (season === 's9' && itemWindows.bag.doc) {
          itemWindows.bag.doc.seasonNine = { width: 416, height: 672, top: 8 };
          itemWindows.placeAll();
        }
        const expectedRightW = season === 's9' ? 260 : 190;
        assert.equal(itemWindows.dockedRightWidth(), expectedRightW, `${season} ${vp.w}x${vp.h} gatekeeper width`);
        const rightLeft = parseFloat(gatekeeperWindow.window.document.$('#panel').style.left);
        const bagLeft = parseFloat(itemWindows.bag.panel.style.left);
        assert.ok(bagLeft >= 0 && bagLeft < rightLeft, `${season} ${vp.w}x${vp.h}: bag (${bagLeft}) sits cleanly left of gatekeeper (${rightLeft})`);
        gatekeeperWindow.window.close();
        itemWindows.closeAll();
        assert.equal(itemWindows.dockedRight, 0);
      }
    }

    // Live compiled-class negative control: constructing the non-castle_window windows with origin/main options
    // (no coordinator dock hooks) leaves itemWindows.dockedRight === 0 and collides with inventory at the right edge.
    setSeason(parseSeason('s6'));
    env.setViewport(1280, 720, false);
    const unhookedGuard = new GuardWindow({
      ...siegeOpts,
      closeOthers: () => {},
      dockRight: undefined,
      dockTotalWidth: undefined,
      onDockedToggle: undefined,
    });
    const unhookedDuel = new DuelWatchWindow({ duel, closeNpc: () => {}, click: () => {} });
    const unhookedEvent = new EventEntryWindow({ hero: () => ({ level: 400, classIndex: 0, master: false }), enter: () => {}, onClose: () => {}, click: () => {} });
    await unhookedDuel.open();
    await unhookedEvent.open('bloodCastle');
    unhookedGuard.open();
    await waitUntil(() => Boolean(unhookedGuard.window.document), 'unhooked guard open');
    await itemWindows.toggle();
    assert.equal(itemWindows.dockedRight, 0, 'negative control: unhooked non-castle_window classes never increment dockedRight');
    assert.equal(parseFloat(itemWindows.bag.panel.style.left), 1280 - 190 * (720 / 480), 'negative control: bag collides with unhooked right window at right edge');
    unhookedGuard.window.close(false);
    unhookedDuel.hide();
    unhookedEvent.close(false);
    itemWindows.closeAll();
  } finally {
    if (setSeason && parseSeason) setSeason(parseSeason('s6'));
    setTheme?.('legacy');
    await new Promise((r) => setTimeout(r, 25));
    env.cleanup();
  }
});

test('QuestWindows preserves newly opened quest windows when RightDockCoordinator.willOpen closes a prior quest window', async () => {
  const env = installTestEnv({ width: 1280, height: 720 });
  let setTheme = null;
  try {
    const { setSeason, parseSeason } = await import(jsUrl('dataRoot.js'));
    ({ setTheme } = await import(jsUrl('ui/rml.js')));
    setSeason(parseSeason('s6'));
    setTheme('legacy');
    const { Inventory } = await import(jsUrl('game/inventory.js'));
    const { ItemWindows } = await import(jsUrl('ui/itemWindows.js'));
    const { RightDockCoordinator } = await import(jsUrl('ui/rightDockCoordinator.js'));
    const { CharacterWindow } = await import(jsUrl('ui/characterWindow.js'));
    const { PartyWindow } = await import(jsUrl('ui/partyWindow.js'));
    const { Party } = await import(jsUrl('game/party.js'));
    const { QuestWindows } = await import(jsUrl('ui/questWindows.js'));
    const { QuestLog } = await import(jsUrl('game/quests.js'));

    const sent = [];
    const conn = { ...makeConnection(), send: (_direction, name) => { sent.push(name); } };
    const stats = makeStats();
    const inventory = new Inventory(conn);
    const itemWindows = new ItemWindows({ inventory, parent: env.document.body });
    const party = new Party(conn, () => 'Hero');
    const coordinator = new RightDockCoordinator({
      applyToItemWindows: (dockedRight, widthPx) => {
        itemWindows.dockedRight = dockedRight;
        itemWindows.dockedRightWidth = widthPx;
        itemWindows.placeAll();
      },
      leftColumnsWidth: () => itemWindows.leftColumnsWidth,
    });
    itemWindows.dockedRightWidth = () => coordinator.rightOccupiedWidth();
    itemWindows.dockedRightHeight = () => coordinator.rightMaxHeight();

    const characterWindow = new CharacterWindow({
      connection: conn, stats, inventory, classIndex: 0, name: 'Hero',
      dockRight: () => coordinator.rightOffsetFor('character'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onOpen: () => coordinator.willOpen('character'),
      onToggle: (open) => coordinator.setOpen('character', open, characterWindow.dockedWidth),
    });
    const partyWindow = new PartyWindow({
      connection: conn, party, heroName: 'Hero', mapName: () => 'Lorencia',
      onOpen: () => coordinator.willOpen('party'),
      onToggle: (open) => coordinator.setOpen('party', open, partyWindow.dockedWidth),
    });
    const quests = new QuestWindows({
      connection: conn,
      hero: { name: 'Hero', baseClass: 0, level: () => 400, money: () => 0, bagItems: () => [] },
      message: () => {},
      closeOthers: (opening, fromPlayer = false) => coordinator.willOpen(opening ?? 'npc_dialogue', fromPlayer),
      dockRight: (kind) => coordinator.rightOffsetFor(kind),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onDockedChange: (kind, open, w) => coordinator.setOpen(kind, open, w),
    });
    quests.log = new QuestLog(conn, { words: new Map([[1, 'Spider Hunt!'], [2, 'Next Quest']]), dialogues: new Map(), progress: new Map(), legacy: [] }, quests.hero, quests);

    coordinator.register('character', { slotOrder: 0, isOpen: () => characterWindow.isOpen, dockedWidth: () => characterWindow.dockedWidth, close: () => characterWindow.close(), place: () => characterWindow.place() });
    coordinator.register('party', { slotOrder: 1, isOpen: () => partyWindow.isOpen, dockedWidth: () => partyWindow.dockedWidth, close: () => partyWindow.close(), place: () => partyWindow.place() });
    for (const k of ['my_quest', 'npc_dialogue', 'quest_progress', 'quest_progress_etc', 'npc_quest']) {
      coordinator.register(k, {
        slotOrder: k === 'my_quest' || k === 'quest_progress_etc' ? 10 : 1,
        isOpen: () => quests.isKindOpen(k),
        dockedWidth: () => quests.dockedWidthOf(k),
        close: (fromPlayer = false) => quests.closeKind(k, fromPlayer),
        place: () => quests.place(),
      });
    }

    const waitUntil = async (pred, label) => {
      for (let i = 0; i < 100; i++) {
        if (pred()) return;
        await new Promise((r) => setTimeout(r, 5));
      }
      assert.ok(pred(), `Timed out waiting for ${label}`);
    };

    // 1. my_quest_info open -> quest_progress_etc opens (one-quest-window.spec.ts:46): closeKind('my_quest') must not abort progressEtc!
    quests.toggleMyQuest();
    await waitUntil(() => quests.isMyQuestOpen, 'my_quest opens first');
    await quests.showProgress(1, true, false);
    assert.equal(quests.isMyQuestOpen, false, 'my_quest closed when quest_progress_etc opened');
    assert.equal(quests.isProgressEtcOpen, true, 'quest_progress_etc must stay open after closing my_quest');
    assert.equal(itemWindows.dockedRight, 1);
    assert.equal(itemWindows.dockedRightWidth(), 190);

    // 2. quest_progress_etc open -> T opens my_quest_info (one-quest-window.spec.ts:61): closeKind('quest_progress_etc') must not abort my_quest!
    quests.toggleMyQuest();
    await waitUntil(() => quests.isMyQuestOpen, 'my_quest opens over quest_progress_etc');
    assert.equal(quests.isProgressEtcOpen, false);
    assert.equal(quests.isMyQuestOpen, true);
    assert.equal(itemWindows.dockedRight, 1);

    // 3. npc_dialogue open -> quest_progress opens (quests.spec.ts:94 & Trial quest): closeKind('npc_dialogue') must not abort progress!
    quests.openDialogue(0);
    await waitUntil(() => quests.isDialogueOpen, 'npc_dialogue opens over my_quest');
    assert.equal(quests.isMyQuestOpen, false);
    await quests.showProgress(1, false, false);
    assert.equal(quests.isDialogueOpen, false, 'npc_dialogue closed when quest_progress opened');
    assert.equal(quests.isKindOpen('quest_progress'), true, 'quest_progress must stay open after closing npc_dialogue');
    assert.equal(itemWindows.dockedRight, 1);
    assert.equal(itemWindows.dockedRightWidth(), 190);

    // 4. quest_progress open -> npc_quest opens: closeKind('quest_progress') must not abort npc_quest!
    quests.showLegacyQuest();
    await waitUntil(() => quests.isKindOpen('npc_quest'), 'npc_quest opens over quest_progress');
    assert.equal(quests.isKindOpen('quest_progress'), false);
    assert.equal(quests.isKindOpen('npc_quest'), true);
    quests.closeAll();
    assert.equal(itemWindows.dockedRight, 0);

    // 5. Character + my_quest -> quest_progress_etc keeps Character at slot 0 and docks quest_progress_etc at slot 10 (380px total).
    await characterWindow.open();
    quests.toggleMyQuest();
    await waitUntil(() => quests.isMyQuestOpen, 'my_quest beside character');
    assert.equal(itemWindows.columnsWidth, 380);
    await quests.showProgress(1, true, false);
    assert.equal(characterWindow.isOpen, true, 'Character stays open beside quest_progress_etc');
    assert.equal(quests.isMyQuestOpen, false);
    assert.equal(quests.isProgressEtcOpen, true);
    assert.equal(itemWindows.columnsWidth, 380);
    characterWindow.close();
    quests.closeAll();
    assert.equal(itemWindows.dockedRight, 0);

    // 5b. The player opens another window over the NPC's dialogue: the server's dialog ends too, or no NPC answers any more.
    // A window the server opened leaves it alone: the dialog goes on in there.
    const closed = () => sent.filter((name) => name === 'CloseNpcRequest').length;
    quests.openDialogue(0);
    await waitUntil(() => quests.isDialogueOpen, 'npc_dialogue opens');
    const before = closed();
    await partyWindow.open();
    assert.equal(quests.isDialogueOpen, false);
    assert.equal(closed(), before + 1, 'the server is told');
    partyWindow.close();
    quests.openDialogue(0);
    await waitUntil(() => quests.isDialogueOpen, 'npc_dialogue opens again');
    await quests.showProgress(1, false, false);
    assert.equal(closed(), before + 1, 'the dialog goes on');
    quests.closeAll();

    // 6. Mid-fetch Group A preemption: if Party opens while quest_progress_etc is loading, closeKind cancels it cleanly.
    setTheme('classic');
    let releaseEtc = null;
    try {
      let paused = false;
      env.setAsyncRmlGate((url) => {
        if (paused || !url.endsWith('/quest_progress_etc.rml')) return undefined;
        paused = true;
        return new Promise((resolve) => { releaseEtc = resolve; });
      });
      const pendingEtc = quests.showProgress(1, true, false);
      assert.ok(releaseEtc, 'quest_progress_etc fetch paused');
      await partyWindow.open();
      releaseEtc();
      releaseEtc = null;
      await pendingEtc;
      assert.equal(quests.isProgressEtcOpen, false, 'preempted quest_progress_etc must remain closed');
      assert.equal(partyWindow.isOpen, true);
      assert.equal(itemWindows.dockedRight, 1);
      partyWindow.close();
      assert.equal(itemWindows.dockedRight, 0);
    } finally {
      env.setAsyncRmlGate(null);
      releaseEtc?.();
    }

    // 7. Rapid sequential showProgress while initial fetch is in flight must not kill the newer request on resolution.
    setTheme('classic');
    let releaseSecondEtc = null;
    try {
      let paused = false;
      env.setAsyncRmlGate((url) => {
        if (paused || !url.endsWith('/quest_progress_etc.rml')) return undefined;
        paused = true;
        return new Promise((resolve) => { releaseSecondEtc = resolve; });
      });
      const firstOpen = quests.showProgress(1, true, false);
      const secondOpen = quests.showProgress(2, true, false);
      assert.ok(releaseSecondEtc, 'rapid showProgress paused on single RML load');
      releaseSecondEtc();
      releaseSecondEtc = null;
      await Promise.all([firstOpen, secondOpen]);
      assert.equal(quests.isProgressEtcOpen, true, 'superseded first open must not close newer open');
      assert.equal(quests.state.progressEtc, 2);
      assert.equal(itemWindows.dockedRight, 1);
      quests.closeAll();
      assert.equal(itemWindows.dockedRight, 0);
    } finally {
      env.setAsyncRmlGate(null);
      releaseSecondEtc?.();
    }
  } finally {
    setTheme?.('legacy');
    await new Promise((r) => setTimeout(r, 25));
    env.cleanup();
  }
});

test('main.ts wires all 7 non-castle_window docked groups into RightDockCoordinator', () => {
  const mainSrc = fs.readFileSync(path.join(webRoot, 'src/main.ts'), 'utf8');
  for (const id of [
    'guard', 'gatekeeper', 'gate_switch', 'catapult',
    'gens_ranking', 'duel_watch', 'blood_castle_enter',
    'doppelganger_enter', 'empire_guardian_enter', 'mu_helper',
  ]) {
    assert.match(mainSrc, new RegExp(`register\\(['"]${id}['"]`), `main.ts should register ${id} with dockCoordinator`);
  }
  for (const qid of ['my_quest', 'npc_dialogue', 'quest_progress', 'quest_progress_etc', 'npc_quest']) {
    assert.match(mainSrc, new RegExp(`'${qid}'`), `main.ts should include quest window ${qid} in coordinator registration`);
  }
  assert.match(mainSrc, /coordinator\.register\(kind,/);
  assert.match(mainSrc, /new LuckyItemMachine\(\{[\s\S]*beforeOpen:\s*\(\)\s*=>\s*dockCoordinator\?\.willOpen\('inventory_secondary',\s*false\)/, 'main.ts must wire LuckyItemMachine beforeOpen into RightDockCoordinator');
  assert.doesNotMatch(mainSrc, /register\(['"]castle['"]/, 'main.ts must not register castle_window (AD boundary)');
  assert.doesNotMatch(mainSrc, /if\s*\(\s*itemWindows\.bag\.isOpen\s*\)\s*petInfoWindow\.close\(/, 'inventory must keep pet open per workspace.rml:76-77');
});
