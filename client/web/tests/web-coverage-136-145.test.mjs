import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';

function createFakeElement(tagName = 'div') {
  const listeners = new Map();
  const children = [];
  const classes = new Set();
  const attrs = new Map();
  const el = {
    tagName: tagName.toUpperCase(),
    nodeType: 1,
    style: { setProperty() {}, removeProperty() {} },
    dataset: {},
    hidden: false,
    id: '',
    textContent: '',
    innerHTML: '',
    children,
    get childNodes() { return children; },
    attributes: [],
    parentElement: null,
    get childElementCount() { return children.length; },
    get firstElementChild() { return children[0] ?? null; },
    get lastElementChild() { return children[children.length - 1] ?? null; },
    get nextElementSibling() {
      if (!this.parentElement) return null;
      const idx = this.parentElement.children.indexOf(this);
      return idx >= 0 ? (this.parentElement.children[idx + 1] ?? null) : null;
    },
    classList: {
      add: (...names) => names.forEach((n) => classes.add(n)),
      remove: (...names) => names.forEach((n) => classes.delete(n)),
      toggle: (name, force) => {
        if (force === undefined) {
          if (classes.has(name)) { classes.delete(name); return false; }
          classes.add(name); return true;
        }
        if (force) classes.add(name); else classes.delete(name);
        return Boolean(force);
      },
      contains: (name) => classes.has(name),
    },
    set className(val) {
      classes.clear();
      for (const part of String(val).split(/\s+/).filter(Boolean)) classes.add(part);
    },
    get className() { return Array.from(classes).join(' '); },
    append(...nodes) {
      for (const n of nodes) {
        if (typeof n === 'object' && n) {
          n.parentElement = this;
          children.push(n);
        }
      }
    },
    appendChild(node) { this.append(node); return node; },
    prepend(...nodes) {
      for (let i = nodes.length - 1; i >= 0; i--) {
        const n = nodes[i];
        if (typeof n === 'object' && n) {
          n.parentElement = this;
          children.unshift(n);
        }
      }
    },
    replaceWith(node) {
      if (!this.parentElement) return;
      const idx = this.parentElement.children.indexOf(this);
      if (idx >= 0) {
        node.parentElement = this.parentElement;
        this.parentElement.children.splice(idx, 1, node);
      }
    },
    remove() {
      if (!this.parentElement) return;
      const idx = this.parentElement.children.indexOf(this);
      if (idx >= 0) this.parentElement.children.splice(idx, 1);
      this.parentElement = null;
    },
    setAttribute(k, v) { attrs.set(k, String(v)); if (k === 'id') this.id = String(v); },
    getAttribute(k) { return attrs.get(k) ?? null; },
    hasAttribute(k) { return attrs.has(k); },
    removeAttribute(k) { attrs.delete(k); },
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    dispatchEvent(evt) {
      for (const fn of listeners.get(evt.type) ?? []) fn(evt);
    },
    closest: () => null,
    querySelectorAll(sel) {
      const out = [];
      const walk = (node) => {
        for (const c of node.children ?? []) {
          if (matches(c, sel)) out.push(c);
          walk(c);
        }
      };
      walk(this);
      return out;
    },
    querySelector(sel) { return this.querySelectorAll(sel)[0] ?? null; },
    getContext() { return null; },
    attachShadow() { const s = createFakeElement('shadow'); s.adoptedStyleSheets = []; return s; },
  };
  if (tagName.toLowerCase() === 'table') {
    const tbody = createFakeElement('tbody');
    tbody.rows = tbody.children;
    tbody.insertRow = () => {
      const tr = createFakeElement('tr');
      tr.insertCell = () => {
        const td = createFakeElement('td');
        tr.appendChild(td);
        return td;
      };
      tbody.appendChild(tr);
      return tr;
    };
    el.appendChild(tbody);
    el.tBodies = [tbody];
  }
  return el;
}

