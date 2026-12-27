// i498: the rider stays seated for every skill on every mount (picture only).
// Table over all skills and classes: while mounted outside a safe zone no skill plays an on-foot pose;
// in a safe zone and on foot nothing changes. The own hero (skillCastPlan) and other players
// (skillAnimationAction, targeted and area, the same path the live view uses) are checked alike.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const game = path.resolve(__dirname, '../public/js/game');
const net = path.resolve(__dirname, '../public/js/net');
const { skillCastPlan, skillAnimationAction, riderAwareAction, SkillId } = await import(pathToFileURL(path.join(game, 'skillCast.js')).href);
const { PlayerActions: A, ServerAnimation } = await import(pathToFileURL(path.join(game, 'combatLook.js')).href);
const { Character } = await import(pathToFileURL(path.join(game, 'characters.js')).href);
const { Combat } = await import(pathToFileURL(path.join(game, 'combat.js')).href);
const { write } = await import(pathToFileURL(path.join(net, 'packets.js')).href);

Math.random = () => 0;

const MOUNTS = ['fenrir', 'uniria', 'dinorant', 'darkHorse'];
const CLASSES = [0, 1, 2, 3, 4, 5, 6];
const KEYS = ['hero', 'otherTargeted', 'otherArea'];

// Poses that are the same on foot and mounted because they are already riding poses:
// Rider skill (68, 69 flying), Earthshake on the Dark Horse (87), Fenrir Impale (99), Plasma Storm on Fenrir (102..105, Rage Fighter 262..265).
const ALREADY_RIDING = new Set([
  A.SKILL_RIDER, A.SKILL_RIDER_FLY, A.ATTACK_DARKHORSE, A.FENRIR_ATTACK_SPEAR,
  A.FENRIR_SKILL, A.FENRIR_SKILL_TWO_SWORD, A.FENRIR_SKILL_ONE_RIGHT, A.FENRIR_SKILL_ONE_LEFT,
  A.RAGE_FENRIR, A.RAGE_FENRIR_TWO_SWORD, A.RAGE_FENRIR_ONE_RIGHT, A.RAGE_FENRIR_ONE_LEFT,
]);

function ctxFor(cls, mount, safeZone, variant = {}) {
  const ctx = { mount, mounted: mount !== 'none', safeZone, ...variant };
  if (cls === 2) {
    if (variant.crossbow) ctx.rightHandKind = 'crossbow';
    else ctx.leftHandKind = 'bow';
  }
  else if (cls === 6) { ctx.rightHandKind = 'glove'; ctx.leftHandKind = 'glove'; }
  else if (variant.spear) { ctx.rightHandKind = 'spear'; }
  else { ctx.rightHandKind = 'sword'; ctx.leftHandKind = 'sword'; }
  return ctx;
}

function actions(skill, cls, mount, safeZone, variant = {}) {
  const ctx = ctxFor(cls, mount, safeZone, variant);
  const plan = skillCastPlan(skill, cls, ctx);
  return {
    hero: plan ? plan.heroAction : null,
    otherTargeted: skillAnimationAction(skill, cls, { ...ctx, own: false, via: 'targeted' }),
    otherArea: skillAnimationAction(skill, cls, { ...ctx, own: false, via: 'area' }),
    packet: plan ? plan.packet : null,
  };
}

test('rider skill table: no on-foot pose while mounted outside a safe zone', () => {
  let rows = 0, checks = 0;
  const bad = [];
  for (const [name, skill] of Object.entries(SkillId)) {
    for (const cls of CLASSES) {
      const foot = actions(skill, cls, 'none', false);
      if (foot.hero === null && foot.otherTargeted === null && foot.otherArea === null) continue;
      rows++;
      for (const mount of MOUNTS) {
        const ride = actions(skill, cls, mount, false);
        assert.equal(ride.packet, foot.packet, name + '/' + cls + ' ' + mount + ': packet kind unchanged');
        for (const key of KEYS) {
          const onFoot = foot[key];
          const mounted = ride[key];
          if (onFoot === null || mounted === null) continue;
          checks++;
          if (mounted === onFoot && !ALREADY_RIDING.has(onFoot)) {
            bad.push(name + '/' + cls + ' ' + mount + ' ' + key + ': on-foot pose ' + onFoot + ' while mounted');
          }
        }
      }
    }
  }
  assert.ok(rows > 200, 'table rows ' + rows);
  assert.deepEqual(bad, [], bad.join('\n'));
  console.log('rider table: ' + rows + ' skill/class rows, ' + checks + ' mounted action checks');
});

