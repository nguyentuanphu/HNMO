// i498 findings 1 & 2:
// 1. Effects that gate on owner.currentAction() (Chain Drive, Dragon Kick, Dragon Roar, Dark Side dash/ghosts)
//    keep running to the on-foot action's keys while mounted, instead of stopping on tick 1 or at key 6.
// 2. Other players' Rage Fighter party buffs (RAGEBUFF_1/RAGEBUFF_2) and Blocking (SKILL_BLOCKING) via
//    ObjectAnimation stay seated on every mount outside a safe zone.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const dataDirectory = path.resolve(__dirname, '../../src/bin/Data');
const jsRoot = path.resolve(__dirname, '../public/js');
const load = (rel) => import(pathToFileURL(path.join(jsRoot, rel)).href);

globalThis.fetch = async (url) => {
  const match = /^\/data\/(.+)$/.exec(String(url));
  if (!match) return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
  try {
    const buf = await readFile(path.join(dataDirectory, match[1]));
    return { ok: true, status: 200, arrayBuffer: async () => buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength) };
  } catch {
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
  }
};

const { loadSkillData } = await load('game/skills.js');
const { Character } = await load('game/characters.js');
const { Combat } = await load('game/combat.js');
const { SkillId } = await load('game/skillCast.js');
const { CharacterClass, PlayerActions: A, ServerAnimation, SKILL_BLOCKING } = await load('game/combatLook.js');
const { ownerFromCharacter } = await load('render/effects/characterOwner.js');
const { EXTRA_EFFECTS } = await load('render/effects/extraEffects.js');
await load('render/effects/rageEffects.js');
await load('render/effects/rageStrikeEffects.js');
const { DarkSideDash } = await load('render/effects/darkSideDash.js');
const { DarkSideGhosts } = await load('game/darkSideGhosts.js');
const { write } = await load('net/packets.js');

await loadSkillData();

function playerModel() {
  // Match player.bmd key counts: seated poses have 7 keys while Rage skills have 10-15 keys.
  const actions = Array.from({ length: 320 }, (_, i) => {
    if (i === A.SKILL_RIDER || i === A.SKILL_RIDER_FLY || i === A.ATTACK_RIDE_ATTACK_MAGIC || i === A.FENRIR_ATTACK_MAGIC) return { numKeys: 7 };
    if (i === A.SKILL_GIANTSWING) return { numKeys: 15 };
    if (i === A.SKILL_DARKSIDE_READY) return { numKeys: 13 };
    if (i === A.SKILL_DRAGONKICK || i === A.SKILL_DRAGONLORE) return { numKeys: 10 };
    if (i === A.SKILL_FLAMESTRIKE) return { numKeys: 14 };
    return { numKeys: 12 };
  });
  return {
    group: new THREE.Group(),
    skeleton: { actions, bones: [] },
    matrices: Array.from({ length: 60 }, () => new THREE.Matrix4()),
    parts: [{ mesh: { material: new THREE.MeshBasicMaterial() } }],
    pose() {},
    setLight() {},
    overlay() { return new THREE.Object3D(); },
    release() {},
  };
}

function makeWorld(safeZone = false) {
  const flags = new Uint8Array(256 * 256);
  if (safeZone) flags.fill(1); // TerrainFlag.SAFEZONE
  return { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags, mapNumber: 0 };
}

function makeEffectSystem() {
  const createdEffects = [];
  const createdJoints = [];
  return {
    time: 0,
    createdEffects,
    createdJoints,
    createEffect(type, position, angle, light, subType, owner, scale, extras = {}) {
      const obj = { type, position: position.clone(), angle: angle.clone(), light: light.clone(), subType, owner, target: extras.target ?? null, lifeTime: 200, scale: scale ?? 1, callScale: scale ?? 1, distance: 0, startPosition: new THREE.Vector3(), velocity: 0, live: true };
      obj.self = obj;
      createdEffects.push(obj);
      return obj;
    },
    createJoint(type, position, target, angle, subType, owner, lifeTime) {
      createdJoints.push({ type, subType, lifeTime });
    },
    createParticle() {},
  };
}

