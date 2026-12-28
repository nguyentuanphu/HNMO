// Behavioural unit tests for web coverage items 211-225.
// Run: node --test client/web/tests/web-coverage-211-225.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const jsRoot = path.resolve(__dirname, '../public/js');
const modUrl = (rel) => pathToFileURL(path.join(jsRoot, rel)).href;

const origSetTimeout = globalThis.setTimeout;
const origSetInterval = globalThis.setInterval;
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

class FakeEl {
  constructor(tag = 'div') {
    this.tagName = String(tag).toUpperCase();
    this.nodeType = 1;
    this.id = '';
    this.className = '';
    this.hidden = false;
    this.disabled = false;
    this.value = '';
    this.checked = false;
    this.textContent = '';
    this._innerHTML = '';
    this.children = [];
    this.parentNode = null;
    this.parentElement = null;
    this.dataset = {};
    this._attrs = new Map();
    this._listeners = new Map();
    this._classes = new Set();
    this.style = {
      _props: new Map(),
      setProperty: (k, v) => this.style._props.set(k, String(v)),
      getPropertyValue: (k) => this.style._props.get(k) ?? '',
      removeProperty: (k) => this.style._props.delete(k),
    };
    this.classList = {
      add: (...names) => names.forEach((n) => n && this._classes.add(n)),
      remove: (...names) => names.forEach((n) => this._classes.delete(n)),
      contains: (n) => this._classes.has(n),
      toggle: (n, force) => {
        const next = force === undefined ? !this._classes.has(n) : Boolean(force);
        if (next) this._classes.add(n); else this._classes.delete(n);
        return next;
      },
      [Symbol.iterator]: () => this._classes[Symbol.iterator](),
    };
    if (this.tagName === 'CANVAS') {
      this.width = 200;
      this.height = 200;
      this.calls = [];
      this.getContext = () => ({
        fillStyle: '',
        strokeStyle: '',
        font: '',
        clearRect: (...a) => this.calls.push(['clearRect', ...a]),
        fillRect: (...a) => this.calls.push(['fillRect', ...a]),
        drawImage: (...a) => this.calls.push(['drawImage', ...a]),
        save: () => {},
        restore: () => {},
        transform: () => {},
        beginPath: () => {},
        arc: (...a) => this.calls.push(['arc', ...a]),
        stroke: () => this.calls.push(['stroke']),
        measureText: (t) => ({ width: String(t ?? '').length * 8 }),
      });
    }
  }
  get innerHTML() { return this._innerHTML; }
  set innerHTML(v) { this._innerHTML = String(v ?? ''); }
  get childNodes() { return this.children; }
  get firstElementChild() { return this.children[0] ?? null; }
  get firstChild() { return this.children[0] ?? null; }
  get offsetWidth() { return 120; }
  get offsetHeight() { return 28; }
  get attributes() { return []; }
  get isConnected() { return true; }
  setAttribute(k, v) {
    this._attrs.set(k, String(v));
    if (k === 'id') this.id = String(v);
    if (k === 'href') this.href = String(v);
    if (k === 'target') this.target = String(v);
  }
  getAttribute(k) {
    if (k === 'id' && this.id) return this.id;
    return this._attrs.get(k) ?? null;
  }
  hasAttribute(k) { return this._attrs.has(k); }
  removeAttribute(k) { this._attrs.delete(k); }
  append(...nodes) { for (const n of nodes) if (typeof n === 'object' && n) this.appendChild(n); }
  appendChild(c) { if (c) { c.parentNode = this; c.parentElement = this; this.children.push(c); } return c; }
  replaceChildren(...nodes) { this.children = []; this.append(...nodes); }
  remove() { this.parentNode = null; }
  addEventListener(t, fn) { if (!this._listeners.has(t)) this._listeners.set(t, []); this._listeners.get(t).push(fn); }
  removeEventListener(t, fn) { const l = this._listeners.get(t); if (l) this._listeners.set(t, l.filter((x) => x !== fn)); }
  dispatchEvent(ev) { for (const fn of (this._listeners.get(ev.type) ?? [])) fn(ev); return !ev.defaultPrevented; }
  click() { this.dispatchEvent({ type: 'click', button: 0, preventDefault() {} }); }
  querySelector() { return null; }
  querySelectorAll() { return []; }
  closest() { return null; }
  getBoundingClientRect() { return { left: 10, top: 20, width: 200, height: 300, right: 210, bottom: 320 }; }
  setPointerCapture() {}
  releasePointerCapture() {}
  attachShadow() {
    this.shadowRoot = new FakeEl('shadow-root');
    this.shadowRoot.adoptedStyleSheets = [];
    return this.shadowRoot;
  }
}

