// Behavioural unit tests for web coverage items 166-180.
// Run: node --test client/web/tests/web-coverage-166-180.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const jsRoot = path.resolve(__dirname, '../public/js');
const modUrl = (rel) => pathToFileURL(path.join(jsRoot, rel)).href;

// Ensure timers from RML / OnboardingWindow do not keep the Node process alive.
const origSetTimeout = globalThis.setTimeout;
const origSetInterval = globalThis.setInterval;
const keepAlive = origSetInterval(() => {}, 60_000);
test.after(() => clearInterval(keepAlive));
globalThis.setTimeout = (fn, ms, ...args) => {
  const t = origSetTimeout(fn, ms, ...args);
  t?.unref?.();
  return t;
};
globalThis.setInterval = (fn, ms, ...args) => {
  const t = origSetInterval(fn, ms, ...args);
  t?.unref?.();
  return t;
};

// Minimal DOM + browser environment for UI/bridge modules.
class FakeElement {
  constructor(tagName = 'div') {
    this.tagName = String(tagName).toUpperCase();
    this.nodeType = 1;
    this.id = '';
    this.className = '';
    this.hidden = false;
    this.disabled = false;
    this.type = '';
    this.title = '';
    this.href = '';
    this.target = '';
    this.children = [];
    this.parentNode = null;
    this.parentElement = null;
    this.dataset = {};
    this._text = '';
    this._innerHTML = '';
    this._attrs = new Map();
    this._listeners = new Map();
    this._classes = new Set();
    if (this.tagName === 'CANVAS') {
      this.width = 0;
      this.height = 0;
      this.getContext = () => ({
        fillStyle: '',
        font: '',
        fillRect() {},
        clearRect() {},
        drawImage() {},
        createImageData: (w, h) => ({ data: new Uint8ClampedArray(Math.max(1, w * h * 4)) }),
        putImageData() {},
        measureText: (t) => ({ width: String(t ?? '').length * 8 }),
      });
    }
    this.style = {
      _props: new Map(),
      setProperty: (k, v) => this.style._props.set(k, String(v)),
      getPropertyValue: (k) => this.style._props.get(k) ?? '',
    };
    this.classList = {
      add: (...names) => names.forEach((n) => { if (n) this._classes.add(n); }),
      remove: (...names) => names.forEach((n) => this._classes.delete(n)),
      contains: (n) => this._classes.has(n),
      toggle: (n, force) => {
        const next = force === undefined ? !this._classes.has(n) : Boolean(force);
        if (next) this._classes.add(n); else this._classes.delete(n);
        return next;
      },
      [Symbol.iterator]: () => this._classes[Symbol.iterator](),
    };
  }
  get textContent() {
    if (this.children.length === 0) return this._text;
    return this._text + this.children.map((c) => c.textContent).join('');
  }
  set textContent(v) {
    this._text = v == null ? '' : String(v);
    this.children = [];
  }
  get innerHTML() { return this._innerHTML; }
  set innerHTML(v) { this._innerHTML = String(v ?? ''); this.children = []; }
  get firstElementChild() { return this.children[0] ?? null; }
  get firstChild() { return this.children[0] ?? null; }
  get childNodes() { return this.children; }
  get attributes() { return []; }
  get offsetWidth() { return 100; }
  get isConnected() {
    let cur = this;
    while (cur) {
      if (cur === globalThis.document?.body || cur === globalThis.document?.documentElement) return true;
      cur = cur.parentNode;
    }
    return false;
  }
  setAttribute(k, v) {
    const s = String(v);
    this._attrs.set(k, s);
    if (k === 'id') this.id = s;
    if (k === 'class') {
      this.className = s;
      this._classes = new Set(s.split(/\s+/).filter(Boolean));
    }
    if (k === 'href') this.href = s;
    if (k === 'target') this.target = s;
  }
  getAttribute(k) {
    if (k === 'id' && this.id) return this.id;
    if (k === 'href' && this.href) return this.href;
    if (k === 'target' && this.target) return this.target;
    return this._attrs.get(k) ?? null;
  }
  hasAttribute(k) { return this._attrs.has(k) || (k === 'href' && Boolean(this.href)); }
  removeAttribute(k) { this._attrs.delete(k); }
  append(...nodes) {
    for (const n of nodes) {
      if (typeof n === 'string') {
        const span = new FakeElement('span');
        span.textContent = n;
        this.appendChild(span);
      } else if (n) {
        this.appendChild(n);
      }
    }
  }
  appendChild(child) {
    if (!child) return child;
    child.parentNode = this;
    child.parentElement = this;
    this.children.push(child);
    return child;
  }
  replaceWith(other) {
    if (!this.parentNode) return;
    const idx = this.parentNode.children.indexOf(this);
    if (idx >= 0) {
      other.parentNode = this.parentNode;
      other.parentElement = this.parentNode;
      this.parentNode.children[idx] = other;
    }
  }
  remove() {
    if (!this.parentNode) return;
    this.parentNode.children = this.parentNode.children.filter((c) => c !== this);
    this.parentNode = null;
    this.parentElement = null;
  }
  addEventListener(type, fn, opts) {
    const capture = typeof opts === 'boolean' ? opts : Boolean(opts?.capture);
    if (!this._listeners.has(type)) this._listeners.set(type, []);
    this._listeners.get(type).push({ fn, capture });
  }
  removeEventListener(type, fn) {
    const list = this._listeners.get(type);
    if (!list) return;
    this._listeners.set(type, list.filter((x) => x.fn !== fn));
  }
  dispatchEvent(ev) {
    if (!ev.target) ev.target = this;
    if (this.isConnected && globalThis.document?.dispatchEvent) {
      return globalThis.document.dispatchEvent(ev);
    }
    const path = [];
    let cur = this;
    while (cur) { path.unshift(cur); cur = cur.parentNode; }
    for (const node of path) {
      for (const entry of (node._listeners.get(ev.type) ?? [])) {
        if (entry.capture) entry.fn(ev);
      }
    }
    for (let i = path.length - 1; i >= 0; i--) {
      for (const entry of (path[i]._listeners.get(ev.type) ?? [])) {
        if (!entry.capture) entry.fn(ev);
      }
    }
    return !ev.defaultPrevented;
  }
  attachShadow() {
    if (!this.shadowRoot) {
      this.shadowRoot = new FakeElement('shadow-root');
      this.shadowRoot.adoptedStyleSheets = [];
      this.shadowRoot.getElementById = (id) => this.shadowRoot.querySelector(`#${id}`);
    }
    return this.shadowRoot;
  }
  click() {
    this.dispatchEvent({
      type: 'click',
      button: 0,
      defaultPrevented: false,
      preventDefault() { this.defaultPrevented = true; },
      stopPropagation() {},
    });
  }
  matchesSelector(sel) {
    if (sel.startsWith('#')) return this.id === sel.slice(1);
    if (sel.startsWith('.')) return this._classes.has(sel.slice(1)) || this.className.split(/\s+/).includes(sel.slice(1));
    if (sel === 'a[href]') return this.tagName === 'A' && Boolean(this.getAttribute('href'));
    return this.tagName === sel.toUpperCase();
  }
  querySelector(sel) {
    for (const part of sel.split(',').map((s) => s.trim())) {
      for (const c of this.children) {
        if (c.matchesSelector(part)) return c;
        const found = c.querySelector(part);
        if (found) return found;
      }
    }
    return null;
  }
  querySelectorAll(sel) {
    const out = [];
    const walk = (node) => {
      for (const c of node.children) {
        if (sel.split(',').some((p) => c.matchesSelector(p.trim()))) out.push(c);
        walk(c);
      }
    };
    walk(this);
    return out;
  }
  closest(sel) {
    let cur = this;
    while (cur) {
      if (cur.matchesSelector?.(sel)) return cur;
      cur = cur.parentNode;
    }
    return null;
  }
  getBoundingClientRect() {
    return { left: 0, top: 0, width: 100, height: 40, right: 100, bottom: 40 };
  }
}

