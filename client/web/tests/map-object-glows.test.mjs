// The lights on the maps' lamps, crystals and machines (src/game/objectGlows.ts), and the boxes that rest between their
// bursts: bubbles, vents, geysers (src/game/markerEffects.ts).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const js = (file) => pathToFileURL(path.resolve(__dirname, '../public/js', file)).href;
const { objectMatrix, worldModelFiles, filesFolder, HIDDEN_OBJECTS } = await import(js('world.js'));
const { OBJECT_GLOWS, ObjectGlows, objectGlows, glowBoneTypes } = await import(js('game/objectGlows.js'));
const { MarkerEffects, markerEmitters, FULL_BUDGET, REDUCED_BUDGET } = await import(js('game/markerEffects.js'));

function fake(time = 0) {
  return {
    root: { visible: true }, time, sprites: [], particles: [], lights: [], effects: [],
    createSprite(type, position, scale, light, owner, rotation = 0) { this.sprites.push({ type, position: position.clone(), scale, light: light.clone(), rotation }); },
    createParticle(type, position, angle, light, subType) { this.particles.push({ type, subType }); },
    createEffect(type) { this.effects.push(type); },
    createJoint() {},
    groundLight(at, r, g, b, range) { this.lights.push({ at: at.clone(), r, g, b, range }); },
    counts: () => ({ particles: 0 }),
  };
}
const object = (type, position = [1000, 2000, 300], angle = [0, 0, 90], scale = 2) => ({ type, position, angle, scale });
const bonesAt = (x, y, z) => () => Array.from({ length: 70 }, () => new THREE.Matrix4().makeTranslation(x, y, z));

test('a light sits on its bone, turned and sized with the object', () => {
  const [glow] = objectGlows(3, [object(9)], bonesAt(10, 0, 50), objectMatrix);
  const fx = fake();
  new ObjectGlows([glow]).tick(fx, 1000, 2000, 0, FULL_BUDGET);
  assert.equal(fx.sprites.length, 1);
  assert.deepEqual(fx.sprites[0].position.toArray().map(Math.round), [1000, 2020, 400]);
  assert.equal(fx.sprites[0].type, 'light');
});

test('a light over an object without a bone keeps its height, whatever the size', () => {
  const [glow] = objectGlows(4, [object(40)], () => undefined, objectMatrix);
  assert.deepEqual(glow.parts[0].position.toArray(), [1000, 2000, 560]);
  const fx = fake(1000);
  new ObjectGlows([glow]).tick(fx, 1000, 2000, 0, FULL_BUDGET);
  assert.deepEqual(fx.sprites.map((s) => s.rotation), [100, -100], 'two stars turning against each other');
});

test('a missing model or bone and a broken place give no light and no error', () => {
  assert.deepEqual(objectGlows(3, [object(9)], () => undefined, objectMatrix), []);
  assert.deepEqual(objectGlows(3, [object(9)], () => [], objectMatrix), []);
  assert.deepEqual(objectGlows(4, [object(40, [Number.NaN, 0, 0])], () => undefined, objectMatrix), []);
  assert.deepEqual(objectGlows(91, [object(9)], bonesAt(0, 0, 0), objectMatrix), []);
});

test('street lamps and candles light the ground and need no model', () => {
  assert.ok(!glowBoneTypes(0).includes(90) && glowBoneTypes(0).includes(56));
  const fx = fake();
  new ObjectGlows(objectGlows(0, [object(90), object(150)], () => undefined, objectMatrix)).tick(fx, 1000, 2000, 0, FULL_BUDGET);
  assert.equal(fx.lights.length, 2);
  assert.ok(fx.lights.every((l) => l.range === 3 && l.r > l.g && l.g > l.b));
});

test('only the nearest objects shine, fewer with the reduced effects', () => {
  const many = Array.from({ length: 300 }, (_, i) => object(9, [i * 10, 0, 0]));
  const glows = new ObjectGlows(objectGlows(3, many, bonesAt(0, 0, 0), objectMatrix));
  assert.equal(glows.tick(fake(), 0, 0, 0, FULL_BUDGET), FULL_BUDGET.markers);
  assert.equal(glows.tick(fake(), 0, 0, 1, REDUCED_BUDGET), REDUCED_BUDGET.markers);
  assert.equal(glows.tick(fake(), 50000, 0, 2, REDUCED_BUDGET), 0);
  assert.equal(glows.tick({ ...fake(), root: { visible: false } }, 0, 0, 30, FULL_BUDGET), 0);
});

test('Tarkan\'s two statues, hidden but for their eyes, shine blue and red', () => {
  for (const type of [63, 64]) assert.ok(HIDDEN_OBJECTS[8].includes(type));
  const fx = fake();
  new ObjectGlows(objectGlows(8, [object(63), object(64)], bonesAt(0, 0, 0), objectMatrix)).tick(fx, 1000, 2000, 0, FULL_BUDGET);
  const [blue, red] = fx.sprites;
  assert.ok(blue.light.z > blue.light.x && red.light.x > red.light.z);
});