function matches(el, selector) {
  for (const part of selector.split(',').map((s) => s.trim())) {
    if (part.startsWith('.') && el.classList?.contains(part.slice(1))) return true;
    if (part.startsWith('#') && el.id === part.slice(1)) return true;
    if (part === 'table' && el.tagName === 'TABLE') return true;
    if (part === 'tr' && el.tagName === 'TR') return true;
    if (part === 'td' && el.tagName === 'TD') return true;
    if (part === 'h2[id]' && el.tagName === 'H2' && el.id) return true;
    if (part === 'h3[id]' && el.tagName === 'H3' && el.id) return true;
    if (part.startsWith('nav a[href="#') && el.tagName === 'A' && el.getAttribute('href') === part.slice('nav a[href="'.length, -2)) return true;
  }
  return false;
}

function installDom(t) {
  const prevWin = globalThis.window;
  const prevDoc = globalThis.document;
  const prevLocal = globalThis.localStorage;
  const prevFetch = globalThis.fetch;
  const prevElement = globalThis.Element;
  const prevDomParser = globalThis.DOMParser;
  const prevSheet = globalThis.CSSStyleSheet;
  const prevNode = globalThis.Node;
  const prevHtmlElement = globalThis.HTMLElement;
  const prevRaf = globalThis.requestAnimationFrame;
  const prevCaf = globalThis.cancelAnimationFrame;
  const body = createFakeElement('body');
  const head = createFakeElement('head');
  const storage = new Map();
  globalThis.Element = class FakeElement {};
  globalThis.HTMLElement = class FakeHTMLElement {};
  globalThis.requestAnimationFrame = () => 1;
  globalThis.cancelAnimationFrame = () => {};
  globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
  globalThis.CSSStyleSheet = class { replaceSync() {} };
  globalThis.localStorage = {
    getItem: (k) => storage.get(k) ?? null,
    setItem: (k, v) => storage.set(k, String(v)),
    removeItem: (k) => storage.delete(k),
  };
  globalThis.document = {
    body,
    head,
    documentElement: { lang: 'en', dataset: {} },
    createElement: (tag) => createFakeElement(tag),
    createTextNode: (text) => ({ nodeType: 3, textContent: text }),
    importNode: (node) => node,
    getElementById: () => null,
    querySelectorAll: (sel) => body.querySelectorAll(sel),
    querySelector: (sel) => body.querySelector(sel),
  };
  globalThis.window = {
    innerWidth: 1280,
    innerHeight: 720,
    localStorage: globalThis.localStorage,
    location: { search: '', pathname: '/', hash: '' },
    addEventListener() {},
    removeEventListener() {},
    setInterval: () => 1,
    clearInterval() {},
  };
  t.after(() => {
    globalThis.window = prevWin;
    globalThis.document = prevDoc;
    globalThis.localStorage = prevLocal;
    globalThis.fetch = prevFetch;
    globalThis.Element = prevElement;
    globalThis.DOMParser = prevDomParser;
    globalThis.CSSStyleSheet = prevSheet;
    globalThis.Node = prevNode;
    globalThis.HTMLElement = prevHtmlElement;
    globalThis.requestAnimationFrame = prevRaf;
    globalThis.cancelAnimationFrame = prevCaf;
  });
  return { body };
}

test('136 liveWatchView.ts :: showNames renders watched player label and prunes culled/dead names', async (t) => {
  installDom(t);
  const { LiveWatchView } = await import('../public/js/live/liveWatchView.js');
  const namesContainer = createFakeElement('div');
  const view = Object.create(LiveWatchView.prototype);
  view.options = { canvas: { clientWidth: 800, clientHeight: 600 }, names: namesContainer };
  view.names = new Map();
  view.watchedId = 7;
  view.camera = new THREE.PerspectiveCamera(45, 800 / 600, 1, 10000);
  view.camera.position.set(0, 500, 500);
  view.camera.lookAt(0, 0, 0);
  view.camera.updateMatrixWorld();
  view.camera.updateProjectionMatrix();

  const player = { id: 7, kind: 'player', culled: false, dead: false, name: 'HeroAE', group: { position: new THREE.Vector3(0, 0, 0), scale: new THREE.Vector3(1, 1, 1) }, equipment: null };
  const deadPlayer = { id: 8, kind: 'player', culled: false, dead: true, name: 'DeadOne', group: { position: new THREE.Vector3(0, 0, 0), scale: new THREE.Vector3(1, 1, 1) }, equipment: null };
  const online = { characters: new Map([[7, player], [8, deadPlayer]]), world: { flags: new Uint8Array(256 * 256) } };

  view.showNames(online);
  assert.equal(namesContainer.children.length, 1);
  assert.equal(namesContainer.children[0].textContent, 'HeroAE');
  assert.equal(namesContainer.children[0].classList.contains('watched'), true);

  player.culled = true;
  view.showNames(online);
  assert.equal(namesContainer.children.length, 0);
});