class FakeAnchor extends FakeElement {
  constructor() { super('a'); }
}

function installBrowserShims() {
  const storage = new Map();
  const makeStorage = () => ({
    getItem: (k) => (storage.has(k) ? storage.get(k) : null),
    setItem: (k, v) => storage.set(k, String(v)),
    removeItem: (k) => storage.delete(k),
    clear: () => storage.clear(),
  });
  const docEl = new FakeElement('html');
  const headEl = new FakeElement('head');
  const bodyEl = new FakeElement('body');
  docEl.appendChild(headEl);
  docEl.appendChild(bodyEl);
  const winListeners = new Map();
  const docListeners = new Map();

  globalThis.Element = FakeElement;
  globalThis.HTMLElement = FakeElement;
  globalThis.HTMLAnchorElement = FakeAnchor;
  globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
  globalThis.MutationObserver = class {
    observe() {}
    disconnect() {}
  };
  globalThis.DOMParser = class {
    parseFromString() {
      const doc = new FakeElement('document');
      const body = new FakeElement('body');
      doc.body = body;
      doc.appendChild(body);
      return doc;
    }
  };
  globalThis.requestAnimationFrame = (cb) => {
    const t = origSetTimeout(() => cb(Date.now()), 0);
    t?.unref?.();
    return 1;
  };
  globalThis.cancelAnimationFrame = () => {};
  globalThis.localStorage = makeStorage();
  globalThis.sessionStorage = makeStorage();
  globalThis.document = {
    documentElement: docEl,
    head: headEl,
    body: bodyEl,
    visibilityState: 'visible',
    activeElement: null,
    fonts: { addEventListener() {}, removeEventListener() {} },
    createElement: (tag) => (String(tag).toLowerCase() === 'a' ? new FakeAnchor() : new FakeElement(tag)),
    createTextNode: (t) => { const s = new FakeElement('span'); s.textContent = t; return s; },
    getElementById: (id) => docEl.querySelector(`#${id}`),
    querySelector: (sel) => docEl.querySelector(sel),
    querySelectorAll: (sel) => docEl.querySelectorAll(sel),
    addEventListener: (type, fn, opts) => {
      const capture = typeof opts === 'boolean' ? opts : Boolean(opts?.capture);
      if (!docListeners.has(type)) docListeners.set(type, []);
      docListeners.get(type).push({ fn, capture });
    },
    removeEventListener: (type, fn) => {
      const list = docListeners.get(type);
      if (list) docListeners.set(type, list.filter((x) => x.fn !== fn));
    },
    dispatchEvent: (ev) => {
      const path = [];
      let cur = ev.target;
      while (cur && cur !== docEl) { path.unshift(cur); cur = cur.parentNode; }
      for (const entry of (docListeners.get(ev.type) ?? [])) {
        if (entry.capture) entry.fn(ev);
      }
      for (const node of path) {
        for (const entry of (node._listeners?.get(ev.type) ?? [])) {
          if (entry.capture) entry.fn(ev);
        }
      }
      for (let i = path.length - 1; i >= 0; i--) {
        for (const entry of (path[i]._listeners?.get(ev.type) ?? [])) {
          if (!entry.capture) entry.fn(ev);
        }
      }
      for (const entry of (docListeners.get(ev.type) ?? [])) {
        if (!entry.capture) entry.fn(ev);
      }
      return !ev.defaultPrevented;
    },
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
    addEventListener: (type, fn) => {
      if (!winListeners.has(type)) winListeners.set(type, []);
      winListeners.get(type).push(fn);
    },
    removeEventListener: (type, fn) => {
      const list = winListeners.get(type);
      if (list) winListeners.set(type, list.filter((x) => x !== fn));
    },
    setInterval: globalThis.setInterval,
    clearInterval: globalThis.clearInterval,
    setTimeout: globalThis.setTimeout,
    clearTimeout: globalThis.clearTimeout,
    dispatchEvent: (ev) => {
      for (const fn of (winListeners.get(ev.type) ?? [])) fn(ev);
    },
    open: () => null,
    matchMedia: () => ({ matches: false, addEventListener() {}, removeEventListener() {} }),
  };
  if (!globalThis.navigator) {
    Object.defineProperty(globalThis, 'navigator', {
      value: { userAgent: 'node-test', onLine: true, language: 'en-US' },
      configurable: true,
    });
  }
}

