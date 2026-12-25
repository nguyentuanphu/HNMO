// The particles which the older maps' boxes give off (game/markerEffects.ts) and which no skill uses: small flames, dark
// and pale smoke, low clouds, falling and splashing water. Types of their own, so nothing of the skills' changes.
//
// Followed C++ (client/src/source/Render/Effects/ZzzEffectParticle.cpp, CreateParticle / MoveParticles /
// DescribeParticle); the callers are the maps' UpdateObjectEffects (World/GameMaps, GameLogic/Events, GameLogic/Quests).

import { randInt } from './core.js';
import { EXTRA_PARTICLES, type ExtraParticle } from './extraEffects.js';
import type { BitmapName } from './core.js';
import type { Particle } from './types.js';

// BITMAP_TRUE_FIRE and _TRUE_BLUE: a small flame leaning and shrinking as it rises. SubType 5 lives 20 ticks, others 24.
function smallFlame(texture: BitmapName): ExtraParticle {
  return {
    texture,
    init: (o) => {
      o.lifeTime = o.subType === 5 ? 20 : 24;
      o.velocity.set((randInt(10) - 5) * 0.4, 0, (randInt(10) + 5) * 0.2);
      return true;
    },
    move: (o) => {
      o.scale = Math.max(0, o.scale - 0.02);
      o.velocity.x *= 0.95;
      o.position.z += 1;
      o.light.setScalar(o.lifeTime / 25);
    },
  };
}
EXTRA_PARTICLES.trueFire = smallFlame('trueFire');
EXTRA_PARTICLES.trueBlue = smallFlame('trueBlue');

// BITMAP_SMOKE: 13 a glowing puff, 14 and 21 dark smoke (subtracted), 22 reddish smoke, 33 a lamp's bluish haze,
// 49 pale mist (drawn with BITMAP_CLOUD).
EXTRA_PARTICLES.mapSmoke = {
  texture: 'smoke',
  init: (o, scale) => {
    o.rotation = randInt(360);
    switch (o.subType) {
      case 13:
        o.lifeTime = 20;
        o.scale = (randInt(64) + 64) * 0.01;
        return true;
      case 14:
        o.lifeTime = 50;
        o.position.x += randInt(64) - 32;
        o.position.y += randInt(64) - 32;
        o.position.z += randInt(64) + 32;
        o.angle.set(randInt(90) - 45, o.angle.y, randInt(360));
        o.turningForce.copy(o.light);
        o.velocity.set(0, -(randInt(8) + 40), 0);
        return true;
      case 21:
      case 22:
        o.lifeTime = o.subType === 21 ? 80 : 60;
        o.scale = scale * (randInt(64) + 64) * 0.005;
        o.gravity = (randInt(32) + 60) * 0.1;
        return true;
      case 33:
        o.lifeTime = randInt(150);
        o.scale = scale + 0.1;
        o.angle.set(randInt(90) - 45, o.angle.y, randInt(360));
        o.velocity.set(0, -randInt(8), 0);
        return true;
      case 49:
        o.texture = 'cloud';
        o.lifeTime = randInt(50) + 100;
        o.scale = scale * 0.4;
        o.turningForce.x = randInt(2) ? 1 : -1; // the way it turns
        return true;
      default:
        return false;
    }
  },
  move: (o, system) => {
    switch (o.subType) {
      case 13: {
        const l = o.lifeTime / 20;
        o.light.set(l, l * 0.5, l * 0.1);
        o.scale += 0.09;
        break;
      }
      case 14:
        o.light.copy(o.turningForce).multiplyScalar(o.lifeTime / 50);
        o.velocity.multiplyScalar(0.4);
        o.scale += 0.05;
        o.position.z -= 1;
        break;
      case 21:
        o.light.setScalar(o.lifeTime / 50);
        o.gravity -= 0.1;
        o.position.x -= o.gravity * 0.2;
        o.position.z += o.gravity;
        o.scale -= 0.01;
        if (o.scale <= 0) o.live = false;
        break;
      case 22: {
        const l = o.lifeTime / 50;
        o.light.set(l * 0.9, l * 0.5, l * 0.5);
        o.gravity -= 0.1;
        o.position.x += o.gravity * Math.sin(system.time) * 0.05;
        o.position.z += o.gravity;
        o.scale += 0.04;
        break;
      }
      case 33: {
        const l = o.lifeTime / 8;
        o.light.set(l * 0.4, l * 0.4, l);
        o.velocity.multiplyScalar(0.001);
        o.scale += 0.02;
        o.position.z += o.scale;
        break;
      }
      default:
        o.light.multiplyScalar(o.lifeTime < 100 ? 0.97 : 1.03);
        if (o.light.x <= 0.01) o.live = false;
        o.scale += (randInt(15) + 4) * 0.001;
        o.position.z += o.scale * 6;
        o.rotation += (randInt(10) + 10) * 0.1 * o.turningForce.x;
    }
  },
  blend: (o) => (o.subType === 14 || o.subType === 21 ? 'subtract' : 'glow'),
};

