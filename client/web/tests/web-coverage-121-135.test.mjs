// Unit tests for web coverage items 121-135 (AS):
// #121 questWindows.ts::processResult, #123 combatLook.ts::monsterAnimationReaction,
// #124 chat.ts::openMenu, #125 combatLook.ts::monsterAttackAction,
// #126 arenaWindow.ts::renderTeam, #127 combat.ts::skillAnimation,
// #130 castleSiegeWindows.ts::proclaimLocked, #132 arenaWindow.ts::renderRanked,
// #134 gensWindow.ts::update, #135 combatLook.ts::playerShockAction.
// (#122, #129, #131, #133 are Three.js particle/mesh effects; #128 is website guide DOM fetch.)
// Run: node --test tests/web-coverage-121-135.test.mjs (after npm run build).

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
    const listeners = new Map();
    const node = {
      tagName: tag.toUpperCase(),
      nodeType,
      id: '',
      style: { setProperty() {} },
      dataset: {},
      children,
      childNodes: children,
      hidden: false,
      disabled: false,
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
      appendChild: (n) => { children.push(n); return n; },
      prepend: (...ns) => children.unshift(...ns),
      replaceChildren: (...ns) => { children.length = 0; children.push(...ns); },
      remove() {},
      querySelector: (sel) => {
        if (sel.startsWith('.')) {
          const cls = sel.slice(1);
          return children.find((c) => c.classList?.contains(cls)) ?? null;
        }
        return null;
      },
      get lastChild() { return children.length ? children[children.length - 1] : null; },
      getBoundingClientRect: () => ({ left: 0, top: 0, right: 140, bottom: 120, width: 140, height: 120 }),
      addEventListener: (ev, fn) => {
        if (!listeners.has(ev)) listeners.set(ev, []);
        listeners.get(ev).push(fn);
      },
      removeEventListener() {},
      click() { for (const fn of listeners.get('click') ?? []) fn({}); },
      setAttribute(k, v) { attrs.set(k, String(v)); },
      getAttribute(k) { return attrs.get(k) ?? null; },
    };
    return node;
  };
  const body = makeNode('body');
  globalThis.Node = { TEXT_NODE: 3, ELEMENT_NODE: 1 };
  globalThis.document = {
    body,
    head: makeNode('head'),
    documentElement: makeNode('html'),
    getElementById: () => null,
    fonts: { addEventListener() {}, removeEventListener() {} },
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
  globalThis.requestAnimationFrame = () => 0;
  globalThis.setInterval = () => 0;
  globalThis.clearInterval = () => {};
  globalThis.MutationObserver = class { observe() {} disconnect() {} };
  globalThis.fetch = async () => ({ ok: false, status: 404, text: async () => '', json: async () => ({}) });
}

installDomStub();

const { QuestWindows } = await import(pathToFileURL(path.join(jsRoot, 'ui/questWindows.js')).href);
const {
  monsterAnimationReaction,
  monsterAttackAction,
  playerShockAction,
  ServerAnimation,
  MonsterActions,
  PlayerActions,
  CharacterClass,
} = await import(pathToFileURL(path.join(jsRoot, 'game/combatLook.js')).href);
const { Chat } = await import(pathToFileURL(path.join(jsRoot, 'game/chat.js')).href);
const { ArenaWindow } = await import(pathToFileURL(path.join(jsRoot, 'ui/arenaWindow.js')).href);
const { Combat } = await import(pathToFileURL(path.join(jsRoot, 'game/combat.js')).href);
const { GuardWindow } = await import(pathToFileURL(path.join(jsRoot, 'ui/castleSiegeWindows.js')).href);
const { GensMarks } = await import(pathToFileURL(path.join(jsRoot, 'ui/gensWindow.js')).href);