installBrowserShims();

// ---------- 166: ui/miniMap.ts markerQuad ----------
test('166: markerQuad computes portal vs NPC hitBox and rotated quad corners', async () => {
  const { markerQuad } = await import(modUrl('ui/miniMap.js'));
  const screen = { width: 640, height: 480, scaleX: 1, scaleY: 1, offsetX: 0, offsetY: 0 };
  const portal = markerQuad(screen, 100, 100, 120, 140, 30, 0, 800, 45, true);
  const npc = markerQuad(screen, 100, 100, 120, 140, 15, 0, 800, 45, false);

  assert.equal(portal.hitBox[2], 30);
  assert.equal(portal.hitBox[3], 30);
  assert.equal(npc.hitBox[2], 7.5);
  assert.equal(npc.hitBox[3], 7.5);
  assert.notEqual(portal.quad.topLeft.x, portal.quad.topRight.x);
  assert.notEqual(portal.quad.topLeft.y, portal.quad.bottomLeft.y);
});

// ---------- 167: ui/questWindows.ts NpcQuestWindow.conditionRows ----------
test('167: QuestWindows NpcQuestWindow builds conditionRows for active legacy quest', async () => {
  const origFetch = globalThis.fetch;
  const origCreate = globalThis.document.createElement;
  globalThis.fetch = async (url) => {
    const s = String(url);
    if (s.includes('.bmd')) {
      const buf = new Uint8Array(64);
      return { ok: true, status: 200, arrayBuffer: async () => buf.buffer, text: async () => '' };
    }
    if (s.includes('.rml')) {
      return {
        ok: true,
        status: 200,
        text: async () => '<rml><body><div id="content_root"><div class="nq-answers"></div><div class="nq-message-line"></div><div id="conditions_anchor"></div></div></body></rml>',
      };
    }
    if (s.includes('.rcss')) return { ok: true, status: 200, text: async () => '' };
    if (s.includes('item-tooltips.json')) {
      return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0), text: async () => '' };
    }
    if (s.includes('.json')) {
      const payload = s.includes('QuestWords')
        ? {}
        : { models: [], items: [], partModels: [], entries: [], rules: [], texts: {}, layouts: [], definitions: [], tables: [], default: {}, profiles: [], sets: [], options: [] };
      const txt = JSON.stringify(payload);
      const bytes = new TextEncoder().encode(txt).buffer;
      return { ok: true, status: 200, json: async () => payload, text: async () => txt, arrayBuffer: async () => bytes };
    }
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0), text: async () => '' };
  };
  try {
    const { QuestWindows } = await import(modUrl('ui/questWindows.js'));
    let onPacketCb = null;
    const connection = {
      onPacket: (cb) => { onPacketCb = cb; return () => {}; },
      send: () => {},
    };
    const qw = new QuestWindows({
      connection,
      hero: {
        baseClass: 0,
        level: () => 200,
        classIndex: () => 0,
        money: () => 1_000_000,
        itemCount: () => 0,
        name: () => 'Hero',
      },
    });
    // Wait for QuestWindows constructor promise to settle
    await new Promise((r) => origSetTimeout(r, 30));
    assert.ok(qw.log, 'QuestLog should initialize');
    const itemTypeFlag = qw.log.constructor.LEGACY_ACT_ITEM ?? 1;
    const classIdx = qw.log.legacyClassIndex ?? 0;
    qw.log.currentLegacyQuest = () => ({
      name: 'Scroll of Emperor',
      conditionCount: 1,
      acts: [
        {
          requestClass: { [classIdx]: true },
          questType: itemTypeFlag,
          itemType: 14,
          itemSubType: 0,
          itemNum: 2,
          itemLevel: 0,
        },
      ],
    });
    qw.log.findQuestItems = () => true;
    const result = qw.npcQuest.conditionRows();
    assert.equal(result.rows.length, 1);
    assert.equal(result.complete, false);
  } finally {
    globalThis.fetch = origFetch;
    globalThis.document.createElement = origCreate;
  }
});

