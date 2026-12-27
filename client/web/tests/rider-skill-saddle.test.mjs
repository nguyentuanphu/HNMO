// i498: the rider stays seated for every skill on every mount (picture only).
// Table over all skills and classes: while mounted outside a safe zone no skill plays an on-foot pose;
// in a safe zone and on foot nothing changes. The own hero (skillCastPlan) and other players
// (skillAnimationAction, targeted and area, the same path the live view uses) are checked alike.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const game = path.resolve(__dirname, '../public/js/game');
const { skillCastPlan, skillAnimationAction, riderAwareAction, SkillId } = await import(pathToFileURL(path.join(game, 'skillCast.js')).href);
const { PlayerActions: A } = await import(pathToFileURL(path.join(game, 'combatLook.js')).href);

Math.random = () => 0;

const MOUNTS = ['fenrir', 'uniria', 'dinorant', 'darkHorse'];
const CLASSES = [0, 1, 2, 3, 4, 5, 6];
const KEYS = ['hero', 'otherTargeted', 'otherArea'];

// Poses that are the same on foot and mounted because they are already riding poses:
// Rider skill (68), Earthshake on the Dark Horse (87), Plasma Storm on Fenrir (103, 105, Rage Fighter 263).
const ALREADY_RIDING = new Set([A.SKILL_RIDER, A.ATTACK_DARKHORSE, A.FENRIR_SKILL_TWO_SWORD, A.FENRIR_SKILL_ONE_LEFT, A.RAGE_FENRIR_TWO_SWORD]);

function ctxFor(cls, mount, safeZone) {
  const ctx = { mount, mounted: mount !== 'none', safeZone };
  if (cls === 2) { ctx.leftHandKind = 'bow'; }
  else if (cls === 6) { ctx.rightHandKind = 'glove'; ctx.leftHandKind = 'glove'; }
  else { ctx.rightHandKind = 'sword'; ctx.leftHandKind = 'sword'; }
  return ctx;
}

function actions(skill, cls, mount, safeZone) {
  const ctx = ctxFor(cls, mount, safeZone);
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
