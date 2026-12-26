import test from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { Character } from '../public/js/game/characters.js';

// RenderCharacter (ZzzCharacter.cpp): the player's own body has the light 1, 1, 1 on every ground; its weapons and wings
// (c->Light) and everybody else have the ground's.
const DARK = { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3).fill(0.25), flags: new Uint8Array(256 * 256), mapNumber: 10 };

function lightsOf(change) {
  const lights = {};
  const model = (name) => ({
    group: new THREE.Group(), skeleton: { actions: [] }, matrices: [], parts: [], pose() {}, release() {},
    overlay() { return new THREE.Object3D(); }, setLight(color) { lights[name] = color.toArray(); },
  });
  const character = new Character({ id: 1, name: 'Test', kind: 'player', model: model('body'), actions: { stop: 0, walk: 2 }, keysPerSecond: () => 6 });
  character.attachments = [{ slot: 'wings', item: {}, model: model('wings'), place() {} }];
  character.placeAt(14, 13);
  change(character);
  character.update(0.04, DARK);
  return lights;
}

test('the own body is fully lit on dark ground, its wings are not', () => {
  assert.deepEqual(lightsOf((c) => { c.ownHero = true; }), { body: [1, 1, 1], wings: [0.25, 0.25, 0.25] });
});

test('another player has the light of the ground', () => {
  assert.deepEqual(lightsOf(() => {}), { body: [0.25, 0.25, 0.25], wings: [0.25, 0.25, 0.25] });
});

test('a debuff colours the own body too', () => {
  assert.deepEqual(lightsOf((c) => { c.ownHero = true; c.bodyTint = new THREE.Color(0, 1, 0); }).body, [0, 1, 0]);
});