// BITMAP_CLOUD: 9 and 20 low mist round a box, rising for half its life and sinking again; 21 the same, quicker and
// nearer; 10 a dark cloud drifting off (subtracted).
EXTRA_PARTICLES.mapCloud = {
  texture: 'cloud',
  init: (o, scale) => {
    if (o.subType === 10) {
      o.lifeTime = 500;
      o.light.set(0, 0, 0);
      o.position.x += randInt(400) - 200;
      o.position.y += randInt(400) - 200;
      o.position.z += randInt(400) - 200;
      o.startPosition.copy(o.position);
      o.rotation = randInt(360);
      o.scale = (randInt(15) + 10) / 15 + scale;
      const speed = (randInt(10) + 5) * 0.12;
      o.velocity.set(speed, speed, 0);
      return true;
    }
    if (o.subType !== 9 && o.subType !== 20 && o.subType !== 21) return false;
    const near = o.subType === 21;
    const range = near ? 100 : 250;
    o.lifeTime = near ? 100 : 300;
    o.alpha = near ? 0.6 : 0.1;
    o.position.x += randInt(range * 2) - range;
    o.position.y += randInt(range * 2) - range;
    o.position.z += randInt(20) - 20;
    o.scale = (randInt(20) + 180) * 0.01 * scale;
    o.rotation = randInt(360);
    o.turningForce.copy(o.light);
    o.light.multiplyScalar(o.alpha);
    return true;
  },
  move: (o) => {
    if (o.subType === 10) {
      o.position.add(o.velocity); // on top of the common move, as the desktop does
      o.rotation += 0.5 + randInt(2);
      const far = o.position.distanceTo(o.startPosition);
      if (far <= 300) o.light.setScalar(Math.min(0.15, o.light.x + 0.01));
      else o.light.multiplyScalar(1 / 1.05);
      if (far > 500) o.live = false;
      return;
    }
    const near = o.subType === 21;
    if (o.lifeTime > (near ? 50 : 150)) {
      o.alpha = Math.min(1, o.alpha + 0.04);
      o.position.z += near ? 2 : 1;
    } else {
      o.alpha = Math.max(0, o.alpha - (near ? 0.02 : 0.025)); // the desktop's 21 vanishes at once; here it fades out
      o.position.z -= near ? 1 : 0.5;
    }
    o.light.copy(o.turningForce).multiplyScalar(o.alpha);
  },
  blend: (o) => (o.subType === 10 ? 'subtract' : 'glow'),
};

/** Fades in the first ticks and out in the last, as the falling water does. */
function waterFade(o: Particle, last: number): void {
  if (o.lifeTime < last) o.light.multiplyScalar(1 / 1.2);
  else if (o.lifeTime > 20) o.light.multiplyScalar(1.1);
}

