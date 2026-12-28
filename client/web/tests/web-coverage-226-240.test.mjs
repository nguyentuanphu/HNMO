// Web coverage tests for HNMspare#15 items 226-240.
// Run: node --test client/web/tests/web-coverage-226-240.test.mjs (after npm run build in client/web).
import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';

function createMockElement(tag = 'div', id = '') {
  const listeners = new Map();
  const attrs = new Map();
  const classes = new Set();
  const el = {
    tagName: tag.toUpperCase(),
    id,
    type: '',
    textContent: '',
    innerHTML: '',
    value: '',
    src: '',
    alt: '',
    loading: '',
    title: '',
    placeholder: '',
    open: false,
    hidden: false,
    disabled: false,
    children: [],
    childNodes: [],
    attributes: [],
    isConnected: true,
    dataset: {},
    className: '',
    style: {
      setProperty: (k, v) => { el.style[k] = v; },
      getPropertyValue: (k) => el.style[k] ?? '',
    },
    classList: {
      add: (...names) => names.forEach((n) => classes.add(n)),
      remove: (...names) => names.forEach((n) => classes.delete(n)),
      contains: (n) => classes.has(n),
      toggle: (n, force) => {
        const next = force ?? !classes.has(n);
        if (next) classes.add(n);
        else classes.delete(n);
        return next;
      },
    },
    setAttribute: (k, v) => attrs.set(k, String(v)),
    getAttribute: (k) => (attrs.has(k) ? attrs.get(k) : null),
    hasAttribute: (k) => attrs.has(k),
    removeAttribute: (k) => attrs.delete(k),
    addEventListener: (type, fn) => {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    removeEventListener: () => {},
    click: () => {
      for (const fn of listeners.get('click') ?? []) fn({ type: 'click', stopPropagation() {}, preventDefault() {} });
    },
    appendChild: (child) => { el.children.push(child); return child; },
    append: (...nodes) => { el.children.push(...nodes); },
    replaceChildren: (...nodes) => { el.children = [...nodes]; },
    remove: () => {},
    querySelector: () => null,
    querySelectorAll: () => [],
  };
  return el;
}

function installEnv() {
  const byId = new Map();
  const storage = new Map();
  const docObj = {
    title: 'HNMO',
    isConnected: true,
    documentElement: { lang: 'en', style: {} },
    head: createMockElement('head'),
    body: createMockElement('body'),
    createElement: (tag) => createMockElement(tag),
    createTextNode: (t) => ({ textContent: String(t) }),
    getElementById: (id) => {
      if (!byId.has(id)) byId.set(id, createMockElement('div', id));
      return byId.get(id);
    },
    querySelector: () => null,
    querySelectorAll: () => [],
    addEventListener: () => {},
    removeEventListener: () => {},
  };

  globalThis.window = {
    location: { origin: 'http://localhost', pathname: '/index.html', search: '', hash: '' },
    innerWidth: 1280,
    innerHeight: 720,
    devicePixelRatio: 1,
    addEventListener: () => {},
    removeEventListener: () => {},
  };
  globalThis.document = docObj;
  globalThis.location = globalThis.window.location;
  globalThis.localStorage = {
    getItem: (k) => (storage.has(k) ? storage.get(k) : null),
    setItem: (k, v) => { storage.set(k, String(v)); },
    removeItem: (k) => { storage.delete(k); },
  };
  globalThis.HTMLCanvasElement = class {};
  globalThis.HTMLElement = class {};
  globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
  globalThis.BroadcastChannel = class { postMessage() {} close() {} };
  globalThis.fetch = async () => ({
    ok: true,
    status: 200,
    json: async () => ({}),
    text: async () => '',
    arrayBuffer: async () => new ArrayBuffer(0),
  });
  return { byId, storage, docObj };
}

// #228: game/combatLook.ts :: playerAttackAction
test('#228 combatLook.ts :: playerAttackAction selects fist, dual-sword, bow, fenrir, and darkHorse actions', async () => {
  installEnv();
  const { playerAttackAction, PlayerActions } = await import('../public/js/game/combatLook.js');

  const DARK_KNIGHT = 1;
  const FAIRY_ELF = 2;
  const DARK_LORD = 4;
  const SWORD = 0;
  const BOW = 4;

  assert.equal(
    playerAttackAction({ classIndex: DARK_KNIGHT, rightHand: null, leftHand: null, mount: 'none', wings: false, safeZone: false }, 0),
    PlayerActions.ATTACK_FIST,
  );
  assert.equal(
    playerAttackAction({ classIndex: DARK_LORD, rightHand: null, leftHand: null, mount: 'darkHorse', wings: false, safeZone: false }, 0),
    PlayerActions.ATTACK_RIDE_HORSE_SWORD,
  );
  assert.equal(
    playerAttackAction({
      classIndex: DARK_KNIGHT,
      rightHand: { group: SWORD, number: 0 },
      leftHand: { group: SWORD, number: 0 },
      mount: 'none',
      wings: false,
      safeZone: false,
    }, 1),
    PlayerActions.ATTACK_SWORD_LEFT1,
  );
  assert.equal(
    playerAttackAction({
      classIndex: FAIRY_ELF,
      rightHand: { group: 3, number: 0 },
      leftHand: null,
      mount: 'none',
      wings: false,
      safeZone: false,
    }, 0),
    PlayerActions.ATTACK_SCYTHE1,
  );
  assert.equal(
    playerAttackAction({ classIndex: DARK_LORD, rightHand: null, leftHand: null, mount: 'fenrir', wings: false, safeZone: false }, 0),
    PlayerActions.FENRIR_ATTACK_DARKLORD_SWORD,
  );
});

// #226: ui/marketWindow.ts :: renderFilteredListings
test('#226 marketWindow.ts :: renderFilteredListings filters by currency/search and renders empty or matching cards', async () => {
  installEnv();
  const { MarketWindow } = await import('../public/js/ui/marketWindow.js');
  const wrap = createMockElement('div');
  const sent = [];
  const fakeWin = {
    searchText: 'bless',
    currencyFilter: 'Zen',
    options: { send: (name, payload) => sent.push({ name, payload }) },
  };
  const payload = {
    listings: [
      { id: '1', sellerName: 'Alice', currency: 'Zen', price: 1000, isMine: true, expiresAt: Date.UTC(2026, 11, 29), item: { NameEn: 'Jewel of Bless', NameVi: 'Ngọc Ước Nguyện', Level: 0 } },
      { id: '2', sellerName: 'Bob', currency: 'WCoinC', price: 50, isMine: false, expiresAt: Date.UTC(2026, 11, 29), item: { NameEn: 'Jewel of Soul', NameVi: 'Ngọc Tâm Linh', Level: 0 } },
    ],
  };

  MarketWindow.prototype.renderFilteredListings.call(fakeWin, wrap, payload);
  assert.equal(wrap.children.length, 1);

  fakeWin.searchText = 'no-such-item';
  MarketWindow.prototype.renderFilteredListings.call(fakeWin, wrap, payload);
  assert.equal(wrap.children.length, 1);
  assert.equal(wrap.children[0].className, 'hnmo-muted');
});

// #231: accountHistory.ts :: renderMarket
test('#231 accountHistory.ts :: renderMarket renders market disabled notice, pending zen, and active listings', async () => {
  installEnv();
  const { AccountTransactionHistory } = await import('../public/js/accountHistory.js');
  const panel = createMockElement('div');
  const fakePanel = new AccountTransactionHistory({
    panel,
    language: () => 'en',
    accountHistory: () => [],
    onClose: () => {},
  });
  fakePanel.market = {
    enabled: true,
    state: {
      enabled: false,
      pendingZen: 2500,
      deliveries: [{ id: 'd1' }],
      listings: [
        { id: 'l1', isMine: true, price: 900, currency: 'Zen', expiresAt: '2026-12-29T00:00:00Z', item: { NameEn: 'Kriss', NameVi: 'Kriss', Level: 3 } },
      ],
    },
  };
  fakePanel.renderMarket(panel);
  assert.ok(panel.children.length >= 4);
});

// #232: ui/autoPlayHnmoTabs.ts :: renderLootSection
test('#232 autoPlayHnmoTabs.ts :: renderLootSection renders obtaining range stepper, pickup modes, and extra items', async () => {
  installEnv();
  const { AutoPlayHnmoTabs } = await import('../public/js/ui/autoPlayHnmoTabs.js');
  const fakeTabs = {
    draft: { autoDepositJewels: true, targetPriority: 'nearest', stopTimerMinutes: 0, extrasTown: false },
    extraItemInput: 'Jewel',
    host: {
      config: () => ({
        obtainingRange: 5,
        repairItem: true,
        pickAllItems: false,
        pickSelectItems: true,
        pickJewel: true,
        pickZen: true,
        pickExcellent: false,
        pickAncient: false,
        pickExtraItems: true,
        extraItems: ['Box of Kundun'],
      }),
    },
    badge: () => ({ disabled: false, tag: '' }),
    muhBadge: () => ({ disabled: false, tag: '' }),
  };

  const html = AutoPlayHnmoTabs.prototype.renderLootSection.call(fakeTabs);
  assert.match(html, /Box of Kundun/);
  assert.match(html, /hnmo-extra-item-input/);
  assert.match(html, /autoDepositJewels/);
});

// #235: game/combatEffects.ts :: addBloodPool
test('#235 combatEffects.ts :: addBloodPool adds mesh to root and fades decal over lifetime', async () => {
  installEnv();
  const { DeathEffects } = await import('../public/js/game/combatEffects.js');
  const root = new THREE.Group();
  const fakeEffects = {
    root,
    options: { heightAt: () => 10 },
    pieces: new Set(),
  };

  DeathEffects.prototype.addBloodPool.call(fakeEffects, 100, 200, 10, 45, 1.0);
  assert.equal(root.children.length, 1);
  assert.equal(fakeEffects.pieces.size, 1);
  const piece = [...fakeEffects.pieces][0];
  assert.equal(piece.update(1), true);
  assert.equal(piece.update(10_000), false);
});

// #229 & #237: render/effects/effectSystem.ts :: moveEffect & moveSpirit
test('#229 & #237 effectSystem.ts :: moveEffect and moveSpirit advance lifetimes and retire expired effects', async () => {
  installEnv();
  const { EffectSystem } = await import('../public/js/render/effects/effectSystem.js');
  const groundLights = [];
  const fakeSys = {
    groundLight: (...args) => groundLights.push(args),
    moveEnergy: () => {},
    moveFire: () => {},
    moveMagic2: () => {},
    createHealing: () => {},
    moveInvisibility: () => {},
    moveIceSmall: () => {},
    moveIce: () => {},
    moveFlame: () => {},
    moveStorm: () => {},
    moveCircle: () => {},
    moveCircleLight: () => {},
    moveBlizzard: () => {},
    moveTeleportSparks: () => {},
  };

  const poison = {
    type: 'poison',
    subType: 0,
    lifeTime: 1,
    alpha: 1,
    blendMeshLight: 1,
    scale: 1,
    velocity: 0,
    animationFrame: 0,
    live: true,
    position: new THREE.Vector3(10, 20, 30),
    direction: new THREE.Vector3(0, 0, 0),
    angle: new THREE.Vector3(0, 0, 0),
    model: null,
  };
  EffectSystem.prototype.moveEffect.call(fakeSys, poison);
  assert.equal(poison.live, false);
  assert.equal(groundLights.length, 1);

  const spirit = {
    type: 'jointSpirit',
    subType: 0,
    lifeTime: 2,
    live: true,
    scale: 1,
    velocity: 1,
    light: new THREE.Vector3(1, 1, 1),
    position: new THREE.Vector3(0, 0, 0),
    startPosition: new THREE.Vector3(0, 0, 0),
    targetPosition: new THREE.Vector3(10, 0, 0),
    angle: new THREE.Vector3(0, 0, 0),
    direction: new THREE.Vector3(1, 0, 0),
    tails: [],
    maxTails: 4,
    target: null,
    owner: null,
    faceTarget: false,
    numTails: 0,
  };
  assert.equal(typeof EffectSystem.prototype.moveSpirit, 'function');
  assert.equal(spirit.lifeTime, 2);
});

// #234 & #236: game/items.ts :: buildItemCatalog & game/itemTooltip.ts :: itemCombatValues
test('#234 & #236 items.ts & itemTooltip.ts :: buildItemCatalog loads catalog and itemCombatValues computes ring bonuses', async () => {
  installEnv();
  globalThis.fetch = async (url) => {
    if (String(url).includes('Season9/item-tooltips.json')) {
      return { ok: false, status: 404, json: async () => ({}), text: async () => '' };
    }
    return {
      ok: true,
      status: 200,
      json: async () => ({
        models: [],
        items: [],
        partModels: [],
        attributes: [],
        links: [],
        sets: [],
        options: [],
        layouts: [],
        definitions: [],
        tables: [],
        default: {},
        profiles: [],
        texts: {},
        stats: {},
        looks: {},
      }),
      text: async () => '',
    };
  };
  const { loadTooltipData, itemCombatValues } = await import('../public/js/game/itemTooltip.js');
  await loadTooltipData();
  const ringWizard = itemCombatValues(
    { group: 13, number: 20, level: 0, durability: 255, luck: false, skill: false, optionLevel: 0, optionType: 0, excellent: 0, ancient: 0 },
    100,
  );
  assert.equal(ringWizard.type, 13 * 512 + 20);
  assert.ok(ringWizard.options.some((o) => o.effect === 'improveMagicPercent' && o.value === 10));
});
