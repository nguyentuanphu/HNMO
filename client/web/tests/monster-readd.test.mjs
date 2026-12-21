import test, { afterEach } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { OnlineWorld } from '../public/js/game/online.js';
import { Character } from '../public/js/game/characters.js';
import { Combat } from '../public/js/game/combat.js';

// A monster the server takes out of view and adds again moments later under the same id (its view handover) is drawn
// from where it was shown and eases to its cell. Only the drawing: position, cell and path, which combat, chase and every
// packet use, are the server's from the first frame. Real Character (placeAt, walkStraightTo, advance, update) with a
// minimal model; OnlineWorld fed real packets for the scope changes.

const SCALE = 100;
const centre = (cell) => (cell + 0.5) * SCALE;
const outOfScope = (...ids) => new Uint8Array([0xc1, 4 + ids.length * 2, 0x14, ids.length, ...ids.flatMap((id) => [id >> 8, id & 0xff])]);
const world = { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags: new Uint8Array(256 * 256), mapNumber: 0 };

let released = 0;
function model() {
  return { group: new THREE.Group(), skeleton: { actions: [] }, matrices: [], parts: [], pose() {}, setLight() {}, overlay() { return new THREE.Object3D(); }, release() { released++; } };
}
function monster(id, kind = 'monster') {
  return new Character({ id, name: `m${id}`, model: model(), kind, actions: { stop: 0, walk: 2 }, keysPerSecond: () => 6 });
}

const worlds = [];
afterEach(() => { for (const w of worlds.splice(0)) clearInterval(w.pingTimer); });

function newWorld() {
  let listener = null;
  const sent = [];
  const connection = { onPacket(fn) { listener = fn; return () => {}; }, send(group, name, fields) { sent.push({ name, fields }); } };
  const hero = monster(100, 'player');
  hero.placeAt(120, 130);
  const online = new OnlineWorld({ connection, root: new THREE.Group(), world, hero, playerId: 100 });
  worlds.push(online);
  return { online, hero, sent, connection, send: (bytes) => listener(bytes) };
}

const placement = (x, y, tx = x, ty = y) => ({ x, y, targetX: tx, targetY: ty, rotation: 0 });

/** Shows a monster at `cell`, takes it out of view, adds it again with `again`; returns the new Character. */
async function readd(env, { cell = [130, 130], again, type = 7, againType = type, kind = 'monster', dead = false }) {
  const { online, send } = env;
  online.npcTypes.set(541, type);
  await online.spawn(541, async () => monster(541, kind), placement(...cell));
  const before = online.characters.get(541);
  before.dead = dead;
  send(outOfScope(0x8000 | 541));
  online.npcTypes.set(541, againType);
  await online.spawn(541, async () => monster(541, kind), again);
  return online.characters.get(541);
}

/** The gameplay state the rest of the client reads. */
const gameplay = (c) => ({ cell: { ...c.cell }, x: +c.position.x.toFixed(3), y: +c.position.y.toFixed(3), path: c.path.map((p) => ({ ...p })) });

test('positive control: the drawing starts where it was shown and eases in; gameplay state matches no easing at every tick', async () => {
  const eased = await readd(newWorld(), { again: placement(131, 130, 133, 130) });
  const plain = monster(541); // the same packets without any remembered look
  plain.placeAt(131, 130); plain.walkStraightTo(133, 130);
  assert.deepEqual(gameplay(eased), gameplay(plain), 'first frame');
  assert.ok(Math.abs(eased.group.position.x - centre(130)) < 1e-6, `drawn where it was shown: ${eased.group.position.x}`);
  for (const dt of [1 / 60, 1 / 60, 0.1, 0.5, 1 / 60, 0.2]) { // a long frame in between
    eased.update(dt, world); plain.update(dt, world);
    assert.deepEqual(gameplay(eased), gameplay(plain), `after dt ${dt}`);
  }
  assert.ok(Math.abs(eased.group.position.x - eased.position.x) < 1e-6, 'eased in within 0.35 s');
});

test('the audit fixture snaps: shown at 130, server current 160, target 133 (30 cells from the current cell)', async () => {
  const c = await readd(newWorld(), { again: placement(160, 130, 133, 130) });
  assert.equal(c.group.position.x, c.position.x);
  assert.deepEqual(c.cell, { x: 160, y: 130 });
});