// Falling water. SubType 100: BITMAP_WATERFALL_1 0; 200, 201, 204: BITMAP_WATERFALL_2 0, 1, 4; 500, 506, 509:
// BITMAP_WATERFALL_5 0, 6, 9.
EXTRA_PARTICLES.mapFall = {
  texture: 'waterfall1',
  init: (o, scale) => {
    o.rotation = randInt(360);
    switch (o.subType) {
      case 100: case 500: case 506: case 509:
        if (o.subType !== 100) o.texture = 'waterfall5';
        o.lifeTime = 30;
        o.scale = o.subType >= 506 ? scale + 0.6 : 1.6;
        o.velocity.set(0, 0, -(randInt(5) + (o.subType === 506 ? 12 : 7)));
        o.light.setScalar(0.2);
        return true;
      case 200: case 201: case 204:
        o.texture = 'waterfall2';
        o.lifeTime = o.subType === 200 ? 30 : o.subType === 201 ? 50 : 70;
        o.scale = (randInt(6) + 6) * 0.1 + (o.subType === 204 ? scale : 0);
        o.velocity.set(0, 0, -(randInt(3) + 3));
        if (o.subType === 201) o.light.set(0, 0.4, 0.4);
        else o.light.setScalar(0.4);
        o.position.x += randInt(20) - 10;
        o.position.y += randInt(20) - 10;
        o.position.z += randInt(40) - 20;
        return true;
      default:
        return false;
    }
  },
  move: (o) => {
    o.velocity.z += 0.1;
    if (o.texture !== 'waterfall2') {
      o.scale -= 0.005;
      waterFade(o, o.texture === 'waterfall1' ? 5 : 8);
      return;
    }
    o.scale += 0.03;
    o.velocity.x = (randInt(20) - 10) * 0.1;
    o.velocity.y = (randInt(20) - 10) * 0.1;
    if (o.lifeTime < 10) o.light.multiplyScalar(1 / 1.1);
    if (o.subType === 201) o.light.multiplyScalar(1 / 1.05);
    if (o.subType === 204) o.rotation -= 1.1;
  },
};

// BITMAP_WATERFALL_3 (and _4 for half of the SubType 0): 0 a splash falling back at once, 3 drops sinking slowly, 7 drops
// rising, 8 and 14 a splash which grows.
EXTRA_PARTICLES.mapSpray = {
  texture: 'waterfall3',
  init: (o, scale) => {
    const spread = o.subType === 3 ? 40 : o.subType === 7 ? 18 : 40;
    switch (o.subType) {
      case 0:
        if (randInt(2)) o.texture = 'waterfall4';
        o.lifeTime = 20;
        o.velocity.set(0, 0, randInt(5) + 2);
        o.scale = (randInt(10) + 10) * 0.02;
        break;
      case 3: case 7:
        o.lifeTime = 60;
        o.velocity.set(0, 0, o.subType === 3 ? -1 : randInt(4) * 0.1 + 0.8);
        o.scale = scale * (randInt(10) + 15) * 0.02;
        break;
      case 8: case 14:
        o.lifeTime = 30;
        o.velocity.set(0, 0, randInt(5) + 5);
        o.scale = (randInt(10) + 10) * 0.05 * (o.subType === 14 ? scale : 1);
        break;
      default:
        return false;
    }
    o.rotation = randInt(360);
    o.position.x += randInt(spread) - spread / 2;
    if (o.subType !== 3 && o.subType !== 7) o.position.y += randInt(spread) - spread / 2;
    o.position.z += randInt(20) - 10;
    return true;
  },
  move: (o) => {
    if (o.subType === 3 || o.subType === 7) {
      if (o.subType === 3) o.scale += 0.005;
      o.velocity.z += o.subType === 3 ? -0.05 : 0.01;
      o.light.multiplyScalar(0.97);
      return;
    }
    o.scale += o.subType === 0 ? 0.005 : 0.05;
    o.velocity.z -= o.subType === 0 ? 2.5 : 0.6;
    o.light.multiplyScalar(1 / 1.1);
  },
};

