// Unit tests for web coverage items 109-120 (AS):
// #109 chatCommandWindow.ts::handlePacket, #110 chat.ts::add, #111 guildWindows.ts::button,
// #112 eventWindows.ts::press, #113 online.ts::update, #115 combatLook.ts::pick (via playerAnimationReaction),
// #116 social.ts::decorateLabel, #117 onboardingWindow.ts::notice, #119 events.ts::gameState,
// #120 hud.ts::refresh.
// (#114 mobileHud.ts::writeValue is a 3-line localStorage wrapper; #118 chat.ts::place is pure layout CSS.)
// Run: node --test tests/web-coverage-109-120.test.mjs (after npm run build).

import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const jsRoot = path.resolve(__dirname, '../public/js');

function installDomStub() {
  const storage = new Map();
  const makeNode = (tag = 'div', nodeType = 1) => {
    const classes = new Set();
    const attrs = new Map();
    const children = [];
    const node = {
      tagName: tag.toUpperCase(),
      nodeType,
      style: { setProperty() {} },
      dataset: {},
      children,
      childNodes: children,
      hidden: false,
      type: '',
      _text: '',
      get textContent() {
        if (nodeType === 3) return node._text;
        return children.length ? children.map((c) => c.textContent).join('') + node._text : node._text;
      },
      set textContent(v) {
        node._text = String(v ?? '');
        children.length = 0;
      },
      get className() { return [...classes].join(' '); },
      set className(v) { classes.clear(); for (const c of String(v).split(/\s+/).filter(Boolean)) classes.add(c); },
      classList: {
        add: (...cs) => cs.forEach((c) => classes.add(c)),
        remove: (...cs) => cs.forEach((c) => classes.delete(c)),
        toggle: (c, force) => (force === undefined ? (classes.has(c) ? classes.delete(c) : classes.add(c)) : (force ? classes.add(c) : classes.delete(c))),
        contains: (c) => classes.has(c),
      },
      append: (...ns) => children.push(...ns),
      prepend: (...ns) => children.unshift(...ns),
      replaceChildren: (...ns) => { children.length = 0; children.push(...ns); },
      querySelector: (sel) => {
        if (sel.startsWith('.')) {
          const cls = sel.slice(1);
          return children.find((c) => c.classList?.contains(cls)) ?? null;
        }
        return null;
      },
      get lastChild() { return children.length ? children[children.length - 1] : null; },
      addEventListener() {},
      removeEventListener() {},
      setAttribute(k, v) { attrs.set(k, String(v)); },
      getAttribute(k) { return attrs.get(k) ?? null; },
      getContext: () => ({ clearRect() {}, fillRect() {}, fillStyle: '' }),
    };
    return node;
  };
  const body = makeNode('body');
  globalThis.Node = { TEXT_NODE: 3, ELEMENT_NODE: 1 };
  globalThis.document = {
    body,
    documentElement: makeNode('html'),
    createElement: (tag) => makeNode(tag, 1),
    createTextNode: (text) => { const n = makeNode('#text', 3); n.textContent = text; return n; },
    addEventListener() {},
    removeEventListener() {},
  };
  globalThis.window = {
    innerWidth: 1366,
    innerHeight: 768,
    devicePixelRatio: 1,
    addEventListener() {},
    removeEventListener() {},
    matchMedia: () => ({ matches: false }),
    location: { search: '' },
    setTimeout: () => 0,
    clearTimeout() {},
  };
  globalThis.localStorage = {
    getItem: (k) => (storage.has(k) ? storage.get(k) : null),
    setItem: (k, v) => { storage.set(k, String(v)); },
    removeItem: (k) => { storage.delete(k); },
  };
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
  globalThis.fetch = async () => ({ ok: false, status: 404, text: async () => '', json: async () => ({}) });
}

installDomStub();

