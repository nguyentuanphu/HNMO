import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const web = path.resolve(__dirname, '..');
const repo = path.resolve(web, '../..');
const modelsDir = path.resolve(web, '../src/bin/Data/Items/Models');
const readJson = (file) => JSON.parse(fs.readFileSync(file, 'utf8'));

const GROUP_FILES = [
  'Group00_Sword', 'Group01_Axe', 'Group02_Mace', 'Group03_Spear',
  'Group04_Bow', 'Group05_Staff', 'Group06_Shield', 'Group07_Helm',
  'Group08_Armor', 'Group09_Pants', 'Group10_Gloves', 'Group11_Boots',
  'Group12_Wing', 'Group13_Helper', 'Group14_Potion', 'Group15_Etc',
];

test('every Season 9 item has its picture/model file in Data_S9 or Data and names any missing one', () => {
  const updates = path.join(repo, 'server/src/Persistence/Initialization/Updates/SeasonNine');
  const catalog = fs.readFileSync(path.join(updates, 'SeasonNineOnlyItemsCatalog.cs'), 'utf8');
  const serverItems = [];
  for (const [, table, rows] of catalog.matchAll(/static readonly \w+Spec\[\] (\w+) =([\s\S]*?)\n {4}\];/g)) {
    const group = { Shields: 6, Wings: 12 }[table];
    for (const [, first, second] of rows.matchAll(/^\s*new\((\d+), (\d+),/gm)) {
      serverItems.push(group === undefined ? [Number(first), Number(second)] : [group, Number(first)]);
    }
  }
  const systems = fs.readFileSync(path.join(updates, 'SeasonNineSystemsUpdatePlugIn.cs'), 'utf8');
  const scrolls = [...systems.matchAll(/^\s*\(SkillNumber\.\w+, (\d+), "/gm)].map((r) => [15, Number(r[1])]);
  serverItems.push(...scrolls);
  assert.ok(serverItems.length >= 294, `expected >= 294 Season 9 server items, got ${serverItems.length}`);

  const sharedDoc = readJson(path.join(modelsDir, 'SharedModels.json'));
  const sharedFiles = new Map((sharedDoc.models ?? sharedDoc).map((s) => [s.name, s.file]));

  const s9Item = new Set(fs.readdirSync(path.join(repo, 'client/src/bin/Data_S9/Item')).map((f) => f.toLowerCase()));
  const baseItem = new Set(fs.readdirSync(path.join(repo, 'client/src/bin/Data/Item')).map((f) => f.toLowerCase()));
  const s9Player = new Set(fs.readdirSync(path.join(repo, 'client/src/bin/Data_S9/Player')).map((f) => f.toLowerCase()));
  const basePlayer = new Set(fs.readdirSync(path.join(repo, 'client/src/bin/Data/Player')).map((f) => f.toLowerCase()));
  const hasFile = (n) => s9Item.has(n) || baseItem.has(n) || s9Player.has(n) || basePlayer.has(n);

  const withoutLook = new Set(['10:77']);
  let foundCount = 0;
  const missing = [];
  for (const [group, number] of serverItems) {
    if (withoutLook.has(`${group}:${number}`)) continue;
    const modelsDoc = readJson(path.join(modelsDir, `${GROUP_FILES[group]}.json`));
    const model = modelsDoc.models.find((m) => m.number === number);
    const raw = model?.file || sharedFiles.get(model?.model) || model?.model || '';
    const baseName = path.basename(raw).toLowerCase();
    const bmdName = baseName.endsWith('.bmd') ? baseName : `${baseName}.bmd`;
    if (raw && (hasFile(baseName) || hasFile(bmdName))) {
      foundCount += 1;
    } else {
      missing.push(`${group}:${number} (${raw || 'no model'})`);
    }
  }

  assert.deepEqual(missing, [], `missing Season 9 item pictures: ${missing.join(', ')}`);
  assert.equal(foundCount, serverItems.length - withoutLook.size);
});
