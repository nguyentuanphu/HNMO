// HNMO: the effects of the Season 9 maps' effect markers. Those maps place their fog, smoke, fire, spray and sparkles
// as bare 50-unit cubes named for what they give off (안개박스 fog box, 연기박스 smoke box, 불박스 fire box, 물보라 spray,
// 불기운 heat, 반짝솟음 rising sparkles, ...). The cubes are never drawn (world.ts HIDDEN_OBJECTS); this draws what
// they stand for at their places, the way the desktop does for the older maps' boxes in each map's object effects
// (UpdateObjectEffects). The desktop source has no Season 9 map, so each kind takes the recipe of the older map's box
// with the same name, or the closest one:
//   Illusion Temple League's boxes are Illusion Temple's (w_CursedTemple.cpp, types 70-79, the same models);
//   Acheron's are Aida's and Kanturu's (GMAida.cpp 56-60, GM_Kanturu_1st.cpp 81-83, GM_Kanturu_3rd.cpp 53);
//   Uruk Mountain's are Vulcanus's and Karutan's (GM_PK_Field.cpp 0-6, GMKarutan1.cpp 113-116);
//   Debenter's fog boxes are Illusion Temple's again, its fire box Karutan's;
//   Chaos Castle Survival's cloud boxes are Chaos Castle's (CSChaosCastle.cpp UpdateChaosCastleObjectEffects, 6-12).
// Only the markers near the hero give off anything (the desktop animates the objects in view), within a particle
// budget, and nothing while the effects are switched off (render/quality.ts). Of the older maps Chaos Castle and Icarus
// (ZzzObject.cpp, WD_10HEAVEN 0-5) have a row, for their cloud boxes.

import * as THREE from 'three';
import type { WorldObject } from '../formats.js';
import type { EffectType, ParticleType, SpriteType } from '../render/effects/types.js';
import { RESTING_CLOUD_TICKS } from '../render/effects/core.js';

/** What a marker gives off. */
export type MarkerEffect =
  | 'fogCyan' | 'fogPink' | 'fogCyanPink' | 'fogWhite' | 'fogBlack' | 'fogGhost' | 'fogThick' | 'fogRed' | 'fogBlue' | 'fogMist'
  | 'torchRed' | 'torchCyan' | 'fireBox' | 'fireSmoke' | 'risingSmoke' | 'waterDrops' | 'toxicGas'
  | 'mistFall' | 'mistSpray' | 'mistDrift' | 'sparklesBlue' | 'sparklesRed' | 'heatRed' | 'heatBlue' | 'firefly'
  | 'fallingStones' | 'heatHaze'
  | 'skyCloud0' | 'skyCloud1' | 'skyCloud2' | 'skyCloud3' | 'skyCloud4' | 'skyCloud5'
  | 'castleCloud0' | 'castleCloud1' | 'castleCloud2' | 'castleCloud3' | 'castleCloud4' | 'castleCloud5' | 'castleCloudDark';