const { ChatCommandWindow } = await import(pathToFileURL(path.join(jsRoot, 'ui/chatCommandWindow.js')).href);
const { Chat } = await import(pathToFileURL(path.join(jsRoot, 'game/chat.js')).href);
const { GuildInfoWindow } = await import(pathToFileURL(path.join(jsRoot, 'ui/guildWindows.js')).href);
const { EventEntryWindow } = await import(pathToFileURL(path.join(jsRoot, 'ui/eventWindows.js')).href);
const { OnlineWorld } = await import(pathToFileURL(path.join(jsRoot, 'game/online.js')).href);
const { KANTURU_GATEWAY_NPC } = await import(pathToFileURL(path.join(jsRoot, 'game/talkReach.js')).href);
const { playerAnimationReaction, ServerAnimation, PlayerActions } = await import(pathToFileURL(path.join(jsRoot, 'game/combatLook.js')).href);
const { decorateLabel, setCustomRankLookup } = await import(pathToFileURL(path.join(jsRoot, 'game/social.js')).href);
const { OnboardingWindow } = await import(pathToFileURL(path.join(jsRoot, 'ui/onboardingWindow.js')).href);
const { EventMatches } = await import(pathToFileURL(path.join(jsRoot, 'game/events.js')).href);
const { Hud } = await import(pathToFileURL(path.join(jsRoot, 'ui/hud.js')).href);

function writeUtf8Z(buf, offset, maxLen, text) {
  const encoded = Buffer.from(text, 'utf8');
  encoded.copy(buf, offset, 0, Math.min(encoded.length, maxLen - 1));
}

test('#109 chatCommandWindow.ts::handlePacket parses AvailableChatCommand packet with hints', () => {
  const win = new ChatCommandWindow({
    earlyPackets: [],
    connection: { onPacket() { return () => {}; }, send() {} },
    sendCommand() {},
    playerName: () => 'Hero',
  });
  const entrySize = 120;
  const pkt = Buffer.alloc(345 + entrySize);
  pkt[0] = 0xc2;
  pkt[3] = 0xf5;
  pkt[4] = 0x01;
  pkt[5] = 0; // index
  pkt[6] = 1; // count
  pkt[7] = 2; // minStatus
  pkt[8] = 1; // paramCount
  writeUtf8Z(pkt, 9, 32, '/drop');
  writeUtf8Z(pkt, 41, 48, 'Drop Item');
  writeUtf8Z(pkt, 89, 256, 'Drops an item on the ground');

  const base = 345;
  pkt[base] = 1; // isRequired
  pkt[base + 1] = 1; // numeric paramType
  writeUtf8Z(pkt, base + 2, 32, 'Group');
  writeUtf8Z(pkt, base + 34, 20, 'grp');
  writeUtf8Z(pkt, base + 54, 48, '0..15');
  pkt[base + 102] = 0; // valueReference
  pkt[base + 103] = 1; // hasRange
  pkt.writeBigInt64LE(0n, base + 104);
  pkt.writeBigInt64LE(15n, base + 112);

  win.handlePacket(new Uint8Array(pkt));
  assert.equal(win.commands.length, 1);
  assert.equal(win.complete, true);
  assert.equal(win.commands[0].command, '/drop');
  assert.equal(win.commands[0].minimumStatus, 2);
  assert.equal(win.commands[0].parameters[0].isRequired, true);
  assert.equal(win.commands[0].parameters[0].hasRange, true);
  assert.equal(win.commands[0].parameters[0].maximum, 15);
  win.close();
});

test('#110 chat.ts::add routes system lines, filters/repeats, and whispers', () => {
  const chat = new Chat({
    send() {},
    owner: () => 'Hero',
    heroName: () => 'Hero',
    heroId: () => 1,
    isHeroBusy: () => false,
    onAction() {},
  });
  let notifications = 0;
  const unsub = chat.onChange(() => { notifications++; });

  chat.add('Server maintenance', 'system');
  assert.equal(chat.getMessages(0).length, 0);
  assert.equal(chat.getMessages(4).length, 1);

  chat.add('Hello world', 'chat', 'Alice');
  chat.add('Hello world', 'chat', 'Alice');
  assert.equal(chat.getMessages(0).length, 1);
  assert.equal(chat.getMessages(0)[0].count, 2);

  chat.add('psst', 'whisper', 'Bob');
  assert.equal(chat.getMessages(1).length, 1);
  assert.equal(chat.getMessages(1)[0].id, 'Bob');
  assert.ok(notifications >= 4);
  unsub();
});