test('the bound is 3 cells, in world units, from the centre of the server current cell (straight and diagonal)', async () => {
  const within = await readd(newWorld(), { again: placement(133, 130) }); // exactly 300 units
  assert.ok(Math.abs(within.group.position.x - centre(130)) < 1e-6, '300 units eases');
  const beyond = await readd(newWorld(), { again: placement(133, 131) }); // hypot(300, 100) > 300
  assert.equal(beyond.group.position.x, beyond.position.x, 'beyond 300 units snaps');
  const diagonal = await readd(newWorld(), { again: placement(132, 132) }); // 283 units
  assert.notEqual(diagonal.group.position.x, diagonal.position.x, 'a 2-cell diagonal eases');
});

test('another type, a player, a monster that was dead, or a late add snap', async () => {
  for (const [label, options] of [['type', { againType: 8 }], ['player', { kind: 'player' }], ['dead', { dead: true }]]) {
    const c = await readd(newWorld(), { again: placement(131, 130), ...options });
    assert.equal(c.group.position.x, c.position.x, label);
  }
  const env = newWorld();
  const now = performance.now;
  try {
    env.online.npcTypes.set(541, 7);
    await env.online.spawn(541, async () => monster(541), placement(130, 130));
    env.send(outOfScope(0x8000 | 541));
    const t = now.call(performance);
    performance.now = () => t + 2100;
    await env.online.spawn(541, async () => monster(541), placement(131, 130));
    const c = env.online.characters.get(541);
    assert.equal(c.group.position.x, c.position.x, 'after the 2 s window');
  } finally { performance.now = now; }
});

test('a move while loading or while easing is a snap', async () => {
  const env = newWorld();
  env.online.npcTypes.set(541, 7);
  await env.online.spawn(541, async () => monster(541), placement(130, 130));
  env.send(outOfScope(0x8000 | 541));
  let finish;
  const adding = env.online.spawn(541, () => new Promise((resolve) => { finish = resolve; }), placement(131, 130));
  env.online.moved({ ObjectId: 541, PositionX: 131, PositionY: 131 });
  finish(monster(541));
  await adding;
  const c = env.online.characters.get(541);
  assert.equal(c.group.position.x, c.position.x, 'moved while loading');

  const easing = await readd(newWorld(), { again: placement(131, 130) });
  assert.notEqual(easing.group.position.x, easing.position.x);
  easing.placeAt(140, 130); easing.update(0, world);
  assert.equal(easing.group.position.x, easing.position.x, 'placeAt mid-blend');
});

function combatOf(env) {
  const connection = { send: (group, name, fields) => env.sent.push({ name, fields }), onPacket: () => () => {} };
  return new Combat(connection, env.online, { items: new Map() }, 0, {});
}

test('combat sees the server cell: chase and hit decisions are those of the same packets without easing', async () => {
  const run = async (remember) => {
    const env = newWorld();
    env.hero.placeAt(130, 130); // next to where the monster was shown, 4 cells from where the server has it now
    env.online.npcTypes.set(541, 7);
    await env.online.spawn(541, async () => monster(541), placement(remember ? 131 : 133, 130));
    if (remember) {
      env.send(outOfScope(0x8000 | 541));
      env.online.npcTypes.set(541, 7); // as addNpcs does before it adds
      await env.online.spawn(541, async () => monster(541), placement(133, 130));
    }
    const target = env.online.characters.get(541);
    const walks = [];
    env.online.walkTo = (cell) => { walks.push(cell); return true; };
    const combat = combatOf(env);
    combat.attack(target);
    combat.update();
    return { walks, hits: env.sent.filter((p) => p.name === 'HitRequest').length, drawnX: target.group.position.x };
  };
  const eased = await run(true), plain = await run(false);
  assert.notEqual(eased.drawnX, plain.drawnX, 'the drawing differs');
  assert.deepEqual({ walks: eased.walks, hits: eased.hits }, { walks: plain.walks, hits: plain.hits }, 'the decisions do not');
});

test('a monster added again under its id is a new target: the old one is dropped by combat', async () => {
  const env = newWorld();
  env.hero.placeAt(130, 130);
  env.online.npcTypes.set(541, 7);
  await env.online.spawn(541, async () => monster(541), placement(131, 130));
  const old = env.online.characters.get(541);
  const combat = combatOf(env);
  combat.attack(old);
  env.send(outOfScope(0x8000 | 541));
  await env.online.spawn(541, async () => monster(541), placement(131, 130));
  assert.notEqual(env.online.characters.get(541), old);
  const before = env.sent.length;
  combat.update();
  assert.equal(env.sent.slice(before).filter((p) => p.name === 'HitRequest').length, 0, 'no hit at the old instance');
});