/** The marker types of each map and what they give off, by map number (rows: maps, then type → effect). */
export const MARKER_EFFECTS: Record<number, Record<number, MarkerEffect>> = markerRows([
  // Acheron (Object92): Aida's boxes by name.
  [[91, 92], {
    38: 'fogMist',     // 안개박스 fog box (Aida's, 59)
    54: 'mistFall',    // 연기박스01 (Aida's 56 and Kanturu's waterfall1: BITMAP_WATERFALL_1)
    55: 'mistSpray',   // 연기박스02 (Aida's 57, Kanturu's waterfall3: BITMAP_WATERFALL_3)
    56: 'mistDrift',   // 연기박스03 (Aida's 58, Kanturu's waterfall2: BITMAP_WATERFALL_2)
    57: 'firefly',     // 반딧불 firefly (Aida's 60: a butterfly effect; here a drifting glow)
    69: 'waterDrops',  // 물방울박스 water drop box (Kanturu's Refinery Tower, 53)
    80: 'mistFall',    // 연기박스04 (no older box: as 연기박스01)
  }],
  // Debenter (Object96): Illusion Temple's fog boxes by name, Karutan's fire box.
  [[95, 96], {
    56: 'fireSmoke',   // 하얀연기박스 white smoke box (none placed)
    57: 'fogWhite',    // 하얀안개박스 white fog box (none placed)
    58: 'fogCyan',     // 안개박스시안 cyan fog box (Illusion Temple's 70)
    59: 'fogRed',      // 안개박스흑적색 dark red fog box (Vulcanus's red fog box, 3)
    60: 'fogCyanPink', // 안개박스통합 (Illusion Temple's 72; none placed)
    61: 'fogWhite',    // 흰안개박스 white fog box (Illusion Temple's 73)
    62: 'fogGhost',    // 유령안개박스 ghost fog box (Illusion Temple's 75)
    63: 'fireBox',     // 불박스 fire box (Karutan's 113)
    64: 'fireSmoke',   // 연기박스 smoke box (Vulcanus's fire smoke box, 1)
    65: 'fogGhost',    // 유령박스 ghost box (as the ghost fog box)
    66: 'fogBlue',     // 안개박스블루 blue fog box (none placed)
    67: 'heatHaze',    // 아지랑이박스 heat haze box (no older box: a faint warm shimmer rising)
  }],
  // Illusion Temple League (Object99): Illusion Temple's boxes 70-79, the same models.
  [[98, 99], {
    70: 'fogCyan', 71: 'fogPink', 72: 'fogCyanPink', 73: 'fogWhite', 74: 'fogBlack', 75: 'fogGhost',
    76: 'torchRed', 77: 'torchCyan', 78: 'fallingStones', 79: 'fogThick',
  }],
  // Icarus: the clouds round its ways.
  [[10], { 0: 'skyCloud0', 1: 'skyCloud1', 2: 'skyCloud2', 3: 'skyCloud3', 4: 'skyCloud4', 5: 'skyCloud5' }],
  // Chaos Castle, and Chaos Castle Survival with the same files (world.ts): the cloud boxes.
  [[18, 19, 20, 21, 22, 23, 53, 97], {
    6: 'castleCloud0', 7: 'castleCloud1', 8: 'castleCloud2', 9: 'castleCloud3', 10: 'castleCloud4', 11: 'castleCloud5',
    12: 'castleCloudDark',
  }],
  // Uruk Mountain (Object101): Vulcanus's and Karutan's boxes.
  [[100, 101], {
    27: 'fireBox',      // 불01 fire (Karutan's / Vulcanus's fire box)
    87: 'mistFall',     // 물보라01 spray (the waterfall boxes 1, 3 and 2, as Acheron's)
    88: 'mistSpray',    // 물보라02
    94: 'mistDrift',    // 물보라03
    89: 'toxicGas',     // 유독가스 toxic gas (Karutan's 116)
    90: 'heatRed',      // 불기운_적 red heat (a glow; no older box)
    91: 'heatBlue',     // 불기운_청 blue heat
    92: 'risingSmoke',  // 연기솟음 rising smoke (Vulcanus's 0 is a burst of spray; here rising smoke)
    93: 'fireSmoke',    // 불연기 fire smoke (Vulcanus's 1)
    105: 'sparklesBlue', // 반짝솟음_청 rising sparkles (Karutan's 114)
    106: 'sparklesRed',  // 반짝솟음_적
  }],
]);

/**
 * The hidden marker types of those maps that give off nothing here, and why (none left: Debenter's heat haze,
 * Illusion Temple League's falling stones and Chaos Castle Survival's clouds have rows above).
 */
export const MARKERS_WITHOUT_EFFECT: Record<number, number[]> = {};

function markerRows(rows: [number[], Record<number, MarkerEffect>][]): Record<number, Record<number, MarkerEffect>> {
  const out: Record<number, Record<number, MarkerEffect>> = {};
  for (const [maps, types] of rows) for (const map of maps) out[map] = { ...out[map], ...types };
  return out;
}