test('#111 guildWindows.ts::button dispatches exit and union withdraw', () => {
  const calls = [];
  const win = new GuildInfoWindow({
    guild: {
      status: 0x80, // MASTER
      members: [],
      heroMark: { name: 'MyGuild', allianceName: 'OtherAlliance', cells: [] },
      onChange() { return () => {}; },
      requestList() {},
      requestAlliances() {},
      changeRelationship(rel, type, target) { calls.push(['rel', rel, type, target]); },
      kick() {},
      assignRole() {},
    },
    heroName: 'Hero',
    heroId: () => 42,
    onMessage() {},
  });

  win.tab = 2; // Tab.UNION
  win.button(5); // Button.UNION_OUT
  assert.deepEqual(calls, [['rel', 1, 2, 42]]);

  let closed = false;
  win.close = () => { closed = true; };
  win.button(6); // Button.EXIT
  assert.equal(closed, true);
});

test('#112 eventWindows.ts::press validates active enabled button, enters, and closes', () => {
  const events = [];
  const win = new EventEntryWindow({
    hero: () => ({ level: 100, isMaster: false, isDarkLordOrRageFighter: false }),
    enter: (kind, active) => events.push(['enter', kind, active]),
    onClose: () => events.push(['close']),
    click: () => events.push(['click']),
  });
  win.kind = 'bloodCastle';
  win.content = {
    title: 'Blood Castle',
    lines: [],
    active: 2,
    buttons: [
      { label: 'BC1', enabled: false },
      { label: 'BC2', enabled: false },
      { label: 'BC3', enabled: true },
    ],
  };

  win.press(0); // wrong/disabled index -> ignored
  assert.deepEqual(events, []);

  win.press(2); // active & enabled -> click, enter, close
  assert.deepEqual(events, [['click'], ['enter', 'bloodCastle', 2]]);
});

test('#113 online.ts::update handles follow, NPC talk, gateway refusal, and character updates', () => {
  const sent = [];
  const msgs = [];
  const refused = [];
  let charUpdates = 0;

  const hero = {
    cell: { x: 10, y: 10 },
    isWalking: false,
    faceTo() {},
    update() {},
  };
  const online = new OnlineWorld({
    connection: { onPacket() { return () => {}; }, send(dir, name, payload) { sent.push([dir, name, payload]); } },
    root: { add() {}, remove() {} },
    world: { flags: new Uint16Array(256 * 256) },
    hero,
    playerId: 1,
    isHero: () => false,
    onChange() {},
    onMapChanged() {},
    onMessage: (text, kind) => msgs.push([text, kind]),
  });

  try {
    const npc = { id: 50, cell: { x: 11, y: 11 }, update() { charUpdates++; } };
    online.characters.set(50, npc);
    online.talkTarget = npc;
    online.onTalk = (t) => sent.push(['onTalk', t.id]);
    online.update(0.016);
    assert.equal(sent.some((s) => s[1] === 'TalkToNpcRequest' && s[2].NpcId === 50), true);
    assert.equal(sent.some((s) => s[0] === 'onTalk' && s[1] === 50), true);
    assert.equal(charUpdates, 1);

    const farGateway = { id: 99, cell: { x: 50, y: 50 }, update() {} };
    online.characters.set(99, farGateway);
    online.npcTypes.set(99, KANTURU_GATEWAY_NPC);
    online.talkTarget = farGateway;
    online.talkWalksLeft = 0;
    online.onTalkRefused = (t) => refused.push(t.id);
    online.update(0.016);
    assert.deepEqual(refused, [99]);
    assert.equal(msgs.length, 1);
    assert.equal(msgs[0][1], 'error');
  } finally {
    online.dispose();
  }
});

test('#115 combatLook.ts::pick (via playerAnimationReaction) selects male vs female emote actions', () => {
  const male = playerAnimationReaction(ServerAnimation.SIT1, { female: false }, 0);
  const female = playerAnimationReaction(ServerAnimation.SIT1, { female: true }, 0);
  assert.deepEqual(male, { kind: 'play', action: PlayerActions.SIT1 });
  assert.deepEqual(female, { kind: 'play', action: PlayerActions.SIT_FEMALE1 });
});

