// The rank 6-9 active skills of the master tree (Blood Storm, Earth Prison, Iron Defense, Blood Howling, Poison Arrow,
// Bless, Cure, Party Healing) with Season 9's own models and textures, from the Season 9 pack (/data/s9/Skill and
// /data/s9/Effect, served in every season). The desktop's source has no code for these skills; each recipe puts together
// the files the Season 9 client loads as one group for the skill (its model list: blood_storm_sword, blood_stom_small,
// blood_stom_big, impact_force, shock_wave_plan; earth_prison_tower with earthprison_b and impact_force02;
// Poison_arrow01 with sharke_arrows01; cylinder_force with bloodhow and magic_ground1_4 with magic_ground1_4red;
// Magic_type01 and Magic_type_rotae01 with mzine_irondefence; GeoSphere01 with magic_ground1_3/1_4 and Shockwave2),
// laid out like the nearest skills the desktop draws. Each recipe also makes particles from the base game, so a game
// without the Season 9 pack still shows the cast.
//
// Summon Satyros (432) and Blind (461/463) keep the ported effects of the elf's summons and the Summoner's Blind
// (skills.ts MASTER_ACTIVE_LOOKS): the Season 9 files have no models of their own for them.

import * as THREE from 'three';
import { createAngle2D, randInt } from './core.js';
import type { EffectSystem } from './effectSystem.js';
import { EXTRA_EFFECTS } from './extraEffects.js';
import type { ExtraEffect } from './extraEffects.js';
import type { Effect, EffectOwner } from './types.js';

/** The base skills that have Season 9 effects here (strengtheners show their base skill's). */
export const MasterActiveSkill = {
  BLOOD_STORM: 344,
  CURE: 425,
  PARTY_HEALING: 426,
  POISON_ARROW: 427,
  BLESS: 430,
  EARTH_PRISON: 495,
  IRON_DEFENSE: 521,
  BLOOD_HOWLING: 565,
} as const;

/** Each rank 6-9 skill and strengthener with its own effect here, and the base skill whose effect it shows. */
export const MASTER_ACTIVE_EFFECTS: ReadonlyMap<number, number> = new Map([
  [344, 344], [346, 344], [495, 495], [497, 495], [521, 521], [524, 521], [565, 565], [567, 565],
  [427, 427], [434, 427], [430, 430], [433, 430], [425, 425], [426, 426], [429, 426],
]);

/** The Season 9 models (directory under /data, file), by effect type. */
export const MASTER_ACTIVE_MODELS = {
  bloodStormSword: ['s9/Skill', 'blood_storm_sword.bmd'],
  bloodStormFall: ['s9/Skill', 'blood_stom_small.bmd'],
  bloodStormFallBig: ['s9/Skill', 'blood_stom_big.bmd'],
  bloodStormImpact: ['s9/Skill', 'impact_force.bmd'],
  earthPrisonTower: ['s9/Skill', 'earth_prison_tower.bmd'],
  earthPrisonGlow: ['s9/Skill', 'earth_prison_tower.bmd'],
  earthPrisonColumn: ['s9/Skill', 'impact_force02.bmd'],
  poisonArrow: ['s9/Skill', 'Poison_arrow01.bmd'],
  ironDefenseCircle: ['s9/Effect', 'Magic_type01.bmd'],
  runeCircle: ['s9/Effect', 'Magic_type_rotae01.bmd'],
  bloodHowlColumn: ['s9/Effect', 'cylinder_force.bmd'],
  bloodHowlRing: ['s9/Skill', 'magic_ground1_4.bmd'],
  blessSphere: ['s9/Skill', 'GeoSphere01.bmd'],
  cureBurst: ['s9/Effect', 'light_pin01.bmd'],
} as const satisfies Record<string, readonly [string, string]>;

const WHITE = new THREE.Vector3(1, 1, 1);
const RED = new THREE.Vector3(1, 0.25, 0.2);
const GOLD = new THREE.Vector3(1, 0.8, 0.4);
const GREEN = new THREE.Vector3(0.45, 1, 0.4);
const EARTH = new THREE.Vector3(0.75, 0.6, 0.4);
const BLUE = new THREE.Vector3(0.4, 0.7, 1);

type Point = { readonly x: number; readonly y: number; readonly z: number };
/** A new point at `p`'s place, at height z. */
function atHeight(p: Point, z: number): THREE.Vector3 {
  return new THREE.Vector3(p.x, p.y, z);
}
/** A new point `by` away from `p`. */
function offset(p: Point, by: THREE.Vector3): THREE.Vector3 {
  return new THREE.Vector3(p.x + by.x, p.y + by.y, p.z + by.z);
}

