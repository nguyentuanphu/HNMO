import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import * as THREE from 'three';
import { companionLight, modelSource } from '../public/js/game/pets.js';

const DARK = [0, 0, 0];
const at = (kind, ground = DARK, time = 0) => companionLight(kind, new THREE.Color(...ground), time).toArray();

// CreateMountSub (GOBoid.cpp) and PetObject::Init (w_BasePet.cpp): Vector(3, 3, 3, o->Light), which BodyLight adds to
// the ground's light. On dark ground (Icarus between its ways) they were almost black.
test('mounts and pets are bright on dark ground, whatever the map', () => {
  for (const kind of ['fenrirRed', 'fenrirBlack', 'fenrirBlue', 'fenrirGold', 'darkHorse', 'uniria', 'dinorant', 'imp',
    'guardianAngel', 'panda', 'rudolph']) {
    assert.deepEqual(at(kind), [1, 1, 1], kind);
  }
});

// CSPetSystem.cpp: Vector(0.5, 0.5, 0.5, o->Light).
test('the Dark Raven adds half a light to the ground\'s', () => {
  assert.deepEqual(at('darkRaven'), [0.5, 0.5, 0.5]);
  assert.deepEqual(at('darkRaven', [0.25, 0.5, 1]), [0.75, 1, 1]);
});

// PetActionDemon::Model: sin of ten seconds from 0 to pi.
test('the Demon grows bright and dark in ten seconds', () => {
  assert.deepEqual(at('demon'), [0, 0, 0]);
  assert.equal(Math.round(at('demon', DARK, 5000)[0] * 100), 100);
  assert.equal(Math.round(at('demon', DARK, 10000)[0] * 100), 0);
});

// Rider01.bmd names unicon.jpg and unicon01.tga, which are in the Item folder: the desktop finds them because the
// Horn of Uniria loaded them first. Without them the Uniria was plain white.
test('the Uniria finds its textures', () => {
  const data = new URL('../../src/bin/Data/', import.meta.url);
  const { dir, fileName, textureDir } = modelSource('uniria', undefined);
  const names = fs.readFileSync(new URL(`${dir}/${fileName}`, data)).toString('latin1').match(/unicon\w*\.(?:jpg|tga)/gi);
  assert.deepEqual(names.map((name) => name.toLowerCase()), ['unicon.jpg', 'unicon01.tga']);
  const files = textureDir.flatMap((folder) => fs.readdirSync(new URL(`${folder}/`, data))).map((name) => name.toLowerCase());
  for (const name of names) assert.ok(files.includes(name.toLowerCase().replace('.jpg', '.ozj').replace('.tga', '.ozt')), name);
});
