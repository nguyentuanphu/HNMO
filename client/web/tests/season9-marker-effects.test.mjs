// The maps' effect markers give off what they stand for (src/game/markerEffects.ts), with the particles they
// use (src/render/effects/ambientParticles.ts, the smoke SubTypes in effectSystem.ts), while the cubes stay hidden.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const js = (file) => pathToFileURL(path.resolve(__dirname, '../public/js', file)).href;
const { HIDDEN_OBJECTS, drawnObjects, drawsGround, filesFolder, skyColor } = await import(js('world.js'));
const markers = await import(js('game/markerEffects.js'));
const { MARKER_EFFECTS, MARKERS_WITHOUT_EFFECT, markerEmitters, MarkerEffects, FULL_BUDGET, REDUCED_BUDGET, markerChance } = markers;

const SEASON9_MAPS = [91, 92, 95, 96, 97, 98, 99, 100, 101];
const sorted = (list) => [...list].sort((a, b) => a - b);

test('every hidden marker of every map gives off its effect or is listed as giving off none, with the reason', () => {
  const maps = new Set([HIDDEN_OBJECTS, MARKER_EFFECTS, MARKERS_WITHOUT_EFFECT].flatMap((rows) => Object.keys(rows)));
  for (const map of maps) {
    const covered = sorted([...Object.keys(MARKER_EFFECTS[map] ?? {}).map(Number), ...(MARKERS_WITHOUT_EFFECT[map] ?? [])]);
    assert.deepEqual(covered, sorted(new Set(HIDDEN_OBJECTS[map])), `map ${map}`);
  }
});

test('the markers that give off an effect stay hidden', () => {
  for (const [map, types] of Object.entries(MARKER_EFFECTS)) {
    for (const type of Object.keys(types).map(Number)) {
      assert.ok(HIDDEN_OBJECTS[map].includes(type), `map ${map} type ${type} is hidden`);
      const objects = [{ type, position: [100, 100, 0], angle: [0, 0, 0], scale: 1 }];
      assert.equal(drawnObjects({ worldNumber: filesFolder(Number(map)), mapNumber: Number(map), objects }).size, 0, `map ${map} type ${type} not drawn`);
    }
  }
});

test('maps with the same files give off the same, and the older maps have their rows', () => {
  for (const map of [18, 23, 53]) assert.deepEqual(MARKER_EFFECTS[map], MARKER_EFFECTS[97], `map ${map}`);
  for (const map of [45, 46, 47, 48, 49, 50]) assert.deepEqual(MARKER_EFFECTS[map], MARKER_EFFECTS[98], `map ${map}`);
  for (const map of [25, 26, 27, 28, 29, 36]) assert.deepEqual(MARKER_EFFECTS[map], MARKER_EFFECTS[24], `map ${map}`);
  assert.deepEqual(MARKER_EFFECTS[54], MARKER_EFFECTS[33]);
  assert.deepEqual(MARKER_EFFECTS[81], MARKER_EFFECTS[80]);
  // Doppelganger's volcano has Vulcanus's boxes and its own marks.
  assert.deepEqual({ ...MARKER_EFFECTS[63], 47: 'iceFlame', 48: 'lightsRising' }, { ...MARKER_EFFECTS[66] });
  assert.deepEqual([57, 71, 72, 77, 78].map((t) => MARKER_EFFECTS[34][t]), ['flameSmoke', 'flameSmall', 'smokeLamp', 'mistGreen', 'mistTeal'], 'Crywolf');
  assert.deepEqual([56, 59, 67].map((t) => MARKER_EFFECTS[33][t]), ['mistFall', 'cloudBlue', 'lowFlame'], 'Aida');
  assert.deepEqual([0, 54, 58, 59, 60, 61].map((t) => MARKER_EFFECTS[51][t]), ['flameTall', 'fallSlow', 'fallFoam', 'splashHigh', 'cloudTown', 'flameBlue'], 'Elbeland');
});

test('the torches of Dungeon and the lamps of Devias burn', async () => {
  const { objectFires } = await import(js('game/objectFires.js'));
  assert.equal(typeof objectFires, 'function');
  const at = (map, type) => objectFires(map, [{ type, position: [100, 200, 300], angle: [0, 0, 0], scale: 1.5 }], () => new THREE.Vector3(1, 1, 1));
  for (const [map, type, z] of [[1, 41, 540], [1, 42, 490], [2, 66, 350], [2, 30, 460]]) {
    const fires = at(map, type);
    assert.equal(fires.length, 1, `map ${map} type ${type}`);
    assert.equal(fires[0].position.z, z);
    assert.equal(fires[0].scale, 1.5);
  }
});