/** Ticks over which a model fades out at the end of its life. */
const FADE_TICKS = 10;

function fade(o: Effect, ticks = FADE_TICKS): number {
  return o.lifeTime < ticks ? Math.max(0, o.lifeTime / ticks) : 1;
}

/** Keeps the effect on its owner's feet while the owner lives; false once the owner is gone. */
function follow(o: Effect, height = 0): boolean {
  const owner = o.owner;
  if (!owner) return true;
  if (owner.isLive && !owner.isLive()) return false;
  o.position.set(owner.position.x, owner.position.y, owner.position.z + height);
  return true;
}

// ---------------------------------------------------------------------------
// Blood Storm: the storm of red swords turning over the aimed cell, swords falling around it, the impact's rings.
// ---------------------------------------------------------------------------

// blood_storm_sword.bmd: its one action (41 keys) is a fan of red swords raised over the knight (keys 0-8) that flies up
// into the sky (keys 12-20, up to 2700 high), with their red swing.
EXTRA_EFFECTS.bloodStormSword = {
  model: [...MASTER_ACTIVE_MODELS.bloodStormSword],
  prewarmBlendMesh: 0,
  create: (o) => {
    o.lifeTime = 24;
    o.velocity = 0.9; // keys 0-21: raised, then flying up out of sight
    o.blendMesh = 0; // the swing (blood_stomswing) glows, the swords (blood_stomsword) are drawn as they are
    o.scale = 1.1;
    return true;
  },
  move: (o, system) => {
    o.blendMeshLight = fade(o, 6);
    o.alpha = fade(o, 6);
    system.groundLight(o.position, 0.8 * o.alpha, 0.15 * o.alpha, 0.1 * o.alpha, 3);
    if (o.lifeTime % 3 === 0) {
      const p = offset(o.position, new THREE.Vector3(randInt(240) - 120, randInt(240) - 120, 60 + randInt(120)));
      system.createParticle('spark', p, o.angle, RED);
    }
    return true;
  },
};

// blood_stom_small / _big.bmd: a sword falls from high above into the ground, throws blood and sparks where it lands,
// stays a moment and fades.
function fallingSword(big: boolean): ExtraEffect {
  return {
    model: [...(big ? MASTER_ACTIVE_MODELS.bloodStormFallBig : MASTER_ACTIVE_MODELS.bloodStormFall)],
    create: (o, system) => {
      o.lifeTime = big ? 34 : 26;
      o.scale = big ? 0.8 : 1;
      // Its blade hangs below its origin (412 long, the small one 162): it stops with two thirds of it in the ground.
      o.counter = system.heightAt(o.position.x, o.position.y) + (big ? 412 * 0.8 : 162) / 3;
      o.position.z = o.counter + (big ? 900 : 700);
      o.angle.set(0, 0, randInt(360));
      return true;
    },
    move: (o, system) => {
      const ground = o.counter;
      if (o.position.z > ground) {
        o.position.z = Math.max(ground, o.position.z - (big ? 70 : 60));
        if (o.position.z === ground) {
          for (let i = 0; i < (big ? 10 : 5); i++) system.createParticle('blood2', o.position, o.angle, RED);
          for (let i = 0; i < (big ? 12 : 6); i++) system.createParticle('spark', atHeight(o.position, ground + 20), o.angle, RED);
          system.createSprite('shockWave2', atHeight(o.position, ground + 30), big ? 2.5 : 1.2, RED);
          if (big) system.setEarthQuakeAt(o.position, 4);
        }
      }
      o.blendMeshLight = fade(o) * 1.2;
      o.alpha = fade(o);
      return false;
    },
  };
}
EXTRA_EFFECTS.bloodStormFall = fallingSword(false);
EXTRA_EFFECTS.bloodStormFallBig = fallingSword(true);

// impact_force.bmd: the impact's rings (magic_ground1, Shockwave2, ground_star) widening on the ground.
EXTRA_EFFECTS.bloodStormImpact = {
  model: [...MASTER_ACTIVE_MODELS.bloodStormImpact],
  prewarmBlendMesh: -2,
  create: (o) => {
    o.lifeTime = 24;
    o.blendMesh = -2;
    o.scale = 0.4;
    return true;
  },
  move: (o) => {
    o.scale += 0.05;
    o.angle.z += 6;
    o.blendMeshLight = fade(o, 14);
    o.alpha = fade(o, 14);
    return false;
  },
  draw: (o, system) => {
    const light = RED.clone().multiplyScalar(fade(o, 14));
    system.quads.decal('magicGroundRed', 'glow', o.position.x, o.position.y, 1.5 + o.scale * 2, light, o.angle.z, (x, y) => system.heightAt(x, y), o.position.z);
  },
};

