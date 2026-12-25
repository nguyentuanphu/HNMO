import test, { before, after } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

// The desktop draws some items with another model at some levels, and some armour with another model in a window
// (FindInventoryModel, GetInventoryAnchor, the display tables of ItemDisplay.cpp, DrawnModel of ItemDropModel.cpp, GetLevel of
// ItemGlow.cpp). These tables are that list, row by row; every level 0 to 15 of every item is compared with it.

const here = path.dirname(fileURLToPath(import.meta.url));
const data = path.resolve(here, '../../src/bin/Data');
const js = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);

function find(relative) {
  let current = data;
  for (const part of relative.split('/').filter(Boolean)) {
    const name = fs.existsSync(current) && fs.readdirSync(current).find((entry) => entry.toLowerCase() === part.toLowerCase());
    if (!name) return null;
    current = path.join(current, name);
  }
  return current;
}

const originalFetch = globalThis.fetch;
const originalWarn = console.warn;
let items, characters;
before(async () => {
  globalThis.fetch = async (url) => {
    const file = find(decodeURIComponent(String(url)).replace(/^\/data\//, ''));
    return file && /\.(json|bmd)$/i.test(file) ? new Response(fs.readFileSync(file)) : new Response(null, { status: 404 });
  };
  console.warn = () => {}; // the pictures are not loaded here
  items = await js('game/items.js');
  characters = await js('game/characters.js');
  await items.loadItemCatalog();
});
after(() => { globalThis.fetch = originalFetch; console.warn = originalWarn; });

const OWN = 'own', NOTHING = 'nothing';
const D = [270, -10, 0]; // the default turn in a window
const G = [0, 0, -45]; // and on the ground
// Model: file, textures, window offset / rotation / scale, ground rotation / scale.
const MODEL = {
  0: ['Event02', 'Item', [0, 0], [180, 0, 0], 0.0025, G, 0.8],
  1: ['Event03', 'Item', [0, 0], [90, 0, 0], 0.0025, G, 0.8],
  4: ['MagicBox02', 'Item', [0, 0], D, 0.0025, [90, 0, -45], 0.8],
  5: ['MagicBox03', 'Item', [0, 0], [270, 180, 0], 0.0025, [90, 0, -45], 0.8],
  6: ['MagicBox05', 'Item', [0, 0], [270, 90, 0], 0.0039, G, 0.8],
  7: ['Beer02', 'Item', [0, 0], [270, 0, 0], 0.0025, [0, 0, 45], 0.8],
  8: ['MagicBox06', 'Item', [0, 0], D, 0.0015, [270, 0, 45], 0.8],
  9: ['MagicBox07', 'Item', [0, 0], D, 0.0019, [270, 0, 45], 0.8],
  10: ['MagicBox08', 'Item', [0, 0], D, 0.001, [0, 0, -45], 0.2],
  11: ['EventBloodCastle03', 'Item', [0, 0], [-90, -20, -20], 0.0015, [115, 75, 8], 0.4],
  12: ['QuestItem3rd00', 'Item', [0, 0], [250, 140, 0], 0.0012, [160, -183, 198], 0.38],
  13: ['QuestItem3rd01', 'Item', [0, 0], D, 0.0025, [160, -183, 198], 0.54],
  14: ['RingOfLordEvent00', 'Item', [0, 0], [255, 160, 0], 0.0028, G, 0.8],
  15: ['MagicRing00', 'Item', [0, 0], [270, 0, 0], 0.0023, G, 0.8],
  16: ['DarkLordSleeve', 'Item', [0, 0], [-90, 0, 0], 0.002, [0, 0, 45], 0.5],
  18: ['LifestoneItem', 'Monster', [0, 0], D, 0.0025, G, 0.8],
  21: ['p03box', 'Item', [0, 0.08], [0, -10, 0], 0.002, [0, 0, 90], 0.7],
  22: ['obox02', 'Item', [0, 0.06], [0, -10, 0], 0.002, [0, 0, 90], 0.7],
  23: ['blue01', 'Item', [0, 0.06], [0, -10, 0], 0.002, [0, 0, 90], 0.7],
};
// Item, levels, model, anchor in its box, glow level by level (a look which draws alone has 0).
const ROWS = [
  ['13:11', [1], 18, [0.5, 0.5], { 1: 1 }],
  ['13:14', [1], 16, [0.55, 0.85], { 1: 0 }],
  ['13:20', [0], 15, [0.5, 0.65], { 0: 8 }],
  ['13:20', [1, 2, 3], 14, [0.5, 0.8], { 1: 8, 2: 0, 3: 10 }],
  ['14:9', [1], 7, [0.5, 0.8], { 1: 0 }],
  ['14:11', [1], 4, [0.5, 0.95], { 1: 0 }],
  ['14:11', [2], 5, [0.5, 0.95], { 2: 0 }],
  ['14:11', [3], 6, [0.5, 0.5], { 3: 9 }],
  ['14:11', [5], 8, [0.5, 0.95], { 5: 0 }],
  ['14:11', [6], 9, [0.5, 0.95], { 6: 8 }],
  ['14:11', [8, 9, 10, 11, 12], 10, [0.5, 0.95], { 8: 1, 9: 3, 10: 5, 11: 7, 12: 9 }],
  ['14:11', [13], 6, [0.5, 0.5], { 13: 0 }],
  ['14:11', [14, 15], 5, [0.5, 0.8], { 14: 0, 15: 0 }],
  ['14:12', [0], 0, [0.5, 0.5], { 0: 8 }],
  ['14:12', [2], 1, [0.5, 0.5], { 2: 8 }],
  ['14:21', [1, 2], 11, [0.4, 0.8], { 1: 0, 2: 0 }],
  ['14:23', [1], 12, [0.5, 0.95], { 1: 0 }],
  ['14:24', [1], 13, [0.5, 0.8], { 1: 0 }],
  ['14:32', [1], 21, [0.5, 0.95], { 1: 1 }],
  ['14:33', [1], 22, [0.5, 0.95], { 1: 1 }],
  ['14:34', [1], 23, [0.5, 0.95], { 1: 1 }],
];
// Weapon of Archangel: the item it shows, anchor, window scale, ground scale.
const ARCHANGEL = [['5:10', [0.5, 0.5], 0.001, 0.7], ['0:19', [0.7, 0.8], 0.001, 0.8], ['4:18', [0.7, 0.7], 0.0015, 0.7]];
// The last level a window draws; above it nothing.
const LAST_IN_WINDOW = { '13:19': 2, '13:20': 3, '14:23': 1, '14:24': 1, '14:32': 1, '14:33': 1, '14:34': 1 };
const ARMOR = { '8:59': 'Armor_inventory60.bmd', '8:60': 'ArmorMale61_inventory.bmd', '8:61': 'ArmorMale62_inventory.bmd', '8:73': 'ArmorMale74_inven.bmd' };

const split = (key) => key.split(':').map(Number);

test('every level of every item has the model the desktop draws, in a window and on the ground', () => {
  let compared = 0;
  for (let group = 0; group < 16; group++) {
    for (const { number } of items.itemsWithModels(group)) {
      const key = `${group}:${number}`;
      const own = items.itemModel(group, number);
      for (let level = 0; level <= 15; level++) {
        const at = `${key} +${level}`;
        const window = items.itemModel(group, number, level, 'inventory');
        const ground = items.itemModel(group, number, level, 'ground');
        assert.equal(items.itemModel(group, number, level, 'worn'), own, `${at} worn`);
        compared++;
        const row = ROWS.find(([item, levels]) => item === key && levels.includes(level));
        const expected = row ? 'variant' : key === '13:19' && level <= 2 ? 'archangel' : level > (LAST_IN_WINDOW[key] ?? 15) ? NOTHING : OWN;
        if (expected === OWN) {
          assert.equal(ground, own, `${at} on the ground`);
          if (ARMOR[key]) assert.equal(window.fileName, ARMOR[key], `${at} in a window`);
          else assert.equal(window, own, `${at} in a window`);
        } else if (expected === NOTHING) {
          assert.equal(window, null, `${at} in a window`);
          assert.equal(ground, own, `${at} on the ground`);
        } else if (expected === 'archangel') {
          const [shown, anchor, scale, groundScale] = ARCHANGEL[level];
          const weapon = items.itemModel(...split(shown));
          for (const source of [window, ground]) assert.equal(source.fileName, weapon.fileName, at);
          assert.deepEqual(window.inventory.anchor, anchor, at);
          assert.deepEqual(window.inventory.rotation, weapon.inventory?.rotation, at);
          assert.equal(window.inventory.scale, scale, at);
          assert.equal(ground.ground.scale, weapon.ground?.scale ?? groundScale, at);
        } else {
          const [, , model, anchor, glow] = row;
          const [file, textures, offset, rotation, scale, groundRotation, groundScale] = MODEL[model];
          for (const source of [window, ground]) {
            assert.equal(source.fileName, `${file}.bmd`, at);
            assert.deepEqual(source.textureDir, [textures], at);
            assert.equal(source.glow.level, glow[level], `${at} glow level`);
          }
          assert.deepEqual(window.inventory.anchor, anchor, `${at} anchor`);
          assert.deepEqual(window.inventory.offset ?? [0, 0], offset, `${at} offset`);
          assert.deepEqual(window.inventory.rotation ?? D, rotation, `${at} rotation`);
          assert.equal(window.inventory.scale ?? 0.0025, scale, `${at} scale`);
          assert.deepEqual(ground.ground.rotation ?? G, groundRotation, `${at} ground rotation`);
          assert.equal(ground.ground.scale, groundScale, `${at} ground scale`);
        }
      }
    }
  }
  assert.ok(compared > 5000, `only ${compared} compared`);
});

test('every model of a level variant and of the window armour is there and can be built', async () => {
  const drawn = [...ROWS.flatMap(([key, levels]) => levels.map((level) => [key, level])), ['13:19', 0], ['13:19', 1], ['13:19', 2],
    ...Object.keys(ARMOR).map((key) => [key, 0])];
  for (const [key, level] of drawn) {
    const [group, number] = split(key);
    for (const place of ['inventory', 'ground']) {
      const source = items.itemModel(group, number, level, place);
      assert.ok(find(`${source.dir}/${source.fileName}`), `${key} +${level}: no ${source.dir}/${source.fileName}`);
      const model = await characters.createItemModel({ group, number, glowLevel: level, excellent: false, ancient: false }, place);
      assert.ok(model.parts.some((part) => part.mesh.material.visible), `${key} +${level} ${place} shows nothing`);
    }
  }
});

test('the looks of an item read the level it glows like, not its own', async () => {
  const { glowLevelOf } = await js('game/itemVariants.js');
  assert.equal(glowLevelOf(undefined, 7), 7);
  assert.equal(glowLevelOf({ level: 0 }, 9), 0);
  assert.equal(glowLevelOf({ level: [0, 5, 9] }, 1), 5);
  assert.equal(glowLevelOf({ level: [0, 5, 9] }, 15), 9);
  // These two capes glow like +0 at every level: their look draws the whole cape in a window at 0 to 2 and one mesh above.
  for (const number of [40, 50]) {
    const shown = async (level) => (await characters.createItemModel({ group: 12, number, glowLevel: level, excellent: false, ancient: false }, 'inventory'))
      .parts.filter((part) => part.mesh.material.visible).map((part) => part.meshIndex);
    const plain = await shown(0);
    assert.ok(plain.length > 1, `12:${number} has only ${plain.length} mesh`);
    for (const level of [3, 9, 15]) assert.deepEqual(await shown(level), plain, `12:${number} +${level}`);
  }
});

test('the armour of a window keeps its place and its colours', () => {
  for (const key of Object.keys(ARMOR)) {
    const own = items.itemModel(...split(key));
    const window = items.itemModel(...split(key), 0, 'inventory');
    assert.equal(window.dir, 'Player');
    assert.deepEqual(window.inventory, own.inventory);
    assert.equal(window.glow.color, own.glow.color);
    assert.deepEqual(window.glow.meshes, key === '8:73' ? [0] : undefined);
    assert.equal(window.look.renderStyle, key === '8:73' ? 'phoenixSoulArmorInventory' : undefined);
  }
});

// They are made for the character's skeleton: on the bones of their own file one of them stood above its box.
test('the armour of a window is drawn inside its box', async () => {
  const THREE = await import('three');
  const DEG = Math.PI / 180;
  const pixels = 480 / (2 * 200 * Math.tan(0.5 * DEG)); // the item camera (itemIcons.ts)
  for (const key of Object.keys(ARMOR)) {
    const [group, number] = split(key);
    const { anchor, rotation, scale, offset, bodyHeight } = items.itemModel(group, number, 0, 'inventory').inventory;
    const model = await characters.createItemModel({ group, number, glowLevel: 0, excellent: false, ancient: false }, 'inventory');
    model.pose(0, 0);
    model.group.rotation.set(...rotation.map((angle) => angle * DEG), 'ZYX');
    model.group.scale.setScalar(scale);
    model.group.position.copy(new THREE.Vector3(0, 0, bodyHeight * scale).applyEuler(model.group.rotation));
    model.group.updateMatrixWorld(true);
    const box = new THREE.Box3();
    for (const part of model.parts) {
      part.mesh.geometry.computeBoundingBox();
      box.union(part.mesh.geometry.boundingBox.clone().applyMatrix4(part.mesh.matrixWorld));
    }
    const { width, height } = items.itemDefinition(group, number);
    const top = anchor[1] - (offset[1] + box.max.y) * pixels / (20 * height);
    const bottom = anchor[1] - (offset[1] + box.min.y) * pixels / (20 * height);
    const middle = anchor[0] + (offset[0] + (box.min.x + box.max.x) / 2) * pixels / (20 * width);
    assert.ok(top > -0.05 && bottom < 1.05 && Math.abs(middle - 0.5) < 0.1, `${key}: top ${top.toFixed(2)}, bottom ${bottom.toFixed(2)}, middle ${middle.toFixed(2)}`);
  }
});

test('the special boxes, the ring and the stone have the looks of the desktop', async () => {
  const { meshDraws } = await js('game/itemLooks.js');
  const draws = (key, level) => {
    const source = items.itemModel(...split(key), level, 'inventory');
    return meshDraws({ ...source.look, level: source.glow.level }, { meshTextures: [0, 1], hiddenByTexture: () => false }, 'inventory');
  };
  const reflections = (all) => all[0].filter((draw) => draw.reflection).map((draw) => [draw.reflection.motion, draw.light]);
  assert.deepEqual(draws('14:11', 14)[0][0].light, [0.2, 0.3, 0.5]);
  assert.deepEqual(reflections(draws('14:11', 14)), [['slowDrift', [0.1, 0.3, 1]], ['stillShine', [0.1, 0.3, 1]]]);
  assert.deepEqual(draws('14:11', 15)[0][0].light, [0.5, 0.3, 0.2]);
  assert.deepEqual(reflections(draws('14:11', 15)), [['slowDrift', [1, 0.3, 0.1]], ['stillShine', [1, 0.3, 0.1]]]);
  assert.equal(draws('14:11', 13)[0][0].flat, true);
  assert.deepEqual(draws('14:11', 13)[0][0].light, [0.4, 0.6, 1]);
  assert.equal(reflections(draws('14:11', 3)).length, 0);
  assert.deepEqual(reflections(draws('13:20', 2)), [['slowDrift', [1, 0.8, 0.3]]]);
  assert.deepEqual(reflections(draws('14:21', 1)), [['slowDrift', [0.45, 0.45, 0.45]]]);
  assert.deepEqual(draws('14:24', 1)[0][0].scrollAt(1000), [0, -0.25]);
  assert.deepEqual(draws('13:11', 1).map((mesh) => mesh[0].additive), [false, true]);
});