function setupHero(pet, safeZone = false) {
  const world = makeWorld(safeZone);
  const hero = new Character({ id: 1, name: 'rf', model: playerModel(), kind: 'player', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 10 });
  hero.classIndex = CharacterClass.RAGE_FIGHTER;
  hero.equipment = { ...(pet ? { pet } : {}), rightHand: { group: 0, number: 32 } };
  hero.placeAt(120, 120);
  hero.group.visible = true;
  new THREE.Group().add(hero.group);
  const target = new Character({ id: 900, name: 'm', model: playerModel(), kind: 'monster', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 10 });
  target.placeAt(121, 120);
  target.group.visible = true;
  new THREE.Group().add(target.group);
  const items = new Map();
  if (pet) items.set(8, pet);
  items.set(0, { group: 0, number: 32 });
  const connection = { onPacket: () => () => {}, send() {} };
  const online = {
    playerId: 1, hero, characters: new Map([[900, target]]), world,
    cellNextTo: (c) => ({ x: c.x - 1, y: c.y }), walkTo: () => true,
  };
  const combat = new Combat(connection, online, { items }, CharacterClass.RAGE_FIGHTER, {});
  return { world, hero, target, combat };
}

test('Finding 1: mounted Chain Drive swordEffect runs to key 14 and emits key-6 then key-11 waves instead of ending on tick 1', () => {
  const { world, hero, target, combat } = setupHero({ group: 13, number: 4 }); // Dark Horse
  assert.equal(combat.cast(target, target.cell, SkillId.CHAIN_DRIVE), true);
  combat.update();
  combat.repeatSkill = null;
  assert.equal(hero.oneShot?.action, A.ATTACK_RIDE_ATTACK_MAGIC, 'visually plays seated pose');

  const owner = ownerFromCharacter(hero);
  const targetOwner = ownerFromCharacter(target);
  const system = makeEffectSystem();
  const effect = system.createEffect('swordEffect', owner.position, owner.angle, new THREE.Vector3(1, 1, 1), 0, owner, 1, { target: targetOwner });
  assert.equal(EXTRA_EFFECTS.swordEffect.create(effect, system), true);

  let wave6At = -1;
  let wave11At = -1;
  const dt = 0.04; // 1 tick = 25 fps, 10 kps -> 0.4 keys per tick
  for (let tick = 1; tick <= 40; tick++) {
    hero.update(dt, world);
    system.time += 40;
    if (effect.live) EXTRA_EFFECTS.swordEffect.move(effect, system);
    if (wave6At < 0 && system.createdEffects.some((e) => e.type === 'shockWave1')) wave6At = tick;
    if (wave11At < 0 && system.createdEffects.some((e) => e.type === 'shockWave2')) wave11At = tick;
    if (!effect.live) break;
  }
  assert.ok(wave6At > 1, `expected key-6 wave after tick 1, got tick ${wave6At}`);
  assert.ok(wave11At > wave6At, `expected key-11 wave after key-6 wave (6@${wave6At}, 11@${wave11At})`);
});

test('Finding 1: mounted Dragon Kick and Dragon Roar effects keep playing while seated pose plays', () => {
  for (const [skill, effectName, pet, expectedSubType] of [
    [SkillId.DRAGON_KICK, 'dragonKickDummy', { group: 13, number: 4 }, 0],
    [SkillId.DRAGON_ROAR, 'lava', { group: 13, number: 37 }, 0],
  ]) {
    const { world, hero, target, combat } = setupHero(pet);
    assert.equal(combat.cast(target, target.cell, skill), true);
    combat.update();
    combat.repeatSkill = null;
    assert.notEqual(hero.oneShot?.action, undefined);

    const owner = ownerFromCharacter(hero);
    const targetOwner = ownerFromCharacter(target);
    const system = makeEffectSystem();
    const effect = system.createEffect(effectName, owner.position, owner.angle, new THREE.Vector3(1, 1, 1), expectedSubType, owner, 1, { target: targetOwner });
    assert.equal(EXTRA_EFFECTS[effectName].create(effect, system), true);

    let aliveTicks = 0;
    for (let tick = 1; tick <= 25; tick++) {
      hero.update(0.04, world);
      system.time += 40;
      if (EXTRA_EFFECTS[effectName].move(effect, system)) aliveTicks++;
      else break;
    }
    assert.ok(aliveTicks >= 15, `${effectName} should keep playing through on-foot keys, lasted ${aliveTicks} ticks`);
  }
});

