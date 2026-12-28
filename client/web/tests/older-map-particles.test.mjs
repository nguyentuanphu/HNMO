import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
await import(pathToFileURL(path.resolve(__dirname, '../public/js/render/effects/olderMapParticles.js')).href);
const { EXTRA_EFFECTS, EXTRA_JOINTS, EXTRA_PARTICLES } = await import(
  pathToFileURL(path.resolve(__dirname, '../public/js/render/effects/extraEffects.js')).href
);
const { DUST_TICKS } = await import(
  pathToFileURL(path.resolve(__dirname, '../public/js/render/effects/olderMapParticles.js')).href
);

function makeParticle(subType = 0) {
  return {
    live: true,
    subType,
    texture: 'smoke',
    lifeTime: 0,
    scale: 1,
    alpha: 1,
    rotation: 0,
    gravity: 0,
    frame: 0,
    position: new THREE.Vector3(100, 200, 300),
    startPosition: new THREE.Vector3(),
    velocity: new THREE.Vector3(),
    angle: new THREE.Vector3(),
    light: new THREE.Vector3(1, 1, 1),
    turningForce: new THREE.Vector3(),
  };
}

function makeJoint(subType = 8) {
  return {
    live: true,
    subType,
    lifeTime: 0,
    maxTails: 0,
    createTails: true,
    scale: 16,
    position: new THREE.Vector3(100, 200, 300),
    startPosition: new THREE.Vector3(),
    targetPosition: new THREE.Vector3(150, 250, 100),
    angle: new THREE.Vector3(),
    light: new THREE.Vector3(1, 1, 1),
  };
}

function makeEffect(subType = 0) {
  return {
    live: true,
    subType,
    lifeTime: 0,
    scale: 2,
    velocity: 0,
    kind: 0,
    animationFrame: 0,
    position: new THREE.Vector3(100, 200, 120),
    angle: new THREE.Vector3(),
    direction: new THREE.Vector3(),
    model: { skeleton: { actions: [{ numKeys: 10 }] } },
  };
}

test('olderMapParticles registers all expected particle, joint, and effect handlers', () => {
  for (const name of [
    'trueFire', 'trueBlue', 'mapSmoke', 'mapCloud', 'mapFall',
    'mapSpray', 'iceFlame', 'lowFlame', 'risingLight', 'bubble', 'ventSmoke', 'geyser',
  ]) {
    assert.ok(EXTRA_PARTICLES[name], `missing EXTRA_PARTICLES.${name}`);
  }
  assert.ok(EXTRA_JOINTS.mapBolt, 'missing EXTRA_JOINTS.mapBolt');
  assert.ok(EXTRA_EFFECTS.butterfly, 'missing EXTRA_EFFECTS.butterfly');
  assert.equal(DUST_TICKS, 300);
});

test('mapSmoke, mapFall, mapSpray, bubble, and ventSmoke reject unknown subTypes and initialize valid ones', () => {
  const sys = { time: 0 };
  assert.equal(EXTRA_PARTICLES.mapSmoke.init(makeParticle(999), 1, sys), false);
  assert.equal(EXTRA_PARTICLES.mapFall.init(makeParticle(999), 1, sys), false);
  assert.equal(EXTRA_PARTICLES.mapSpray.init(makeParticle(999), 1, sys), false);
  assert.equal(EXTRA_PARTICLES.bubble.init(makeParticle(1), 1, sys), false);
  assert.equal(EXTRA_PARTICLES.ventSmoke.init(makeParticle(999), 1, sys), false);

  // trueFire subType 5 vs non-5 lifeTime
  const fire5 = makeParticle(5);
  assert.equal(EXTRA_PARTICLES.trueFire.init(fire5, 1, sys), true);
  assert.equal(fire5.lifeTime, 20);
  const fireOther = makeParticle(0);
  assert.equal(EXTRA_PARTICLES.trueFire.init(fireOther, 1, sys), true);
  assert.equal(fireOther.lifeTime, 24);
  EXTRA_PARTICLES.trueFire.move(fireOther, sys);
  assert.equal(fireOther.position.z, 301);
  assert.ok(fireOther.scale < 1);

  // ventSmoke subType 6 uses DUST_TICKS and sways in move
  const dust = makeParticle(6);
  assert.equal(EXTRA_PARTICLES.ventSmoke.init(dust, 1, sys), true);
  assert.equal(dust.lifeTime, DUST_TICKS);
  dust.lifeTime = 10;
  EXTRA_PARTICLES.ventSmoke.move(dust, { time: 2500 });
  assert.ok(dust.light.x > 0 && dust.light.y > 0 && dust.light.z > 0);
});

