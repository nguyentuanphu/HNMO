// The glows of the maps' drawn objects: lamps, crystals, eyes and machines with a light on some of their bones, and the
// light which street lamps and candles throw on the ground (ZzzObject.cpp, UpdateObjectVisual and the AddTerrainLight
// calls of the object animation; World/GameMaps, GMAida.cpp and GM_Kanturu_1st/_2nd.cpp, UpdateObjectEffects). The web
// game drew the models without them.
//
// The world's objects stand still here (world.ts builds them in their first pose), so each glow's place is worked out
// once, when the map loads. Every tick only the glows near the hero are drawn.
import * as THREE from 'three';
import type { WorldObject } from '../formats.js';
import type { MarkerBudget } from './markerEffects.js';
import type { ParticleType, SpriteType } from '../render/effects/types.js';

/** What a glow draws with: the parts of EffectSystem it uses. */
export interface GlowTarget {
  readonly root: { visible: boolean };
  /** WorldTime in milliseconds. */
  readonly time: number;
  createParticle(type: ParticleType, position: THREE.Vector3, angle: THREE.Vector3, light: THREE.Vector3, subType?: number, scale?: number): void;
  createSprite(type: SpriteType, position: THREE.Vector3, scale: number, light: THREE.Vector3, owner?: null, rotation?: number): void;
  groundLight(at: THREE.Vector3, r: number, g: number, b: number, range: number): void;
}

type Look = (fx: GlowTarget, at: THREE.Vector3, glow: ObjectGlow) => void;

/** One light of an object type: on a bone (with an offset in the bone's space) or, without a bone, at the object. */
interface GlowRow {
  bone?: number;
  offset?: readonly [number, number, number];
  look: Look;
}

export interface ObjectGlow {
  type: number;
  /** The object's own place, by which the nearest ones are chosen. */
  origin: THREE.Vector3;
  angle: THREE.Vector3;
  parts: { position: THREE.Vector3; look: Look }[];
}

const light = new THREE.Vector3();
const at2 = new THREE.Vector3();

/** (rand() % 30 + 70) * 0.01: the flicker UpdateObjectVisual gives every lamp. */
const flicker = (): number => (Math.floor(Math.random() * 30) + 70) * 0.01;
/** (int)(WorldTime * 0.1) % 360, in degrees. */
const turning = (fx: GlowTarget): number => Math.floor(fx.time * 0.1) % 360;
/** sin(WorldTime * speed) * swing + middle. */
const wave = (fx: GlowTarget, speed: number, swing: number, middle: number, phase = 0): number => Math.sin((fx.time + phase) * speed) * swing + middle;

/** A flickering light. */
const lamp = (scale: number, r: number, g: number, b: number): Look => (fx, at) => {
  const l = flicker();
  fx.createSprite('light', at, scale, light.set(l * r, l * g, l * b));
};
/** The warm lamps whose size flickers too. */
const warmLamp: Look = (fx, at) => {
  const l = flicker();
  fx.createSprite('light', at, l * 5, light.set(l * 0.6, l * 0.3, l * 0.1));
};
/** Two copies of a star, turning against each other. */
const twinStar = (sprite: SpriteType, scale: number, r: number, g: number, b: number): Look => (fx, at) => {
  const l = flicker();
  const rotation = turning(fx);
  light.set(l * r, l * g, l * b);
  fx.createSprite(sprite, at, scale, light, null, rotation);
  fx.createSprite(sprite, at, scale, light, null, -rotation);
};
/** A steady glow of BITMAP_SPARK+1. */
const steady = (scale: number, r: number, g: number, b: number): Look => (fx, at) => fx.createSprite('spark3', at, scale, light.set(r, g, b));
/** A coloured halo with a smaller one inside. */
const halo = (scale: number, outer: readonly [number, number, number], inner: readonly [number, number, number]): Look => (fx, at) => {
  fx.createSprite('spark3', at, scale, light.set(...outer));
  fx.createSprite('spark3', at, 3, light.set(...inner));
};
/** Tarkan's eyes: brighter and larger, then darker and smaller, each statue at its own time. */
const eye = (r: number, g: number, b: number): Look => (fx, at, glow) => {
  const l = wave(fx, 0.002, 0.3, 0.7, glow.angle.z * 5);
  fx.createSprite('impact', at, l * 1.5, light.set(l * r, l * g, l * b));
};
/** Light on the ground. */
const ground = (luminosity: (fx: GlowTarget, glow: ObjectGlow) => number, g: number, b: number, range: number): Look => (fx, at, glow) => {
  const l = luminosity(fx, glow);
  fx.groundLight(at, l, l * g, l * b, range);
};
const slowWave = (fx: GlowTarget): number => wave(fx, 0.002, 0.35, 0.65);
/** RangeFloat-like steps: (rand() % n + from) * 0.1. */
const step = (n: number, from: number) => (): number => (Math.floor(Math.random() * n) + from) * 0.1;

const each = (bones: readonly number[], look: Look): GlowRow[] => bones.map((bone) => ({ bone, look }));