// ---------- 168 & 169: world.ts buildObjectType & createWorld ----------
test('168-169: createWorld builds terrain/objects and invokes buildObjectType with progress', async () => {
  const origFetch = globalThis.fetch;
  globalThis.fetch = async () => ({
    ok: false,
    status: 404,
    arrayBuffer: async () => new ArrayBuffer(0),
    text: async () => '',
  });
  try {
    const { createWorld } = await import(modUrl('world.js'));
    const progresses = [];
    const size = 256 * 256;
    const heights = new Float32Array(size);
    const mapping = {
      version: 0,
      mapNumber: 0,
      layer1: new Uint8Array(size),
      layer2: new Uint8Array(size),
      alpha: new Float32Array(size),
    };
    const light = new Float32Array(size * 3).fill(1);
    const world = await createWorld(
      {
        worldNumber: 0,
        mapNumber: 0,
        dir: 'World1',
        heights,
        mapping,
        light,
        objects: [
          { type: 0, position: [1000, 1000, 0], angle: [0, 0, 0], scale: 1 },
        ],
      },
      { near: 100, far: 1000, color: 0x000000 },
      (p) => progresses.push(p),
    );
    assert.ok(world.group, 'createWorld returns World with Three.js group');
    assert.ok(world.terrain, 'createWorld returns terrain');
    assert.ok(progresses.includes(1), 'createWorld reports final progress 1');
  } finally {
    globalThis.fetch = origFetch;
  }
});

