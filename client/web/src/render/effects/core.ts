// The math, timing and texture helpers the effect system shares, ported from the desktop
// client (client/src/source):
//   AngleMatrix / VectorRotate              Core/Math (angles in degrees, applied z, y, x)
//   CreateAngle, CreateAngle2D, TurnAngle2  Engine/AI/AngleMath.cpp
//   MoveHumming                             Engine/AI/ZzzAI.cpp
//   GetMagicScrewAt, ReferenceFrameClock    Render/Effects/ZzzEffectJoint.cpp
// Everything is in the desktop's units: x and y on the ground (100 per terrain cell), z up,
// angles in degrees, and one tick per 25 FPS frame (40 ms).

import * as THREE from 'three';
import { loadTexture } from '../../bmd.js';

/** The desktop advances effects once per reference frame: 25 per second. */
export const TICKS_PER_SECOND = 25;
export const TICK_SECONDS = 1 / TICKS_PER_SECOND;

const DEGREES = Math.PI / 180;

/** Random::Rand() % n. */
export function randInt(n: number): number {
  return Math.floor(Math.random() * n);
}

/** AngleMatrix: degrees around x, y and z, applied z, y, x (three.js 'ZYX'). */
export function angleEuler(angle: THREE.Vector3, out = new THREE.Euler()): THREE.Euler {
  return out.set(angle.x * DEGREES, angle.y * DEGREES, angle.z * DEGREES, 'ZYX');
}

const rotateEuler = new THREE.Euler();

/** VectorRotate(v, AngleMatrix(angle)): v turned by the angle, written to out. */
export function rotateByAngle(v: THREE.Vector3, angle: THREE.Vector3, out = new THREE.Vector3()): THREE.Vector3 {
  return out.copy(v).applyEuler(angleEuler(angle, rotateEuler));
}

function normalizeDegrees(angle: number): number {
  const a = angle % 360;
  return a < 0 ? a + 360 : a;
}

/** CreateAngle: the heading from (x1, y1) to (x2, y2) in degrees, 0 facing -y. */
export function createAngle(x1: number, y1: number, x2: number, y2: number): number {
  const dx = x2 - x1, dy = y2 - y1;
  if (Math.abs(dx) < Number.EPSILON && Math.abs(dy) < Number.EPSILON) return 0;
  return normalizeDegrees(Math.atan2(dx, -dy) / DEGREES);
}

/** CreateAngle2D. */
export function createAngle2D(from: THREE.Vector3, to: THREE.Vector3): number {
  return createAngle(from.x, from.y, to.x, to.y);
}

/** TurnAngle2: turns angle towards a by at most d degrees. */
export function turnAngle2(angle: number, a: number, d: number): number {
  if (d <= 0) return normalizeDegrees(angle);
  let delta = normalizeDegrees(a) - normalizeDegrees(angle);
  if (delta > 180) delta -= 360;
  else if (delta < -180) delta += 360;
  return normalizeDegrees(angle + Math.max(-d, Math.min(d, delta)));
}

/** MoveHumming: turns angle (x pitch, z heading) towards the target by `turn` degrees; returns the distance. */
export function moveHumming(position: THREE.Vector3, angle: THREE.Vector3, target: THREE.Vector3, turn: number): number {
  angle.z = turnAngle2(angle.z, createAngle(position.x, position.y, target.x, target.y), turn);
  const rx = position.x - target.x, ry = position.y - target.y, rz = position.z - target.z;
  const flat = Math.sqrt(rx * rx + ry * ry);
  angle.x = turnAngle2(angle.x, 360 - createAngle(position.z, flat, target.z, 0), turn);
  return Math.sqrt(rx * rx + ry * ry + rz * rz);
}