test('no Season 9 marker is left without an effect', () => {
  for (const map of SEASON9_MAPS) assert.equal(MARKERS_WITHOUT_EFFECT[map], undefined, `map ${map}`);
  for (const map of [95, 96]) assert.equal(MARKER_EFFECTS[map][67], 'heatHaze', `Debenter's heat haze box, map ${map}`);
  for (const map of [98, 99]) assert.equal(MARKER_EFFECTS[map][78], 'fallingStones', `Illusion Temple League's falling stone box, map ${map}`);
  // Chaos Castle Survival: Chaos Castle's cloud boxes 6-12 (UpdateChaosCastleObjectEffects).
  assert.deepEqual({ ...MARKER_EFFECTS[97] }, {
    6: 'castleCloud0', 7: 'castleCloud1', 8: 'castleCloud2', 9: 'castleCloud3', 10: 'castleCloud4', 11: 'castleCloud5', 12: 'castleCloudDark',
  });
});

test('a Chaos Castle cloud box keeps about as many clouds as the desktop makes for it', () => {
  // The desktop makes 10 (6-8), 5 (9-11) or 7 (12) once; here each lives 500 ticks, made at count / 500 a tick.
  for (const [kind, count] of [['castleCloud0', 10], ['castleCloud3', 5], ['castleCloudDark', 7]]) {
    assert.ok(Math.abs(markerChance(kind) * 500 - count) < 1e-9, kind);
  }
  const fx = fakeEffects();
  const effects = new MarkerEffects(markerEmitters(97, [6, 7, 8, 9, 10, 11, 12].map((type) => ({ type, position: [5000, 5000, 100], angle: [0, 0, 0], scale: 1 }))));
  for (let tick = 0; tick < 5000; tick++) effects.tick(fx, 5000, 5000, tick, FULL_BUDGET);
  assert.ok(fx.made.every((p) => p.type === 'cloud'));
  assert.deepEqual(sorted(new Set(fx.made.map((p) => p.subType))), [0, 1, 2, 3, 4, 5, 7]);
});

test('Icarus is ways and clouds in a blue sky, without a ground', () => {
  for (let map = 0; map <= 101; map++) assert.equal(drawsGround(map), map !== 10, `map ${map}`);
  assert.deepEqual(skyColor(10).toArray().map((c) => Math.round(c * 256)), [3, 25, 44]);
  assert.notDeepEqual(skyColor(0).toArray(), skyColor(10).toArray());
  // The desktop makes 20 clouds round a box of type 0-2 and 10 round one of type 3-5 (ZzzObject.cpp, WD_10HEAVEN).
  for (let type = 0; type <= 5; type++) {
    const kind = MARKER_EFFECTS[10][type];
    assert.ok(Math.abs(markerChance(kind) * 500 - (type < 3 ? 20 : 10)) < 1e-9, kind);
    const fx = fakeEffects();
    const effects = new MarkerEffects(cluster(10, type, 1));
    for (let tick = 0; tick < 3000; tick++) effects.tick(fx, 5000, 5000, tick, FULL_BUDGET);
    assert.ok(fx.made.length > 0 && fx.made.every((p) => p.type === 'cloud' && p.subType === type), kind);
  }
});

test('a falling stone box drops four small stones and a larger one, with dust and smoke', () => {
  const fx = fakeEffects();
  const effects = new MarkerEffects(cluster(99, 78, 1));
  for (let tick = 0; tick < 2000; tick++) effects.tick(fx, 5000, 5000, tick, FULL_BUDGET);
  assert.ok(fx.effects.length > 0, 'some bursts in 80 seconds');
  assert.equal(fx.effects.length % 5, 0);
  assert.ok(fx.effects.every((e) => e.type === 'fallStone'));
  assert.equal(fx.effects.filter((e) => e.subType === 1).length * 5, fx.effects.length, 'one larger stone a burst');
  assert.deepEqual([...new Set(fx.made.map((p) => p.type))].sort(), ['smoke', 'waterfall2']);
});

