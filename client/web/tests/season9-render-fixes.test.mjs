// Season 9 render fixes (2026-12-04):
// - the effect marker boxes of the Season 9 maps (bare 50-unit cubes the desktop never draws) are hidden, as the
//   older maps' markers are (src/world.ts HIDDEN_OBJECTS, drawnObjects);
// - the character stage loads the item catalog before dressing the characters, so they wear their armour, weapons and
//   wings and not their class's base clothes (src/scenes/characterStage.ts loadStageLooks).
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const js = (file) => pathToFileURL(path.resolve(__dirname, '../public/js', file)).href;
const { HIDDEN_OBJECTS, drawnObjects, filesFolder } = await import(js('world.js'));
let stage;
try {
  stage = await import(js('scenes/characterStage.js'));
} catch {
  // The module loads the world and models with the browser; if it can't load here, the test says so.
}
const skipStage = !stage && 'characterStage.js not loadable here';

const range = (first, last) => Array.from({ length: last - first + 1 }, (_, i) => first + i);
const object = (type) => ({ type, position: [0, 0, 0], angle: [0, 0, 0], scale: 1 });

test('Debenter hides its fog, smoke, fire, ghost and haze boxes (Object96 types 56-67) and keeps its scenery', () => {
  for (const map of [95, 96]) {
    assert.deepEqual([...HIDDEN_OBJECTS[map]].sort((a, b) => a - b), range(56, 67), `map ${map}`);
    const drawn = drawnObjects({ mapNumber: map, worldNumber: filesFolder(map), objects: [object(0), object(26), object(55), object(58), object(63), object(67)] });
    assert.deepEqual([...drawn.keys()].sort((a, b) => a - b), [0, 26, 55], `map ${map}: the gate, the fire stand and the trees stay`);
  }
});

test('Uruk Mountain hides its effect boxes, the ones over the portals too, and keeps the portals', () => {
  const boxes = [27, ...range(87, 94), 105, 106];
  for (const map of [100, 101]) {
    assert.deepEqual([...HIDDEN_OBJECTS[map]].sort((a, b) => a - b), boxes, `map ${map}`);
    // 57, 58: the portals' glow; 70, 71: the portal grounds (blue at 212,31, red at 108,225); 95: the horns.
    const drawn = drawnObjects({ mapNumber: map, worldNumber: filesFolder(map), objects: [57, 58, 70, 71, 95, 105, 106, 90, 27].map(object) });
    assert.deepEqual([...drawn.keys()].sort((a, b) => a - b), [57, 58, 70, 71, 95], `map ${map}`);
  }
});

test('the other Season 9 maps hide their marker boxes too', () => {
  for (const map of [91, 92]) assert.deepEqual(HIDDEN_OBJECTS[map], [38, 54, 55, 56, 57, 69, 80], `Acheron ${map}`);
  for (const map of [98, 99]) assert.deepEqual(HIDDEN_OBJECTS[map], range(70, 79), `Illusion Temple League ${map}`);
  assert.deepEqual(HIDDEN_OBJECTS[97], range(6, 12), 'Chaos Castle Survival: Chaos Castle\'s cloud boxes');
  assert.equal(HIDDEN_OBJECTS[102], undefined, 'Tormented Square has no marker boxes');
  // The Season 6 rows are unchanged by these.
  assert.deepEqual(HIDDEN_OBJECTS[18], [...range(6, 12), ...range(18, 35)]);
  assert.deepEqual(HIDDEN_OBJECTS[45], range(70, 79));
});

const dressed = { helm: { group: 7, number: 29, glowLevel: 15 }, armor: { group: 8, number: 29, glowLevel: 15 }, wings: { group: 12, number: 36 } };

test('the stage loads the item catalog and glow colours before dressing characters who wear items', { skip: skipStage }, async () => {
  const calls = [];
  const loaders = { items: async () => { calls.push('items'); }, glows: async () => { calls.push('glows'); } };
  assert.equal(await stage.loadStageLooks([{ equipment: {} }, { equipment: dressed }], loaders), true);
  assert.deepEqual(calls.sort(), ['glows', 'items']);
});

test('nothing is loaded for characters who wear nothing (a new account, the class preview)', { skip: skipStage }, async () => {
  const calls = [];
  const loaders = { items: async () => { calls.push('items'); }, glows: async () => { calls.push('glows'); } };
  assert.equal(stage.wearsItems([{}, { equipment: {} }, { equipment: { helm: null, wings: null } }]), false);
  assert.equal(await stage.loadStageLooks([{}, { equipment: { helm: null } }], loaders), false);
  assert.deepEqual(calls, []);
  assert.equal(stage.wearsItems([{ equipment: { pet: { group: 13, number: 37 } } }]), true, 'a mount alone is worn too');
});

test('a catalog that fails to load leaves the base clothes and does not stop the stage', { skip: skipStage }, async () => {
  const warn = console.warn;
  console.warn = () => {};
  try {
    const loaders = { items: async () => { throw new Error('404 /data/Items/Group00_Swords.json'); }, glows: async () => {} };
    assert.equal(await stage.loadStageLooks([{ equipment: dressed }], loaders), false);
  } finally {
    console.warn = warn;
  }
});

test("Crywolf's fire, smoke and mist markers are never drawn (GMCrywolf1st.cpp, RenderCryWolf1stObjectMesh)", () => {
  // 81 is the statue's shine, which the desktop draws only while the Crywolf war runs.
  assert.deepEqual([...HIDDEN_OBJECTS[34]].sort((a, b) => a - b), [57, 71, 72, 73, 74, 77, 78, 81, 82, 83, 84]);
});