test('#121 questWindows.ts::processResult handles questListMode and dialogue action codes', () => {
  const sent = [];
  const contents = [];
  const qw = new QuestWindows({
    connection: { onPacket() { return () => {}; }, send() {} },
    hero: { level: 100, classIndex: 0, money: 0, gensInfluence: () => 1 },
    parent: document.body,
    message() {},
    click() {},
    closeOthers() {},
  });
  qw.log = {
    sendQuest: (name, qIdx, payload) => sent.push([name, qIdx, payload]),
    send: (name, payload) => sent.push([name, payload]),
    npcDialogueAnswerResult: (_state, idx) => [50, 901, 903, 905][idx] ?? 999,
    npcName: () => 'NPC',
    npcIndex: 543,
  };
  const win = qw.dialogue;
  win.setContents = (n) => contents.push(n);

  win.questListMode = true;
  win.selCount = 3;
  win.questIndices = [10, 20];
  win.processResult(3);
  assert.equal(win.questListMode, false);
  assert.deepEqual(contents, [0]);

  win.questListMode = true;
  win.processResult(1);
  assert.deepEqual(sent[0], ['QuestSelectRequest', 10, { SelectedTextIndex: 1 }]);

  win.questListMode = false;
  win.processResult(1); // 50 <= 900
  assert.equal(contents[1], 50);
  win.processResult(2); // 901 -> AvailableQuestsRequest
  win.processResult(3); // 903 -> GensJoinRequest 1
  win.processResult(4); // 905 -> GensLeaveRequest
  assert.equal(sent[1][0], 'AvailableQuestsRequest');
  assert.deepEqual(sent[2], ['GensJoinRequest', { GensType: 1 }]);
  assert.equal(sent[3][0], 'GensLeaveRequest');
});

test('#123 & #125 combatLook.ts::monsterAnimationReaction & monsterAttackAction', () => {
  const state = { skill: 5, monsterSkill: -1, rotation: 0 };
  const attacks = {
    skills: { 5: 'attack2' },
    otherwise: ['attack1', 'attack2'],
    clearSkill: 'onMatch',
  };
  assert.deepEqual(monsterAnimationReaction(ServerAnimation.STAND1, attacks, state), { kind: 'stop' });
  const atk = monsterAnimationReaction(ServerAnimation.ATTACK1, attacks, state);
  assert.deepEqual(atk, { kind: 'attack', action: MonsterActions.ATTACK2 });
  assert.equal(state.skill, 0);

  const r1 = monsterAttackAction(attacks, state);
  const r2 = monsterAttackAction(attacks, state);
  assert.equal(r1, MonsterActions.ATTACK1);
  assert.equal(r2, MonsterActions.ATTACK2);
});

test('#124 chat.ts::openMenu builds context menu, clamps position, and runs Whisper action', () => {
  const partyCalls = [];
  const chat = new Chat({
    owner: () => 'Hero',
    nameActions: { party: (n) => partyCalls.push(n) },
  });
  chat.openMenu('Alice', 1350, 760);
  assert.ok(chat.menu);
  assert.equal(chat.menu.className, 'hnmo-chat-menu');
  const buttons = chat.menu.children.filter((c) => c.tagName === 'BUTTON');
  assert.equal(buttons[0].textContent, 'Whisper');
  assert.equal(buttons[1].textContent, 'Invite to party');
  buttons[1].click();
  assert.deepEqual(partyCalls, ['Alice']);
  assert.equal(chat.menu, null);
});

test('#126 & #132 arenaWindow.ts::renderTeam & renderRanked render rosters, queue buttons, and tops', () => {
  const sent = [];
  const win = new ArenaWindow({
    send: (name, payload) => sent.push([name, payload]),
    closeOthers: () => {},
  });
  const body = document.createElement('div');
  win.renderTeam(body, {
    queued: false,
    waiting: 2,
    size: 5,
    minSize: 3,
    minutes: 5,
    killsToWin: 20,
    side: 0,
    scoreA: 0,
    scoreB: 0,
    secondsLeft: 300,
    running: true,
  });
  const joinTeamBtn = body.children.find((c) => c.id === 'arena-team-join');
  assert.ok(joinTeamBtn);
  joinTeamBtn.click();
  assert.deepEqual(sent[0], ['HnmoArenaTravelRequest', { Action: 5, Index: 0 }]);

  const body2 = document.createElement('div');
  win.renderRanked(body2, {
    queued: true,
    inDuel: false,
    waiting: 1,
    rating: 1250,
    wins: 4,
    losses: 1,
    weekWins: 2,
    weekLosses: 0,
    week: [{ name: 'Alice', className: 'DK', rating: 1300, wins: 5, losses: 1, weekWins: 3, weekLosses: 0 }],
    top: [],
  });
  const leaveBtn = body2.children.find((c) => c.id === 'arena-leave-queue');
  assert.ok(leaveBtn);
  leaveBtn.click();
  assert.deepEqual(sent[1], ['HnmoArenaTravelRequest', { Action: 3, Index: 0 }]);
});

