// The particles the maps' effect marker boxes give off (game/markerEffects.ts): fog, ghost wisps, torch flames and
// waterfall mist. Each follows its CreateParticle case and its MoveParticles case.
//
// Followed C++ (client/src/source):
//   CreateParticle / MoveParticles / DescribeParticle: BITMAP_CLOUD (SubType 0-5, 7, 11, 15, 16, 17), BITMAP_TORCH_FIRE,
//     BITMAP_GHOST_CLOUD1, BITMAP_WATERFALL_1 (2), BITMAP_WATERFALL_2 (2), BITMAP_WATERFALL_3 (4, 16)
//                                                      Render/Effects/ZzzEffectParticle.cpp
//   Their callers: Illusion Temple's boxes 70-79      GameLogic/Events/w_CursedTemple.cpp
//                  Vulcanus's boxes 0-6                World/GameMaps/GM_PK_Field.cpp
//                  Karutan's boxes 113-118             World/GameMaps/GMKarutan1.cpp
//                  Aida's / Kanturu's waterfall boxes  World/GameMaps/GMAida.cpp, GM_Kanturu_1st.cpp
//                  Chaos Castle's cloud boxes 6-12     GameLogic/Events/CSChaosCastle.cpp (UpdateChaosCastleObjectEffects)
//   CreateEffect / MoveEffect: MODEL_FALL_STONE_EFFECT (SubType 0, 1: Illusion Temple's falling stone box 78)
//                                                      Render/Effects/ZzzEffect.cpp, Behaviors/MoveHandlers.cpp

import { randInt, RESTING_CLOUD_TICKS } from './core.js';
import { EXTRA_EFFECTS, EXTRA_PARTICLES } from './extraEffects.js';
import type { Particle } from './types.js';

const RESTING_CLOUD_FADE = 50;

/** How far a particle has drifted from where it was made. */
function drift(o: Particle): number {
  return o.position.distanceTo(o.startPosition);
}

/** Spreads a fog particle around its box (±200 on every axis) and remembers where it starts. */
function spread(o: Particle, range: number, rise = 0): void {
  o.position.x += randInt(range * 2) - range;
  o.position.y += randInt(range * 2) - range;
  o.position.z += rise ? randInt(20) + rise : randInt(range * 2) - range;
  o.startPosition.copy(o.position);
  o.rotation = randInt(360);
}