test('marker kinds map to the older maps\' boxes of the same name', () => {
  // Illusion Temple League = Illusion Temple's 70-79.
  assert.deepEqual({ ...MARKER_EFFECTS[98] }, {
    70: 'fogCyan', 71: 'fogPink', 72: 'fogCyanPink', 73: 'fogWhite', 74: 'fogBlack', 75: 'fogGhost',
    76: 'torchRed', 77: 'torchCyan', 78: 'fallingStones', 79: 'fogThick',
  });
  assert.deepEqual(MARKER_EFFECTS[99], MARKER_EFFECTS[98]);
  // Debenter: fog boxes, the fire box, the smoke box.
  assert.equal(MARKER_EFFECTS[95][58], 'fogCyan');
  assert.equal(MARKER_EFFECTS[95][62], 'fogGhost');
  assert.equal(MARKER_EFFECTS[95][63], 'fireBox');
  assert.equal(MARKER_EFFECTS[95][64], 'fireSmoke');
  assert.deepEqual(MARKER_EFFECTS[96], MARKER_EFFECTS[95]);
  // Uruk Mountain: Vulcanus's and Karutan's.
  assert.equal(MARKER_EFFECTS[100][27], 'fireBox');
  assert.equal(MARKER_EFFECTS[100][89], 'toxicGas');
  assert.equal(MARKER_EFFECTS[100][93], 'fireSmoke');
  assert.equal(MARKER_EFFECTS[100][90], 'heatRed');
  assert.equal(MARKER_EFFECTS[100][105], 'sparklesBlue');
  assert.deepEqual([87, 88, 94].map((t) => MARKER_EFFECTS[101][t]), ['mistFall', 'mistSpray', 'mistDrift']);
  // Acheron: Aida's.
  assert.deepEqual([54, 55, 56, 57, 69].map((t) => MARKER_EFFECTS[91][t]), ['mistFall', 'mistSpray', 'mistDrift', 'firefly', 'waterDrops']);
});

test('the Season 9 scene folders 94 and 95 hide their marker boxes too', () => {
  assert.equal(filesFolder(93), 94);
  assert.equal(filesFolder(94), 95);
  assert.deepEqual(sorted(HIDDEN_OBJECTS[93]), [13, 14, 15, 16, 17, 39, 40, 54, 55, 56]);
  assert.deepEqual(sorted(HIDDEN_OBJECTS[94]), [38, 54]);
});

test('markerEmitters keeps the marker places and skips the rest', () => {
  const objects = [
    { type: 63, position: [1500, 10700, 407], angle: [0, 0, 90], scale: 1 },
    { type: 10, position: [5200, 1300, 273], angle: [0, 0, 0], scale: 0.5 },
    { type: 67, position: [1500, 10600, 683], angle: [0, 0, 0], scale: 1 }, // heat haze
    { type: 68, position: [1500, 10600, 683], angle: [0, 0, 0], scale: 1 }, // not a marker
    { type: 58, position: [Number.NaN, 0, 0], angle: [0, 0, 0], scale: 1 },
  ];
  const emitters = markerEmitters(95, objects);
  assert.deepEqual(emitters.map((e) => e.effect), ['fireBox', 'heatHaze']);
  assert.deepEqual(emitters[0].position.toArray(), [1500, 10700, 407]);
  assert.equal(emitters[0].angle.z, 90);
});

/** A stand-in for the effect system that counts what it is asked to make. */
function fakeEffects(particles = 0) {
  return {
    root: { visible: true }, time: 0, made: [], effects: [], joints: [], sprites: 0, lights: 0, particles,
    createParticle(type, position, angle, light, subType, scale) { this.made.push({ type, subType, scale }); },
    createEffect(type, position, angle, light, subType) { this.effects.push({ type, subType }); return null; },
    createJoint(type, position, target, angle, subType) { this.joints.push({ type, subType }); return null; },
    createSprite() { this.sprites++; },
    groundLight() { this.lights++; },
    counts() { return { particles: this.particles + this.made.length }; },
  };
}

function cluster(map, type, count, at = [5000, 5000, 100]) {
  return markerEmitters(map, Array.from({ length: count }, (_, i) => ({ type, position: [at[0] + i * 10, at[1], at[2]], angle: [0, 0, 0], scale: 1 })));
}

test('a tick stays within the budget and only near markers give off anything', () => {
  const fx = fakeEffects();
  const effects = new MarkerEffects([...cluster(100, 93, 200), ...cluster(100, 93, 50, [50000, 50000, 0])]);
  for (let tick = 0; tick < 50; tick++) {
    const made = effects.tick(fx, 5000, 5000, tick, FULL_BUDGET);
    assert.ok(made <= FULL_BUDGET.particlesPerTick);
  }
  assert.ok(fx.made.length > 0);
  assert.ok(fx.made.every((p) => p.type === 'smoke' && p.subType === 60));
  assert.ok(effects.nearest(5000, 5000, 100, FULL_BUDGET).length <= FULL_BUDGET.markers);
  assert.ok(effects.nearest(5000, 5000, 100, FULL_BUDGET).every((e) => e.position.x < 10000), 'the far cluster is out of range');
});

test('no new particles past the ceiling, and nothing at all with the effects off', () => {
  const full = fakeEffects(FULL_BUDGET.particleCeiling);
  const effects = new MarkerEffects(cluster(99, 76, 10)); // torches: glow every tick, flames on chance
  for (let tick = 0; tick < 20; tick++) effects.tick(full, 5000, 5000, tick, FULL_BUDGET);
  assert.equal(full.made.length, 0);
  assert.ok(full.sprites > 0, 'the glows are not particles');

  const off = fakeEffects();
  off.root.visible = false;
  for (let tick = 0; tick < 20; tick++) effects.tick(off, 5000, 5000, tick, FULL_BUDGET);
  assert.equal(off.made.length + off.sprites + off.lights, 0);
});