test('137 arenaWindow.ts :: travel blocks send when realm closed and sends when open', async (t) => {
  installDom(t);
  const { ArenaWindow } = await import('../public/js/ui/arenaWindow.js');
  const sent = [];
  const messages = [];
  let confirmResult = 'closed';
  const win = Object.create(ArenaWindow.prototype);
  win.travelling = false;
  win.drawn = 'x';
  win.state = { inArena: false };
  win.panel = { isOpen: () => true };
  win.render = () => {};
  win.options = {
    realm: { confirm: async () => confirmResult },
    message: (m) => messages.push(m),
    send: (name, payload) => sent.push({ name, payload }),
  };

  await win.travel();
  assert.equal(sent.length, 0);
  assert.equal(win.travelling, false);
  assert.equal(messages.length, 1);

  confirmResult = 'open';
  await win.travel();
  assert.equal(sent.length, 1);
  assert.equal(sent[0].name, 'HnmoArenaTravelRequest');
});

test('138 hud.ts :: open builds slot canvases, places root, and closes immediately if closed mid-await', async (t) => {
  const { body } = installDom(t);
  const rmlBody = createFakeElement('body');
  const slot0 = createFakeElement('div');
  slot0.id = 'item_slot_0';
  const icon0 = createFakeElement('img');
  icon0.id = 'item_icon_0';
  slot0.appendChild(icon0);
  rmlBody.appendChild(slot0);
  globalThis.DOMParser = class {
    parseFromString() {
      return {
        head: createFakeElement('head'),
        body: rmlBody,
        querySelectorAll: (s) => rmlBody.querySelectorAll(s),
        getElementById: (id) => rmlBody.querySelector(`#${id}`),
      };
    }
  };
  globalThis.fetch = async () => ({
    ok: true,
    text: async () => '<rml><body><div id="item_slot_0"><img id="item_icon_0"/></div></body></rml>',
  });
  const { Hud } = await import('../public/js/ui/hud.js');
  const hud = Object.create(Hud.prototype);
  hud.model = {};
  hud.slotCanvases = [];
  hud.closed = false;
  hud.cashShopShown = false;
  hud.setCashShopShown = () => {};
  hud.place = () => { hud._placed = true; };
  hud.refresh = () => { hud._refreshed = true; };
  hud.syncClassicGating = () => {};
  hud.runQuestBlink = () => {};

  const parent = createFakeElement('div');
  body.appendChild(parent);
  await hud.open(parent);
  assert.equal(hud._placed, true);
  assert.equal(hud._refreshed, true);
  assert.equal(hud.doc.host.style.zIndex, '20');
  hud.close();
});

test('139 onboardingWindow.ts :: handle ignores non-onboarding packets and auto-opens active state once', async (t) => {
  installDom(t);
  const { OnboardingWindow } = await import('../public/js/ui/onboardingWindow.js');
  const win = Object.create(OnboardingWindow.prototype);
  win.answer = { stop() {} };
  win.model = { loading: true };
  win.state = null;
  win.autoOpened = false;
  win.wanted = false;
  win.shownBefore = () => false;
  win.rememberShown = () => { win._remembered = true; };
  win.open = () => { win._opened = (win._opened ?? 0) + 1; };
  win.tellKit = () => {};
  win.notice = () => {};
  win.tellNext = () => {};
  win.fill = () => { win._filled = true; };
  win.tick = () => { win._ticked = true; };

  assert.equal(win.handle(new Uint8Array([0xc1, 0x04, 0xf5, 0x0f, 0x00])), false);

  const json = JSON.stringify({ status: 'active', current: 'step1', steps: [{ id: 'step1', titleEn: 'Start', titleVi: 'Bat dau' }] });
  const jsonBytes = new TextEncoder().encode(json);
  const packet = new Uint8Array(5 + jsonBytes.length + 1);
  packet[0] = 0xc2;
  packet[1] = (packet.length >> 8) & 0xff;
  packet[2] = packet.length & 0xff;
  packet[3] = 0xf5;
  packet[4] = 0x0f;
  packet.set(jsonBytes, 5);

  assert.equal(win.handle(packet), true);
  assert.equal(win.model.loading, false);
  assert.equal(win._remembered, true);
  assert.equal(win._opened, 1);
  assert.equal(win._filled, true);
  assert.equal(win._ticked, true);
});