/** One marker that gives off an effect. */
export interface MarkerEmitter {
  effect: MarkerEffect;
  position: THREE.Vector3;
  angle: THREE.Vector3;
  scale: number;
  /** 0..2π: where this marker is in its pulse (so neighbours don't flicker together). */
  phase: number;
}

/** The emitters of a map's markers (none on maps without a row). */
export function markerEmitters(mapNumber: number, objects: readonly WorldObject[]): MarkerEmitter[] {
  const table = MARKER_EFFECTS[mapNumber] as Record<number, MarkerEffect> | undefined;
  if (!table) return [];
  const out: MarkerEmitter[] = [];
  for (const object of objects) {
    const effect = table[object.type] as MarkerEffect | undefined;
    if (!effect) continue;
    const [x, y, z] = object.position;
    if (![x, y, z, object.scale].every(Number.isFinite)) continue;
    out.push({
      effect,
      position: new THREE.Vector3(x, y, z),
      angle: new THREE.Vector3(object.angle[0], object.angle[1], object.angle[2]),
      scale: object.scale,
      phase: ((Math.abs(x * 7 + y * 13 + z) % 628) / 100),
    });
  }
  return out;
}

/** What the markers draw with: the effect system (a fake in tests). */
export interface MarkerEffectTarget {
  readonly root: { visible: boolean };
  /** WorldTime in milliseconds. */
  readonly time: number;
  createParticle(type: ParticleType, position: THREE.Vector3, angle: THREE.Vector3, light: THREE.Vector3, subType?: number, scale?: number): void;
  createSprite(type: SpriteType, position: THREE.Vector3, scale: number, light: THREE.Vector3): void;
  groundLight(at: THREE.Vector3, r: number, g: number, b: number, range: number): void;
  createEffect(type: EffectType, position: THREE.Vector3, angle: THREE.Vector3, light: THREE.Vector3, subType?: number): unknown;
  counts(): { particles: number };
}

/** The limits a tick works in: full, or with the reduced effects switch (render/quality.ts). */
export interface MarkerBudget {
  /** Markers farther than this from the hero give off nothing. */
  range: number;
  /** At most this many of the nearest markers give off anything. */
  markers: number;
  /** New particles a tick at most. */
  particlesPerTick: number;
  /** No new particles while the effect system has this many. */
  particleCeiling: number;
}

export const FULL_BUDGET: MarkerBudget = { range: 1500, markers: 48, particlesPerTick: 16, particleCeiling: 900 };
export const REDUCED_BUDGET: MarkerBudget = { range: 900, markers: 20, particlesPerTick: 5, particleCeiling: 350 };

const WHITE = new THREE.Vector3(1, 1, 1);
const light = new THREE.Vector3();
const at = new THREE.Vector3();

/** One marker's recipe: the chance a tick that it gives off particles, what it gives off, and its glow (every tick). */
interface Recipe {
  chance: number;
  emit?(fx: MarkerEffectTarget, e: MarkerEmitter): void;
  glow?(fx: MarkerEffectTarget, e: MarkerEmitter): void;
}

/** Random::Rand() % n. */
function rand(n: number): number {
  return Math.floor(Math.random() * n);
}

/** Illusion Temple's coloured fog (BITMAP_CLOUD 15): its light (r, g, b of 256) times a random luminosity. */
function fog(r: number, g: number, b: number, step = 0.007): Recipe {
  return {
    chance: 1 / 5, // the desktop's 1 in 3, thinned: each wisp lives about ten seconds
    emit: (fx, e) => {
      const lumi = rand(10) * step + 0.03;
      fx.createParticle('cloud', e.position, e.angle, light.set(r / 256 * lumi, g / 256 * lumi, b / 256 * lumi), 15, e.scale);
    },
  };
}

/** A flame of a fire box: BITMAP_FIRE_HIK1, _CURSEDLICH or _HIK3 (Karutan's 113, Vulcanus's 6). */
function fireBoxFlame(fx: MarkerEffectTarget, e: MarkerEmitter): void {
  const kind = rand(3);
  fx.createParticle(kind === 0 ? 'fireHik1' : kind === 1 ? 'fireCursedLich' : 'fireHik3', e.position, e.angle, WHITE, kind === 1 ? 4 : 0, e.scale);
}