test('loading races: only the add that owns the id shows; the others release their model once', async () => {
  const env = newWorld();
  env.online.npcTypes.set(541, 7);
  let finishA, finishB;
  const a = env.online.spawn(541, () => new Promise((r) => { finishA = r; }), placement(130, 130));
  env.send(outOfScope(0x8000 | 541));
  const b = env.online.spawn(541, () => new Promise((r) => { finishB = r; }), placement(150, 150));
  const modelA = monster(541), modelB = monster(541);
  released = 0;
  finishA(modelA); await a; // A resolves after B started: not shown, released, B's pending untouched
  assert.equal(env.online.characters.get(541), undefined);
  assert.ok(env.online.pending.has(541), 'B still pending');
  finishB(modelB); await b;
  assert.equal(env.online.characters.get(541), modelB);
  assert.deepEqual(modelB.cell, { x: 150, y: 150 });
  assert.equal(released, 1, 'A released once');

  for (const end of ['clear', 'dispose']) {
    const e = newWorld();
    let finish;
    const pending = e.online.spawn(9, () => new Promise((r) => { finish = r; }), placement(10, 10));
    if (end === 'clear') e.online.clearCharacters(); else e.online.dispose();
    released = 0;
    finish(monster(9)); await pending;
    assert.equal(e.online.characters.size, 0, end);
    assert.equal(released, 1, `${end}: released once`);
    assert.equal(e.online.pending.size, 0, end);
  }
});

test('the remembered looks stay under their cap and expire as new ones come', async () => {
  const env = newWorld();
  for (let id = 1; id <= 200; id++) {
    env.online.npcTypes.set(id, 7);
    await env.online.spawn(id, async () => monster(id), placement(10 + (id % 100), 10));
    env.send(outOfScope(0x8000 | id));
  }
  assert.ok(env.online.lastShown.size <= 64, `size ${env.online.lastShown.size}`);
  const now = performance.now;
  try {
    const t = now.call(performance);
    performance.now = () => t + 5000;
    env.online.npcTypes.set(500, 7);
    await env.online.spawn(500, async () => monster(500), placement(5, 5));
    env.send(outOfScope(0x8000 | 500));
    assert.equal(env.online.lastShown.size, 1, 'the expired entries were dropped');
  } finally { performance.now = now; }
});

const objectGotKilled = (killedId, killerId) => new Uint8Array([
  0xc1, 9, 0x17, killedId >> 8, killedId & 0xff, 0, 0, killerId >> 8, killerId & 0xff,
]);

test('a dead monster whose id is reused without OutOfScope is evicted, released, and replaced', async () => {
  const env = newWorld();
  const effectCalls = [];
  env.online.onEffects = (id, effects) => effectCalls.push({ id, effects });
  const combat = combatOf(env);

  env.online.npcTypes.set(541, 43);
  await env.online.spawn(541, async () => {
    const c = monster(541);
    c.monsterNumber = 43;
    return c;
  }, placement(192, 129));
  const dead = env.online.characters.get(541);
  assert.equal(dead.monsterNumber, 43);
  assert.equal(dead.group.parent, env.online.root);

  // Server kills the monster and skips OutOfScope (inactive object), then recycles id 541 for monster 78.
  combat.handle(objectGotKilled(541, env.online.playerId));
  assert.equal(dead.dead, true);
  assert.equal(env.online.characters.get(541), dead);

  released = 0;
  env.online.npcTypes.set(541, 78);
  await env.online.spawn(541, async () => {
    const c = monster(541);
    c.monsterNumber = 78;
    return c;
  }, placement(192, 129));

  const replacement = env.online.characters.get(541);
  assert.notEqual(replacement, dead);
  assert.equal(replacement.dead, false);
  assert.equal(replacement.monsterNumber, 78);
  assert.equal(env.online.npcTypes.get(541), 78);
  assert.equal(dead.group.parent, null, 'dead group detached from scene');
  assert.equal(replacement.group.parent, env.online.root, 'replacement group attached to scene');
  assert.equal(released, 1, 'dead model released once');
  assert.deepEqual(effectCalls, [{ id: 541, effects: null }]);
  assert.equal(env.online.pending.size, 0);
});

