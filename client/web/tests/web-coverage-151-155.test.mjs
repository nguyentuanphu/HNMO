// Web coverage items 151-155: chat.buildTabs, pets.fenrirAction, duelWindows.next, quests.beQuestItem, eventWindows.shown.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

function makeEl(tag = 'div') {
  const children = [];
  return {
    tagName: tag.toUpperCase(),
    id: '',
    title: '',
    hidden: false,
    textContent: '',
    className: '',
    style: { setProperty() {}, getPropertyValue: () => '' },
    dataset: {},
    classList: { add() {}, remove() {}, toggle() {}, contains: () => false },
    setAttribute() {},
    getAttribute: () => null,
    addEventListener() {},
    removeEventListener() {},
    append(...nodes) { children.push(...nodes); },
    appendChild(n) { children.push(n); return n; },
    replaceChildren(...nodes) { children.length = 0; children.push(...nodes); },
    remove() {},
    querySelector: () => null,
    querySelectorAll: () => [],
    getBoundingClientRect: () => ({ left: 0, top: 0, width: 100, height: 20, right: 100, bottom: 20 }),
    getClientRects: () => [],
    children,
    childNodes: children,
    nodeType: 1,
    attributes: [],
  };
}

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
  head: makeEl('head'),
  body: makeEl('body'),
  fonts: { ready: Promise.resolve() },
  createElement: (t) => makeEl(t),
  querySelector: () => null,
  querySelectorAll: () => [],
};
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.localStorage = { getItem: () => null, setItem() {} };
globalThis.Element = class {};
globalThis.HTMLElement = class {};
globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
globalThis.THREE = {
  Vector3: class { constructor(x = 0, y = 0, z = 0) { this.x = x; this.y = y; this.z = z; } set(x, y, z) { this.x = x; this.y = y; this.z = z; return this; } copy(v) { this.x = v.x; this.y = v.y; this.z = v.z; return this; } },
  Euler: class { constructor() { this.x = 0; this.y = 0; this.z = 0; } set(x, y, z) { this.x = x; this.y = y; this.z = z; } },
  Matrix4: class { makeRotationFromEuler() { return this; } setPosition() { return this; } },
  Quaternion: class { setFromAxisAngle() { return this; } },
  Group: class { constructor() { this.position = new globalThis.THREE.Vector3(); this.rotation = new globalThis.THREE.Euler(); this.scale = new globalThis.THREE.Vector3(1, 1, 1); this.children = []; } add(...a) { this.children.push(...a); } },
  BufferGeometry: class { setAttribute() {} setIndex() {} computeBoundingSphere() {} dispose() {} },
  BufferAttribute: class { constructor(a, s) { this.array = a; this.itemSize = s; } },
  Float32BufferAttribute: class { constructor(a, s) { this.array = a; this.itemSize = s; } },
  Uint16BufferAttribute: class { constructor(a, s) { this.array = a; this.itemSize = s; } },
  MeshBasicMaterial: class { constructor(o) { Object.assign(this, o); } dispose() {} },
  MeshLambertMaterial: class { constructor(o) { Object.assign(this, o); } dispose() {} },
  Mesh: class { constructor(g, m) { this.geometry = g; this.material = m; } },
  Color: class { constructor(r = 1, g = 1, b = 1) { this.r = r; this.g = g; this.b = b; } setRGB(r, g, b) { this.r = r; this.g = g; this.b = b; return this; } },
  DoubleSide: 2,
  FrontSide: 0,
};
globalThis.fetch = async (url) => {
  const s = String(url);
  if (s.endsWith('.bmd')) {
    // Minimal unencrypted BMD (version 0x0A): 4B magic + 32B name + 3*uint16 (0 meshes, 0 bones, 1 action) + 1 action (numKeys=1, lock=0).
    const bmd = new Uint8Array(48);
    bmd[0] = 0x42; bmd[1] = 0x4d; bmd[2] = 0x44; bmd[3] = 0x0a;
    const dv = new DataView(bmd.buffer);
    dv.setUint16(36, 0, true); dv.setUint16(38, 0, true); dv.setUint16(40, 1, true); dv.setUint16(42, 1, true);
    return { ok: true, status: 200, arrayBuffer: async () => bmd.buffer };
  }
  const rel = s.replace(/^\//, '');
  const file = path.join(root, 'public', rel);
  if (!fs.existsSync(file)) return { ok: false, status: 404, json: async () => ({}) };
  const buf = fs.readFileSync(file);
  return { ok: true, status: 200, arrayBuffer: async () => buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength), json: async () => JSON.parse(buf.toString('utf8')) };
};

const { Chat } = await load('game/chat.js');
const { createCompanion } = await load('game/pets.js');
const { PlayerActions } = await load('game/combatLook.js');
const { DuelDialog } = await load('ui/duelWindows.js');
const { QuestLog } = await load('game/quests.js');
const { EventTimerHud } = await load('ui/eventWindows.js');