test('Finding 1: mounted Dark Side keeps DarkSideDash drawing/ticking and DarkSideGhosts fading past seated pose', () => {
  const { world, hero, target, combat } = setupHero({ group: 13, number: 3 }); // Dinorant
  assert.equal(combat.cast(target, target.cell, SkillId.DARK_SIDE), true);
  combat.update();
  combat.repeatSkill = null;
  assert.equal(hero.oneShot?.action, A.SKILL_RIDER_FLY);

  const system = makeEffectSystem();
  const dash = new DarkSideDash(system, ownerFromCharacter(hero));
  dash.mainTarget = ownerFromCharacter(target);
  dash.setTargets([900, 10000, 10000, 10000, 10000], (id) => (id === 900 ? ownerFromCharacter(target) : null));
  dash.attackTime = 1;

  const ghosts = new DarkSideGhosts(new THREE.Group());
  ghosts.prepare(hero);

  let drawingTicks = 0;
  for (let tick = 1; tick <= 35; tick++) {
    hero.update(0.04, world);
    dash.tick();
    ghosts.show(hero, dash.placements);
    if (dash.drawing) drawingTicks++;
  }
  assert.ok(drawingTicks >= 20, `DarkSideDash.drawing should stay active through DARKSIDE_READY (got ${drawingTicks} ticks)`);
});

test('Finding 2: other players ObjectAnimation RAGEBUFF_1, RAGEBUFF_2, and SKILL_BLOCKING stay seated when mounted', () => {
  const mounts = [
    ['fenrir', { group: 13, number: 37 }, A.FENRIR_ATTACK_MAGIC],
    ['uniria', { group: 13, number: 2 }, A.SKILL_RIDER],
    ['dinorant', { group: 13, number: 3 }, A.SKILL_RIDER_FLY],
    ['darkHorse', { group: 13, number: 4 }, A.ATTACK_RIDE_ATTACK_MAGIC],
  ];
  const world = makeWorld(false);
  const hero = new Character({ id: 1, name: 'hero', model: playerModel(), kind: 'player', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 10 });
  hero.placeAt(100, 100);
  const other = new Character({ id: 2, name: 'other', model: playerModel(), kind: 'player', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 10 });
  other.classIndex = CharacterClass.RAGE_FIGHTER;
  other.placeAt(102, 100);

  let handler;
  const connection = { onPacket: (fn) => { handler = fn; return () => {}; }, send() {} };
  const online = { playerId: 1, hero, characters: new Map([[2, other]]), world, cellNextTo: (c) => c, walkTo: () => true };
  new Combat(connection, online, { items: new Map() }, CharacterClass.DARK_KNIGHT, {});

  const cases = [
    [ServerAnimation.RAGEBUFF_1, A.SKILL_ATT_UP_OURFORCES],
    [ServerAnimation.RAGEBUFF_2, A.SKILL_HP_UP_OURFORCES],
    [SKILL_BLOCKING, A.DEFENSE1],
  ];

  for (const [mountName, pet, expectedSeated] of mounts) {
    other.equipment = { pet };
    other.placeAt(102, 100);
    for (const [anim, expectedOnFoot] of cases) {
      const pkt = write('ServerToClient', 'ObjectAnimation', { ObjectId: 2, Direction: 0, Animation: anim, TargetId: 0 });
      handler(pkt);
      assert.equal(other.oneShot?.action, expectedSeated, `${mountName} anim ${anim} plays seated pose ${expectedSeated}`);
      assert.equal(ownerFromCharacter(other).currentAction?.(), expectedOnFoot, `${mountName} anim ${anim} keeps effect currentAction ${expectedOnFoot}`);
    }
    // Non-skill emotes keep their own pose even while mounted.
    handler(write('ServerToClient', 'ObjectAnimation', { ObjectId: 2, Direction: 0, Animation: ServerAnimation.PROVOCATION, TargetId: 0 }));
    assert.equal(other.oneShot?.action, A.PROVOCATION, `${mountName} emote stays PROVOCATION`);
  }

  // On foot and in safe zone keep the original on-foot actions.
  other.equipment = {};
  handler(write('ServerToClient', 'ObjectAnimation', { ObjectId: 2, Direction: 0, Animation: ServerAnimation.RAGEBUFF_1, TargetId: 0 }));
  assert.equal(other.oneShot?.action, A.SKILL_ATT_UP_OURFORCES, 'on foot keeps SKILL_ATT_UP_OURFORCES');

  world.flags.fill(1);
  other.equipment = { pet: { group: 13, number: 4 } };
  handler(write('ServerToClient', 'ObjectAnimation', { ObjectId: 2, Direction: 0, Animation: SKILL_BLOCKING, TargetId: 0 }));
  assert.equal(other.oneShot?.action, A.DEFENSE1, 'safe zone keeps DEFENSE1');
});