/** A torch box (Illusion Temple's 76 and 77): a flame each tick and a large glow 20 above. */
function torch(colour: () => THREE.Vector3): Recipe {
  return {
    chance: 1 / 2,
    emit: (fx, e) => fx.createParticle('torchFire', e.position, e.angle, colour(), 0, e.scale),
    glow: (fx, e) => fx.createSprite('light', at.copy(e.position).setZ(e.position.z + 20), e.scale * 6, colour()),
  };
}

/** A slow glow pulsing on its place (the heat boxes): no older box, so a light sprite and no particles. */
function heat(r: number, g: number, b: number): Recipe {
  return {
    chance: 0,
    glow: (fx, e) => {
      const pulse = 0.16 + 0.08 * Math.sin(fx.time * 0.002 + e.phase);
      fx.createSprite('light', e.position, 1.6 * e.scale, light.set(r * pulse, g * pulse, b * pulse));
    },
  };
}

/** Karutan's rising sparkles (114: BITMAP_WATERFALL_3 16), tinted. */
function sparkles(r: number, g: number, b: number): Recipe {
  return { chance: 1 / 3, emit: (fx, e) => fx.createParticle('waterfall3', e.position, e.angle, light.set(r, g, b), 16, e.scale) };
}

/**
 * A Chaos Castle cloud box (6-11: BITMAP_CLOUD 0-5, light 0.05, 0.05, 0.1; 12: BITMAP_CLOUD 7, grey, subtracted). The
 * desktop makes `count` clouds at once and keeps them; here one now and then, each living RESTING_CLOUD_TICKS, so about
 * `count` at a time.
 */
function castleCloud(subType: number, count: number, r = 0.05, g = 0.05, b = 0.1): Recipe {
  return { chance: count / RESTING_CLOUD_TICKS, emit: (fx, e) => fx.createParticle('cloud', e.position, e.angle, light.set(r, g, b), subType, e.scale) };
}

const STONE_LIGHT = new THREE.Vector3(1, 0.8, 0.8);
const DUST_LIGHT = new THREE.Vector3(0.7, 0.7, 0.8);

const FOG_CYAN = fog(54, 177, 150);
const FOG_PINK = fog(221, 121, 201);