// ---------- 170: game/castleSiege.ts CastleSiege.b9 ----------
test('170: CastleSiege.b9 handles life stone build time, guild mark, and hunt zone guard', async () => {
  const { CastleSiege } = await import(modUrl('game/castleSiege.js'));
  const { PACKETS } = await import(modUrl('net/packets.generated.js'));
  let packetCb = null;
  const messages = [];
  const connection = {
    onPacket: (cb) => { packetCb = cb; return () => {}; },
    send: () => {},
  };
  const siege = new CastleSiege(connection, {
    mapNumber: () => 30,
    open: () => {},
    close: () => {},
    message: (k, text) => messages.push({ k, text }),
    progress: () => {},
    notice: () => {},
    object: () => null,
    gateCells: () => {},
    battleTerrain: () => {},
    catapultFired: () => {},
    ownerMark: () => {},
    ok: (lines) => messages.push({ k: 'ok', text: lines.join('\n') }),
  });

  // b9 sub 0x01: CastleSiegeLifeStoneBuildTime
  const def = PACKETS.ServerToClient.packets.CastleSiegeLifeStoneBuildTime;
  const p1 = new Uint8Array(def.length);
  p1[0] = 0xc1; p1[1] = def.length; p1[2] = 0xb9; p1[3] = 0x01;
  const dv = new DataView(p1.buffer);
  for (const f of def.fields) {
    if (f.name === 'NpcIndex') {
      if (f.type === 'ShortBigEndian') dv.setUint16(f.index, 42, false);
      else dv.setUint16(f.index, 42, true);
    } else if (f.name === 'BuildTime') {
      p1[f.index] = 3;
    }
  }
  packetCb(p1);
  assert.equal(siege.buildTimes.get(42), 3);

  // b9 sub 0x02: CastleSiegeOwnerGuildMark (Result=1, 32 mark bytes)
  const p2 = new Uint8Array(4 + 32);
  p2[0] = 0xc1; p2[1] = p2.length; p2[2] = 0xb9; p2[3] = 0x02;
  p2[4] = 0x12; // nibbles 1, 2
  packetCb(p2);
  assert.ok(Array.isArray(siege.ownerMarkCells) && siege.ownerMarkCells.length === 64);
  assert.equal(siege.ownerMarkCells[0], 1);
  assert.equal(siege.ownerMarkCells[1], 2);

  // b9 sub 0x05: failure OK dialog (bytes[4] === 0)
  const p5 = new Uint8Array([0xc1, 0x05, 0xb9, 0x05, 0x00]);
  packetCb(p5);
  assert.ok(messages.some((m) => m.k === 'ok'));
});

// ---------- 171: net/session.ts withProbeAbort ----------
test('171: withProbeAbort resolves, aborts via signal, and enforces timeoutMs', async () => {
  const { withProbeAbort } = await import(modUrl('net/session.js'));

  // 1) Normal resolution (finally always closes probe connection)
  let closed = 0;
  const conn = { close: () => { closed++; } };
  const ac1 = new AbortController();
  const val = await withProbeAbort(conn, ac1.signal, async () => 42, 0);
  assert.equal(val, 42);
  assert.equal(closed, 1);

  // 2) Already aborted signal rejects with AbortError
  const ac2 = new AbortController();
  ac2.abort();
  await assert.rejects(() => withProbeAbort(conn, ac2.signal, async () => 1, 0), { name: 'AbortError' });

  // 3) Timeout closes connection and rejects with ConnectionError
  let closedTimeout = 0;
  const conn2 = { close: () => { closedTimeout++; } };
  const ac3 = new AbortController();
  await assert.rejects(
    () => withProbeAbort(conn2, ac3.signal, () => new Promise(() => {}), 20),
    { name: 'ConnectionError' },
  );
  assert.equal(closedTimeout, 1);
});

// ---------- 172: ui/arenaWindow.ts ArenaWindow.renderRoyale ----------
test('172: ArenaWindow.renderRoyale renders battle royale signup button and sends Action 7/8', async () => {
  const { ArenaWindow } = await import(modUrl('ui/arenaWindow.js'));
  const sent = [];
  const realm = {
    view: () => ({ status: 'open', message: null }),
    subscribe: () => () => {},
    watch: () => () => {},
    retry: () => {},
    confirm: async () => 'open',
  };
  const win = new ArenaWindow({
    realm,
    send: (name, data) => sent.push({ name, data }),
  });
  const body = globalThis.document.createElement('div');
  win.renderRoyale(body, {
    times: '20:00',
    nextSydney: '20:00',
    secondsToStart: 125,
    signupOpen: true,
    signedUp: false,
    signups: 3,
    minPlayers: 4,
    running: false,
    secondsLeft: 0,
    zoneX: 100,
    zoneY: 100,
    zoneRadius: 20,
  });
  const joinBtn = body.querySelector('#arena-royale-join');
  assert.ok(joinBtn, 'join button should render');
  joinBtn.click();
  assert.deepEqual(sent[0], { name: 'HnmoArenaTravelRequest', data: { Action: 7, Index: 0 } });

  const body2 = globalThis.document.createElement('div');
  win.renderRoyale(body2, {
    times: '20:00',
    nextSydney: '20:00',
    secondsToStart: 60,
    signupOpen: true,
    signedUp: true,
    signups: 4,
    minPlayers: 4,
    running: false,
    secondsLeft: 0,
    zoneX: 100,
    zoneY: 100,
    zoneRadius: 20,
  });
  const leaveBtn = body2.querySelector('#arena-royale-leave');
  assert.ok(leaveBtn, 'leave button should render when signedUp');
  leaveBtn.click();
  assert.deepEqual(sent[1], { name: 'HnmoArenaTravelRequest', data: { Action: 8, Index: 0 } });
});