// BITMAP_CLOUD: fog drifting slowly off its box.
//   0-5, 7 resting clouds (Chaos Castle's cloud boxes): spread ±250 round the box, bobbing 20 up and down, 1, 4
//     turning one way, 2, 5 the other, 0 and 3 both ways by draw slot (here by the cloud), 7 subtracted;
//   11 red fog (Vulcanus's red fog box): its light from the start;
//   15 coloured fog (Illusion Temple's fog boxes): fades in near the box, out beyond 50;
//   16 black fog (the black fog box): subtracted, at most 0.2, gone beyond 100;
//   17 thick fog (the dense fog box): drawn with BITMAP_EVENT_CLOUD, wide and low.
EXTRA_PARTICLES.cloud = {
  texture: 'cloud',
  init: (o, scale) => {
    o.lifeTime = 500;
    if (o.subType <= 7 && o.subType !== 6) {
      o.lifeTime = RESTING_CLOUD_TICKS;
      o.gravity = randInt(1000);
      o.position.x += randInt(500) - 250;
      o.position.y += randInt(500) - 250;
      o.position.z += randInt(20) + 20;
      o.startPosition.copy(o.position);
      o.scale = (randInt(20) + 180) * 0.01;
      // turningForce: x its turning speed, y where its turn starts, z which way it turns.
      const way = o.subType === 1 || o.subType === 4 ? 1 : o.subType === 2 || o.subType === 5 ? -1 : randInt(2) ? 1 : -1;
      o.turningForce.set(scale + randInt(30) / 100, randInt(100) / 100, way);
      o.angle.copy(o.light); // its light, faded in and out by the move (the angle is unused once it stands still)
      o.light.set(0, 0, 0);
      o.velocity.set(0, 0, 0);
      return true;
    }
    if (o.subType === 11) {
      spread(o, 200);
      o.scale = (randInt(15) + 15) / 30 + scale;
      const speed = (randInt(10) + 5) * 0.12;
      o.velocity.set(speed, speed, 0);
      return true;
    }
    if (o.subType === 15) {
      spread(o, 200);
      o.scale = (randInt(15) + 15) / 30 + scale;
      const speed = (randInt(10) + 5) * 0.08;
      o.velocity.set(speed, speed, 0);
      o.turningForce.copy(o.light);
      o.light.set(0, 0, 0);
      return true;
    }
    if (o.subType === 16) {
      o.light.set(0, 0, 0);
      spread(o, 200);
      o.scale = (randInt(15) + 10) / 15 + scale;
      const speed = (randInt(10) + 5) * 0.05;
      o.velocity.set(speed, speed, 0);
      return true;
    }
    if (o.subType === 17) {
      o.texture = 'eventCloud';
      spread(o, 450, 50);
      o.scale = (randInt(20) + 20) / 80 + scale / 3;
      const speed = (randInt(10) + 5) * 0.006;
      o.velocity.set(speed, speed, 0);
      o.turningForce.copy(o.light);
      o.light.set(0, 0, 0);
      return true;
    }
    return false;
  },
  move: (o, system) => {
    if (o.subType <= 7 && o.subType !== 6) {
      o.position.z = o.startPosition.z + Math.sin((system.time + o.gravity) / 5000) * 20;
      o.rotation = system.time * 0.02 * o.turningForce.x * o.turningForce.z + o.turningForce.y;
      const age = RESTING_CLOUD_TICKS - o.lifeTime;
      const fade = Math.min(1, age / RESTING_CLOUD_FADE, o.lifeTime / RESTING_CLOUD_FADE);
      o.light.copy(o.angle).multiplyScalar(Math.max(0, fade));
      return;
    }
    if (o.lifeTime <= 10) o.live = false;
    o.position.add(o.velocity); // on top of the common move, as the desktop does
    const far = drift(o);
    if (o.subType === 11) {
      o.rotation += 0.5 + randInt(2);
      if (far > 500) o.live = false;
      return;
    }
    if (o.subType === 16) {
      o.rotation += 0.5 + randInt(2);
      if (far <= 50) o.light.setScalar(Math.min(0.2, o.light.x + 0.01));
      else {
        o.light.multiplyScalar(1 / 1.05);
        if (o.light.x < 0.001) o.live = false;
      }
      if (far >= 100) o.live = false;
      return;
    }
    const thick = o.subType === 17;
    o.rotation += thick ? 0.08 + randInt(2) * 0.15 : 0.5 + randInt(2);
    if (thick ? o.lifeTime >= 400 : far <= 50) {
      const rate = (thick ? 0.02 : 0.1) * (500 - o.lifeTime);
      o.light.set(Math.min(o.turningForce.x, o.turningForce.x * rate), Math.min(o.turningForce.y, o.turningForce.y * rate),
        Math.min(o.turningForce.z, o.turningForce.z * rate));
    } else {
      o.light.multiplyScalar(1 / 1.02);
      if (o.light.x < (thick ? 0.015 : 0.001)) o.live = false;
    }
    if (far > 500) o.live = false;
  },
  blend: (o) => (o.subType === 16 || o.subType === 7 ? 'subtract' : 'glow'),
};

// BITMAP_TORCH_FIRE: a flame rising off a torch box, shrinking once it has risen a while; drawn three times, each
// 10 lower.
EXTRA_PARTICLES.torchFire = {
  texture: 'torchFire',
  init: (o, scale) => {
    o.lifeTime = randInt(5) + 60;
    o.scale = (randInt(30) + 30) * 0.02 + scale / 3;
    o.position.x += (randInt(4) - 2) * 0.25;
    o.position.y += (randInt(4) - 2) * 0.25;
    o.position.z += randInt(10) - 5;
    o.gravity = (randInt(2) + 10) * 0.5;
    return true;
  },
  move: (o) => {
    o.position.z += o.gravity;
    if (o.position.z >= 500) o.live = false; // a height on the map, as the desktop has it
    if (o.lifeTime >= 20) {
      o.scale -= 0.02;
      if (o.scale <= 0.02) o.live = false;
    }
  },
  draw: (o, system, width, height, blend) => {
    const at = o.position.clone();
    for (let i = 0; i < 3; i++, at.z -= 10) system.quads.billboard(o.texture, blend, at, width, height, o.light, o.rotation);
  },
};

// BITMAP_GHOST_CLOUD1 SubType 0: a ghost fog box's wisps, turning one way and then the other.
EXTRA_PARTICLES.ghostCloud = {
  texture: 'ghostCloud',
  init: (o, scale) => {
    if (o.subType !== 0) return false;
    o.lifeTime = 500;
    spread(o, 200);
    o.rotation = 0;
    o.scale = (randInt(15) + 15) / 30 + scale;
    const speed = (randInt(10) + 5) * 0.08;
    o.velocity.set(speed, speed, 0);
    o.turningForce.copy(o.light);
    o.light.set(0, 0, 0);
    return true;
  },
  move: (o, system) => {
    o.position.add(o.velocity);
    const turn = 0.2 + randInt(4) * 0.1;
    o.rotation += Math.sin(system.time * 0.001) > 0 ? turn : -turn;
    const far = drift(o);
    if (far <= 20) {
      const rate = 0.1 * (500 - o.lifeTime);
      o.light.set(Math.min(o.turningForce.x, o.turningForce.x * rate), Math.min(o.turningForce.y, o.turningForce.y * rate),
        Math.min(o.turningForce.z, o.turningForce.z * rate));
    } else {
      o.light.multiplyScalar(1 / 1.02);
    }
    if (far > 500) o.live = false;
  },
};