test('on foot and in a safe zone the riding rule changes nothing', () => {
  const poses = Object.values(A).filter((v) => typeof v === 'number');
  for (const pose of poses) {
    assert.equal(riderAwareAction(pose, { mount: 'none', safeZone: false }), pose);
    for (const mount of MOUNTS) {
      assert.equal(riderAwareAction(pose, { mount, safeZone: true }), pose, 'safe zone ' + mount + ' pose ' + pose);
      assert.equal(riderAwareAction(pose, { mount, mounted: true, safeZone: true }), pose);
    }
  }
  assert.equal(riderAwareAction(null, { mount: 'fenrir', safeZone: false }), null);
});

test('the skills Main named are seated on every mount, own hero and other players', () => {
  const seated = { fenrir: A.FENRIR_ATTACK_MAGIC, uniria: A.SKILL_RIDER, dinorant: A.SKILL_RIDER_FLY, darkHorse: A.ATTACK_RIDE_ATTACK_MAGIC };
  const named = [
    ['TWISTING_SLASH', 1], ['DEATHSTAB', 1], ['RAGEFUL_BLOW', 1],
    ['TELEPORT', 0], ['DEEPIMPACT', 2], ['MULTI_SHOT', 2],
    ['ALICE_CHAINLIGHTNING', 5], ['SUMMON_REQUIEM', 5], ['ALICE_DRAINLIFE', 5],
    ['BEAST_UPPERCUT', 6], ['CHAIN_DRIVE', 6], ['DRAGON_KICK', 6], ['DARK_SIDE', 6], ['DRAGON_ROAR', 6],
  ];
  for (const [name, cls] of named) {
    const skill = SkillId[name];
    assert.notEqual(skill, undefined, name);
    const foot = actions(skill, cls, 'none', false);
    for (const mount of MOUNTS) {
      const ride = actions(skill, cls, mount, false);
      for (const key of KEYS) {
        if (foot[key] === null || ride[key] === null) continue;
        assert.ok(ride[key] !== foot[key] || ALREADY_RIDING.has(ride[key]) || ride[key] === seated[mount], name + "/" + cls + " " + mount + " " + key + " " + ride[key]);
      }
      assert.ok(ride.hero !== null || ride.otherTargeted !== null || ride.otherArea !== null, name + ' plays an action');
    }
  }
  // Magic that already uses RIDE_SKILL (155) on Uniria/Dinorant keeps it.
  assert.equal(actions(SkillId.POISON, 0, 'uniria', false).hero, A.RIDE_SKILL);
  assert.equal(actions(SkillId.POISON, 0, 'dinorant', false).hero, A.RIDE_SKILL);
});

test('rider skill table covers crossbow, spear, wings, and flyingMap variants', () => {
  for (const variant of [
    { crossbow: true, wings: false, flyingMap: false },
    { spear: true, wings: false, flyingMap: false },
    { crossbow: false, wings: true, flyingMap: false },
    { crossbow: true, wings: true, flyingMap: true },
  ]) {
    for (const [name, skill] of Object.entries(SkillId)) {
      for (const cls of CLASSES) {
        const foot = actions(skill, cls, 'none', false, variant);
        if (foot.hero === null && foot.otherTargeted === null && foot.otherArea === null) continue;
        for (const mount of MOUNTS) {
          const ride = actions(skill, cls, mount, false, variant);
          for (const key of KEYS) {
            const onFoot = foot[key];
            const mounted = ride[key];
            if (onFoot === null || mounted === null) continue;
            assert.ok(mounted !== onFoot || ALREADY_RIDING.has(onFoot), `${name}/${cls} ${mount} ${key} ${JSON.stringify(variant)}: on-foot ${onFoot}`);
          }
        }
      }
    }
  }
});

