import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const data = path.resolve(here, '../../src/bin/Data');
const pack = path.resolve(here, '../../src/bin/Data_S9');
const js = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);

const CELL = 20; // reference pixels
const PIXELS_PER_UNIT = 480 / (2 * 200 * Math.tan(0.5 * Math.PI / 180)); // the item camera (itemIcons.ts)
const DEG = Math.PI / 180;

/** Serves /data from the repository's data folders, without regard to upper and lower case as the web server does. */
function find(root, relative) {
  let current = root;
  for (const part of relative.split('/').filter(Boolean)) {
    const name = fs.existsSync(current) && fs.readdirSync(current).find((entry) => entry.toLowerCase() === part.toLowerCase());
    if (!name) return null;
    current = path.join(current, name);
  }
  return current;
}

async function serveData(url) {
  const relative = decodeURIComponent(String(url)).replace(/^\/data\//, '');
  const file = relative.startsWith('s9/') ? find(pack, relative.slice(3)) : find(data, relative);
  if (!file || !/\.(json|bmd)$/i.test(file)) return new Response(null, { status: 404 });
  return new Response(fs.readFileSync(file));
}

// An item which only Season 9 has and without a place of its own is drawn at the place of a small Season 6.3 item: the
// pets, rings and boxes stood above their box, so a player saw only the feet, or nothing.
test('the items of the Season 9 pack are drawn inside their box', async () => {
  const THREE = await import('three');
  const { createItemModel } = await js('game/characters.js');
  const { loadItemCatalog, itemModel, itemDefinition, itemsWithModels } = await js('game/items.js');
  const originalFetch = globalThis.fetch;
  const originalWarn = console.warn;
  globalThis.fetch = serveData;
  console.warn = () => {}; // the pictures are not loaded here
  const outside = [];
  let measured = 0;
  try {
    await loadItemCatalog();
    for (const group of [12, 13, 14]) {
      for (const { number } of itemsWithModels(group)) {
        const source = itemModel(group, number);
        if (!/^s9\//i.test(source.dir)) continue;
        // Wings are wider than their box, as every wing is.
        if (group === 12 && number >= 262) continue;
        const model = await createItemModel({ group, number, glowLevel: 0, excellent: false, ancient: false }, 'inventory');
        const { anchor = [0.5, 0.6], rotation = [270, -10, 0], scale = 0.0025, offset = [0, 0] } = source.inventory ?? {};
        model.pose(0, 0);
        model.group.rotation.set(rotation[0] * DEG, rotation[1] * DEG, rotation[2] * DEG, 'ZYX');
        model.group.scale.setScalar(scale);
        model.group.updateMatrixWorld(true);
        const box = new THREE.Box3();
        for (const part of model.parts) {
          if (!part.mesh.visible) continue;
          part.mesh.geometry.computeBoundingBox();
          box.union(part.mesh.geometry.boundingBox.clone().applyMatrix4(part.mesh.matrixWorld));
        }
        const definition = itemDefinition(group, number);
        const width = CELL * (definition?.width ?? 1);
        const height = CELL * (definition?.height ?? 1);
        const centreX = anchor[0] * width + (offset[0] + (box.min.x + box.max.x) / 2) * PIXELS_PER_UNIT;
        const centreY = anchor[1] * height - (offset[1] + (box.min.y + box.max.y) / 2) * PIXELS_PER_UNIT;
        measured++;
        // The middle of the model is in the middle half of its box, and the model is not much larger than the box.
        const size = Math.max((box.max.x - box.min.x) * PIXELS_PER_UNIT / width, (box.max.y - box.min.y) * PIXELS_PER_UNIT / height);
        if (Math.abs(centreX / width - 0.5) > 0.25 || Math.abs(centreY / height - 0.5) > 0.25 || size > 1.5) {
          outside.push(`${group}/${number} ${definition?.name?.en ?? ''} (${(centreX / width).toFixed(2)}, ${(centreY / height).toFixed(2)}, size ${size.toFixed(2)})`);
        }
      }
    }
  } finally {
    globalThis.fetch = originalFetch;
    console.warn = originalWarn;
  }
  assert.ok(measured > 150, `only ${measured} items were measured`);
  assert.deepEqual(outside, [], `${outside.length} of ${measured} items are not in their box`);
});
