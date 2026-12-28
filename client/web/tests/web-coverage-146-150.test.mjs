// Web coverage items 146-150: events.useTicket, newSkills.flyHnMarks, newSkills.makeStep, calculator.renderResult, calculator.buildInputPayload.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

const byIdMap = new Map();
function makeEl(id = '', tag = 'div') {
  const listeners = new Map();
  const children = [];
  const el = {
    tagName: tag.toUpperCase(),
    id,
    value: '',
    hidden: false,
    disabled: false,
    textContent: '',
    className: '',
    dataset: {},
    style: { setProperty() {}, getPropertyValue: () => '' },
    classList: { add() {}, remove() {}, toggle() {}, contains: () => false },
    setAttribute() {},
    getAttribute: () => null,
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    removeEventListener() {},
    async trigger(type, event = {}) {
      for (const fn of [...(listeners.get(type) ?? [])]) await fn(event);
    },
    append(...nodes) {
      for (const n of nodes) {
        if (n && typeof n === 'object') n.parentElement = el;
        children.push(n);
      }
    },
    appendChild(n) { el.append(n); return n; },
    replaceChildren(...nodes) { children.length = 0; el.append(...nodes); },
    remove() {},
    querySelector: () => makeEl('', 'meta'),
    querySelectorAll: () => [],
    getBoundingClientRect: () => ({ left: 0, top: 0, width: 100, height: 20, right: 100, bottom: 20 }),
    getClientRects: () => [],
    getContext: () => ({ font: '', fillStyle: '', strokeStyle: '', lineWidth: 1, textAlign: '', textBaseline: '', fillRect() {}, fillText() {}, strokeText() {}, clearRect() {}, beginPath() {}, arc() {}, fill() {}, createLinearGradient: () => ({ addColorStop() {} }) }),
    children,
    childNodes: children,
    nodeType: 1,
    attributes: [],
  };
  el.parentElement = { hidden: false };
  if (id) byIdMap.set(id, el);
  return el;
}

const calcRequests = [];
globalThis.window = {
  addEventListener() {},
  removeEventListener() {},
  innerWidth: 1280,
  innerHeight: 720,
  setTimeout: (...a) => setTimeout(...a),
  clearTimeout: (...a) => clearTimeout(...a),
  getComputedStyle: () => ({ fontFamily: 'sans-serif', fontSize: '12px', getPropertyValue: () => '' }),
};
globalThis.getComputedStyle = globalThis.window.getComputedStyle;
globalThis.document = {
  addEventListener() {},
  documentElement: { lang: 'en', classList: { contains: () => false } },
  title: '',
  head: makeEl('head', 'head'),
  body: makeEl('body', 'body'),
  fonts: { ready: Promise.resolve() },
  createElement: (t) => makeEl('', t),
  createTextNode: (t) => ({ textContent: String(t) }),
  getElementById: (id) => byIdMap.get(id) ?? makeEl(id, id === 'calc-class' || id === 'calc-season' ? 'select' : 'div'),
  querySelector: () => makeEl('', 'meta'),
  querySelectorAll: () => [],
};
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.window.location = globalThis.location;
globalThis.localStorage = { getItem: () => null, setItem() {} };
globalThis.Element = class {};
globalThis.HTMLElement = class {};
globalThis.HTMLSelectElement = class {};
globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
globalThis.THREE = {
  Vector3: class {
    constructor(x = 0, y = 0, z = 0) { this.x = x; this.y = y; this.z = z; }
    set(x, y, z) { this.x = x; this.y = y; this.z = z; return this; }
    add(v) { this.x += v.x; this.y += v.y; this.z += v.z; return this; }
    multiplyScalar(s) { this.x *= s; this.y *= s; this.z *= s; return this; }
    lerpVectors(a, b, t) {
      this.x = a.x + (b.x - a.x) * t;
      this.y = a.y + (b.y - a.y) * t;
      this.z = a.z + (b.z - a.z) * t;
      return this;
    }
  },
  DataTexture: class {
    constructor(d, w, h) { this.data = d; this.width = w; this.height = h; this.needsUpdate = false; }
  },
  CanvasTexture: class {
    constructor(c) { this.image = c; this.needsUpdate = false; }
  },
  RGBAFormat: 1023,
  SpriteMaterial: class {
    constructor(opts) { Object.assign(this, opts); this.opacity = 1; this.disposed = false; }
    dispose() { this.disposed = true; }
  },
  Sprite: class {
    constructor(mat) {
      this.material = mat;
      this.position = new globalThis.THREE.Vector3();
      this.scale = new globalThis.THREE.Vector3(1, 1, 1);
      this.renderOrder = 0;
      this.name = '';
    }
  },
};
globalThis.fetch = async (url, init = {}) => {
  const s = String(url);
  if (s.startsWith('/website/build-calculator/metadata')) {
    return {
      ok: true,
      status: 200,
      json: async () => ({
        classes: [{ number: 16, nameEn: 'Dark Knight', nameVi: 'Chiến Binh' }],
        items: [],
      }),
    };
  }
  if (s.startsWith('/website/build-calculator')) {
    calcRequests.push(JSON.parse(String(init.body ?? '{}')));
    return {
      ok: true,
      status: 200,
      json: async () => ({
        minPhysDmg: 100,
        maxPhysDmg: 150,
        minWizDmg: 10,
        maxWizDmg: 20,
        minCurseDmg: 0,
        maxCurseDmg: 0,
        defensePvm: 300,
        defensePvp: 250,
        attackSpeed: 55,
        magicSpeed: 40,
        maximumHealth: 1200,
        maximumMana: 400,
        maximumShield: 800,
        maximumAbility: 300,
        attackRatePvm: 900,
        attackRatePvp: 700,
        defenseRatePvm: 450,
        defenseRatePvp: 350,
        criticalDamageChancePct: 10,
        excellentDamageChancePct: 5,
      }),
    };
  }
  return { ok: false, status: 404, json: async () => ({}) };
};