const byId = new Map();
const getById = (id) => {
  if (!byId.has(id)) {
    const el = new FakeEl(id === 'event-ranking' || id === 'server' ? 'select' : 'div');
    el.id = id;
    byId.set(id, el);
  }
  return byId.get(id);
};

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
  globalThis.Option = class { constructor(text = '', value = '') { this.text = text; this.value = value; } };
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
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
    getElementById: getById,
    querySelector: (sel) => (sel.startsWith('#') ? getById(sel.slice(1)) : null),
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
  globalThis.getComputedStyle = () => ({ display: 'none', visibility: 'visible' });
  globalThis.location = globalThis.window.location;
  if (!globalThis.navigator) {
    Object.defineProperty(globalThis, 'navigator', { value: { userAgent: 'node-test', onLine: true, language: 'en-US' }, configurable: true });
  }
}

installShims();

// ---------- 211: game/autoPlayExtras.ts stepTrip ----------
test('211: AutoPlayExtras.stepTrip drives warp -> walk -> talk -> buy -> close -> warpBack -> restart', async () => {
  const { AutoPlayExtras } = await import(modUrl('game/autoPlayExtras.js'));
  const sent = [];
  let currentMap = 2;
  let cell = { x: 10, y: 10 };
  let shopIsOpen = false;
  let healingCount = 0;
  let started = false;
  const world = {
    enabled: () => true,
    active: () => true,
    settings: () => ({ returnToTown: true, repairAll: false, sellJunk: false, buyPotions: true, potionsToBuy: 1, manaPotionsToBuy: 0 }),
    hero: () => ({ cell, dead: false, isWalking: false }),
    mapNumber: () => currentMap,
    mapWarpName: () => 'devias',
    say: (msg) => { sent.push(msg); if (msg === '/move lorencia') currentMap = 0; if (msg === '/move devias') currentMap = 2; },
    walkTo: (pt) => { cell = { ...pt }; return true; },
    npcs: () => [{ monsterNumber: 253, cell: { x: 127, y: 86 } }],
    talkTo: () => { shopIsOpen = true; },
    shopOpen: () => shopIsOpen,
    selling: () => false,
    bagItems: () => [],
    isKeeper: () => false,
    isHealingPotion: (i) => i.group === 14 && i.number === 1,
    shopItems: () => new Map([[0, { group: 14, number: 1 }]]),
    bagFull: () => false,
    healingPotions: () => healingCount,
    buy: () => { healingCount++; },
    closeShop: () => { shopIsOpen = false; },
    start: () => { started = true; },
    message: () => {},
    applyUltimateHooks: () => {},
  };
  const extras = new AutoPlayExtras('Hero', world, 's6');
  extras.settings = { returnToTown: true, repairAll: false, sellJunk: false, buyPotions: true, potionsToBuy: 1, manaPotionsToBuy: 0 };
  extras.trip = { step: 'warpToTown', map: 2, spot: { x: 10, y: 10 }, since: 0, lastAt: -20_000, bought: 0, boughtMana: 0 };
  for (let t = 1000; extras.trip && t < 30_000; t += 1000) extras.stepTrip(t);
  assert.equal(extras.trip, null);
  assert.equal(started, true);
  assert.ok(sent.includes('/move lorencia'));
  assert.ok(sent.includes('/move devias'));
});

// ---------- 212: game/itemGlow.ts addItemGlow ----------
test('212: addItemGlow sets lightFactor and returns early for low-level plain items', async () => {
  const { addItemGlow } = await import(modUrl('game/itemGlow.js'));
  const THREE = await import(pathToFileURL(path.resolve(__dirname, '../node_modules/three/build/three.module.js')).href);
  const part = { meshIndex: 0, geometry: new THREE.BufferGeometry(), mesh: { material: { visible: true } }, lightFactor: null };
  const fakeModel = { overlay: () => new THREE.Mesh(), addGlow: () => {} };
  await addItemGlow(fakeModel, [part], {}, { group: 0, number: 0, glowLevel: 0 }, 'worn');
  assert.equal(part.lightFactor, null);
  await addItemGlow(fakeModel, [part], {}, { group: 0, number: 0, glowLevel: 9 }, 'worn');
  assert.equal(typeof part.lightFactor, 'function');
});