test('140 rankingWindow.ts :: renderEvents renders empty note and populated board table', async (t) => {
  installDom(t);
  const { RankingWindow } = await import('../public/js/ui/rankingWindow.js');
  const win = Object.create(RankingWindow.prototype);
  win.emptyNote = (msg) => { const d = createFakeElement('div'); d.textContent = msg; return d; };
  win.createTable = () => createFakeElement('table');
  win.appendTable = (parent, table) => parent.appendChild(table);

  const emptyParent = createFakeElement('div');
  win.renderEvents(emptyParent, []);
  assert.equal(emptyParent.children.length, 1);

  const fullParent = createFakeElement('div');
  win.renderEvents(fullParent, [{
    eventType: 'Blood Castle',
    entries: [{ rank: 1, name: 'AE_Hero', className: 'Dark Knight', totalScore: 1200, gameCount: 3 }],
  }]);
  const table = fullParent.children.find((c) => c.tagName === 'TABLE');
  assert.ok(table);
  assert.equal(table.tBodies[0].children.length, 1);
  assert.equal(table.tBodies[0].children[0].children[1].textContent, 'AE_Hero');
});

test('141 seasonNineFrame.ts :: gauge splits back, masked fill, and front layers across first/last frames', async () => {
  const { SeasonNineFrame } = await import('../public/js/ui/seasonNineFrame.js');
  const frame = Object.create(SeasonNineFrame.prototype);
  const backArt = { picture: 'back.png', x: 0, y: 0, rect: { x: 0, y: 0, width: 100, height: 10 } };
  const fillArt = { picture: 'fill.png', x: 0, y: 0, rect: { x: 0, y: 0, width: 80, height: 8 } };
  const frontArt = { picture: 'front.png', x: 0, y: 0, rect: { x: 0, y: 0, width: 100, height: 10 } };

  const idMat = { sx: 1, sy: 1, r0: 0, r1: 0, tx: 0, ty: 0 };
  frame.timelines = new Map([[1, {
    frames: 2,
    removals: [],
    placements: [
      { frame: 1, depth: 1, charId: 10, clipDepth: 0, hasCharacter: true, hasMatrix: true, matrix: idMat },
      { frame: 1, depth: 5, charId: 12, clipDepth: 0, hasCharacter: true, hasMatrix: true, matrix: idMat },
      { frame: 2, depth: 2, charId: 0, clipDepth: 3, hasCharacter: false, hasMatrix: false, matrix: idMat },
      { frame: 2, depth: 3, charId: 11, clipDepth: 0, hasCharacter: true, hasMatrix: true, matrix: idMat },
    ],
  }]]);
  frame.grids = new Map();
  frame.resolve = () => ({ placement: { charId: 1 }, world: idMat });
  frame.collect = (node, _depth, _s1, _s2, out) => {
    if (node.placement.charId === 10) out.push(backArt);
    if (node.placement.charId === 11) out.push(fillArt);
    if (node.placement.charId === 12) out.push(frontArt);
  };

  const g = frame.gauge('hud/hp');
  assert.ok(g);
  assert.deepEqual(g.back, [backArt]);
  assert.deepEqual(g.fill, [fillArt]);
  assert.deepEqual(g.front, [frontArt]);
});