function bloodStorm(system: EffectSystem, caster: EffectOwner, center: THREE.Vector3): void {
  // The fan of swords rises over the knight, facing the aimed cell, and flies up into the sky (its keys 8-20)...
  const facing = new THREE.Vector3(0, 0, createAngle2D(caster.position, center));
  system.createEffect('bloodStormSword', atHeight(caster.position, caster.position.z), facing, WHITE);
  let tick = 0;
  system.schedule(() => {
    tick++;
    // ... and comes down on the aimed cell: the big sword in its middle, the small ones around it.
    if (tick === 12) system.createEffect('bloodStormImpact', center, new THREE.Vector3(), WHITE);
    if (tick === 14) system.createEffect('bloodStormFallBig', center, new THREE.Vector3(), WHITE);
    if (tick >= 10 && tick <= 34 && tick % 3 === 0) {
      const a = randInt(360) * Math.PI / 180, r = 80 + randInt(130);
      system.createEffect('bloodStormFall', offset(center, new THREE.Vector3(Math.cos(a) * r, Math.sin(a) * r, 0)), new THREE.Vector3(), WHITE);
    }
    return tick < 36;
  });
}

// ---------------------------------------------------------------------------
// Earth Prison: a prison tower rises from cracked ground at the aimed cell, its light glows through, stones fly.
// ---------------------------------------------------------------------------

// earth_prison_tower.bmd: its one action (71 keys) raises the walls out of the ground (keys 7-14), holds them and breaks
// them apart (keys 56-63); key 70 is underground again, so the life ends before it.
const TOWER_TICKS = 56;
const TOWER_SPEED = 1.15;
EXTRA_EFFECTS.earthPrisonTower = {
  model: [...MASTER_ACTIVE_MODELS.earthPrisonTower],
  create: (o, system) => {
    o.lifeTime = TOWER_TICKS;
    o.velocity = TOWER_SPEED;
    o.position.z = system.heightAt(o.position.x, o.position.y);
    return true;
  },
  move: (o, system) => {
    o.alpha = fade(o);
    if (o.lifeTime > TOWER_TICKS - 14 && o.lifeTime % 2 === 0) {
      const p = offset(o.position, new THREE.Vector3(randInt(200) - 100, randInt(200) - 100, 10));
      system.createParticle('smoke', p, o.angle, EARTH);
    }
    return true;
  },
  draw: (o, system) => {
    system.quads.decal('groundCrack', 'alpha', o.position.x, o.position.y, 3.5, WHITE.clone().multiplyScalar(fade(o)), 0, (x, y) => system.heightAt(x, y), o.position.z);
  },
};

// The same tower drawn bright with earthprison_b (the prison's blue light) over the stone one.
EXTRA_EFFECTS.earthPrisonGlow = {
  model: [...MASTER_ACTIVE_MODELS.earthPrisonGlow],
  skin: () => 'earthprison_b.jpg',
  skins: ['earthprison_b.jpg'],
  prewarmBlendMesh: -2,
  create: (o, system) => {
    o.lifeTime = TOWER_TICKS;
    o.velocity = TOWER_SPEED;
    o.blendMesh = -2;
    o.scale = 1.02;
    o.position.z = system.heightAt(o.position.x, o.position.y);
    return true;
  },
  move: (o, system) => {
    o.blendMeshLight = (0.6 + Math.sin(o.lifeTime * 0.4) * 0.2) * fade(o);
    o.blendMeshTexCoordV -= 0.03;
    system.groundLight(o.position, 0.2 * o.blendMeshLight, 0.4 * o.blendMeshLight, o.blendMeshLight, 3);
    return true;
  },
};

// impact_force02.bmd: a column of light lines rising from the ground and widening.
EXTRA_EFFECTS.earthPrisonColumn = {
  model: [...MASTER_ACTIVE_MODELS.earthPrisonColumn],
  prewarmBlendMesh: -2,
  create: (o, system) => {
    o.lifeTime = 22;
    o.blendMesh = -2;
    o.scale = 0.3;
    o.position.z = system.heightAt(o.position.x, o.position.y);
    return true;
  },
  move: (o) => {
    o.scale += 0.04;
    o.angle.z += 8;
    o.blendMeshLight = fade(o, 12);
    o.blendMeshTexCoordV += 0.05;
    return false;
  },
};