// ---------- 173: ui/onboardingWindow.ts OnboardingWindow.tick ----------
test('173: OnboardingWindow.tick updates arrow visibility, rotation, and label text', async () => {
  const { OnboardingWindow } = await import(modUrl('ui/onboardingWindow.js'));
  let steps = 5;
  const win = new OnboardingWindow({
    send: () => {},
    mapNumber: () => 0,
    direction: () => ({ angle: Math.PI, steps }),
    characterName: () => 'Tester',
  });
  win.wanted = true;
  win.state = {
    status: 'active',
    done: 0,
    total: 5,
    current: {
      id: 'TalkNpc',
      titleEn: 'Talk to Guard',
      titleVi: 'Noi chuyen',
      hintEn: '',
      hintVi: '',
      where: { map: 0, mapEn: 'Lorencia', mapVi: 'Lorencia', x: 130, y: 120, targetEn: 'Guard', targetVi: 'Linh canh' },
      optional: false,
      done: false,
      skipped: false,
      progress: 0,
      target: 1,
      reward: { zen: 0, coins: 0, coinType: 0, items: [] },
    },
    steps: [],
    final: { zen: 0, coins: 0, coinType: 0, items: [] },
    owed: [],
  };
  win.tick();
  assert.equal(win.arrowLine.hidden, false);
  const pointer = win.arrowLine.querySelector('.hnmo-guide-pointer');
  const label = win.arrowLine.querySelector('.hnmo-guide-label');
  assert.equal(pointer.style.transform, 'rotate(90deg)');
  assert.equal(label.textContent, 'Target · 5 steps');

  steps = 0;
  win.tick();
  assert.equal(label.textContent, 'Target is here');

  win.wanted = false;
  win.tick();
  assert.equal(win.arrowLine.hidden, true);
  if (win.timer !== null) clearInterval(win.timer);
});

// ---------- 174: game/combatEffects.ts DeathEffects.burst ----------
test('174: DeathEffects.burst emits pieces for monster death burst', async () => {
  const { DeathEffects } = await import(modUrl('game/combatEffects.js'));
  const THREE = await import(pathToFileURL(path.resolve(__dirname, '../node_modules/three/build/three.module.js')).href);
  const root = new THREE.Group();
  const effects = new DeathEffects(root, { map: () => 0 });
  const charGroup = new THREE.Group();
  const character = {
    id: 1,
    kind: 'monster',
    transformed: false,
    group: charGroup,
    model: { matrices: Array.from({ length: 45 }, () => new THREE.Matrix4()) },
  };
  effects.died(character, 0);
  const record = effects.dying.get(character);
  assert.ok(record, 'record added on died()');
  record.look = {
    slot: 'MONSTER_MODEL_ICE_GIANT',
    playerModel: false,
    headBone: 0,
    bloodDone: false,
    deathEffectArmed: false,
    parts: [],
  };
  effects.burst(record, 'MONSTER_MODEL_ICE_GIANT');
  assert.ok(effects.pieces.size > 0, 'burst should create falling/glowing pieces');
});

// ---------- 175: game/combatLook.ts monsterActionPlayback ----------
test('175: monsterActionPlayback returns hold, once, and loop appropriately', async () => {
  const { monsterActionPlayback, MonsterActions } = await import(modUrl('game/combatLook.js'));
  assert.equal(monsterActionPlayback(MonsterActions.DIE, ['die']), 'hold');
  assert.equal(monsterActionPlayback(MonsterActions.SHOCK, ['shock']), 'hold');
  assert.equal(monsterActionPlayback(MonsterActions.ATTACK1), 'once');
  assert.equal(monsterActionPlayback(MonsterActions.STOP2), 'once');
  assert.equal(monsterActionPlayback(MonsterActions.WALK), 'loop');
  assert.equal(monsterActionPlayback(MonsterActions.STOP1), 'loop');
});

