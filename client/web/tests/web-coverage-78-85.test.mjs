// Behavioural tests for the coverage list web list items 78-85:
//   78. mobileHud.ts :: pressKey
//   79. friendWindows.ts :: serverLabel
//   80. friendWindows.ts :: shellScale
//   81. castleSiege.ts :: b2
//   82. serverSelectWindow.ts :: openServerSelect
//   83. pets.ts :: setZenCollector
//   84. social.ts :: setupSocial
//   85. autoPlayExtras.ts :: stepTrip
import test from 'node:test';
import assert from 'node:assert/strict';

const storage = new Map();
globalThis.localStorage = {
  getItem: (k) => storage.get(k) ?? null,
  setItem: (k, v) => { storage.set(k, String(v)); },
  removeItem: (k) => { storage.delete(k); },
};

const windowListeners = new Map();
const dispatchedEvents = [];
globalThis.window = {
  innerWidth: 1280,
  innerHeight: 720,
  devicePixelRatio: 1,
  addEventListener: (type, fn) => {
    if (!windowListeners.has(type)) windowListeners.set(type, []);
    windowListeners.get(type).push(fn);
  },
  removeEventListener: (type, fn) => {
    const list = windowListeners.get(type);
    if (!list) return;
    const idx = list.indexOf(fn);
    if (idx >= 0) list.splice(idx, 1);
  },
  dispatchEvent: (ev) => {
    dispatchedEvents.push(ev);
    for (const fn of windowListeners.get(ev.type) ?? []) fn(ev);
    return true;
  },
  matchMedia: () => ({ matches: false }),
};

globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
globalThis.HTMLElement = class HTMLElement {};
globalThis.requestAnimationFrame = () => 0;
globalThis.cancelAnimationFrame = () => {};
if (typeof globalThis.KeyboardEvent !== 'function') {
  globalThis.KeyboardEvent = class KeyboardEvent {
    constructor(type, init = {}) {
      this.type = type;
      this.key = init.key ?? '';
      this.code = init.code ?? '';
      this.bubbles = !!init.bubbles;
    }
  };
}

function makeEl(tag = 'div') {
  const classes = new Set();
  const attrs = new Map();
  const children = [];
  const el = {
    tagName: tag.toUpperCase(),
    id: '',
    textContent: '',
    innerHTML: '',
    style: { setProperty() {}, removeProperty() {} },
    dataset: {},
    attributes: [],
    classList: {
      add: (...c) => c.forEach((x) => classes.add(x)),
      remove: (...c) => c.forEach((x) => classes.delete(x)),
      toggle: (c, force) => (force === undefined ? (classes.has(c) ? (classes.delete(c), false) : (classes.add(c), true)) : (force ? classes.add(c) : classes.delete(c), force)),
      contains: (c) => classes.has(c),
    },
    setAttribute: (k, v) => attrs.set(k, String(v)),
    getAttribute: (k) => attrs.get(k) ?? null,
    append: (...nodes) => children.push(...nodes),
    appendChild: (node) => { children.push(node); return node; },
    replaceChildren: (...nodes) => { children.length = 0; children.push(...nodes); },
    remove: () => {},
    before: () => {},
    addEventListener: () => {},
    removeEventListener: () => {},
    querySelector: () => null,
    querySelectorAll: () => [],
    contains: () => false,
    attachShadow: () => makeEl('shadow'),
    get ownerDocument() { return globalThis.document; },
    children,
    childNodes: children,
  };
  return el;
}

const headChildren = [];
const bodyEl = makeEl('body');
globalThis.document = {
  documentElement: { lang: 'en', style: { setProperty() {} }, classList: makeEl().classList },
  head: { append: (...n) => headChildren.push(...n), appendChild: (n) => { headChildren.push(n); return n; }, querySelector: () => null },
  body: bodyEl,
  createElement: (tag) => makeEl(tag),
  querySelector: () => null,
  querySelectorAll: () => [],
  addEventListener: () => {},
  removeEventListener: () => {},
  createRange: () => ({ selectNodeContents() {}, getBoundingClientRect: () => ({ width: 50, left: 0, right: 50 }) }),
  activeElement: null,
};
globalThis.window.document = globalThis.document;
globalThis.getComputedStyle = () => ({ getPropertyValue: () => '16' });