// BITMAP_FIRE_HIK1_MONO (2), _HIK2_MONO (6) and _HIK3_MONO (2), here SubType 1, 2 and 3: a large flame leaning sideways
// in its caller's colour.
EXTRA_PARTICLES.iceFlame = {
  texture: 'fireMono1',
  init: (o, scale) => {
    if (o.subType < 1 || o.subType > 3) return false;
    o.texture = o.subType === 1 ? 'fireMono1' : o.subType === 2 ? 'fireMono2' : 'fireMono3';
    o.lifeTime = randInt(5) + (o.subType === 1 ? 27 : o.subType === 2 ? 24 : 17);
    o.scale = (randInt(72) + 72) * 0.01 * scale;
    o.rotation = randInt(360);
    o.gravity = (randInt(24) + 100) * 0.1;
    const lean = randInt(50) * 0.03;
    // Its drift is along the map's axes: the box's own turn isn't used.
    o.angle.set(0, 0, 0);
    o.velocity.set(2.5 + lean, (o.subType === 1 ? -7 : -5) - lean, 0);
    o.alpha = 0;
    o.turningForce.copy(o.light);
    o.light.set(0, 0, 0);
    return true;
  },
  move: (o) => {
    if (o.lifeTime < 10) o.alpha -= 0.2;
    else o.alpha = Math.min(1, o.alpha + (randInt(2) + 2) * 0.1);
    if (o.alpha < 0.1) o.live = false;
    o.light.copy(o.turningForce).multiplyScalar(Math.max(0, o.alpha));
    o.scale -= (randInt(3) + (o.subType === 2 ? 6 : 7)) * 0.01;
    if (o.scale <= 0) o.live = false;
    o.position.add(o.velocity); // on top of the common move, as the desktop does
    o.position.z += o.gravity;
    o.rotation += 3;
  },
};

// BITMAP_FLAME 7: a low flame creeping up and shrinking.
EXTRA_PARTICLES.lowFlame = {
  texture: 'flame',
  init: (o, scale) => {
    o.lifeTime = 33;
    o.scale = scale - randInt(20) / 100;
    o.rotation = randInt(360) - 180;
    const side = randInt(2) / 2 * o.scale;
    o.position.x += side;
    o.position.y += side;
    o.turningForce.x = side > 0 ? 2 : -2; // how it turns
    o.gravity = (randInt(100) / 100 + 1.8) * o.scale;
    o.velocity.set(0, randInt(10) >= 3 ? (randInt(20) / 10 - 1) * o.scale : 0, 0);
    return true;
  },
  move: (o) => {
    o.rotation += o.turningForce.x;
    o.position.z += o.gravity;
    o.scale -= o.gravity / 95;
    if (o.scale <= 0) o.live = false;
    o.light.multiplyScalar(1 / 1.007);
  },
};

// BITMAP_LIGHT 6: a light rising and shrinking (Kalima); 15: small lights circling upwards (Doppelganger).
EXTRA_PARTICLES.risingLight = {
  texture: 'light',
  init: (o, scale) => {
    if (o.subType === 6) {
      o.lifeTime = 45;
      return true;
    }
    if (o.subType !== 15) return false;
    o.lifeTime = randInt(10) + 100;
    o.gravity = randInt(3) + 2;
    o.scale = (randInt(20) + 20) / 100 * scale;
    o.startPosition.z = 0; // where it is in its circle
    o.turningForce.copy(o.light);
    o.light.set(0, 0, 0);
    o.alpha = 0;
    return true;
  },
  move: (o) => {
    if (o.subType === 6) {
      o.position.z += 2.5;
      o.scale *= 0.95;
      o.light.multiplyScalar(0.95);
      if (o.scale <= 0.1) o.live = false;
      return;
    }
    o.startPosition.z += (randInt(10) + 5) * 0.01;
    o.position.x = o.startPosition.x + Math.sin(o.startPosition.z) * o.gravity * 2;
    o.position.y = o.startPosition.y + Math.cos(o.startPosition.z) * o.gravity * 2;
    o.position.z += o.gravity;
    const ends = o.lifeTime <= 20;
    o.scale = Math.max(0, o.scale - (ends ? 0.01 : 0.001));
    o.alpha = Math.min(1, Math.max(0, o.alpha + (ends ? -0.1 : 0.1)));
    o.light.copy(o.turningForce).multiplyScalar(o.alpha);
  },
};