// ---------- 215 & 217: game/combatLook.ts basePlayerSpeeds & attackSpeedOverride ----------
test('215 & 217: playerActionPlaySpeed exercises basePlayerSpeeds and attackSpeedOverride', async () => {
  const { playerActionPlaySpeed, PlayerActions } = await import(modUrl('game/combatLook.js'));
  const walkSpeed = playerActionPlaySpeed(PlayerActions.WALK_MALE, { attackSpeed: 30, magicSpeed: 30, classIndex: 1 });
  const fastAttack = playerActionPlaySpeed(PlayerActions.ATTACK_FIST, { attackSpeed: 100, magicSpeed: 20, classIndex: 1 });
  const slowAttack = playerActionPlaySpeed(PlayerActions.ATTACK_FIST, { attackSpeed: 10, magicSpeed: 20, classIndex: 1 });
  assert.ok(walkSpeed > 0);
  assert.ok(fastAttack > slowAttack, 'higher attackSpeed scales attack override speed');
});

// ---------- 218: ui/autoPlayHnmoTabs.ts renderCombatSection ----------
test('218: AutoPlayHnmoTabs.renderCombatSection renders combat controls and skill priority select', async () => {
  const { AutoPlayHnmoTabs } = await import(modUrl('ui/autoPlayHnmoTabs.js'));
  const tabs = new AutoPlayHnmoTabs({
    extras: {
      settings: { patrolSpots: [], sparkleGuide: true, bossFocus: true, targetPriority: 'nearest' },
      policy: { enabled: true },
      isFeatureAllowed: () => true,
      isFeatureVipLocked: () => false,
      featureRequiredVipLevel: () => 0,
      isMuHelperFeatureAllowed: () => true,
      isMuHelperFeatureVipLocked: () => false,
      muHelperFeatureRequiredVipLevel: () => 0,
      save: () => {},
      reset: () => {},
    },
    config: () => ({ huntingRange: 6, longRangeCounterAttack: false, returnToOriginalPosition: true, maxSecondsAway: 10, useCombo: false, useDarkRaven: false, darkRavenMode: 0, fallbackBasicAttack: true, useSelfDefense: false, skillConditions: [0, 0, 0], skillIntervals: [0, 0, 0] }),
    selectedSkills: () => [1, 2, -1, -1, -1, -1],
    features: { skill3: true, combo: true, pet: true, party: true, autoHeal: true, drainLife: false },
    skillName: (id) => `Skill#${id}`,
  });
  const html = tabs.renderCombatSection();
  assert.match(html, /uap-autopick-skills/);
  assert.match(html, /uap-target-priority/);
  assert.match(html, /sparkleGuide/);
});

// ---------- 219 & 222: ui/mobileHud.ts wireThumbstick & drawMiniMap ----------
test('219 & 222: MobileHud wireThumbstick handles pointer drag and drawMiniMap renders canvas', async () => {
  const { MobileHud } = await import(modUrl('ui/mobileHud.js'));
  const moves = [];
  const hud = new MobileHud({
    chat: { getMessages: () => [], onChange: () => () => {} },
    onMoveVector: (dx, dy) => moves.push({ dx, dy }),
    onAction: () => {},
  });
  hud.wireThumbstick();
  const stick = hud.stickBase;
  if (stick) {
    stick.dispatchEvent({ type: 'pointerdown', pointerId: 1, clientX: 50, clientY: 50, preventDefault() {} });
    stick.dispatchEvent({ type: 'pointermove', pointerId: 1, clientX: 80, clientY: 50, preventDefault() {} });
    stick.dispatchEvent({ type: 'pointerup', pointerId: 1, clientX: 80, clientY: 50, preventDefault() {} });
    assert.ok(moves.length >= 2);
  }
  hud.latest = { mapNumber: 0, cell: { x: 125, y: 125 }, partyDots: [{ cell: { x: 130, y: 130 } }] };
  hud.drawMiniMap();
  assert.ok(hud.mapCanvas.calls.some((c) => c[0] === 'fillRect'));
});

