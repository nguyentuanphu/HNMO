// Verifies Chain Drive's swordEffect still emits the key-6 wave (shockWave1, wolfHeadEffect2, damage1)
// when a slow frame steps hero.update past the end of PLAYER_SKILL_GIANTSWING (249) back to idle before
// effects.update runs (CI slow-frame regression for skill-effects-cast.spec.ts:64).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const effectsBase = path.resolve(__dirname, '../public/js/render/effects');

const { EXTRA_EFFECTS } = await import(pathToFileURL(path.join(effectsBase, 'extraEffects.js')).href);
await import(pathToFileURL(path.join(effectsBase, 'rageStrikeEffects.js')).href);

function actor(action, frame = 0, { live = true, present = true } = {}) {
  return {
    position: new THREE.Vector3(1000, 1000, 0),
    angle: new THREE.Vector3(0, 0, 0),
    light: new THREE.Vector3(1, 1, 1),
    isLive: () => live,
    isPresent: () => present,
    currentAction: () => action,
    animationFrame: () => frame,
    boneCount: () => 8,
    bonePosition: () => new THREE.Vector3(1000, 1000, 60),
    boneTransform: (index, offset, out) => out.copy(offset).add(new THREE.Vector3(1000, 1000, 60)),
  };
}

function makeSystem() {
  const createdEffects = [];
  return {
    createdEffects,
    createEffect(type, position, angle, light, subType, effectOwner, _arg, extras = {}) {
      const obj = { type, position, angle, light, subType, owner: effectOwner, target: extras.target ?? null, lifeTime: 20, live: true };
      createdEffects.push(obj);
      return obj;
    },
    createJoint() {},
    createParticle() {},
  };
}

test('swordEffect emits shockWave1 once when owner finishes GIANTSWING before lifeTime <= 50', () => {
  const handler = EXTRA_EFFECTS.swordEffect;
  assert.ok(handler, 'swordEffect handler registered');

  const idleAction = 1; // left GIANTSWING (249) on a slow frame before move() stepped key 6
  const owner = actor(idleAction, 0, { live: true, present: true });
  const target = actor(1, 0, { live: true, present: true });
  const system = makeSystem();
  const o = {
    type: 'swordEffect',
    position: owner.position.clone(),
    angle: new THREE.Vector3(0, 0, 0),
    light: new THREE.Vector3(1, 1, 1),
    owner,
    target,
    lifeTime: 200,
    live: true,
  };

  assert.equal(handler.create(o, system), true);
  assert.equal(handler.move(o, system), false);
  assert.equal(o.live, false);

  const types = system.createdEffects.map((e) => e.type);
  assert.ok(types.includes('shockWave1'), `expected shockWave1, got ${types.join(', ')}`);
  assert.ok(types.includes('wolfHeadEffect2'), `expected wolfHeadEffect2, got ${types.join(', ')}`);
  assert.ok(types.includes('damage1'), `expected damage1, got ${types.join(', ')}`);
  assert.ok(types.includes('shockWave2'), `expected shockWave2, got ${types.join(', ')}`);
  assert.ok(types.includes('shockWaveSpin1'), `expected shockWaveSpin1, got ${types.join(', ')}`);

  // If lifeTime <= 20 already (both key-6 and key-11 waves already fired), leaving GIANTSWING does not emit twice.
  const systemAfter = makeSystem();
  const oDone = { ...o, lifeTime: 20, live: true };
  assert.equal(handler.move(oDone, systemAfter), false);
  assert.equal(systemAfter.createdEffects.length, 0);
});
