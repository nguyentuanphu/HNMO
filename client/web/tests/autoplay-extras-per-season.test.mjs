// The auto play extras (patrol spots, supplies...) are saved per character and season: two seasons can have a character
// of the same name, which overwrote each other's patrol spots.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';

const saved = new Map();
globalThis.localStorage = {
  getItem: (key) => saved.get(key) ?? null,
  setItem: (key, value) => { saved.set(key, String(value)); },
  removeItem: (key) => { saved.delete(key); },
};
const { AutoPlayExtras, defaultExtrasSettings, loadExtrasSettings, saveExtrasSettings } = await import('../public/js/game/autoPlayExtras.js');
const withSpot = (x) => ({ ...defaultExtrasSettings(), patrolSpots: [{ x, y: x }] });
const spots = (name, realm) => loadExtrasSettings(name, realm).patrolSpots.map((spot) => spot.x);

test('a character of the same name in another season has settings of its own', () => {
  saved.clear();
  ['s6', 's9', 'arena', 'classic'].forEach((realm, index) => saveExtrasSettings('Hero', withSpot(index + 1), realm));

  assert.deepEqual(['s6', 's9', 'arena', 'classic'].map((realm) => spots('Hero', realm)), [[1], [2], [3], [4]]);
  const extras = new AutoPlayExtras('Hero', {}, 's9');
  extras.save(withSpot(9));
  assert.deepEqual(spots('Hero', 's9'), [9]);
  assert.deepEqual(spots('Hero', 's6'), [1]);
});

test('settings saved before are kept: Season 6.3 stays where it is, the others take them over once', () => {
  saved.clear();
  saved.set('hnmo.autoPlayExtras.Hero', JSON.stringify(withSpot(5)));

  assert.deepEqual(spots('Hero', 's9'), [5]);
  saveExtrasSettings('Hero', withSpot(6), 's6');
  assert.deepEqual(spots('Hero', 's6'), [6]);
  assert.deepEqual(spots('Hero', 's9'), [5], 'only once');
  assert.deepEqual(spots('Other', 's9'), []);
});