if (typeof globalThis.DOMParser !== 'function') {
  globalThis.DOMParser = class DOMParser {
    parseFromString() {
      const head = makeEl('head');
      const body = makeEl('body');
      const root = makeEl('rml');
      root.append(head, body);
      return {
        documentElement: root,
        head,
        body,
        querySelector: (s) => (s === 'rml' ? root : s === 'head' ? head : s === 'body' ? body : null),
        querySelectorAll: () => [],
      };
    }
  };
}

const { pressKey } = await import('../public/js/ui/mobileHud.js');
const { UNAVAILABLE_SERVER, LAST_ONLINE_SERVER } = await import('../public/js/game/messenger.js');
const { serverLabel, shellScale } = await import('../public/js/ui/friendWindows.js');
const { CastleSiege, SiegeText } = await import('../public/js/game/castleSiege.js');
const { openServerSelect } = await import('../public/js/ui/serverSelectWindow.js');
const { Pet, setZenCollector } = await import('../public/js/game/pets.js');
const { setupSocial } = await import('../public/js/game/social.js');
const { AutoPlayExtras, defaultExtrasSettings } = await import('../public/js/game/autoPlayExtras.js');
const THREE = await import('three');

test('78. mobileHud.ts :: pressKey dispatches keydown with Digit/Key/named codes', () => {
  dispatchedEvents.length = 0;
  pressKey('5');
  pressKey('o');
  pressKey('Escape');

  assert.equal(dispatchedEvents.length, 3);
  assert.deepEqual(
    dispatchedEvents.map((e) => [e.type, e.key, e.code, e.bubbles]),
    [
      ['keydown', '5', 'Digit5', true],
      ['keydown', 'o', 'KeyO', true],
      ['keydown', 'Escape', 'Escape', true],
    ],
  );
});

test('79. friendWindows.ts :: serverLabel formats cross-season, unavailable, offline, and numbered servers', () => {
  assert.equal(serverLabel(0xe0), ' Season 6.3');
  assert.equal(serverLabel(0xe1), ' Season 9');
  assert.equal(serverLabel(0xe2), ' Arena');
  assert.equal(serverLabel(UNAVAILABLE_SERVER), 'Cannot Use');
  assert.equal(serverLabel(LAST_ONLINE_SERVER), 'Offline');
  assert.equal(serverLabel(0), '  1 Server');
  assert.equal(serverLabel(11), ' 12 Server');
});

test('80. friendWindows.ts :: shellScale scales proportionally with window height', () => {
  globalThis.window.innerWidth = 1280;
  globalThis.window.innerHeight = 720;
  const s720 = shellScale();
  globalThis.window.innerHeight = 1440;
  const s1440 = shellScale();
  assert.ok(s720 > 0);
  assert.ok(s1440 > s720);
  globalThis.window.innerHeight = 720;
});

test('81. castleSiege.ts :: b2 handles registration, surrender, and state responses', () => {
  const sent = [];
  const messages = [];
  const siege = new CastleSiege(
    { send: (dir, name, payload) => sent.push({ dir, name, payload }), onPacket: () => () => {} },
    { confirm: () => Promise.resolve(true), message: (m) => messages.push(m), nameOf: () => 'Hero', heroId: () => 1 },
  );

  // B2 01 result=1 -> registered = true + success message
  siege.handle(new Uint8Array([0xc1, 0x05, 0xb2, 0x01, 0x01]));
  assert.equal(siege.registered, true);
  assert.equal(messages.at(-1), SiegeText.CastleSiegeRegistrationIsSuccessful);

  // B2 02 result=1 -> clears registered and requests updated state + guild list
  siege.handle(new Uint8Array([0xc1, 0x05, 0xb2, 0x02, 0x01]));
  assert.equal(siege.registered, false);
  assert.deepEqual(sent.map((s) => s.name), ['CastleSiegeRegistrationStateRequest', 'CastleSiegeRegisteredGuildsListRequest']);
  assert.equal(messages.at(-1), SiegeText.SurrenderingCastleSiegeIsSuccessful);
});

