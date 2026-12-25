// Every texture a monster's or an NPC's model names is found in one of the folders the game searches: Loren Market's Raul
// and Selupan had white parts, because theirs are in the folders of the skills and items.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const web = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const data = path.resolve(web, '../src/bin/Data');
const listings = new Map();
/** The file's real path below the game data (the names differ in case), or null. */
function find(file) {
  let folder = data;
  for (const part of file.split('/')) {
    if (!listings.has(folder)) {
      listings.set(folder, new Map(fs.existsSync(folder) && fs.statSync(folder).isDirectory() ? fs.readdirSync(folder).map((name) => [name.toLowerCase(), name]) : []));
    }
    const name = listings.get(folder).get(part.toLowerCase());
    if (!name) return null;
    folder = path.join(folder, name);
  }
  return folder;
}

globalThis.fetch = async (url) => {
  const own = path.join(web, 'public', String(url));
  const file = fs.existsSync(own) ? own : find(String(url).replace(/^\/data\//, ''));
  return file ? { ok: true, status: 200, json: async () => JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '')) } : { ok: false, status: 404 };
};

test('each monster finds the textures of its model', async () => {
  const { loadMonsterCatalog, describeMonster } = await import('../public/js/game/monsterData.js');
  const { parseBMD } = await import('../public/js/formats.js');
  const catalog = await loadMonsterCatalog();
  const missing = new Set();
  let checked = 0;
  for (const number of catalog.byNumber.keys()) {
    const { body } = describeMonster(number);
    const file = body && find(`${body.dir}/${body.fileName}`);
    if (!file) continue; // a player's shape, or a model of the Season 9 pack
    checked++;
    for (const { textureName } of parseBMD(new Uint8Array(fs.readFileSync(file))).meshes) {
      const name = textureName.replace(/\.[^.]*$/, '');
      if (!body.textureDir.some((folder) => ['.ozj', '.ozt'].some((ending) => find(`${folder}/${name}${ending}`)))) {
        missing.add(`${number} ${body.fileName}: ${textureName} in ${body.textureDir.join(', ')}`);
      }
    }
  }

  assert.ok(checked > 400, `${checked} models`);
  assert.deepEqual([...missing], []);
  assert.equal(describeMonster(546, { map: 79 }).body.textureDir[0], 'NPC', 'its own folder comes first');
});