const RECIPES: Record<MarkerEffect, Recipe> = {
  fogCyan: FOG_CYAN,
  fogPink: FOG_PINK,
  // Illusion Temple's 72: both at once.
  fogCyanPink: { chance: FOG_CYAN.chance, emit: (fx, e) => { FOG_CYAN.emit!(fx, e); FOG_PINK.emit!(fx, e); } },
  fogWhite: fog(1.2 * 256, 1.2 * 256, 1.2 * 256, 0.002),
  fogBlue: fog(54, 71, 180),
  fogMist: fog(90, 150, 230, 0.004),
  // Illusion Temple's 74: black fog subtracted from what is behind it (BITMAP_CLOUD 16).
  fogBlack: { chance: 1 / 6, emit: (fx, e) => fx.createParticle('cloud', e.position, e.angle, light.set(0, 0, 0), 16, e.scale) },
  // Illusion Temple's 75: now and then a ghost's wisp (BITMAP_GHOST_CLOUD1).
  fogGhost: {
    chance: 1 / 35,
    emit: (fx, e) => {
      const lumi = rand(10) * 0.05 + 0.03;
      fx.createParticle('ghostCloud', e.position, e.angle, light.set(lumi, lumi, lumi), 0, e.scale);
    },
  },
  // Illusion Temple's 79: thick low fog (BITMAP_CLOUD 17; the desktop makes five a tick).
  fogThick: {
    chance: 1 / 4,
    emit: (fx, e) => {
      const lumi = rand(10) * 0.03 + 0.008;
      fx.createParticle('cloud', e.position, e.angle, light.set(100 / 256 * lumi, 110 / 256 * lumi, 160 / 256 * lumi), 17, e.scale);
    },
  },
  // Vulcanus's 3: dark red fog (BITMAP_CLOUD 11).
  fogRed: {
    chance: 1 / 6,
    emit: (fx, e) => fx.createParticle('cloud', e.position, e.angle, light.set(Math.random() * 2 * 0.01 + 0.015, 0, 0), 11, e.scale),
  },
  torchRed: torch(() => light.set(180 / 255 + rand(100) * 0.01, 71 / 255, 55 / 255)),
  torchCyan: torch(() => light.set(55 / 256, 71 / 256, 180 / 256 + rand(100) * 0.005)),
  // Karutan's 113: a flame each tick, a glow on the box and on the ground.
  fireBox: {
    chance: 1 / 2,
    emit: fireBoxFlame,
    glow: (fx, e) => {
      fx.createSprite('light', e.position, 2 * e.scale, light.set(1, 0.2, 0));
      const lumi = (rand(4) + 3) * 0.1;
      fx.groundLight(e.position, lumi, lumi * 0.6, lumi * 0.2, 3);
    },
  },
  // Vulcanus's 1: grey smoke rising and swaying (BITMAP_SMOKE 60).
  fireSmoke: { chance: 1 / 3, emit: (fx, e) => fx.createParticle('smoke', e.position, e.angle, WHITE, 60, e.scale) },
  // Kanturu's Refinery Tower's 53: smoke rising ever faster (BITMAP_SMOKE 46).
  risingSmoke: { chance: 1 / 3, emit: (fx, e) => fx.createParticle('smoke', e.position, e.angle, light.set(0.3, 0.3, 0.3), 46, e.scale) },
  waterDrops: { chance: 1 / 3, emit: (fx, e) => fx.createParticle('smoke', e.position, e.angle, light.set(0.3, 0.3, 0.3), 46, e.scale) },
  // Karutan's 116: green gas (BITMAP_SMOKE 69).
  toxicGas: { chance: 1 / 8, emit: (fx, e) => fx.createParticle('smoke', e.position, e.angle, light.set(0.5, 0.9, 0.5), 69, e.scale) },
  // The waterfall boxes (Aida's 56-58, Kanturu's 81-83).
  mistFall: { chance: 1 / 2, emit: (fx, e) => fx.createParticle('waterfall1', e.position, e.angle, WHITE, 2, e.scale) },
  mistSpray: { chance: 1 / 2, emit: (fx, e) => fx.createParticle('waterfall3', e.position, e.angle, WHITE, 4, e.scale) },
  mistDrift: { chance: 1 / 3, emit: (fx, e) => fx.createParticle('waterfall2', e.position, e.angle, WHITE, 2, e.scale) },
  sparklesBlue: sparkles(0.1, 0.15, 0.3),
  sparklesRed: sparkles(0.3, 0.12, 0.08),
  heatRed: heat(1, 0.25, 0.05),
  heatBlue: heat(0.1, 0.3, 1),
  // Illusion Temple's 78: now and then (a few ms in each 500: about one tick in 70) four small stones and a larger one
  // fall from the box, with dust (BITMAP_WATERFALL_3 / _4 2; here the waterfall box's mist) and a dark red smoke.
  fallingStones: {
    chance: 1 / 70,
    emit: (fx, e) => {
      for (let i = 0; i < 4; i++) fx.createEffect('fallStone', e.position, e.angle, STONE_LIGHT, 0);
      fx.createEffect('fallStone', e.position, e.angle, STONE_LIGHT, 1);
      at.set(e.position.x + rand(80) - 40, e.position.y + rand(80) - 40, e.position.z);
      fx.createParticle('waterfall2', at, e.angle, DUST_LIGHT, 2, e.scale);
      fx.createParticle('smoke', e.position, e.angle, light.set(0.9, 0, 0), 0, 1.5);
    },
  },
  // Debenter's heat haze: the Season 9 client bends the picture over it; here a faint warm smoke rising (BITMAP_SMOKE 46).
  heatHaze: { chance: 1 / 6, emit: (fx, e) => fx.createParticle('smoke', e.position, e.angle, light.set(0.07, 0.05, 0.03), 46, e.scale) },
  // Icarus's boxes: 20 clouds round the first three kinds, 10 round the others, in a brighter grey.
  skyCloud0: castleCloud(0, 20, 0.1, 0.1, 0.1),
  skyCloud1: castleCloud(1, 20, 0.1, 0.1, 0.1),
  skyCloud2: castleCloud(2, 20, 0.1, 0.1, 0.1),
  skyCloud3: castleCloud(3, 10, 0.1, 0.1, 0.1),
  skyCloud4: castleCloud(4, 10, 0.1, 0.1, 0.1),
  skyCloud5: castleCloud(5, 10, 0.1, 0.1, 0.1),
  castleCloud0: castleCloud(0, 10),
  castleCloud1: castleCloud(1, 10),
  castleCloud2: castleCloud(2, 10),
  castleCloud3: castleCloud(3, 5),
  castleCloud4: castleCloud(4, 5),
  castleCloud5: castleCloud(5, 5),
  castleCloudDark: castleCloud(7, 7, 0.3, 0.3, 0.3),
  // A firefly: a small yellow-green glow wandering round its box and blinking.
  firefly: {
    chance: 0,
    glow: (fx, e) => {
      const t = fx.time * 0.001 + e.phase * 10;
      const blink = Math.max(0, Math.sin(t * 2.3 + e.phase));
      if (blink < 0.05) return;
      at.set(e.position.x + Math.sin(t * 0.7) * 80, e.position.y + Math.cos(t * 0.53) * 80, e.position.z + Math.sin(t * 1.1) * 30);
      fx.createSprite('light', at, 0.35, light.set(0.5 * blink, 0.7 * blink, 0.2 * blink));
    },
  },
};

