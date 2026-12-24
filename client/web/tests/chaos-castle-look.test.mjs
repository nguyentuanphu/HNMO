// In Chaos Castle everybody looks the same: the angel's body with the class's plain weapons, no armour, wings or pet
// (the desktop's ClearChaosCastleHelper, ChangeChaosCastleUnit and RenderCharacter). The web showed everybody's own gear.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const data = path.resolve(here, '../../src/bin/Data');
const js = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);

/** Serves /data from the repository, without regard to upper and lower case as the web server does. */
async function serveData(url) {
  let current = data;
  for (const part of decodeURIComponent(String(url)).replace(/^\/data\//, '').split('/').filter(Boolean)) {
    const name = fs.existsSync(current) && fs.readdirSync(current).find((entry) => entry.toLowerCase() === part.toLowerCase());
    if (!name) return new Response(null, { status: 404 });
    current = path.join(current, name);
  }
  return /\.(json|bmd)$/i.test(current) ? new Response(fs.readFileSync(current)) : new Response(null, { status: 404 });
}

const item = (group, number, glowLevel = 0) => ({ group, number, glowLevel, excellent: false, ancient: false });
const GEAR = {
  rightHand: item(0, 5, 15), leftHand: item(6, 4, 15), helm: item(7, 1, 15), armor: item(8, 1, 15), pants: item(9, 1, 15),
  gloves: item(10, 1, 15), boots: item(11, 1, 15), wings: item(12, 5, 15), pet: item(13, 3),
};
const SWORD = '0/16', CROSSBOW = '4/19', STAFF = '5/5';
const WEAPONS = [[STAFF], [SWORD, SWORD], [CROSSBOW], [SWORD, SWORD], [SWORD, SWORD], [STAFF], [SWORD, SWORD]]; // by class

test('everybody is the same angel in Chaos Castle, and wears the own gear anywhere else', async () => {
  const { createPlayerCharacter } = await js('game/characters.js');
  const { loadItemCatalog } = await js('game/items.js');
  const { loadModel } = await js('bmd.js');
  const originalFetch = globalThis.fetch, originalWarn = console.warn;
  globalThis.fetch = serveData;
  console.warn = () => {}; // the pictures are not loaded here
  try {
    await loadItemCatalog();
    const meshes = (await loadModel('Player', 'Angel.bmd')).meshes.length;
    assert.ok(meshes > 0);
    for (const mapNumber of [18, 23, 53]) {
      for (let classIndex = 0; classIndex < 7; classIndex++) {
        const angel = await createPlayerCharacter({ id: 1, name: 'A', bodySet: classIndex + 1, equipment: GEAR, mapNumber });
        const where = `class ${classIndex} on map ${mapNumber}`;
        assert.equal(angel.chaosCastle, true, where);
        assert.equal(angel.model.parts.length, meshes, where);
        assert.deepEqual([angel.equipment.rightHand, angel.equipment.leftHand].filter(Boolean).map((held) => `${held.group}/${held.number}`), WEAPONS[classIndex], where);
        assert.ok([angel.equipment.rightHand, angel.equipment.leftHand].every((held) => !held || held.glowLevel === 0), where);
        assert.deepEqual(angel.attachments.map((attachment) => attachment.slot).filter((slot) => slot === 'wings' || slot === 'ornament'), [], where);
        assert.equal(angel.companions.length, 0, where);
      }
    }
    for (const mapNumber of [0, 17, 24, 52, undefined]) {
      const own = await createPlayerCharacter({ id: 1, name: 'A', bodySet: 2, equipment: GEAR, mapNumber });
      assert.equal(own.chaosCastle, false);
      assert.equal(own.equipment, GEAR);
    }
  } finally {
    globalThis.fetch = originalFetch;
    console.warn = originalWarn;
  }
});

// The Great Reign Crossbow, the elf's weapon there, was pink: its picture took over the purple light of the layer
// before it (a tint is of the item's own light), and the glowing layers were drawn over the picture instead of under it.
test('a look\'s tint is of the item\'s own light, and a glow which the picture covers is drawn under it', async () => {
  const { loadItemLooks, meshDraws } = await js('game/itemLooks.js');
  const originalFetch = globalThis.fetch;
  globalThis.fetch = serveData;
  try {
    await loadItemLooks();
  } finally {
    globalThis.fetch = originalFetch;
  }
  const [draws] = meshDraws({ renderStyle: 'greatReignCrossbow', level: 0 }, { meshTextures: [0], hiddenByTexture: () => false }, 'worn');
  assert.deepEqual(draws.map((draw) => draw.light), [[0.8, 0, 0.8], [1, 1, 1], [1, 1, 1]]);
  assert.deepEqual(draws.map((draw) => draw.under === true), [true, true, false]);
  const [plain] = meshDraws({ level: 0 }, { meshTextures: [0], hiddenByTexture: () => false }, 'worn');
  assert.deepEqual(plain.map((draw) => draw.under === true), [false]);
});