test('Deep Impact (highBowAction) matches hero pose on Fenrir and falls back to on-foot in safe zone', () => {
  for (const crossbow of [false, true]) {
    for (const wings of [false, true]) {
      const variant = { crossbow, wings };
      const expectedFoot = crossbow ? (wings ? A.ATTACK_FLY_CROSSBOW_UP : A.ATTACK_CROSSBOW_UP) : (wings ? A.ATTACK_FLY_BOW_UP : A.ATTACK_BOW_UP);
      const expectedRide = crossbow ? A.ATTACK_RIDE_CROSSBOW_UP : A.ATTACK_RIDE_BOW_UP;

      // Outside safe zone: Fenrir uses 97 (FENRIR_ATTACK_MAGIC), Uniria/Dinorant use 134/135, Dark Horse uses 86.
      for (const [mount, expected] of [
        ['none', expectedFoot],
        ['fenrir', A.FENRIR_ATTACK_MAGIC],
        ['uniria', expectedRide],
        ['dinorant', expectedRide],
        ['darkHorse', A.ATTACK_RIDE_ATTACK_MAGIC],
      ]) {
        const act = actions(SkillId.DEEPIMPACT, 2, mount, false, variant);
        assert.equal(act.hero, expected, `hero DEEPIMPACT ${mount} ${JSON.stringify(variant)}`);
        assert.equal(act.otherTargeted, expected, `other DEEPIMPACT ${mount} ${JSON.stringify(variant)}`);
      }

      // Inside safe zone: every mount falls back to on-foot pose (no 134/135).
      for (const mount of ['none', ...MOUNTS]) {
        const act = actions(SkillId.DEEPIMPACT, 2, mount, true, variant);
        assert.equal(act.hero, expectedFoot, `safeZone hero DEEPIMPACT ${mount} ${JSON.stringify(variant)}`);
        assert.equal(act.otherTargeted, expectedFoot, `safeZone other DEEPIMPACT ${mount} ${JSON.stringify(variant)}`);
      }
    }
  }
});

test('Combat.animation (0x18): remote mounted Rage Fighter buffs (164/165) and BLOCKING (18) stay seated', () => {
  const dummyModel = () => ({
    group: new THREE.Group(),
    skeleton: { actions: Array.from({ length: 320 }, () => ({ numKeys: 10 })) },
    matrices: [],
    parts: [],
    pose() {},
    setLight() {},
    overlay() { return new THREE.Object3D(); },
    release() {},
  });
  const flags = new Uint8Array(256 * 256);
  flags[120 * 256 + 120] = 0x01; // safeZone cell at (120, 120); field cell at (130, 130)
  const world = { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags, mapNumber: 0 };

  const petOf = {
    none: null,
    fenrir: { group: 13, number: 37 },
    uniria: { group: 13, number: 2 },
    dinorant: { group: 13, number: 3 },
    darkHorse: { group: 13, number: 4 },
  };
  const seated = {
    fenrir: A.FENRIR_ATTACK_MAGIC,
    uniria: A.SKILL_RIDER,
    dinorant: A.SKILL_RIDER_FLY,
    darkHorse: A.ATTACK_RIDE_ATTACK_MAGIC,
  };

  for (const [anim, footAction] of [
    [ServerAnimation.RAGEBUFF_1, A.SKILL_ATT_UP_OURFORCES],
    [ServerAnimation.RAGEBUFF_2, A.SKILL_HP_UP_OURFORCES],
    [18, A.DEFENSE1],
  ]) {
    for (const [mount, pet] of Object.entries(petOf)) {
      for (const safeZone of [false, true]) {
        let onPacket = null;
        const hero = new Character({ id: 1, name: 'hero', model: dummyModel(), kind: 'player', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 6 });
        const remote = new Character({ id: 2, name: 'other', model: dummyModel(), kind: 'player', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 6 });
        remote.classIndex = anim === 18 ? 1 : 6;
        remote.equipment = pet ? { pet } : {};
        remote.placeAt(safeZone ? 120 : 130, safeZone ? 120 : 130);

        const online = {
          playerId: 1,
          hero,
          characters: new Map([[2, remote]]),
          world,
          cellNextTo: () => ({ x: 129, y: 130 }),
          walkTo: () => true,
        };
        const connection = {
          onPacket(fn) { onPacket = fn; return () => {}; },
          send() {},
        };
        const combat = new Combat(connection, online, { items: new Map() }, 0, {});
        onPacket(write('ServerToClient', 'ObjectAnimation', { ObjectId: 2, Direction: 1, Animation: anim, TargetId: 0 }));

        const expected = !safeZone && mount !== 'none' ? seated[mount] : footAction;
        assert.equal(remote.oneShot?.action ?? null, expected, `0x18 anim=${anim} mount=${mount} safeZone=${safeZone}`);
        combat.dispose();
      }
    }
  }
});