// Pre-seed calculator inputs before importing calculator.ts (which runs init() on load).
makeEl('calc-class', 'select').value = '16';
makeEl('calc-level', 'input').value = '400';
makeEl('calc-mlevel', 'input').value = '50';
makeEl('calc-str', 'input').value = '1000';
makeEl('calc-agi', 'input').value = '500';
makeEl('calc-vit', 'input').value = '300';
makeEl('calc-ene', 'input').value = '200';
makeEl('calc-cmd', 'input').value = '0';
const calcBtn = makeEl('calc-run', 'button');
const calcGrid = makeEl('calc-stats-grid', 'div');

const { EventMatches } = await load('game/events.js');
const { flyHnMarks, playNewSkillEffect } = await load('game/newSkills.js');
await load('calculator.js');

test('146. events.useTicket handles Chaos Castle, Devil Square, Blood Castle, and non-ticket items', () => {
  const sent = [];
  const messages = [];
  const oks = [];
  let inSafe = true;
  let mapNo = 0;

  const ec = Object.create(EventMatches.prototype);
  ec.connection = { send: (_g, name, fields) => sent.push({ name, fields }) };
  ec.actions = {
    mapNumber: () => mapNo,
    safeZone: () => inSafe,
    ok: (msg) => oks.push(msg),
    message: (msg) => messages.push(msg),
  };
  ec.standby = null;

  // Chaos Castle ticket (13:29) outside safezone -> ok() warning, no send.
  inSafe = false;
  assert.equal(ec.useTicket(12, { group: 13, number: 29, level: 2 }), true);
  assert.equal(oks.length, 1);
  assert.equal(sent.length, 0);

  // Chaos Castle ticket in safezone -> sends EventType=4, EventLevel=2 and sets standby.
  inSafe = true;
  assert.equal(ec.useTicket(12, { group: 13, number: 29, level: 2 }), true);
  assert.deepEqual(sent.at(-1).fields, { EventType: 4, EventLevel: 2 });
  assert.deepEqual(ec.standby, { slot: 12, level: 2 });

  // Devil Square ticket (14:19) -> sends EventType=1.
  assert.equal(ec.useTicket(13, { group: 14, number: 19, level: 3 }), true);
  assert.deepEqual(sent.at(-1).fields, { EventType: 1, EventLevel: 3 });

  // Blood Castle cloak (13:18) level 0 -> message(), level 3 -> EventType=2, EventLevel=2.
  assert.equal(ec.useTicket(14, { group: 13, number: 18, level: 0 }), true);
  assert.equal(messages.length, 1);
  assert.equal(ec.useTicket(14, { group: 13, number: 18, level: 3 }), true);
  assert.deepEqual(sent.at(-1).fields, { EventType: 2, EventLevel: 2 });

  // Non-ticket -> returns false.
  assert.equal(ec.useTicket(15, { group: 14, number: 0, level: 0 }), false);
});

test('147 & 148. newSkills.flyHnMarks and makeStep spawn marks/effects and clean up after ticks', () => {
  const scheduled = [];
  const added = [];
  const removed = [];
  const particles = [];
  const sprites = [];
  const system = {
    root: {
      add: (o) => added.push(o),
      remove: (o) => removed.push(o),
    },
    schedule: (fn) => scheduled.push(fn),
    createParticle: (...args) => particles.push(args),
    createSprite: (...args) => sprites.push(args),
    createEffect: (...args) => particles.push(args),
  };
  const caster = { position: new globalThis.THREE.Vector3(10, 20, 30), angle: new globalThis.THREE.Vector3(0, 0, 0) };
  const target = { position: new globalThis.THREE.Vector3(50, 60, 30), angle: new globalThis.THREE.Vector3(0, 0, 0) };

  // Test 147: flyHnMarks adds sprites, steps through 26 ticks, then removes & disposes them.
  flyHnMarks(system, caster);
  assert.ok(added.length > 0, 'marks added');
  const markTask = scheduled[0];
  while (markTask()) {}
  assert.equal(removed.length, added.length);
  assert.ok(added.every((s) => s.material.opacity === 0));

  // Test 148: playNewSkillEffect invokes makeStep across ticks to create particles/sprites.
  scheduled.length = 0;
  const played = playNewSkillEffect(system, 700, caster, target);
  assert.equal(played, true);
  if (played) {
    for (const task of scheduled) {
      let guard = 0;
      while (task() && guard++ < 200) {}
    }
    assert.ok(particles.length + sprites.length > 0, 'makeStep spawned particles or sprites');
  }
});

test('149 & 150. calculator.buildInputPayload and renderResult submit inputs and render stat cards', async () => {
  for (let i = 0; i < 10; i++) await new Promise((r) => setImmediate(r));
  calcRequests.length = 0;

  await calcBtn.trigger('click');
  assert.equal(calcRequests.length, 1);
  assert.equal(calcRequests[0].classNumber, 16);
  assert.equal(calcRequests[0].level, 400);
  assert.equal(calcRequests[0].strength, 1000);

  assert.equal(calcGrid.children.length, 12);
  assert.equal(calcGrid.children[0].children[1].textContent, '100 ~ 150');
  assert.equal(calcGrid.children[11].children[1].textContent, '10% / 5%');
});