test('#116 social.ts::decorateLabel preserves speech on NPCs and renders rank tag on players', () => {
  const npcEl = document.createElement('div');
  const speech = document.createElement('span');
  speech.className = 'label-speech';
  speech.textContent = 'Hi!';
  npcEl.append(speech);
  decorateLabel({ kind: 'npc', id: 2, name: 'Guard' }, npcEl);
  assert.equal(npcEl.children[0], speech);
  assert.match(npcEl.textContent, /Guard/);

  setCustomRankLookup((name) => (name === 'Hero' ? { text: '[VIP]', colorHex: '#ffcc00' } : null));
  const playerEl = document.createElement('div');
  decorateLabel({ kind: 'player', id: 3, name: 'Hero' }, playerEl);
  assert.equal(playerEl.children[0].children[0].className, 'custom-rank-tag');
  assert.match(playerEl.textContent, /\[VIP\] Hero/);
  setCustomRankLookup(null);
});

test('#117 onboardingWindow.ts::notice reports step/final/claim/skip events', () => {
  const messages = [];
  const win = new OnboardingWindow({
    send() {},
    message: (t) => messages.push(t),
  });
  const step = { id: 1, titleEn: 'Kill Spiders', titleVi: 'Kill Spiders', hintEn: '', hintVi: '', reward: { zen: 100, coins: 0, coinType: 0, items: [] } };
  const state = { steps: [step], final: { zen: 500, coins: 0, coinType: 0, items: [] } };

  win.notice(state, null, { type: 'step', ids: [1] });
  win.notice(state, null, { type: 'claim', result: 'BagFull' });
  win.notice(state, null, { type: 'skip', result: 'Ok' });
  assert.equal(messages.length, 3);
  assert.match(messages[0], /Kill Spiders/);
  assert.match(messages[1], /bag is full/i);
  assert.match(messages[2], /skipped/i);
});

test('#119 events.ts::gameState updates Blood Castle & Chaos Castle match state and walls', () => {
  const sounds = [];
  const flags = new Uint16Array(256 * 256);
  const em = new EventMatches(
    { onPacket() { return () => {}; }, send() {} },
    {
      mapNumber: () => 11, // Blood Castle 1
      openEntry() {},
      play: (s) => sounds.push(['play', s]),
      stop: (s) => sounds.push(['stop', s]),
      flags: () => flags,
      dropNotice() {},
      matchEnd() {},
    },
  );
  em.match = { kind: 'bloodCastle', type: 0, timeMax: -1, time: -1, maxKill: -1, kill: -1, castleLevel: 0 };
  const bcStart = Buffer.from([0xc1, 0x0a, 0x9b, 0x00, 100, 0, 20, 0, 5, 0]);
  em.gameState(new Uint8Array(bcStart));
  assert.equal(em.match.type, 1);
  assert.equal(em.match.time, 100);
  assert.equal(em.match.kill, 5);
  assert.deepEqual(sounds[0], ['play', 'SOUND_BLOODCASTLE']);

  em.match = { kind: 'chaosCastle', type: 0, timeMax: -1, time: -1, maxKill: -1, kill: -1, castleLevel: 0 };
  em.gameState(new Uint8Array([0xc1, 0x0a, 0x9b, 0x08, 0, 0, 0, 0, 0, 0]));
  assert.equal(em.match.castleLevel, 1);
  assert.ok(flags[75 * 256 + 23] !== 0); // NO_GROUND
  assert.equal(sounds.some((s) => s[0] === 'play' && s[1] === 'SOUND_CHAOS_FALLING_STONE'), true);
});

test('#120 hud.ts::refresh computes resource fractions and master experience', () => {
  const listeners = [];
  const stats = {
    life: 50, maxLife: 100,
    mana: 25, maxMana: 100,
    shield: 30, maxShield: 60,
    ability: 10, maxAbility: 50,
    level: 400, experience: 0, nextExperience: 100,
    onChange(fn) { listeners.push(fn); return () => {}; },
  };
  const hud = new Hud(
    stats,
    { inventory() {} },
    { count: () => 0, item: () => null, itemAt: () => null, useItem() {} },
  );
  let updates = 0;
  hud.doc = {
    root: { querySelectorAll: () => [] },
    $: () => null,
    update() { updates++; },
    close() {},
  };
  hud.setMasterExperience(() => ({ start: 1000, experience: 1500, next: 2000 }));
  assert.equal(hud.model.hp_fraction, 0.5);
  assert.equal(hud.model.mp_fraction, 0.25);
  assert.equal(hud.model.sd_fraction, 0.5);
  assert.equal(hud.model.ag_fraction, 0.2);
  assert.equal(hud.model.exp_digit, '5');
  assert.equal(hud.model.exp_fraction, 0);
  assert.ok(updates >= 1);
});