const runBox = (map, type, time, { angle = [0, 0, 0], position = [5000, 5000, 100] } = {}, ticks = 200) => {
  const fx = fake(time);
  const effects = new MarkerEffects(markerEmitters(map, [{ type, position, angle, scale: 1 }]));
  for (let i = 0; i < ticks; i++) effects.tick(fx, 5000, 5000, i, FULL_BUDGET);
  return fx.particles.length;
};

test('vents, bubbles and geysers rest between their bursts', () => {
  assert.equal(runBox(8, 76, 4000), 0);
  assert.equal(runBox(8, 76, 4800), 200);
  assert.equal(runBox(8, 83, 3400), 0);
  assert.ok(runBox(8, 83, 3700) >= 200);
  assert.equal(runBox(8, 83, 3700, { angle: [0, 0, 90] }), 0, 'each vent by its angle');
  const at = (time) => runBox(7, 22, time);
  assert.ok((at(0) === 0) !== (at(4000) === 0), 'bubbles half the time');
  const blows = Array.from({ length: 63 }, (_, i) => runBox(63, 0, i * 100, {}, 1));
  assert.ok(blows.some((n) => n === 0) && blows.some((n) => n === 6));
});

test('resting boxes leave the tick\'s budget to the others', () => {
  const vents = Array.from({ length: 30 }, () => ({ type: 76, position: [5000, 5000, 100], angle: [0, 0, 0], scale: 1 }));
  const sand = { type: 70, position: [5100, 5000, 100], angle: [0, 0, 0], scale: 1 };
  const fx = fake(1000);
  const effects = new MarkerEffects(markerEmitters(8, [...vents, sand]));
  for (let i = 0; i < 300; i++) effects.tick(fx, 5000, 5000, i, FULL_BUDGET);
  assert.ok(fx.particles.length > 20 && fx.particles.every((p) => p.subType === 7));
});

test('a butterfly circles near the ground with its glow and is gone after ten seconds', async () => {
  await import(js('render/effects/index.js'));
  const { EXTRA_EFFECTS } = await import(js('render/effects/extraEffects.js'));
  const o = { subType: 3, scale: 1.2, position: new THREE.Vector3(0, 0, 100), angle: new THREE.Vector3(), direction: new THREE.Vector3(), light: new THREE.Vector3(1, 1, 1), animationFrame: 3, model: { skeleton: { actions: [{ numKeys: 4 }] } } };
  const fx = { ...fake(), heightAt: () => 0 };
  assert.equal(EXTRA_EFFECTS.butterfly.create({ ...o, subType: 9 }, fx), false);
  assert.equal(EXTRA_EFFECTS.butterfly.create(o, fx), true);
  assert.deepEqual([o.lifeTime, o.scale, o.direction.y], [250, 0.9, -6]);
  for (let i = 0; i < 250; i++) {
    assert.equal(EXTRA_EFFECTS.butterfly.move(o, fx), true);
    o.position.z += o.direction.z; // the shared move
    EXTRA_EFFECTS.butterfly.sprites(o, fx);
    assert.ok(o.position.z > -100 && o.position.z < 300, `height ${o.position.z}`);
  }
  assert.ok(o.animationFrame < 3, 'its wings beat on');
  assert.equal(fx.sprites.length, 250);
});

const DATA = path.resolve(__dirname, '../../src/bin/Data');
test('every light sits on a bone its model has, and each map with lights has some of them placed', { skip: !fs.existsSync(path.join(DATA, 'World4')) && 'no Data here' }, async () => {
  const { parseWorldObjects, parseBMD } = await import(js('formats.js'));
  for (const [map, types] of Object.entries(OBJECT_GLOWS)) {
    const folder = filesFolder(Number(map));
    const file = path.join(DATA, `World${folder}`, `EncTerrain${folder}.obj`);
    if (!fs.existsSync(file)) continue;
    const placed = new Set(parseWorldObjects(new Uint8Array(fs.readFileSync(file))).objects.map((o) => o.type));
    if (map !== '40') assert.ok(Object.keys(types).some((type) => placed.has(Number(type))), `map ${map}`); // the GM area has Kanturu's files, not its machines
    for (const [type, rows] of Object.entries(types)) {
      const bones = rows.map((r) => r.bone).filter((b) => b !== undefined);
      if (!bones.length) continue;
      const name = worldModelFiles(folder).get(Number(type)).toLowerCase();
      const dir = path.join(DATA, `Object${folder}`);
      const found = fs.readdirSync(dir).find((f) => f.toLowerCase() === name);
      if (!found && !placed.has(Number(type))) continue; // a type the desktop knows, without a model or a place
      assert.ok(found, `Object${folder}/${name}`);
      const model = parseBMD(new Uint8Array(fs.readFileSync(path.join(dir, found))));
      for (const bone of bones) assert.ok(bone < model.bones.length, `map ${map} type ${type} bone ${bone} of ${model.bones.length}`);
    }
  }
});