/** The recipes' chances, for tests. */
export function markerChance(effect: MarkerEffect): number {
  return RECIPES[effect].chance;
}

/** The emitters of a map and the nearest of them to the hero, kept between ticks. */
export class MarkerEffects {
  readonly emitters: readonly MarkerEmitter[];
  private near: MarkerEmitter[] = [];
  private sortedAt = { x: Number.NaN, y: Number.NaN, tick: -Infinity, range: 0 };

  constructor(emitters: readonly MarkerEmitter[]) {
    this.emitters = emitters;
  }

  /** The markers that give off something this tick: within range, nearest first (sorted again every second). */
  nearest(x: number, y: number, tick: number, budget: MarkerBudget): readonly MarkerEmitter[] {
    const moved = Math.abs(x - this.sortedAt.x) + Math.abs(y - this.sortedAt.y);
    if (tick - this.sortedAt.tick >= 25 || moved > 200 || budget.range !== this.sortedAt.range || Number.isNaN(moved)) {
      const range2 = budget.range * budget.range;
      const inRange: [number, MarkerEmitter][] = [];
      for (const e of this.emitters) {
        const dx = e.position.x - x, dy = e.position.y - y;
        const d2 = dx * dx + dy * dy;
        if (d2 <= range2) inRange.push([d2, e]);
      }
      inRange.sort((a, b) => a[0] - b[0]);
      this.near = inRange.slice(0, budget.markers).map(([, e]) => e);
      this.sortedAt = { x, y, tick, range: budget.range };
    }
    return this.near;
  }

  /** One tick: the near markers' glows, and their particles within the budget. Returns the particles made. */
  tick(fx: MarkerEffectTarget, x: number, y: number, tick: number, budget: MarkerBudget): number {
    if (!this.emitters.length || !fx.root.visible) return 0;
    const near = this.nearest(x, y, tick, budget);
    let room = Math.min(budget.particlesPerTick, Math.max(0, budget.particleCeiling - fx.counts().particles));
    let made = 0;
    for (const e of near) {
      const recipe = RECIPES[e.effect];
      recipe.glow?.(fx, e);
      if (room <= 0 || !recipe.emit || Math.random() >= recipe.chance) continue;
      recipe.emit(fx, e);
      room--;
      made++;
    }
    return made;
  }
}