test('the reduced effects budget is smaller everywhere', () => {
  for (const key of ['range', 'markers', 'particlesPerTick', 'particleCeiling']) assert.ok(REDUCED_BUDGET[key] < FULL_BUDGET[key], key);
  const fx = fakeEffects();
  const effects = new MarkerEffects(cluster(100, 90, 300)); // heat: glows only
  effects.tick(fx, 5000, 5000, 0, REDUCED_BUDGET);
  assert.equal(fx.made.length, 0);
  assert.equal(fx.sprites, REDUCED_BUDGET.markers);
  assert.equal(markerChance('heatRed'), 0);
});

test('every marker kind\'s particles are made, live and die in the real effect system', async () => {
  const warn = console.warn;
  const random = Math.random;
  console.warn = () => {};
  // The same numbers in every run (mulberry32): with real ones a rare kind was missing now and then.
  let seed = 109;
  Math.random = () => {
    seed = (seed + 0x6d2b79f5) | 0;
    let t = Math.imul(seed ^ (seed >>> 15), 1 | seed);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
  try {
    const { EffectSystem } = await import(js('render/effects/index.js'));
    const fx = new EffectSystem(new THREE.Group());
    fx.ready.catch(() => {});
    const kinds = new Set(Object.values(MARKER_EFFECTS).flatMap((types) => Object.values(types)));
    const emitters = [];
    for (const [map, types] of Object.entries(MARKER_EFFECTS)) {
      for (const [type, kind] of Object.entries(types)) {
        if (!kinds.delete(kind)) continue;
        emitters.push(...markerEmitters(Number(map), [{ type: Number(type), position: [5000, 5000, 100], angle: [0, 0, 0], scale: 1.2 }]));
      }
    }
    const effects = new MarkerEffects(emitters);
    const budget = { ...FULL_BUDGET, markers: emitters.length, particlesPerTick: 1000, particleCeiling: 100000 };
    const types = new Set();
    fx.schedule((tick) => { effects.tick(fx, 5000, 5000, tick, budget); return tick < 1000; });
    let peak = 0;
    for (let i = 0; i < 1000; i++) { // long enough for the rare kinds checked below
      fx.update(0.04);
      for (const key of Object.keys(fx.census())) types.add(key);
      peak = Math.max(peak, fx.counts().particles);
    }
    for (const type of ['particle:cloud', 'particle:ghostCloud', 'particle:torchFire', 'particle:waterfall1', 'particle:waterfall2',
      'particle:waterfall3', 'particle:smoke', 'particle:trueFire', 'particle:trueBlue', 'particle:mapSmoke', 'particle:mapCloud',
      'particle:mapFall', 'particle:mapSpray', 'particle:iceFlame', 'particle:lowFlame', 'particle:bubble', 'particle:ventSmoke', 'joint:mapBolt', 'particle:risingLight', 'sprite:light']) assert.ok(types.has(type), `${type} made`);
    assert.ok(['particle:fireHik1', 'particle:fireCursedLich', 'particle:fireHik3'].some((t) => types.has(t)), 'fire box flames');
    assert.ok(peak > 0);
    for (let i = 0; i < 25 * 30; i++) fx.update(0.04); // 30 seconds with no new ones
    assert.equal(fx.counts().particles, 0, 'every marker particle dies');
  } finally {
    console.warn = warn;
    Math.random = random;
  }
});

const S9_DATA = path.resolve(__dirname, '../../src/bin/Data_S9');
test('the real Season 9 maps place emitters for their markers', { skip: !fs.existsSync(path.join(S9_DATA, 'World96')) && 'no Data_S9 here' }, async () => {
  const { parseWorldObjects } = await import(js('formats.js'));
  const counts = {};
  for (const map of [91, 95, 98, 100]) {
    const folder = filesFolder(map);
    const bytes = new Uint8Array(fs.readFileSync(path.join(S9_DATA, `World${folder}`, `EncTerrain${folder}.obj`)));
    counts[map] = markerEmitters(map, parseWorldObjects(bytes).objects).length;
  }
  for (const [map, count] of Object.entries(counts)) assert.ok(count > 50, `map ${map}: ${count} emitters`);
});

test('Illusion Temple and Illusion Temple League draw their tile 4 as a hole (AlphaTileGround03), other maps none', async () => {
  const { terrainHoleTile } = await import(js('world.js'));
  for (const map of [45, 46, 47, 48, 49, 50, 98, 99]) assert.equal(terrainHoleTile(map), 4, `map ${map}`);
  for (const map of [0, 18, 39, 51, 95, 96, 97, 100]) assert.equal(terrainHoleTile(map), -1, `map ${map}`);
});