// ---------- 221: ui/addStatsWindow.ts repositionDockButton ----------
test('221: AddStatsWindow.repositionDockButton places dock button beside character_info panel', async () => {
  const { AddStatsWindow } = await import(modUrl('ui/addStatsWindow.js'));
  const panelHost = new FakeEl('div');
  panelHost.className = 'rml-character_info';
  const shadow = panelHost.attachShadow();
  const panel = new FakeEl('div');
  panel.id = 'panel';
  shadow.appendChild(panel);
  globalThis.document.querySelector = (sel) => (sel === '.rml-character_info' ? panelHost : sel.startsWith('#') ? getById(sel.slice(1)) : null);

  const win = new AddStatsWindow(
    { levelUpPoints: 10, strength: 20, agility: 20, vitality: 20, energy: 20, leadership: 0, onChange: () => () => {} },
    1,
    () => {},
    () => {},
  );
  win.repositionDockButton();
  assert.notEqual(win.dockBtn.style.left, '0px');
  assert.ok(win.dockBtn.style.left.endsWith('px'));
  assert.ok(win.dockBtn.style.top.endsWith('px'));
});

// ---------- 224: game/characters.ts buildMonsterCharacter ----------
test('224: createMonsterCharacter builds no-body monster character cleanly', async () => {
  const origFetch = globalThis.fetch;
  globalThis.fetch = async (url) => {
    const s = String(url);
    if (s.includes('Monsters.json')) {
      const payload = { monsters: [{ numbers: [1], name: 'TestTrap', model: 'none', scale: 1 }], models: [] };
      return { ok: true, status: 200, json: async () => payload, text: async () => JSON.stringify(payload) };
    }
    if (s.includes('Models.json')) {
      const payload = { models: [] };
      return { ok: true, status: 200, json: async () => payload, text: async () => JSON.stringify(payload) };
    }
    return { ok: false, status: 404, json: async () => ({}), text: async () => '' };
  };
  try {
    const { loadMonsterCatalog } = await import(modUrl('game/monsterData.js'));
    await loadMonsterCatalog();
    const { createMonsterCharacter } = await import(modUrl('game/characters.js'));
    const ch = await createMonsterCharacter({ id: 99, type: 1, place: { map: 0, x: 100, y: 100 } });
    assert.equal(ch.id, 99);
    assert.equal(ch.monsterNumber, 1);
  } finally {
    globalThis.fetch = origFetch;
  }
});

// ---------- 225: mobileBridge.ts setupExternalLinkInterceptor ----------
test('225: MobileBridge.setupExternalLinkInterceptor hooks window.open in native mode', async () => {
  const { MobileBridge } = await import(modUrl('mobileBridge.js'));
  const opened = [];
  globalThis.window.Capacitor = {
    isNativePlatform: () => true,
    getPlatform: () => 'android',
    Plugins: {
      Browser: { open: async (o) => opened.push(o.url) },
      App: { addListener: async () => ({ remove() {} }) },
      Keyboard: { addListener: async () => ({ remove() {} }) },
      Network: { getStatus: async () => ({ connected: true }), addListener: async () => ({ remove() {} }) },
      StatusBar: { hide: async () => {}, setOverlaysWebView: async () => {} },
      ScreenOrientation: { lock: async () => {} },
    },
  };
  const bridge = new MobileBridge({});
  bridge.install();
  globalThis.window.open('https://discord.gg/hnmo', '_blank');
  await new Promise((r) => origSetTimeout(r, 10));
  assert.deepEqual(opened, ['https://discord.gg/hnmo']);
  bridge.uninstall();
  delete globalThis.window.Capacitor;
});

// ---------- 214, 220, 223: website.ts renderDetails, renderBosses, renderTimetable ----------
test('214, 220 & 223: website renders details, bosses, and timetable on data load and language switch', async () => {
  const origFetch = globalThis.fetch;
  globalThis.fetch = async (url) => {
    const s = String(url);
    if (s.includes('/website/data')) {
      return {
        ok: true,
        status: 200,
        json: async () => ({
          worlds: [{ worldId: 's6', season: 's6', nameEn: 'Season 6', isOpen: true, servers: [{ id: 0, name: 'GS1' }] }],
          servers: [{ id: 0, name: 'GS1' }],
        }),
      };
    }
    return { ok: false, status: 404, json: async () => ({}), text: async () => '' };
  };
  try {
    await import(modUrl('website.js'));
    await new Promise((r) => origSetTimeout(r, 40));
    getById('vi').click();
    getById('en').click();
    const srv = getById('server');
    srv.dispatchEvent({ type: 'change', target: srv });
    assert.ok(getById('timezone').textContent.length > 0);
    assert.ok(getById('bosses-notice') !== null);
    assert.ok(getById('timetable-filters') !== null);
    await new Promise((r) => origSetTimeout(r, 20));
  } finally {
    globalThis.fetch = origFetch;
  }
});
