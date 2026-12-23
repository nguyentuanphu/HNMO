import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

import { parseBMD } from '../public/js/formats.js';

// The packaged folder holds only the files which tools/build-allowlist.mjs names. A picture which it forgets is there
// for everybody who runs the game from the repository and missing only at the hosts, so nobody sees it in a test.
const WEB = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const DATA = path.resolve(WEB, '..', 'src', 'bin', 'Data');

const files = new Map();
(function walk(folder, prefix) {
  if (!existsSync(folder)) return;
  for (const entry of readdirSync(folder, { withFileTypes: true })) {
    if (entry.isDirectory()) walk(path.join(folder, entry.name), `${prefix}${entry.name}/`);
    else files.set(`${prefix}${entry.name}`.toLowerCase(), path.join(folder, entry.name));
  }
})(DATA, '');

/** The file of the game data which answers a request for a picture or model (the .jpg of a table is an .OZJ here). */
function fileOf(name) {
  const lower = name.replace(/\\/g, '/').replace(/^data\//i, '').toLowerCase();
  return [lower, lower.replace(/\.jpg$/, '.ozj'), lower.replace(/\.tga$/, '.ozt')].find((n) => files.has(n));
}

function packaged() {
  const folder = mkdtempSync(path.join(tmpdir(), 'hnmo-allowlist-'));
  try {
    const list = path.join(folder, 'list.txt');
    execFileSync(process.execPath, [path.join(WEB, 'tools', 'build-allowlist.mjs'), DATA, list], { stdio: 'pipe' });
    return new Set(readFileSync(list, 'utf8').split(/\r?\n/).map((line) => line.toLowerCase()));
  } finally {
    rmSync(folder, { recursive: true, force: true });
  }
}

test('the packaged folder has every picture the monster and NPC models are drawn with', { skip: !files.size }, () => {
  const list = packaged();
  const missing = new Set();
  let checked = 0;
  const look = (entry) => {
    if (!entry || typeof entry !== 'object') return;
    const model = typeof entry.file === 'string' ? fileOf(entry.file) : undefined;
    if (model?.endsWith('.bmd')) {
      if (!list.has(model)) missing.add(model);
      let meshes = [];
      try {
        meshes = parseBMD(new Uint8Array(readFileSync(files.get(model)))).meshes;
      } catch {
        // A model which can't be read shows nothing in either place.
      }

      // What monsterData.ts does: a mesh's picture, or the one the table gives it, in the first folder that has it.
      const names = new Set(meshes.map((mesh, i) => entry.textureNames?.[i] ?? mesh.textureName).filter(Boolean));
      const places = [entry.textureFolders?.length ? entry.textureFolders : [path.posix.dirname(model)],
        ...(entry.mapTextureFolders ?? []).map((row) => row.folders)];
      for (const folders of places) {
        for (const name of names) {
          const picture = folders.map((folder) => fileOf(`${folder}/${path.posix.basename(name.replace(/\\/g, '/'))}`)).find(Boolean);
          if (!picture) continue;
          checked += 1;
          if (!list.has(picture)) missing.add(picture);
        }
      }
    }

    Object.values(entry).forEach(look);
  };
  for (const table of ['Monsters.json', 'Models.json']) {
    look(JSON.parse(readFileSync(path.join(DATA, 'Monsters', table), 'utf8')));
  }

  assert.ok(checked > 500, `only ${checked} pictures looked at`);
  assert.deepEqual([...missing].sort(), []);
});

test('the packaged folder has every model the source names with its folder', { skip: !files.size }, () => {
  const list = packaged();
  const missing = [];
  let checked = 0;
  const scan = (folder) => {
    for (const entry of readdirSync(folder, { withFileTypes: true })) {
      const full = path.join(folder, entry.name);
      if (entry.isDirectory()) scan(full);
      else if (entry.name.endsWith('.ts')) {
        // ['Object47', 'Stoneeffec.bmd'] or 'Data/NPC/c_mon.bmd'
        for (const [, dir, name] of readFileSync(full, 'utf8').matchAll(/'(?:Data\/)?([A-Z][A-Za-z0-9]*)(?:',\s*'|\/)([^'\n]+\.bmd)'/g)) {
          const model = fileOf(`${dir}/${name}`);
          if (!model) continue;
          checked += 1;
          if (!list.has(model)) missing.push(`${entry.name}: ${model}`);
        }
      }
    }
  };
  scan(path.join(WEB, 'src'));
  assert.ok(checked > 20, `only ${checked} models looked at`);
  assert.deepEqual(missing, []);
});