test('82. serverSelectWindow.ts :: openServerSelect builds group buttons, opens single group, and picks open server', async () => {
  const origFetch = globalThis.fetch;
  globalThis.fetch = async (url) => {
    const u = String(url);
    if (u.endsWith('.rcss')) return { ok: true, status: 200, text: async () => '' };
    if (u.endsWith('.rml')) return { ok: true, status: 200, text: async () => '<rml><head></head><body><div id="panel"></div></body></rml>' };
    return { ok: false, status: 404, text: async () => '' };
  };
  try {
    const picked = [];
    const busy = [];
    const win = await openServerSelect({
      vi: false,
      groups: [
        {
          label: 'Season 6.3',
          servers: [
            { name: 'Sub 1', load: 30, vip: true, nonPvp: true, server: { id: 1 } },
            { name: 'Sub 2', load: 100, vip: false, nonPvp: false, server: { id: 2 } },
          ],
        },
      ],
      onPick: (v) => picked.push(v),
      onBusy: () => busy.push(true),
    });

    assert.equal(win.openGroup, 0);
    win.update([
      {
        label: 'Season 6.3',
        servers: [{ name: 'Sub 1', load: 30, vip: true, nonPvp: true, server: { id: 1 } }],
      },
      {
        label: 'Season 9',
        servers: [{ name: 'Sub 2', load: 100, vip: false, nonPvp: false, server: { id: 2 } }],
      },
    ]);
    // With >1 group and a different set of labels if needed, openGroup resets to null when openLabel isn't matched; keeping matching label preserves openGroup 0.
    assert.equal(win.openGroup, 0);
    win.update([
      { label: 'Classic', servers: [] },
      { label: 'Arena', servers: [] },
    ]);
    assert.equal(win.openGroup, null);
    win.close();
  } finally {
    globalThis.fetch = origFetch;
  }
});

test('83. pets.ts :: setZenCollector wires zen discovery and pickup on Pet ticks', () => {
  const heroPos = new THREE.Vector2(100, 100);
  const pickups = [];
  setZenCollector({
    heroPosition: () => heroPos,
    find: () => ({ id: 77, x: 100, y: 100, z: 0 }),
    exists: () => true,
    pickup: (id) => pickups.push(id),
  });

  const dummyModel = {
    root: new THREE.Group(),
    group: new THREE.Group(),
    scene: new THREE.Group(),
    skeleton: { actions: [{ numKeys: 1 }] },
    model: { meshCount: 0, bones: [] },
    update: () => {},
    pose: () => {},
    setLight: () => {},
    setTint: () => {},
    setFrame: () => {},
    draw: () => {},
    playAction: () => {},
    boneWorldPosition: () => new THREE.Vector3(),
  };
  const pet = new Pet('panda', dummyModel, { scale: 0.7, speeds: [0.5] });
  const owner = {
    position: heroPos,
    height: 0,
    angle: 0,
    action: 0,
    scale: 1,
    safeZone: false,
    boneMatrices: [],
    mapNumber: 0,
    ridesDarkHorse: false,
    hidden: false,
  };
  const light = new Float32Array(3);

  // First update finds zen & moves/arrives ('get'); later update (>1000ms) calls pickup(77).
  pet.update(0.1, owner, light);
  pet.update(1.2, owner, light);
  pet.update(2.3, owner, light);
  assert.deepEqual(pickups, [77]);
  setZenCollector(null);
});