function earthPrison(system: EffectSystem, center: THREE.Vector3): void {
  system.createEffect('earthPrisonColumn', center, new THREE.Vector3(), EARTH);
  system.createEffect('earthPrisonTower', center, new THREE.Vector3(), WHITE);
  system.createEffect('earthPrisonGlow', center, new THREE.Vector3(), BLUE);
  system.setEarthQuakeAt(center, 3);
  for (let i = 0; i < 8; i++) {
    const a = i * Math.PI / 4, r = 120;
    system.createEffect('stone1', offset(center, new THREE.Vector3(Math.cos(a) * r, Math.sin(a) * r, 0)), new THREE.Vector3(0, 0, randInt(360)), WHITE);
  }
}

// ---------------------------------------------------------------------------
// Iron Defense and Blood Howling: a rune circle turning under the caster, Iron Defense's emblem or Blood Howling's
// skull over it; Blood Howling also a red column of lines and a red ring.
// ---------------------------------------------------------------------------

// Magic_type01.bmd: Iron Defense's wide rune circle on the ground.
EXTRA_EFFECTS.ironDefenseCircle = {
  model: [...MASTER_ACTIVE_MODELS.ironDefenseCircle],
  prewarmBlendMesh: -2,
  create: (o) => {
    o.lifeTime = 40;
    o.blendMesh = -2;
    o.scale = 0.05;
    return true;
  },
  move: (o) => {
    if (!follow(o, 3)) { o.live = false; return false; }
    o.scale = Math.min(0.4, o.scale + 0.04);
    o.angle.z -= 3;
    o.blendMeshLight = fade(o) * 1.1;
    return false;
  },
};

// Magic_type_rotae01.bmd: a turning rune ring (mzine_typer2) with a skull (bloodhow) and lights (lightmarks).
// SubType 0 (Iron Defense) hides the skull; SubType 1 (Blood Howling) shows it, in red.
EXTRA_EFFECTS.runeCircle = {
  model: [...MASTER_ACTIVE_MODELS.runeCircle],
  prewarmBlendMesh: -2,
  create: (o) => {
    o.lifeTime = 40;
    o.blendMesh = -2;
    o.scale = 0.2;
    return true;
  },
  move: (o) => {
    if (!follow(o, 5)) { o.live = false; return false; }
    o.scale = Math.min(o.subType === 0 ? 0.55 : 0.5, o.scale + 0.06);
    o.angle.z += o.subType === 0 ? 5 : -7;
    o.blendMeshLight = fade(o) * 1.2;
    return false;
  },
  paint: (o, meshIndex, material) => {
    if (o.subType === 0 && meshIndex === 1) material.visible = false;
  },
};

// The emblem rising over the caster's head and fading (Iron Defense's or Blood Howling's).
EXTRA_EFFECTS.masterEmblem = {
  create: (o) => {
    o.lifeTime = 36;
    return o.owner !== null;
  },
  move: (o) => {
    if (!follow(o, 0)) { o.live = false; return false; }
    o.counter += 1;
    return false;
  },
  sprites: (o, system) => {
    const rise = Math.min(1, o.counter / 10);
    const light = (o.subType === 0 ? GOLD : RED).clone().multiplyScalar(fade(o, 12) * rise);
    system.createSprite(o.subType === 0 ? 'ironDefenseMark' : 'bloodHowlMark', atHeight(o.position, o.position.z + 150 + o.counter * 2), 1.2 + rise * 0.6, light);
  },
};

// cylinder_force.bmd: a column of rising lines around the fighter.
EXTRA_EFFECTS.bloodHowlColumn = {
  model: [...MASTER_ACTIVE_MODELS.bloodHowlColumn],
  prewarmBlendMesh: -2,
  create: (o) => {
    o.lifeTime = 30;
    o.blendMesh = -2;
    o.scale = 0.6;
    return true;
  },
  move: (o) => {
    if (!follow(o, 0)) { o.live = false; return false; }
    o.scale = Math.min(1.2, o.scale + 0.05);
    o.angle.z += 10;
    o.blendMeshTexCoordV -= 0.06;
    o.blendMeshLight = fade(o) * 1.3;
    return false;
  },
};