test('mapCloud, bubble, and geyser handle boundary conditions and death checks', () => {
  const sys = { time: 0 };

  // mapCloud subType 21 fades in above 50 and fades out at/below 50
  const cloud = makeParticle(21);
  assert.equal(EXTRA_PARTICLES.mapCloud.init(cloud, 1, sys), true);
  assert.equal(EXTRA_PARTICLES.mapCloud.blend(cloud), 'glow');
  cloud.alpha = 0.5;
  cloud.lifeTime = 60;
  EXTRA_PARTICLES.mapCloud.move(cloud, sys);
  assert.ok(cloud.alpha > 0.5);
  cloud.lifeTime = 40;
  const beforeFade = cloud.alpha;
  EXTRA_PARTICLES.mapCloud.move(cloud, sys);
  assert.ok(cloud.alpha < beforeFade);

  // bubble subType 5 dies when z > 550, subType 0 stays alive above 550
  const b5 = makeParticle(5);
  assert.equal(EXTRA_PARTICLES.bubble.init(b5, 1, sys), true);
  b5.position.z = 560;
  EXTRA_PARTICLES.bubble.move(b5, sys);
  assert.equal(b5.live, false);

  const b0 = makeParticle(0);
  assert.equal(EXTRA_PARTICLES.bubble.init(b0, 1, sys), true);
  b0.position.z = 560;
  EXTRA_PARTICLES.bubble.move(b0, sys);
  assert.equal(b0.live, true);

  // geyser dies when light.x drops below 0.01
  const geyser = makeParticle(6);
  assert.equal(EXTRA_PARTICLES.geyser.init(geyser, 1, sys), true);
  geyser.light.set(0.01, 0.01, 0.01);
  EXTRA_PARTICLES.geyser.move(geyser, sys);
  assert.equal(geyser.live, false);
});

test('mapBolt and butterfly validate subTypes and emit tails/sprites', () => {
  assert.equal(EXTRA_JOINTS.mapBolt.init(makeJoint(99), {}), false);
  const bolt8 = makeJoint(8);
  assert.equal(EXTRA_JOINTS.mapBolt.init(bolt8, {}), true);
  assert.equal(bolt8.createTails, false);
  assert.equal(bolt8.maxTails, 50);
  assert.equal(bolt8.position.z, 1400);

  let tails = 0;
  EXTRA_JOINTS.mapBolt.move(bolt8, { layTail: () => { tails += 1; } });
  // (50 - 5) + 4 + 1 = 50 tails laid
  assert.equal(tails, 50);

  assert.equal(EXTRA_EFFECTS.butterfly.create(makeEffect(4), {}), false);
  const bf = makeEffect(3);
  assert.equal(EXTRA_EFFECTS.butterfly.create(bf, {}), true);
  assert.equal(bf.scale, 0.9);
  assert.equal(bf.lifeTime, 250);

  const sprites = [];
  EXTRA_EFFECTS.butterfly.sprites(bf, {
    createSprite: (type, pos, scale, light) => sprites.push({ type, pos, scale, light }),
  });
  assert.equal(sprites.length, 1);
  assert.equal(sprites[0].type, 'light');
  assert.ok(sprites[0].light.x > 0 && sprites[0].light.y > 0 && sprites[0].light.z > 0);
});