test('spawn still guards live entities, playerId, and pending spawns; addPlayer preserves new effects after evicting dead', async () => {
  const env = newWorld();
  const effectCalls = [];
  env.online.onEffects = (id, effects) => effectCalls.push({ id, effects });

  // Live entity is not evicted.
  await env.online.spawn(542, async () => monster(542), placement(10, 10));
  const live = env.online.characters.get(542);
  let called = 0;
  released = 0;
  await env.online.spawn(542, async () => { called++; return monster(542); }, placement(11, 11));
  assert.equal(called, 0);
  assert.equal(released, 0);
  assert.equal(env.online.characters.get(542), live);
  assert.equal(live.group.parent, env.online.root);

  // Hero playerId and in-flight spawns are still ignored.
  await env.online.spawn(env.online.playerId, async () => { called++; return monster(env.online.playerId, 'player'); }, placement(12, 12));
  assert.equal(called, 0);

  let finish;
  const first = env.online.spawn(543, () => new Promise((r) => { finish = r; }), placement(20, 20));
  await env.online.spawn(543, async () => { called++; return monster(543); }, placement(21, 21));
  assert.equal(called, 0);
  finish(monster(543));
  await first;

  // addPlayer reusing a dead monster id clears stale npcType and dead effects before setting new player effects.
  env.online.npcTypes.set(544, 43);
  await env.online.spawn(544, async () => monster(544), placement(30, 30));
  const dead = env.online.characters.get(544);
  dead.dead = true;
  released = 0;
  const appearance = new Uint8Array(29);
  appearance[27] = 1;
  appearance[28] = 7;
  let pendingAdd;
  const origSpawn = env.online.spawn;
  env.online.spawn = function spawnStub(id, _create, p) {
    pendingAdd = OnlineWorld.prototype.spawn.call(this, id, async () => monster(id, 'player'), p);
    return pendingAdd;
  };
  try {
    env.online.addPlayer({
      Id: 544, Name: 'Hero2', CurrentPositionX: 30, CurrentPositionY: 30,
      TargetPositionX: 30, TargetPositionY: 30, Rotation: 0, AppearanceAndEffects: appearance,
    });
  } finally {
    env.online.spawn = origSpawn;
  }
  await pendingAdd;
  assert.equal(env.online.npcTypes.has(544), false);
  assert.equal(dead.group.parent, null);
  assert.equal(released, 1);
  assert.equal(env.online.characters.get(544)?.kind, 'player');
  assert.deepEqual(effectCalls, [{ id: 544, effects: null }, { id: 544, effects: [7] }]);

  // Colliding addPlayer on a live NPC preserves npcTypes and effects without spawning.
  effectCalls.length = 0;
  env.online.npcTypes.set(542, 43);
  let spawnCalls = 0;
  env.online.spawn = () => { spawnCalls++; return Promise.resolve(); };
  try {
    env.online.addPlayer({
      Id: 542, Name: 'CollideNpc', CurrentPositionX: 10, CurrentPositionY: 10,
      TargetPositionX: 10, TargetPositionY: 10, Rotation: 0, AppearanceAndEffects: appearance,
    });
    assert.equal(spawnCalls, 0);
    assert.equal(env.online.npcTypes.get(542), 43);
    assert.deepEqual(effectCalls, []);

    // Colliding addPlayer on playerId leaves npcTypes and effects untouched.
    env.online.addPlayer({
      Id: env.online.playerId, Name: 'Self', CurrentPositionX: 10, CurrentPositionY: 10,
      TargetPositionX: 10, TargetPositionY: 10, Rotation: 0, AppearanceAndEffects: appearance,
    });
    assert.equal(spawnCalls, 0);
    assert.deepEqual(effectCalls, []);

    // Colliding addPlayer on an in-flight pending NPC spawn preserves npcTypes and effects.
    let finishPendingNpc;
    env.online.spawn = origSpawn;
    env.online.npcTypes.set(545, 78);
    const pendingNpc = env.online.spawn(545, () => new Promise((r) => { finishPendingNpc = r; }), placement(40, 40));
    env.online.spawn = () => { spawnCalls++; return Promise.resolve(); };
    env.online.addPlayer({
      Id: 545, Name: 'CollidePending', CurrentPositionX: 40, CurrentPositionY: 40,
      TargetPositionX: 40, TargetPositionY: 40, Rotation: 0, AppearanceAndEffects: appearance,
    });
    assert.equal(spawnCalls, 0);
    assert.equal(env.online.npcTypes.get(545), 78);
    assert.deepEqual(effectCalls, []);
    finishPendingNpc(monster(545));
    await pendingNpc;

    // Colliding addPlayer on a live player refreshes effects without re-spawning.
    const refreshed = new Uint8Array(29);
    refreshed[27] = 1;
    refreshed[28] = 9;
    env.online.addPlayer({
      Id: 544, Name: 'Hero2', CurrentPositionX: 30, CurrentPositionY: 30,
      TargetPositionX: 30, TargetPositionY: 30, Rotation: 0, AppearanceAndEffects: refreshed,
    });
    assert.equal(spawnCalls, 0);
    assert.deepEqual(effectCalls, [{ id: 544, effects: [9] }]);
  } finally {
    env.online.spawn = origSpawn;
  }
});