// magic_ground1_4.bmd (magic_ground1_4red): a red ring widening on the ground.
EXTRA_EFFECTS.bloodHowlRing = {
  model: [...MASTER_ACTIVE_MODELS.bloodHowlRing],
  prewarmBlendMesh: -2,
  create: (o) => {
    o.lifeTime = 20;
    o.blendMesh = -2;
    o.scale = 1;
    return true;
  },
  move: (o) => {
    if (!follow(o, 2)) { o.live = false; return false; }
    o.scale += 0.4;
    o.blendMeshLight = fade(o, 12);
    return false;
  },
};

function ironDefense(system: EffectSystem, caster: EffectOwner): void {
  system.createEffect('ironDefenseCircle', caster.position, new THREE.Vector3(), GOLD, 0, caster);
  system.createEffect('runeCircle', caster.position, new THREE.Vector3(), GOLD, 0, caster);
  system.createEffect('masterEmblem', caster.position, new THREE.Vector3(), GOLD, 0, caster);
  for (let i = 0; i < 10; i++) {
    const a = i * Math.PI / 5;
    system.createParticle('light', offset(caster.position, new THREE.Vector3(Math.cos(a) * 90, Math.sin(a) * 90, 40)), caster.angle, GOLD);
  }
}

function bloodHowling(system: EffectSystem, caster: EffectOwner): void {
  system.createEffect('bloodHowlColumn', caster.position, new THREE.Vector3(), RED, 0, caster);
  system.createEffect('bloodHowlRing', caster.position, new THREE.Vector3(), WHITE, 0, caster);
  system.createEffect('runeCircle', caster.position, new THREE.Vector3(), RED, 1, caster);
  system.createEffect('masterEmblem', caster.position, new THREE.Vector3(), RED, 1, caster);
  for (let i = 0; i < 8; i++) system.createParticle('blood2', atHeight(caster.position, caster.position.z + 120), caster.angle, RED);
  system.setEarthQuakeAt(caster.position, 2);
}

// ---------------------------------------------------------------------------
// Poison Arrow: Poison_arrow01 flies at the target with a green streak and bursts in a poison cloud.
// ---------------------------------------------------------------------------

const ARROW_SPEED = 70;
const ARROW_HEIGHT = 110;

EXTRA_EFFECTS.poisonArrow = {
  model: [...MASTER_ACTIVE_MODELS.poisonArrow],
  prewarmBlendMesh: -2,
  create: (o) => {
    o.lifeTime = 30;
    o.blendMesh = -2;
    o.blendMeshLight = 1.2;
    o.scale = 0.5;
    return o.target !== null;
  },
  move: (o, system) => {
    const target = o.target;
    if (!target || (target.isLive && !target.isLive())) { o.live = false; return false; }
    const aim = atHeight(target.position, target.position.z + ARROW_HEIGHT);
    const toward = aim.clone().sub(o.position);
    const distance = toward.length();
    o.angle.z = createAngle2D(o.position, aim);
    system.createSprite('sharkeArrows', o.position, 0.5, GREEN, null, 90 - o.angle.z);
    system.createParticle('smoke', o.position, o.angle, GREEN);
    if (distance <= ARROW_SPEED) {
      system.createEffect('poison', target.position, new THREE.Vector3(0, 0, randInt(360)), GREEN);
      for (let i = 0; i < 8; i++) system.createParticle('spark', aim, o.angle, GREEN);
      system.createSprite('groundStar', aim, 2, GREEN);
      o.live = false;
      return false;
    }
    o.position.add(toward.multiplyScalar(ARROW_SPEED / distance));
    return false;
  },
};

function poisonArrow(system: EffectSystem, caster: EffectOwner, target: EffectOwner | null): void {
  if (!target) return;
  const start = atHeight(caster.position, caster.position.z + ARROW_HEIGHT);
  system.createEffect('poisonArrow', start, new THREE.Vector3(0, 0, createAngle2D(caster.position, target.position)), WHITE, 0, caster, 0, { target });
}

// ---------------------------------------------------------------------------
// Bless, Cure, Party Healing: GeoSphere01's watery shell around the blessed player; light_pin01's burst on the cured
// one; Party Healing a green ring of magic_ground1_3 widening from the elf over the party, with Heal's circle.
// ---------------------------------------------------------------------------