/** GetMagicScrewAt: a point on a slowly turning unit sphere, for orbits. */
export function magicScrewAt(frame: number, speedRate: number, out = new THREE.Vector3()): THREE.Vector3 {
  const s0 = 0.048 * speedRate, s1 = 0.0613 * speedRate, s2 = 0.1113 * speedRate;
  const tilt = Math.sin((frame + 55555) * s0);
  const t0 = tilt * Math.cos(frame * s1), t1 = tilt * Math.sin(frame * s1), t2 = Math.cos((frame + 55555) * s0);
  const sinAdd = Math.sin((frame + 11111) * s2), cosAdd = Math.cos((frame + 11111) * s2);
  return out.set(cosAdd * t1 - sinAdd * t2, sinAdd * t1 + cosAdd * t2, t0);
}

// ---------------------------------------------------------------------------
// Textures of the desktop's BITMAP_* numbers (LoadBitmap in Engine/Object/ZzzOpenData.cpp).
// ---------------------------------------------------------------------------

/** The effect textures this port draws, by the name of the desktop's bitmap. */
export const BITMAPS = {
  energy: 'Thunder01.jpg', // BITMAP_ENERGY
  spark: 'Spark02.jpg', // BITMAP_SPARK
  spark3: 'Spark03.jpg', // BITMAP_SPARK+1
  sparkBurst: 'Spark.jpg', // BITMAP_SPARK+2
  fireHik1: 'firehik01.jpg', // BITMAP_FIRE_HIK1
  fireCursedLich: 'firehik02.jpg', // BITMAP_FIRE_CURSEDLICH
  fireHik3: 'firehik03.jpg', // BITMAP_FIRE_HIK3
  fire: 'Fire01.jpg', // BITMAP_FIRE
  smoke: 'smoke01.jpg', // BITMAP_SMOKE
  blood2: 'blood.tga', // BITMAP_BLOOD+1
  explosion: 'Explotion01.jpg', // BITMAP_EXPLOTION
  light: 'flare01.jpg', // BITMAP_LIGHT
  shiny2: 'Shiny02.jpg', // BITMAP_SHINY+1
  flareBlue: 'flareBlue.jpg', // BITMAP_FLARE_BLUE
  magicGround2: 'Magic_Ground2.jpg', // BITMAP_MAGIC+1
  jointThunder: 'JointThunder01.jpg', // BITMAP_JOINT_THUNDER
  jointHealing: 'JointEnergy01.jpg', // BITMAP_JOINT_HEALING
  jointSpirit: 'JointSpirit01.jpg', // BITMAP_JOINT_SPIRIT
  flame: 'Flame01.jpg', // BITMAP_FLAME
  fire2: 'Fire02.jpg', // BITMAP_FIRE+1
  fire3: 'Fire03.jpg', // BITMAP_FIRE+2
  shiny1: 'Shiny01.jpg', // BITMAP_SHINY
  shiny3: 'Shiny03.jpg', // BITMAP_SHINY+2
  flare: 'Flare.jpg', // BITMAP_FLARE
  flareForce: 'NSkill.jpg', // BITMAP_FLARE_FORCE
  magicGround1: 'Magic_Ground1.jpg', // BITMAP_MAGIC
  jointForce: 'motion_blur_r2.jpg', // BITMAP_JOINT_FORCE
  blur1: 'blur01.jpg', // BITMAP_BLUR
  blur2: 'motion_blur.jpg', // BITMAP_BLUR+1
  blur3: 'motion_blur_r.jpg', // BITMAP_BLUR+2
  poundingBall: 'PoundingBall.jpg', // BITMAP_POUNDING_BALL
  spark1: 'Spark01.jpg', // BITMAP_JOINT_SPARK
  piercing: 'Piercing.jpg', // BITMAP_PIERCING
  light3: 'cra_04.jpg', // BITMAP_LIGHT+2
  shiny5: 'shiny05.jpg', // BITMAP_SHINY+5 (loaded twice; shiny05 is the last) and BITMAP_SHINY+6
  pinLight: 'pin_lights.jpg', // BITMAP_PIN_LIGHT
  magicZin: 'mzine_typer2.jpg', // BITMAP_MAGIC_ZIN
  drainLifeGhost: 'gostmark01.jpg', // BITMAP_DRAIN_LIFE_GHOST
  jointEnergy: 'JointLaser01.jpg', // BITMAP_JOINT_ENERGY
  lightningMega1: 'lighting_mega01.jpg', // BITMAP_LIGHTNING_MEGA1
  lightningMega2: 'lighting_mega02.jpg', // BITMAP_LIGHTNING_MEGA2
  lightningMega3: 'lighting_mega03.jpg', // BITMAP_LIGHTNING_MEGA3
  damage01Mono: 'damage01mono.jpg', // BITMAP_DAMAGE_01_MONO
  summonImpact: 'empact01.jpg', // BITMAP_SUMMON_IMPACT
  sbumb: 'sbumb.jpg', // BITMAP_SBUMB
  swordEffectMono: 'SwordEff_mono.jpg', // BITMAP_SWORD_EFFECT_MONO
  eventCloud: 'clouds2.jpg', // BITMAP_EVENT_CLOUD
  lightRed: 'flare01_red.jpg', // BITMAP_LIGHT_RED
  smokeLine1: 'smokelines01.jpg', // BITMAP_SMOKELINE1
  firecracker: 'Fire04.jpg', // BITMAP_FIRECRACKER
  chromeEnergy2: 'energy02.jpg', // BITMAP_CHROME_ENERGY2
  shockWave: 'ShockWave.jpg', // BITMAP_SHOCK_WAVE
  twoLineGhost: '2line_gost.jpg', // BITMAP_2LINE_GHOST (Data/Skill)
  lava: 'Lava.jpg', // BITMAP_LAVA
  swordEff: '!SwordEff.jpg', // BITMAP_SWORDEFF
  forcePillar: 'force_Pillar.jpg', // BITMAP_FORCEPILLAR
  flareRed: 'flareRed.jpg', // BITMAP_FLARE_RED
  sahamuttExplosion: 'loungexflow.jpg', // BITMAP_SUMMON_SAHAMUTT_EXPLOSION
  shiny4: 'ring.jpg', // BITMAP_SHINY+4
  hole: 'Hole.jpg', // BITMAP_HOLE
  twintailWater: 'water.jpg', // BITMAP_TWINTAIL_WATER
  twlight: 'twlighthik01.jpg', // BITMAP_TWLIGHT (Data/Skill)
  flash: 'Flashing.jpg', // BITMAP_FLASH
  inferno: 'Inferno.jpg', // BITMAP_INFERNO
  waterfall3: 'WATERFALL3.jpg', // BITMAP_WATERFALL_3
  waterfall5: 'WATERFALL5.jpg', // BITMAP_WATERFALL_5
  explosion2: 'DinoE.jpg', // BITMAP_EXPLOTION+1
  advSmoke2: 'fi02.tga', // BITMAP_ADV_SMOKE+1
  lightning2: 'lightning2.jpg', // BITMAP_LIGHTNING+1
  groundWind: 'ground_wind.jpg', // BITMAP_GROUND_WIND
  impact: 'Impack03.jpg', // BITMAP_IMPACT
  orora: 'hikorora.jpg', // BITMAP_ORORA
  lightMarks: 'lightmarks.jpg', // BITMAP_LIGHT_MARKS
  damage1: 'Damage1.jpg', // BITMAP_DAMAGE1
  damage2: 'Damage2.jpg', // BITMAP_DAMAGE2
  cloud: 'clouds.jpg', // BITMAP_CLOUD
  torchFire: 'Torchfire.jpg', // BITMAP_TORCH_FIRE (MapManager.cpp loads it for the event maps)
  ghostCloud: 'ghosteffect01.jpg', // BITMAP_GHOST_CLOUD1
  waterfall1: 'waterFall1.jpg', // BITMAP_WATERFALL_1
  waterfall2: 'waterFall2.jpg', // BITMAP_WATERFALL_2
  waterfall4: 'waterFall4.jpg', // BITMAP_WATERFALL_4
  trueFire: 'fantaF.jpg', // BITMAP_TRUE_FIRE
  trueBlue: 'fantaB.jpg', // BITMAP_TRUE_BLUE
  fireMono1: 'firehik_mono01.jpg', // BITMAP_FIRE_HIK1_MONO
  fireMono2: 'firehik_mono02.jpg', // BITMAP_FIRE_HIK2_MONO
  fireMono3: 'firehik_mono03.jpg', // BITMAP_FIRE_HIK3_MONO
  // Two of the maps' own folders ("folder/file"):
  bubble: 'Object8/drop01.jpg', // BITMAP_BUBBLE: nine bubbles in a 4 x 4 sheet
  kanturuMark: 'Object39/k_effect_01.jpg', // BITMAP_KANTURU_2ND_EFFECT1
  // Season 9's own textures of the rank 6-9 master skills (masterSkillEffects.ts): "s9:" files come from the Season 9
  // pack (/data/s9/Effect, /data/s9/Skill), whatever season the world plays.
  ironDefenseMark: 's9:mzine_irondefence.jpg', // Iron Defense's emblem
  bloodHowlMark: 's9:bloodhow.jpg', // Blood Howling's skull
  magicGroundRed: 's9:magic_ground1_4red.jpg', // a red ring on the ground
  magicGround13: 's9:magic_ground1_3.jpg', // a white ring on the ground
  shockWave2: 's9:Shockwave2.jpg', // a ring of streaks
  groundStar: 's9:ground_star.jpg', // a star burst
  groundCrack: 's9:ground_crack01.tga', // cracked ground
  sharkeArrows: 's9:sharke_arrows01.jpg', // an arrow's streak
} as const;