// BITMAP_WATERFALL_1 SubType 2: mist falling from a waterfall box, brightening, then fading in its last ticks.
EXTRA_PARTICLES.waterfall1 = {
  texture: 'waterfall1',
  init: (o, scale) => {
    if (o.subType !== 2) return false;
    o.lifeTime = 30;
    o.rotation = randInt(360);
    o.velocity.set(0, 0, -(randInt(5) + 7));
    o.light.set(0.2, 0.2, 0.2);
    o.scale = 1.6 + scale;
    return true;
  },
  move: (o) => {
    o.scale -= 0.005;
    if (o.lifeTime < 5) o.light.multiplyScalar(1 / 1.2);
    else if (o.lifeTime > 20) o.light.multiplyScalar(1.1);
    o.velocity.z += 0.1;
  },
};

// BITMAP_WATERFALL_2 SubType 2: mist billowing round a waterfall box, growing and wandering.
EXTRA_PARTICLES.waterfall2 = {
  texture: 'waterfall2',
  init: (o, scale) => {
    if (o.subType !== 2) return false;
    o.lifeTime = 40;
    o.rotation = randInt(360);
    o.scale = (randInt(6) + 6) * 0.1 + scale;
    o.velocity.set(0, 0, -(randInt(3) + 3));
    o.light.set(0.4, 0.4, 0.4);
    o.position.x += randInt(20) - 10;
    o.position.y += randInt(20) - 10;
    o.position.z += randInt(40) - 20;
    return true;
  },
  move: (o) => {
    o.scale += 0.03;
    o.velocity.x = (randInt(20) - 10) * 0.1;
    o.velocity.y = (randInt(20) - 10) * 0.1;
    o.velocity.z += 0.1;
    if (o.lifeTime < 10) o.light.multiplyScalar(1 / 1.1);
  },
};

// BITMAP_WATERFALL_3 SubType 4 (a waterfall box's spray: thrown up, falling back) and 16 (Karutan's rising sparkles),
// beside the SubTypes the knights' skills use (knightEffects.ts).
const spray = EXTRA_PARTICLES.waterfall3;
if (spray) {
  EXTRA_PARTICLES.waterfall3 = {
    ...spray,
    init: (o, scale, system) => {
      if (o.subType === 4) {
        o.lifeTime = 20;
        o.rotation = randInt(360);
        o.velocity.set(0, 0, randInt(5) + 2);
        o.scale = (randInt(10) + 10) * 0.02 + scale;
        return true;
      }
      if (o.subType === 16) {
        o.lifeTime = 30;
        o.rotation = randInt(360);
        o.scale = 0.6 + scale;
        o.velocity.set(0, 0, randInt(3) + 5);
        return true;
      }
      return spray.init(o, scale, system);
    },
    move: (o, system) => {
      if (o.subType === 4) {
        o.scale += 0.005;
        o.velocity.z -= 2.5;
        o.light.multiplyScalar(1 / 1.1);
      } else if (o.subType === 16) {
        o.scale -= 0.005;
        o.velocity.z -= 0.1;
        if (o.lifeTime < 8) o.light.multiplyScalar(1 / 1.2);
        else if (o.lifeTime > 20) o.light.multiplyScalar(1.1);
      } else {
        spray.move(o, system);
      }
    },
  };
}

// MODEL_FALL_STONE_EFFECT SubType 0 (small) and 1 (larger): a stone of Illusion Temple's falling stone box, tumbling
// down from the box faster and faster. They never land: the boxes stand by the temple's holes (terrain.ts holeTile)
// and the stones fall through into the void for their 100 ticks.
EXTRA_EFFECTS.fallStone = {
  model: ['Object47', 'Stoneeffec.bmd'],
  create: (o) => {
    if (o.subType !== 0 && o.subType !== 1) return false;
    o.lifeTime = randInt(5) + 100;
    o.scale = o.subType === 0 ? (randInt(20) + 5) * 0.005 + o.scale * 0.05 : (randInt(10) + 5) * 0.02 + o.scale * 0.05;
    o.angle.set(randInt(360), randInt(360), randInt(360));
    o.position.x += randInt(100) - 50;
    o.position.y += randInt(100) - 50;
    o.gravity = (randInt(10) + 10) * 0.5;
    return true;
  },
  move: (o) => {
    o.position.z -= o.gravity;
    o.gravity += 0.1;
    o.angle.x += 0.5;
    o.angle.y += 0.5;
    o.angle.z += 0.5;
    return true;
  },
};