// ---------- 176: game/objectFires.ts tickObjectFires ----------
test('176: tickObjectFires emits particles and terrainLight only for fires within range', async () => {
  const { tickObjectFires } = await import(modUrl('game/objectFires.js'));
  const THREE = await import(pathToFileURL(path.resolve(__dirname, '../node_modules/three/build/three.module.js')).href);
  const particles = [];
  const lights = [];
  const fakeEffects = {
    createParticle: (kind, pos) => particles.push({ kind, x: pos.x, y: pos.y }),
    addTerrainLight: (x, y) => lights.push({ x, y }),
  };
  const fires = [
    { kind: 0, position: new THREE.Vector3(100, 100, 0), angle: new THREE.Vector3(0, 0, 0), light: new THREE.Vector3(1, 1, 1), scale: 1 },
    { kind: 3, position: new THREE.Vector3(120, 120, 0), angle: new THREE.Vector3(0, 0, 0), light: new THREE.Vector3(0.5, 0.5, 0.5), scale: 1 },
    { kind: 0, position: new THREE.Vector3(5000, 5000, 0), angle: new THREE.Vector3(0, 0, 0), light: new THREE.Vector3(1, 1, 1), scale: 1 },
  ];
  const origRandom = Math.random;
  Math.random = () => 0.1;
  try {
    tickObjectFires(fakeEffects, fires, 100, 100);
  } finally {
    Math.random = origRandom;
  }
  assert.equal(lights.length, 1, 'only kind 0 within FIRE_RANGE lights terrain');
  assert.ok(particles.some((p) => p.kind === 'trueFire'));
  assert.ok(particles.some((p) => p.kind === 'fire'));
  assert.equal(particles.some((p) => p.x === 5000), false, 'far fire is skipped');
});

// ---------- 177: game/pets.ts Mount.darkHorseAction ----------
test('177: Mount.darkHorseAction maps owner actions to Dark Horse animations', async () => {
  const origFetch = globalThis.fetch;
  // Minimal valid BMD v10 with 0 meshes, 0 bones, 7 actions (each 1 key, lockPositions=0)
  const bmd = new Uint8Array(4 + 32 + 6 + 7 * 3);
  bmd[0] = 0x42; bmd[1] = 0x4d; bmd[2] = 0x44; bmd[3] = 0x0a; // "BMD\x0a"
  const dv = new DataView(bmd.buffer);
  dv.setUint16(36, 0, true); // meshes
  dv.setUint16(38, 0, true); // bones
  dv.setUint16(40, 7, true); // actions
  for (let i = 0; i < 7; i++) dv.setUint16(42 + i * 3, 1, true); // 1 key per action

  globalThis.fetch = async () => ({
    ok: true,
    status: 200,
    arrayBuffer: async () => bmd.buffer,
    text: async () => '',
  });
  try {
    const { createCompanion } = await import(modUrl('game/pets.js'));
    const { PlayerActions } = await import(modUrl('game/combatLook.js'));
    const mount = await createCompanion('darkHorse');
    assert.ok(mount, 'darkHorse companion created');
    mount.darkHorseAction(PlayerActions.ATTACK_DARKHORSE);
    assert.equal(mount.action, 3);
    mount.darkHorseAction(PlayerActions.RUN_RIDE_HORSE);
    assert.equal(mount.action, 1);
    mount.darkHorseAction(PlayerActions.IDLE1_DARKHORSE);
    assert.equal(mount.action, 5);
    mount.darkHorseAction(PlayerActions.IDLE2_DARKHORSE);
    assert.equal(mount.action, 6);
    mount.darkHorseAction(PlayerActions.STOP_MALE);
    assert.equal(mount.action, 0);
  } finally {
    globalThis.fetch = origFetch;
  }
});