test('151. chat.buildTabs creates #hnmo_tabs and #hnmo_chat_corner and appends style to shadowRoot', () => {
  const panel = makeEl('div');
  const shadowRoot = makeEl('shadow');
  const chat = Object.create(Chat.prototype);
  chat.log = {
    $: (sel) => (sel === '#panel' ? panel : null),
    host: { shadowRoot },
  };
  chat.logModel = { show_frame: false };

  chat.buildTabs();
  assert.equal(shadowRoot.children.length, 1);
  assert.equal(chat.tabBar.id, 'hnmo_tabs');
  assert.equal(chat.resizeCorner.id, 'hnmo_chat_corner');
  assert.equal(chat.resizeCorner.hidden, true);
  assert.equal(panel.children.length, 2);
});

test('152. pets.fenrirAction maps owner actions to Fenrir animation index and velocity', async () => {
  const pet = await createCompanion('fenrirRed');
  assert.ok(pet, 'fenrirRed companion created');
  const actions = [];
  pet.velocity = 0;
  pet.setAction = (idx) => actions.push([idx, pet.velocity]);

  pet.fenrirAction(PlayerActions.FENRIR_ATTACK);
  assert.deepEqual([actions.at(-1)[0], pet.velocity], [3, 0.4]);

  pet.fenrirAction(PlayerActions.FENRIR_SKILL);
  assert.deepEqual([actions.at(-1)[0], pet.velocity], [4, 0.4]);

  pet.fenrirAction(PlayerActions.FENRIR_DAMAGE);
  assert.deepEqual([actions.at(-1)[0], pet.velocity], [5, 0.4]);

  pet.fenrirAction(PlayerActions.DIE1);
  assert.deepEqual([actions.at(-1)[0], pet.velocity], [0, 0.4]);

  pet.fenrirAction(PlayerActions.FENRIR_WALK);
  assert.deepEqual([actions.at(-1)[0], pet.velocity], [1, 1]);

  pet.fenrirAction(PlayerActions.FENRIR_RUN);
  assert.deepEqual([actions.at(-1)[0], pet.velocity], [2, 0.6]);
});

test('153. duelWindows.DuelDialog.next shifts queued questions into model and closes doc when empty', () => {
  let showCalls = 0;
  let closed = 0;
  const dlg = Object.create(DuelDialog.prototype);
  dlg.queue = [{ lines: ['Accept duel?'], bold: [0], cancellable: true, caption: 'Duel', resolve: () => {} }];
  dlg.current = null;
  dlg.doc = { close: () => { closed++; } };
  dlg.model = {};
  dlg.show = async () => { showCalls++; };

  dlg.next();
  assert.equal(showCalls, 1);
  assert.equal(dlg.model.show_cancel, true);
  assert.equal(dlg.model.has_tall_panel, true);
  assert.equal(dlg.model.portrait2d_text, 'Duel');
  assert.deepEqual(dlg.model.lines, [{ text: 'Accept duel?', bold: true, color: '' }]);

  dlg.next();
  assert.equal(closed, 1);
  assert.equal(dlg.doc, null);
});

test('154. quests.QuestLog.beQuestItem checks item and monster kill conditions for current legacy quest', () => {
  const ql = Object.create(QuestLog.prototype);
  ql.currState = QuestLog.LegacyState.ING;
  Object.defineProperty(ql, 'legacyClassIndex', { value: 0 });
  ql.killMobType = [10];
  ql.killMobCount = [3];
  let missingItem = true;
  ql.findQuestItems = () => missingItem;
  ql.currentLegacyQuest = () => ({
    conditionCount: 2,
    acts: [
      { questType: QuestLog.LEGACY_ACT_ITEM, requestClass: [1], itemType: 14, itemSubType: 13, itemNum: 1, itemLevel: 0 },
      { questType: QuestLog.LEGACY_ACT_MONSTER, requestClass: [1], itemType: 10, itemSubType: 0, itemNum: 5, itemLevel: 0 },
    ],
  });

  // Missing item -> false.
  assert.equal(ql.beQuestItem(), false);

  // Item found, but kills (3) < required (5) -> false.
  missingItem = false;
  assert.equal(ql.beQuestItem(), false);

  // Kills >= 5 and item found -> true.
  ql.killMobCount = [5];
  assert.equal(ql.beQuestItem(), true);
});

test('155. eventWindows.EventTimerHud.shown reflects whether doc is open', () => {
  const hud = new EventTimerHud();
  assert.equal(hud.shown, false);

  let closed = 0;
  hud.doc = { close: () => { closed++; }, update() {} };
  assert.equal(hud.shown, true);

  hud.hide();
  assert.equal(closed, 1);
  assert.equal(hud.shown, false);
});