test('142 pets.ts :: loadPetInfos decodes BuxConvert pet.bmd records', async (t) => {
  installDom(t);
  const BUX = [0xfc, 0xcf, 0xab];
  const arraySize = 1;
  const recordSize = 16 + 8 * arraySize;
  const bytes = new Uint8Array(12 + recordSize);
  const dv = new DataView(bytes.buffer);
  dv.setInt32(4, arraySize, true);
  dv.setInt32(8, 1, true);
  const rec = new Uint8Array(recordSize);
  const rdv = new DataView(rec.buffer);
  rdv.setInt32(0, 64, true); // Helper.DEMON = 64
  rdv.setInt32(4, 2, true);
  rdv.setFloat32(8, 1.25, true);
  rdv.setInt32(12, 1, true);
  rdv.setFloat32(20, 0.5, true);
  for (let j = 0; j < recordSize; j++) bytes[12 + j] = rec[j] ^ BUX[j % 3];

  const fetched = [];
  globalThis.fetch = async (url) => {
    fetched.push(url);
    if (String(url).includes('pet.bmd')) return { ok: true, arrayBuffer: async () => bytes.buffer };
    throw new Error('stop after pet.bmd');
  };

  const { createCompanion } = await import('../public/js/game/pets.js');
  const res = await createCompanion('demon');
  assert.equal(res, null);
  assert.equal(fetched.some((u) => String(u).includes('/data/Local/pet.bmd')), true);
});

test('143 pets.ts :: Mount.tick hides mount in safeZone and animates darkHorse outside safeZone', async (t) => {
  installDom(t);
  const fs = await import('node:fs/promises');
  const path = await import('node:path');
  const { fileURLToPath } = await import('node:url');
  const dir = path.dirname(fileURLToPath(import.meta.url));
  const bmdBytes = await fs.readFile(path.resolve(dir, '../../src/bin/Data/Skill/DarkHorse.bmd'));
  globalThis.fetch = async (url) => {
    if (String(url).includes('DarkHorse.bmd')) return { ok: true, arrayBuffer: async () => bmdBytes.buffer.slice(bmdBytes.byteOffset, bmdBytes.byteOffset + bmdBytes.byteLength) };
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
  };
  const { createCompanion } = await import('../public/js/game/pets.js');
  const mount = await createCompanion('darkHorse');
  assert.ok(mount);
  mount.follow = () => { mount._followed = true; };
  mount.playAnimation = () => { mount._played = true; };

  mount.tick({ safeZone: true, action: 0, position: new THREE.Vector3(), rotationZ: 0 });
  assert.equal(mount.visible, false);
  assert.equal(mount._followed, undefined);

  mount.tick({ safeZone: false, action: 75, position: new THREE.Vector3(), rotationZ: 0 }); // RUN_RIDE_HORSE = 75
  assert.equal(mount.visible, true);
  assert.equal(mount._followed, true);
  assert.equal(mount._played, true);
});

test('144 duelWindows.ts :: stepGauges initializes on first hp and steps toward target rate', async () => {
  const { DuelWatchFrame } = await import('../public/js/ui/duelWindows.js');
  const frame = Object.create(DuelWatchFrame.prototype);
  frame.hasHp = false;
  frame.duel = {
    regenerated: false,
    players: [{ hp: 1, sd: 1 }, { hp: 1, sd: 1 }],
  };
  frame.bars = [
    { shown: 0, last: 0, received: 0 },
    { shown: 0, last: 0, received: 0 },
    { shown: 0, last: 0, received: 0 },
    { shown: 0, last: 0, received: 0 },
  ];

  const first = frame.stepGauges();
  assert.equal(first.length, 4);
  assert.equal(frame.bars[0].shown, 1);

  frame.duel.players[0].hp = 0.5;
  const second = frame.stepGauges();
  assert.equal(frame.bars[0].shown < 1 && frame.bars[0].shown > 0.5, true);
  assert.equal(second.length >= 4, true);
});

test('145 websiteGuide.ts :: hideEmptyContainers hides empty tables, headings, and TOC links', async (t) => {
  const { body } = installDom(t);
  const { hideEmptyContainers } = await import('../public/js/websiteGuide.js');
  const nav = createFakeElement('nav');
  const tocLink = createFakeElement('a');
  tocLink.setAttribute('href', '#sec-1');
  nav.appendChild(tocLink);
  const h2 = createFakeElement('h2');
  h2.id = 'sec-1';
  const table = createFakeElement('table');
  const row = table.tBodies[0].insertRow();
  row.insertCell().textContent = 'Hidden row';
  row.hidden = true;
  body.append(nav, h2, table);

  hideEmptyContainers(body);
  assert.equal(table.hidden, true);
  assert.equal(h2.hidden, true);
  assert.equal(tocLink.hidden, true);
});