EXTRA_EFFECTS.blessSphere = {
  model: [...MASTER_ACTIVE_MODELS.blessSphere],
  prewarmBlendMesh: -2,
  create: (o) => {
    o.lifeTime = 45;
    o.blendMesh = -2;
    o.scale = 0.2;
    return true;
  },
  move: (o) => {
    if (!follow(o, 90)) { o.live = false; return false; }
    o.scale = Math.min(1.1, o.scale + 0.1);
    o.angle.z += 4;
    o.blendMeshTexCoordU += 0.01;
    o.blendMeshLight = fade(o, 15) * 1.6;
    return false;
  },
  sprites: (o, system) => {
    if (o.lifeTime % 3 === 0) {
      const p = offset(o.position, new THREE.Vector3(randInt(160) - 80, randInt(160) - 80, randInt(120) - 60));
      system.createSprite('shiny2', p, 0.6, GOLD, null, randInt(360));
    }
  },
};

EXTRA_EFFECTS.cureBurst = {
  model: [...MASTER_ACTIVE_MODELS.cureBurst],
  prewarmBlendMesh: -2,
  create: (o) => {
    o.lifeTime = 28;
    o.blendMesh = -2;
    o.scale = 0.1;
    return true;
  },
  move: (o) => {
    if (!follow(o, 100)) { o.live = false; return false; }
    o.scale = Math.min(0.9, o.scale + 0.06);
    o.angle.z += 15;
    o.blendMeshLight = fade(o, 12) * 1.6;
    return false;
  },
};

EXTRA_EFFECTS.partyHealingRing = {
  create: (o) => {
    o.lifeTime = 25;
    o.scale = 1;
    return true;
  },
  move: (o) => {
    if (!follow(o, 0)) { o.live = false; return false; }
    o.scale += 0.45;
    return false;
  },
  draw: (o, system) => {
    const light = GREEN.clone().multiplyScalar(fade(o, 12));
    system.quads.decal('magicGround13', 'glow', o.position.x, o.position.y, o.scale, light, 0, (x, y) => system.heightAt(x, y), o.position.z);
  },
};

function bless(system: EffectSystem, on: EffectOwner): void {
  system.createEffect('blessSphere', on.position, new THREE.Vector3(), GOLD, 0, on);
  system.createEffect('magicGround2', on.position, on.angle, WHITE, 3, on);
}

function cure(system: EffectSystem, on: EffectOwner): void {
  system.createEffect('cureBurst', on.position, new THREE.Vector3(), WHITE, 0, on);
  system.createEffect('magicGround2', on.position, on.angle, WHITE, 2, on);
  for (let i = 0; i < 6; i++) system.createParticle('light', atHeight(on.position, on.position.z + 60 + randInt(80)), on.angle, GREEN);
}

function partyHealing(system: EffectSystem, caster: EffectOwner, on: EffectOwner): void {
  system.createEffect('partyHealingRing', caster.position, new THREE.Vector3(), GREEN, 0, caster);
  system.createEffect('magicGround2', on.position, on.angle, WHITE, 2, on);
  system.createEffect('cureBurst', on.position, new THREE.Vector3(), GREEN, 0, on);
}

/** The world point of a cell's centre on the ground. */
function cellCenter(system: EffectSystem, cell: { x: number; y: number }): THREE.Vector3 {
  const x = (cell.x + 0.5) * 100, y = (cell.y + 0.5) * 100;
  return new THREE.Vector3(x, y, system.heightAt(x, y));
}

/**
 * Plays a rank 6-9 active skill's Season 9 effect; false for a skill without one here (the caller then shows its
 * ported look). `cell` is the aimed cell of the area skills.
 */
export function playMasterActiveEffect(system: EffectSystem, skill: number, caster: EffectOwner, target: EffectOwner | null,
  cell: { x: number; y: number } | null = null): boolean {
  const base = MASTER_ACTIVE_EFFECTS.get(skill);
  if (base === undefined) return false;
  const on = target ?? caster;
  const center = cell ? cellCenter(system, cell) : atHeight(on.position, on.position.z);
  switch (base) {
    case MasterActiveSkill.BLOOD_STORM: bloodStorm(system, caster, center); return true;
    case MasterActiveSkill.EARTH_PRISON: earthPrison(system, center); return true;
    case MasterActiveSkill.IRON_DEFENSE: ironDefense(system, caster); return true;
    case MasterActiveSkill.BLOOD_HOWLING: bloodHowling(system, caster); return true;
    case MasterActiveSkill.POISON_ARROW: poisonArrow(system, caster, target); return true;
    case MasterActiveSkill.BLESS: bless(system, on); return true;
    case MasterActiveSkill.CURE: cure(system, on); return true;
    case MasterActiveSkill.PARTY_HEALING: partyHealing(system, caster, on); return true;
    default: return false;
  }
}