test('Main rulings: Iron Defense (521/524) & HNMO Vitality (702/717) play 155 on Uniria/Dinorant; Blood Howling keeps 68/69; Impale keeps 68/69/86/99', () => {
  // #6: Iron Defense (521, 524) and HNMO Vitality (702, 717) -> 155 on Uniria/Dinorant, 97 Fenrir, 86 Dark Horse, 67 on foot/safeZone.
  for (const [skill, cls] of [[SkillId.IRON_DEFENSE, 4], [SkillId.IRON_DEFENSE_STR, 4], [702, 1], [717, 4]]) {
    for (const [mount, expected] of [
      ['none', A.SKILL_VITALITY],
      ['uniria', A.RIDE_SKILL],
      ['dinorant', A.RIDE_SKILL],
      ['fenrir', A.FENRIR_ATTACK_MAGIC],
      ['darkHorse', A.ATTACK_RIDE_ATTACK_MAGIC],
    ]) {
      const act = actions(skill, cls, mount, false);
      assert.equal(act.hero, expected, `skill=${skill} cls=${cls} mount=${mount} hero`);
      assert.equal(act.otherTargeted, expected, `skill=${skill} cls=${cls} mount=${mount} otherTargeted`);
    }
    for (const mount of ['none', ...MOUNTS]) {
      const safe = actions(skill, cls, mount, true);
      assert.equal(safe.hero, A.SKILL_VITALITY, `safeZone skill=${skill} mount=${mount} hero`);
      assert.equal(safe.otherTargeted, A.SKILL_VITALITY, `safeZone skill=${skill} mount=${mount} otherTargeted`);
    }
  }

  // Blood Howling (565, 567) stays on 97/68/69/86 outside safeZone, 256 on foot/safeZone.
  for (const skill of [SkillId.BLOOD_HOWLING, SkillId.BLOOD_HOWLING_STR]) {
    for (const [mount, expected] of [
      ['none', A.SKILL_HP_UP_OURFORCES],
      ['fenrir', A.FENRIR_ATTACK_MAGIC],
      ['uniria', A.SKILL_RIDER],
      ['dinorant', A.SKILL_RIDER_FLY],
      ['darkHorse', A.ATTACK_RIDE_ATTACK_MAGIC],
    ]) {
      const act = actions(skill, 6, mount, false);
      assert.equal(act.hero, expected, `BLOOD_HOWLING ${skill} ${mount} hero`);
      assert.equal(act.otherTargeted, expected, `BLOOD_HOWLING ${skill} ${mount} otherTargeted`);
    }
  }

  // #4: Impale (47) keeps 68 Uniria, 69 Dinorant, 86 Dark Horse, 99 Fenrir, 70 on foot/safeZone.
  for (const [mount, expected] of [
    ['none', A.ATTACK_SKILL_SPEAR],
    ['uniria', A.SKILL_RIDER],
    ['dinorant', A.SKILL_RIDER_FLY],
    ['darkHorse', A.ATTACK_RIDE_ATTACK_MAGIC],
    ['fenrir', A.FENRIR_ATTACK_SPEAR],
  ]) {
    const act = actions(SkillId.IMPALE, 1, mount, false, { spear: true });
    assert.equal(act.hero, expected, `IMPALE ${mount} hero`);
    assert.equal(act.otherTargeted, expected, `IMPALE ${mount} otherTargeted`);
  }
});

test('safeZone fallback in strikeActionAnyZone and summonerAction', () => {
  for (const [skill, cls, onFoot] of [
    [SkillId.FIRE_SCREAM, 4, A.ATTACK_STRIKE],
    [SkillId.CHAOTIC_DISEIER, 4, A.ATTACK_STRIKE],
    [SkillId.ALICE_CHAINLIGHTNING, 5, A.SKILL_CHAIN_LIGHTNING],
    [SkillId.ALICE_DRAINLIFE, 5, A.SKILL_DRAIN_LIFE],
    [SkillId.ALICE_SLEEP, 5, A.SKILL_SLEEP],
    [SkillId.SUMMON_REQUIEM, 5, A.SKILL_SUMMON],
  ]) {
    const foot = actions(skill, cls, 'none', false);
    if (foot.hero !== null) assert.equal(foot.hero, onFoot, `foot hero ${skill}`);
    for (const mount of ['none', ...MOUNTS]) {
      const safe = actions(skill, cls, mount, true);
      assert.equal(safe.hero, foot.hero, `safeZone hero ${skill} ${mount}`);
      assert.equal(safe.otherTargeted, foot.otherTargeted, `safeZone otherTargeted ${skill} ${mount}`);
      assert.equal(safe.otherArea, foot.otherArea, `safeZone otherArea ${skill} ${mount}`);
    }
  }
});