// Aida's plants, bones and their offsets: a blue halo, or a red one on the dark ones.
const PLANT: readonly (readonly [number, readonly [number, number, number], number])[] = [
  [6, [0, -3, 1], 5.5], [7, [0, -3, 0], 4.5], [8, [0, -3, 0], 4], [12, [-3, -1, 0], 4.5], [13, [-3, -3, 0], 4], [17, [0, 2, -8], 4],
];
const RED_SIZES = [6, 5.5, 5, 5.5, 5, 5];

// Kanturu's generators (Kanturu 105, the Relics' 8): a light that swells and dies, with energy round it.
const generator: Look = (fx, at, glow) => {
  const l = wave(fx, 0.001, 0.5, 0.5);
  light.set(l, l, l);
  fx.createSprite('spark3', at, 10, light);
  if (l > 0.05) fx.createParticle('energy', at, glow.angle, light, 0, 1.5);
};

/** A small puff now and then, up to `spread` beside its place. */
const puffs = (chance: number, spread: number): Look => (fx, at, glow) => {
  if (Math.random() >= chance) return;
  at2.set(at.x + (Math.random() * 2 - 1) * spread, at.y + (Math.random() * 2 - 1) * spread, at.z);
  fx.createParticle('smoke', at2, glow.angle, light.set(1, 1, 1));
};

// The lamps of Kanturu's Relics (4) and Refinery Tower (5): a blue light with a turning star, or the machine's own mark.
const towerLamp = (star: SpriteType, size: number, turns: boolean): Look => (fx, at) => {
  const l = wave(fx, 0.002, 0.5, 1);
  light.set(l * 0.3, l * 0.5, l);
  fx.createSprite('light', at, l / size, light);
  fx.createSprite(star, at, l / size, light, null, turns ? Math.floor(fx.time / 2) % 360 : 0);
  fx.createSprite(star, at, l / size, light, null, turns ? Math.floor(fx.time / 4) % 360 : 0);
};

// Illusion Temple's statues (62): red eyes.
const templeEye: Look = (fx, at) => fx.createSprite('shiny2', at, 1.5 + wave(fx, 0.001, 0.25, 0.25), light.set(1, 0.5, 0.5));

/** The glows of each map's object types. */
export const OBJECT_GLOWS: Record<number, Record<number, readonly GlowRow[]>> = {
  0: {
    56: each([48, 57], warmLamp),                                                // MODEL_MERCHANT_ANIMAL01: the cart's lamps
    90: [{ look: ground(step(2, 6), 0.8, 0.6, 3) }],                             // MODEL_STREET_LIGHT
    105: [{ bone: 1, offset: [0, -20, 0], look: puffs(0.5, 16) }, { bone: 4, offset: [0, -80, 0], look: puffs(0.5, 16) }], // MODEL_WATERSPOUT: the spray
    150: [{ look: ground(step(4, 3), 0.6, 0.2, 3) }],                            // MODEL_CANDLE
  },
  2: { 100: [{ bone: 0, offset: [0, 0, 150], look: twinStar('lightning2', 2.5, 1, 1, 1) }] },
  3: {
    1: each([2, 4, 6], lamp(0.5, 0.4, 0.7, 1)),
    9: each([1], lamp(1.5, 0.4, 0.7, 1)),
    17: each([4, 7, 10, 13], lamp(1, 0.4, 0.7, 1)),
    35: each([3], lamp(1.5, 0.4, 0.7, 1)),
    39: [...each([57], twinStar('lightning2', 1, 0.4, 0.8, 1)), ...each([61, 62, 63, 64, 65], (fx, at) => fx.createSprite('light', at, 1, light.set(1, 1, 1)))],
  },
  4: {
    19: [...each([15, 19], twinStar('magicGround2', 0.3, 1, 0.2, 0)), ...each([21], twinStar('magicGround2', 1.5, 1, 0.2, 0))],
    20: [...each([15, 19], twinStar('lightning2', 0.3, 0.4, 0.8, 1)), ...each([21], twinStar('lightning2', 1.5, 0.4, 0.8, 1))],
    40: [{ offset: [0, 0, 260], look: twinStar('lightning2', 2.5, 1, 1, 1) }],
  },
  6: { 9: each([1], warmLamp) },
  8: {
    4: [{ look: ground(slowWave, 1, 1, 3) }],
    7: [{ look: ground((fx, glow) => wave(fx, 0.002, 0.35, 0.65, glow.angle.z * 100), 0.6, 0.2, 3) }],
    61: [{ look: ground(slowWave, 0.6, 0.2, 2) }],
    63: each([2], eye(1 / 1.7, 1, 1)),
    64: each([2], eye(1, 0.32, 0.32)),
    65: [{ look: ground(slowWave, 0.6, 0.2, 2) }],
    66: [{ look: ground(slowWave, 0.6, 0.2, 2) }],
  },
  33: {
    30: PLANT.map(([bone, offset, size]) => ({ bone, offset, look: halo(size, [0.1, 0.1, 0.3], [0.15, 0.15, 0.15]) })),
    71: PLANT.map(([bone, offset], i) => ({ bone, offset, look: halo(RED_SIZES[i], [i === 0 ? 0.5 : 0.25, 0, 0], [0.15, 0, 0]) })),
    75: each([4], (fx, at) => fx.createSprite('flare', at, 3, light.set(1, 1, 1), null, (fx.time / 10) % 360)),
  },
  37: {
    70: each([6], (fx, at) => {
      const l = wave(fx, 0.002, 1, 1.8);
      fx.createSprite('spark3', at, l * 7, light.set(0.8, 0.4, 0.2));
      fx.createSprite('spark3', at, l * 4, light.set(0.65, 0.65, 0.65));
    }),
    95: each([0, 1, 2, 3, 4, 5, 6, 7, 8, 9], steady(7.5, 0.1, 0.1, 0.3)),
    105: each([4], generator),
  },
  38: {
    4: [{ bone: 1, offset: [-1, 0, 0], look: towerLamp('kanturuMark', 3.2, false) }],
    8: each([4], generator),
    76: each([0, 1, 2, 3, 4, 5, 6, 7, 8, 9], steady(7.5, 0.1, 0.1, 0.3)),
  },
  39: { 5: [{ bone: 1, offset: [-1, 0, 0], look: towerLamp('shiny2', 2.4, true) }] },
};
// Maps that load the same files: the character scene as Aida, the GM area and a Doppelganger map as Kanturu, Illusion Temple's six levels.
for (const map of [45, 46, 47, 48, 49, 50]) {
  OBJECT_GLOWS[map] = {
    62: [{ bone: 22, offset: [6, 5, 2], look: templeEye }, { bone: 23, offset: [6, -5, 2], look: templeEye }, { bone: 20, look: puffs(0.2, 0) }],
  };
}
OBJECT_GLOWS[54] = OBJECT_GLOWS[33];
OBJECT_GLOWS[40] = OBJECT_GLOWS[37];
OBJECT_GLOWS[68] = OBJECT_GLOWS[37];