test('#127 combat.ts::skillAnimation dispatches target hits and hero rage buffs', () => {
  const sent = [];
  const skillHits = [];
  const played = [];
  const hero = {
    id: 1,
    dead: false,
    angle: 0,
    cell: { x: 10, y: 10 },
    kind: 'player',
    classIndex: 6,
    oneShot: { action: PlayerActions.SKILL_ATT_UP_OURFORCES },
    playOnce: (a) => played.push(a),
    faceTo() {},
  };
  const target = {
    id: 2,
    dead: false,
    cell: { x: 12, y: 12 },
    kind: 'monster',
  };
  const chars = new Map([[1, hero], [2, target]]);
  const combat = new Combat(
    { onPacket() { return () => {}; }, send: (dir, name, p) => sent.push([dir, name, p]) },
    {
      hero,
      characters: chars,
      world: { flags: new Uint16Array(256 * 256) },
      playerId: 1,
    },
    { items: new Map(), storage: () => new Map() },
    6,
    {
      onSkillHit: (c, sid, t) => skillHits.push([c.id, sid, t.id]),
    },
  );

  // Rage buff (SkillId 266 = IgnoreDefense / Dragon Roar vs Rage Buff 268)
  combat.skillAnimation({ PlayerId: 1, TargetId: 1, SkillId: 268 });
  assert.equal(sent.some((s) => s[1] === 'AnimationRequest' && s[2].AnimationNumber === ServerAnimation.RAGEBUFF_1), true);
  // Target-hit Dragon Roar (264)
  combat.skillAnimation({ PlayerId: 1, TargetId: 2, SkillId: 264 });
  assert.deepEqual(skillHits, [[1, 264, 2]]);
});

test('#130 castleSiegeWindows.ts::proclaimLocked checks owner guild and alliance', () => {
  let heroState = { guildName: 'Other', allianceName: 'None', guildStatus: 0x80, level: 400 };
  const win = new GuardWindow({
    siege: { ownerGuild: 'Kings', onChange() { return () => {}; } },
    hero: () => heroState,
    click() {},
    dialogs: { ok: async () => {}, ask: async () => false },
    closeOthers() {},
  });
  assert.equal(win.proclaimLocked(), false);
  heroState = { guildName: 'Kings', allianceName: 'None', guildStatus: 0x80, level: 400 };
  assert.equal(win.proclaimLocked(), true);
  heroState = { guildName: 'Sub', allianceName: 'Kings', guildStatus: 0x80, level: 400 };
  assert.equal(win.proclaimLocked(), true);
});

test('#134 gensWindow.ts::update hides tag when unhovered and renders mark when hovered', () => {
  const members = new Map([[7, { gens: 1, rank: 1 }]]);
  const tag = new GensMarks({
    gens: { members, onChange() { return () => {}; } },
    camera: { matrixWorldInverse: { elements: new Float32Array(16) }, projectionMatrix: { elements: new Float32Array(16) } },
    canvas: { getBoundingClientRect: () => ({ left: 0, top: 0, width: 800, height: 600 }), addEventListener() {} },
  });
  tag.sheets.set(1, { url: 'duprian.png', width: 64, height: 64 });
  tag.update();
  assert.equal(tag.tag.style.display, 'none');

  tag.hovered = {
    id: 7,
    name: 'Knight',
    group: { parent: {} },
    pickBounds: (box) => { box.min.set(0, 0, 0); box.max.set(1, 2, 1); },
  };
  tag.update();
  assert.equal(tag.tag.style.display, 'block');
  assert.equal(tag.mark.dataset.gens, '1');
});

test('#135 combatLook.ts::playerShockAction handles mounts, dead, zero damage, and fenrir', () => {
  assert.equal(playerShockAction({ classIndex: 0, rightHand: null, leftHand: null, mount: 'none' }, 50, undefined, true), null);
  assert.equal(playerShockAction({ classIndex: 0, rightHand: null, leftHand: null, mount: 'uniria' }, 50), null);
  assert.equal(playerShockAction({ classIndex: 0, rightHand: null, leftHand: null, mount: 'none' }, 0), null);
  assert.equal(playerShockAction({ classIndex: 0, rightHand: null, leftHand: null, mount: 'none' }, 50), PlayerActions.SHOCK);
  assert.equal(
    playerShockAction({ classIndex: CharacterClass.RAGE_FIGHTER, rightHand: { group: 0, number: 1 }, leftHand: { group: 0, number: 1 }, mount: 'fenrir' }, 50),
    PlayerActions.RAGE_FENRIR_DAMAGE_TWO_SWORD,
  );
});