// ---------- 178: game/warps.ts loadWarps ----------
test('178: loadWarps decodes BUX-encrypted MoveReq_eng.bmd records and caches result', async () => {
  const origFetch = globalThis.fetch;
  const BUX = [0xfc, 0xcf, 0xab];
  const RECORD = 84;
  const raw = new Uint8Array(4 + RECORD);
  new DataView(raw.buffer).setInt32(0, 1, true); // count = 1
  const rec = new Uint8Array(RECORD);
  const rv = new DataView(rec.buffer);
  rv.setInt32(0, 7, true);
  rec.set(new TextEncoder().encode('Lorencia\0'), 4);
  rec.set(new TextEncoder().encode('Town\0'), 36);
  rv.setInt32(68, 10, true);
  rv.setInt32(72, 400, true);
  rv.setInt32(76, 2000, true);
  rv.setInt32(80, 17, true);
  for (let j = 0; j < RECORD; j++) raw[4 + j] = rec[j] ^ BUX[j % 3];

  let fetchCalls = 0;
  globalThis.fetch = async () => {
    fetchCalls++;
    return { ok: true, status: 200, arrayBuffer: async () => raw.buffer };
  };
  try {
    const { loadWarps } = await import(modUrl('game/warps.js'));
    const first = await loadWarps();
    const second = await loadWarps();
    assert.equal(fetchCalls, 1, 'second call returns cached warps');
    assert.equal(first.length, 1);
    assert.equal(second.length, 1);
    assert.deepEqual(first[0], {
      index: 7,
      mapName: 'Lorencia',
      subName: 'Town',
      level: 10,
      maxLevel: 400,
      zen: 2000,
      gate: 17,
    });
  } finally {
    globalThis.fetch = origFetch;
  }
});

// ---------- 179: mobileBridge.ts onClickCapture ----------
test('179: MobileBridge onClickCapture routes hnmo:// and external _blank links while ignoring #', async () => {
  const { MobileBridge } = await import(modUrl('mobileBridge.js'));
  const openedExternal = [];
  const deepLinks = [];
  globalThis.window.Capacitor = {
    isNativePlatform: () => true,
    getPlatform: () => 'android',
    Plugins: {
      Browser: { open: async (opts) => openedExternal.push(opts.url) },
      App: { addListener: async () => ({ remove() {} }) },
      Keyboard: { addListener: async () => ({ remove() {} }) },
      Network: { getStatus: async () => ({ connected: true }), addListener: async () => ({ remove() {} }) },
      StatusBar: { hide: async () => {}, setOverlaysWebView: async () => {} },
      ScreenOrientation: { lock: async () => {} },
    },
  };
  const bridge = new MobileBridge({
    onDeepLink: (link) => deepLinks.push(link),
  });
  bridge.install();

  // 1) External _blank link
  const extLink = globalThis.document.createElement('a');
  extLink.setAttribute('href', 'https://discord.gg/hnmo');
  extLink.setAttribute('target', '_blank');
  globalThis.document.body.appendChild(extLink);
  extLink.click();
  await new Promise((r) => origSetTimeout(r, 10));
  assert.deepEqual(openedExternal, ['https://discord.gg/hnmo']);

  // 2) hnmo:// deep link
  const hnmoLink = globalThis.document.createElement('a');
  hnmoLink.setAttribute('href', 'hnmo://join?server=season9');
  globalThis.document.body.appendChild(hnmoLink);
  hnmoLink.click();
  await new Promise((r) => origSetTimeout(r, 10));
  assert.equal(deepLinks.length, 1);

  // 3) Hash link is ignored
  const hashLink = globalThis.document.createElement('a');
  hashLink.setAttribute('href', '#section');
  globalThis.document.body.appendChild(hashLink);
  hashLink.click();
  await new Promise((r) => origSetTimeout(r, 10));
  assert.equal(openedExternal.length, 1);

  bridge.uninstall();
  delete globalThis.window.Capacitor;
});

// ---------- 180: ui/hud.ts Hud.place ----------
test('180: Hud.place scales root to 640x480 reference and updates doc scale', async () => {
  const origFetch = globalThis.fetch;
  globalThis.fetch = async (url) => {
    const s = String(url);
    if (s.includes('.rml')) return { ok: true, status: 200, text: async () => '<rml><body><div id="hud_layout"></div></body></rml>' };
    if (s.includes('.rcss')) return { ok: true, status: 200, text: async () => '' };
    if (s.includes('.json')) return { ok: true, status: 200, json: async () => ({}), text: async () => '{}' };
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0), text: async () => '' };
  };
  try {
    const { Hud } = await import(modUrl('ui/hud.js'));
    globalThis.window.innerWidth = 1280;
    globalThis.window.innerHeight = 960;
    const stats = {
      hp: 100, maxHp: 100, mana: 50, maxMana: 50, shield: 10, maxShield: 10,
      ag: 20, maxAg: 20, level: 10, experience: 0, nextExperience: 100, poisoned: false,
      onChange: () => () => {},
    };
    const hud = new Hud(stats, { inventory: () => {} });
    await hud.open(globalThis.document.body);
    assert.ok(hud.doc, 'Hud document opened');
    assert.equal(hud.doc.root.style.width, '640px');
    assert.equal(hud.doc.root.style.height, '480px');
    assert.equal(hud.doc.root.style.transform, 'scale(2)');
    hud.close();
  } finally {
    globalThis.fetch = origFetch;
  }
});