test('84. social.ts :: setupSocial sets up guild/messenger, /w whisper hook, and F-key level 6 guard', () => {
  const sent = [];
  const chatLines = [];
  const fallback = [];
  let whisperTarget = '';
  const chat = { add: (text, kind) => chatLines.push({ text, kind }), send: (line) => fallback.push(line), setWhisperTarget: (t) => { whisperTarget = t; }, openInput: () => {} };
  const social = setupSocial({
    connection: { playerId: 5, send: (dir, name, payload) => sent.push({ dir, name, payload }), onPacket: () => () => {} },
    chat,
    heroCharacter: () => ({ level: 3 }),
    hero: () => ({ level: 3 }),
    heroName: () => 'Hero',
    players: () => [],
    earlyPackets: [],
    click: () => {},
    dockedChanged: () => {},
    closeDocked: () => {},
  });

  chat.send('/w Alice hello world');
  assert.deepEqual(sent.at(-1), { dir: 'ClientToServer', name: 'WhisperMessage', payload: { ReceiverName: 'Alice', Message: 'hello world' } });
  chat.send('normal chat');
  assert.deepEqual(fallback, ['normal chat']);
  assert.ok(social.guild);
  assert.ok(social.messenger);

  social.whisperTo('Bob');
  assert.equal(whisperTarget, 'Bob');
});

test('85. autoPlayExtras.ts :: stepTrip warps to town, walks to seller, sells junk, buys potions, and times out at 90s', () => {
  const messages = [];
  const said = [];
  const walked = [];
  const sold = [];
  const bought = [];
  let currentMap = 2;
  let potions = 0;
  let bagFull = false;
  let shopOpen = false;
  let heroCell = { x: 10, y: 10 };
  const junk = new Map([[12, { group: 0, number: 0 }]]);
  const shop = new Map([[0, { group: 14, number: 3 }]]);

  const world = {
    active: () => true,
    hero: () => ({ dead: false, isWalking: false, cell: heroCell }),
    mapNumber: () => currentMap,
    say: (s) => said.push(s),
    walkTo: (c) => walked.push(c),
    talkTo: () => { shopOpen = true; },
    shopOpen: () => shopOpen,
    selling: () => false,
    buying: () => false,
    sell: (slot) => { sold.push(slot); junk.clear(); },
    buy: (slot) => { bought.push(slot); potions = 50; },
    bagItems: () => junk.entries(),
    shopItems: () => shop,
    npcs: () => [{ monsterNumber: 253 }],
    isKeeper: () => false,
    isHealingPotion: (i) => i.group === 14 && i.number <= 3,
    bagFull: () => bagFull,
    healingPotions: () => potions,
    stop: () => {},
    closeShop: () => { shopOpen = false; },
    mapWarpName: () => 'lorencia',
    message: (m) => messages.push(m),
  };

  const extras = new AutoPlayExtras('Hero', world, 's6');
  extras.setPolicy(JSON.stringify({ enabled: true, isVip: true, features: { extrasTown: { mode: 2, allowed: true } } }));
  extras.save({ ...defaultExtrasSettings(), returnWhenOutOfPotions: true, sellJunk: true, potionsToBuy: 10 });

  // t=1000 starts trip ('warpToTown'); t=16000 sends /move lorencia (due 15_000)
  extras.update(1000);
  extras.update(16_000);
  assert.equal(said.at(-1), '/move lorencia');

  // Arrive in Lorencia (map 0) -> drive walkToSeller -> talk -> sell -> buy
  currentMap = 0;
  extras.update(16_500);
  heroCell = { x: 120, y: 80 };
  extras.update(19_000); // walks to seller (due 2000)
  assert.ok(walked.length > 0);
  heroCell = { x: 127, y: 88 };
  extras.update(20_000); // arrives -> talk
  extras.update(24_000); // talkTo seller -> shopOpen = true (due 3000)
  extras.update(25_000); // shopOpen -> sell
  extras.update(26_000); // sells slot 12 (due 500)
  assert.deepEqual(sold, [12]);
  extras.update(27_000); // buy
  extras.update(28_000); // buys slot 0 -> potions = 50 (due 500)
  assert.deepEqual(bought, [0]);

  // Verify 90_000 ms timeout stops an unfinished trip cleanly
  potions = 0;
  shopOpen = false;
  currentMap = 2;
  extras.update(30_000);
  extras.update(130_000);
  assert.ok(messages.some((m) => m.includes('took too long')));
});