test('Finding 1: other mounted player AreaSkillAnimation Flame Strike / Dragon Roar keeps seated pose and effect action, and walk/interrupt clears skillPose', () => {
  const world = makeWorld(false);
  const hero = new Character({ id: 1, name: 'hero', model: playerModel(), kind: 'player', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 10 });
  hero.placeAt(100, 100);
  const caster = new Character({ id: 3, name: 'mg', model: playerModel(), kind: 'player', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 10 });
  caster.classIndex = CharacterClass.MAGIC_GLADIATOR;
  caster.equipment = { pet: { group: 13, number: 4 } }; // Dark Horse
  caster.placeAt(102, 100);

  let handler;
  const connection = { onPacket: (fn) => { handler = fn; return () => {}; }, send() {} };
  const online = { playerId: 1, hero, characters: new Map([[3, caster]]), world, cellNextTo: (c) => c, walkTo: () => true };
  new Combat(connection, online, { items: new Map() }, CharacterClass.DARK_KNIGHT, {});

  handler(write('ServerToClient', 'AreaSkillAnimation', { SkillId: SkillId.FLAME_STRIKE, PlayerId: 3, PointX: 103, PointY: 100, Rotation: 0 }));
  assert.equal(caster.oneShot?.action, A.ATTACK_RIDE_ATTACK_MAGIC);
  assert.equal(ownerFromCharacter(caster).currentAction?.(), A.SKILL_FLAMESTRIKE);

  // Finish the 7-key seated pose while Flame Strike (14 keys) continues, then start walking -> skillPose clears.
  for (let i = 0; i < 16; i++) caster.update(0.04, world);
  assert.equal(caster.oneShot, null);
  assert.equal(ownerFromCharacter(caster).currentAction?.(), A.SKILL_FLAMESTRIKE);
  caster.walk([{ x: 103, y: 100 }]);
  caster.update(0.04, world);
  assert.equal(caster.skillPose, null);

  // New playOnce overrides skillPose.
  caster.path = [];
  caster.playOnce(A.ATTACK_RIDE_ATTACK_MAGIC, undefined, false, A.SKILL_FLAMESTRIKE);
  assert.equal(caster.skillPose?.action, A.SKILL_FLAMESTRIKE);
  caster.playOnce(A.DAMAGE1);
  assert.equal(caster.skillPose, null);
});
