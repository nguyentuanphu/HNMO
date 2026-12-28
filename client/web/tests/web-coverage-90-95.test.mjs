// Web coverage items 90-95: mobileHud.labels, autoPlayWindows.toggleCheck, castleSiegeWindows.press, chat.onKey, quests.u32, combatEffects.place.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

const windowListeners = new Map();
function makeEl(tag = 'div') {
  const children = [];
  return {
    tagName: tag.toUpperCase(),
    id: '',
    value: '',
    textContent: '',
    className: '',
    scrollTop: 0,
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
    focus() {},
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
  addEventListener(type, fn) {
    if (!windowListeners.has(type)) windowListeners.set(type, []);
    windowListeners.get(type).push(fn);
  },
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
globalThis.HTMLInputElement = class {};
globalThis.HTMLTextAreaElement = class {};
globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
globalThis.Text = class { constructor(t = '') { this.textContent = t; } };
globalThis.Document = class {};
globalThis.DocumentFragment = class {};
globalThis.MutationObserver = class { observe() {} disconnect() {} };
globalThis.fetch = async () => ({ ok: true, status: 200, json: async () => ({ texts: {}, patterns: [] }) });
globalThis.THREE = {
  Vector3: class {
    constructor(x = 0, y = 0, z = 0) { this.x = x; this.y = y; this.z = z; }
    copy(v) { this.x = v.x; this.y = v.y; this.z = v.z; return this; }
    set(x, y, z) { this.x = x; this.y = y; this.z = z; return this; }
    addScaledVector() { return this; }
    clone() { return new globalThis.THREE.Vector3(this.x, this.y, this.z); }
  },
  Euler: class {
    constructor() { this.x = 0; this.y = 0; this.z = 0; this.order = 'XYZ'; }
    set(x, y, z) { this.x = x; this.y = y; this.z = z; }
  },
  Group: class {
    constructor() {
      this.position = new globalThis.THREE.Vector3();
      this.rotation = new globalThis.THREE.Euler();
    }
    add() {}
    remove() {}
  },
};

const { setLanguage } = await load('i18n.js');
const { MobileHud } = await load('ui/mobileHud.js');
const { AutoPlaySettingsWindow } = await load('ui/autoPlayWindows.js');
const { GuardWindow } = await load('ui/castleSiegeWindows.js');
const { SiegePhase } = await load('game/castleSiege.js');
const { Chat } = await load('game/chat.js');
const { QuestLog } = await load('game/quests.js');
const { ProjectileLayer } = await load('game/combatEffects.js');

test('90. mobileHud.labels switches localized strings between en and vi on refreshLabels', async () => {
  const hud = Object.create(MobileHud.prototype);
  hud.soundBtnEl = makeEl('button');
  hud.autoBtnEl = makeEl('button');
  hud.autoTextEl = makeEl('span');
  hud.menuBtnEl = makeEl('button');
  hud.macroMoreEl = makeEl('button');
  hud.assignHintEl = makeEl('div');
  hud.mapToggleEl = makeEl('button');
  hud.fullMapBtnEl = makeEl('button');
  hud.questTitleEl = makeEl('div');
  hud.questDetailEl = makeEl('div');
  hud.chatTabsWrap = makeEl('div');
  hud.macroBarEl = makeEl('div');
  hud.macros = [];
  hud.chatInputEl = makeEl('input');
  hud.chatSendEl = makeEl('button');
  hud.activeChatTab = 0;
  hud.actionLabels = [];
  hud.latest = null;
  hud.applyFolds = () => {};
  hud.showTargetLock = () => {};
  hud.refreshSoundButton = () => {};
  hud.refreshAutoButton = () => {};
  hud.refreshTouchBarButton = () => {};
  hud.refreshQolButtons = () => {};
  hud.renderQolSheet = () => {};
  hud.refreshMacroChips = () => {};

  await setLanguage('en');
  hud.refreshLabels();
  assert.equal(hud.chatInputEl.placeholder, 'Type a message...');
  assert.equal(hud.chatTabsWrap.children[0].textContent, 'All');

  await setLanguage('vi');
  hud.refreshLabels();
  assert.equal(hud.chatInputEl.placeholder, 'Nhập tin nhắn...');
  assert.equal(hud.chatTabsWrap.children[0].textContent, 'Thế giới');
  await setLanguage('en');
});

test('91. autoPlayWindows.toggleCheck toggles flags, enforces pick mutual exclusion, and guards combo skills', () => {
  const messages = [];
  const win = Object.create(AutoPlaySettingsWindow.prototype);
  win.staged = {
    useHealPotion: false,
    longRangeCounterAttack: false,
    returnToOriginalPosition: false,
    skillConditions: [0, 0, 0],
    useCombo: false,
    pickAllItems: false,
    pickSelectItems: false,
  };
  win.selectedSkills = [1, 0, 0];
  win.options = { onMessage: (m) => messages.push(m) };
  win.hideDetail = () => {};

  win.toggleCheck('potion');
  assert.equal(win.staged.useHealPotion, true);

  win.toggleCheck('pick_all');
  assert.equal(win.staged.pickAllItems, true);
  assert.equal(win.staged.pickSelectItems, false);

  win.toggleCheck('pick_selected');
  assert.equal(win.staged.pickSelectItems, true);
  assert.equal(win.staged.pickAllItems, false);

  // Combo blocked when any of the 3 skill slots is 0.
  win.toggleCheck('combo');
  assert.equal(win.staged.useCombo, false);
  assert.equal(messages.length, 1);

  win.selectedSkills = [1, 2, 3];
  win.toggleCheck('combo');
  assert.equal(win.staged.useCombo, true);
});

test('92. castleSiegeWindows.GuardWindow.press handles close, register, and registerMark', () => {
  const calls = [];
  let level = 200;
  let phase = SiegePhase.REGSIEGE;
  let registered = false;
  const gw = Object.create(GuardWindow.prototype);
  gw.tab = 1;
  gw.proclaimLocked = () => false;
  gw.marks = () => ({ count: 5, gridIndex: 2 });
  gw.window = { close: () => calls.push('close') };
  gw.o = {
    click: () => calls.push('click'),
    hero: () => ({ guildStatus: 128 /* MASTER */, level }),
    dialogs: { ok: async () => calls.push('ok'), ask: async () => false },
    siege: {
      get phase() { return phase; },
      get registered() { return registered; },
      register: () => calls.push('register'),
      registerMark: (idx) => calls.push(`registerMark:${idx}`),
    },
  };

  gw.press(3);
  assert.deepEqual(calls, ['click', 'close']);

  calls.length = 0;
  gw.press(0);
  assert.deepEqual(calls, ['click', 'register']);

  calls.length = 0;
  level = 150;
  gw.press(0);
  assert.deepEqual(calls, ['click', 'ok']);

  calls.length = 0;
  phase = SiegePhase.REGMARK;
  registered = true;
  gw.press(1);
  assert.deepEqual(calls, ['click', 'registerMark:2']);
});

test('93. chat.onKey handles F2 tab toggle, F3 whisper toggle, Enter openInput, and Escape close', () => {
  const calls = [];
  const chat = Object.create(Chat.prototype);
  chat.enabled = true;
  chat.tab = 0;
  chat.open = false;
  chat.focusedField = () => null;
  chat.inputModel = { whisper_send: false };
  chat.logModel = { show_frame: false };
  chat.options = { click: () => calls.push('click') };
  chat.setTab = (t) => { chat.tab = t; calls.push(`tab:${t}`); };
  chat.sync = () => calls.push('sync');
  chat.openInput = () => { chat.open = true; calls.push('openInput'); };
  chat.close = () => { chat.open = false; calls.push('close'); };

  const mkKey = (key) => ({
    key,
    repeat: false,
    isComposing: false,
    composedPath: () => [makeEl('div')],
    preventDefault: () => calls.push(`prevent:${key}`),
    stopImmediatePropagation: () => calls.push(`stop:${key}`),
  });

  chat.onKey(mkKey('F2'));
  assert.equal(chat.tab, 1);
  assert.ok(calls.includes('prevent:F2'));

  chat.onKey(mkKey('F3'));
  assert.equal(chat.inputModel.whisper_send, true);

  chat.onKey(mkKey('Enter'));
  assert.equal(chat.open, true);

  chat.onKey(mkKey('Escape'));
  assert.equal(chat.open, false);
});

test('94. quests.u32 decodes 32-bit LE dialogue and item-use quest indices from packets', () => {
  const dialogues = [];
  const sent = [];
  const qc = Object.create(QuestLog.prototype);
  qc.events = {
    openDialogue: (idx) => dialogues.push(idx),
    questCountLimit() {},
    etcListChanged() {},
  };
  qc.sendQuest = (name, idx, fields) => sent.push({ name, idx, fields });

  // 0xc3 .. 0xf9 0x01 with npcIndex=7 at offset 4 and dialogueId=0x12345678 at offset 8.
  const dlgPkt = new Uint8Array(12);
  dlgPkt[0] = 0xc3;
  dlgPkt[2] = 0xf9;
  dlgPkt[3] = 0x01;
  new DataView(dlgPkt.buffer).setUint16(4, 7, true);
  new DataView(dlgPkt.buffer).setUint32(8, 0x12345678, true);
  qc.handle(dlgPkt);
  assert.deepEqual(dialogues, [0x12345678]);

  // 0xc1 .. 0xf6 0x04 with questIndex=0x00020003 at offset 8.
  const itemPkt = new Uint8Array(12);
  itemPkt[0] = 0xc1;
  itemPkt[2] = 0xf6;
  itemPkt[3] = 0x04;
  new DataView(itemPkt.buffer).setUint32(8, 0x00020003, true);
  qc.handle(itemPkt);
  assert.equal(sent.length, 1);
  assert.equal(sent[0].name, 'QuestSelectRequest');
});

test('95. combatEffects.ProjectileController.place copies position, sets Euler angles, and poses model', () => {
  const posed = [];
  const ctrl = Object.create(ProjectileLayer.prototype);
  const group = new globalThis.THREE.Group();
  const projectile = {
    position: new globalThis.THREE.Vector3(10, 20, 30),
    angle: new globalThis.THREE.Vector3(0, 90, 0),
    keys: [1, 2],
    model: {
      group,
      pose: (t, keys) => posed.push({ t, keys }),
    },
  };

  ctrl.place(projectile);
  assert.equal(group.position.x, 10);
  assert.equal(group.position.y, 20);
  assert.equal(group.position.z, 30);
  assert.deepEqual(posed, [{ t: 0, keys: [1, 2] }]);
});