export type BitmapName = keyof typeof BITMAPS;

/** A BITMAPS file with this prefix is Season 9's: it is loaded from /data/s9/ in every season. */
export const S9_BITMAP = 's9:';

/**
 * How long a resting cloud (BITMAP_CLOUD 0-5, 7: Chaos Castle's cloud boxes) lives here, in ticks. The desktop makes a
 * box's clouds once and keeps them while the box is in view; here the box makes one now and then
 * (game/markerEffects.ts) and each fades in, lives this long and fades out (ambientParticles.ts), so about as many float
 * round a box near the hero.
 */
export const RESTING_CLOUD_TICKS = 500;

/** A loaded effect texture and its size in pixels (sprites are Width x Height times their scale). */
export interface EffectTexture {
  texture: THREE.Texture;
  width: number;
  height: number;
  /** Three colour components (a JPEG): drawn glowing (additive) as particles. */
  opaque: boolean;
}

const effectTextures = new Map<BitmapName, EffectTexture | null>();
const effectTextureLoads = new Map<BitmapName, Promise<EffectTexture | null>>();

function imageSize(image: unknown): { width: number; height: number } {
  if (image && typeof image === 'object' && 'width' in image && 'height' in image) {
    const { width, height } = image as { width: unknown; height: unknown };
    if (typeof width === 'number' && typeof height === 'number') return { width, height };
  }
  return { width: 0, height: 0 };
}

/** The texture of a bitmap once loaded (undefined while loading, null if missing). Starts the load. */
export function effectTexture(name: BitmapName): EffectTexture | null | undefined {
  if (!effectTextureLoads.has(name)) {
    const file: string = BITMAPS[name];
    const s9 = file.startsWith(S9_BITMAP);
    const slash = file.indexOf('/');
    const folders = s9 ? ['s9/Effect', 's9/Skill'] : slash > 0 ? [file.slice(0, slash)] : ['Effect', 'Skill'];
    effectTextureLoads.set(name, loadTexture(folders, s9 ? file.slice(S9_BITMAP.length) : file.slice(slash + 1)).then((texture) => {
      const loaded = texture ? { texture, ...imageSize(texture.image), opaque: !file.toLowerCase().endsWith('.tga') } : null;
      effectTextures.set(name, loaded);
      return loaded;
    }));
  }
  return effectTextures.get(name);
}

/** Starts loading the given textures; resolves when all are loaded (or missing). */
export function preloadEffectTextures(names: readonly BitmapName[]): Promise<void> {
  for (const name of names) effectTexture(name);
  return Promise.all(names.map((name) => effectTextureLoads.get(name))).then(() => undefined);
}