/** The object types of a map whose glows sit on bones: their models must be loaded before objectGlows. */
export function glowBoneTypes(mapNumber: number): number[] {
  return Object.entries(OBJECT_GLOWS[mapNumber] ?? {}).filter(([, rows]) => rows.some((row) => row.bone !== undefined)).map(([type]) => Number(type));
}

/**
 * The glows of a map's objects. `bones` gives an object type's bone matrices in the pose the world draws, `place` an
 * object's matrix in the world; a light on a bone the model lacks is left out.
 */
export function objectGlows(mapNumber: number, objects: readonly WorldObject[], bones: (type: number) => readonly THREE.Matrix4[] | undefined,
  place: (object: WorldObject) => THREE.Matrix4): ObjectGlow[] {
  const table = OBJECT_GLOWS[mapNumber] as Record<number, readonly GlowRow[]> | undefined;
  if (!table) return [];
  const glows: ObjectGlow[] = [];
  for (const object of objects) {
    const rows = table[object.type] as readonly GlowRow[] | undefined;
    if (!rows || ![...object.position, object.scale].every(Number.isFinite)) continue;
    const origin = new THREE.Vector3(...object.position);
    const parts: ObjectGlow['parts'] = [];
    for (const { bone, offset = [0, 0, 0], look } of rows) {
      const position = new THREE.Vector3(...offset);
      if (bone === undefined) {
        position.add(origin);
      } else {
        const matrix = bones(object.type)?.[bone];
        if (!matrix) continue;
        position.applyMatrix4(matrix).applyMatrix4(place(object));
      }
      parts.push({ position, look });
    }
    if (parts.length) glows.push({ type: object.type, origin, angle: new THREE.Vector3(...object.angle), parts });
  }
  return glows;
}

/** Shows the glows near the hero; chosen again every second or when the hero has moved, as the marker boxes are. */
export class ObjectGlows {
  readonly glows: readonly ObjectGlow[];
  private near: ObjectGlow[] = [];
  private chosen = { x: Number.NaN, y: Number.NaN, tick: -Infinity, range: 0 };

  constructor(glows: readonly ObjectGlow[]) {
    this.glows = glows;
  }

  /** One tick. Returns how many objects shone. */
  tick(fx: GlowTarget, x: number, y: number, tick: number, budget: MarkerBudget): number {
    if (!this.glows.length || !fx.root.visible) return 0;
    const moved = Math.abs(x - this.chosen.x) + Math.abs(y - this.chosen.y);
    if (!(tick - this.chosen.tick < 25 && moved <= 200 && budget.range === this.chosen.range)) {
      const inRange: [number, ObjectGlow][] = [];
      for (const glow of this.glows) {
        const d2 = (glow.origin.x - x) ** 2 + (glow.origin.y - y) ** 2;
        if (d2 <= budget.range * budget.range) inRange.push([d2, glow]);
      }
      inRange.sort((a, b) => a[0] - b[0]);
      this.near = inRange.slice(0, budget.markers).map(([, glow]) => glow);
      this.chosen = { x, y, tick, range: budget.range };
    }
    for (const glow of this.near) for (const part of glow.parts) part.look(fx, part.position, glow);
    return this.near.length;
  }
}
