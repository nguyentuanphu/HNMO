import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const dataRoot = path.resolve(__dirname, '../../../client/src/bin/Data');
const s9Root = path.resolve(__dirname, '../../../client/src/bin/Data_S9');
const itemsDir = path.join(dataRoot, 'Items');
const modelsDir = path.join(itemsDir, 'Models');

function resolveDataFile(relFromData) {
  const clean = relFromData.replace(/^Data\//i, '');
  if (clean.toLowerCase().startsWith('s9/')) {
    return path.join(s9Root, clean.slice(3));
  }
  return path.join(dataRoot, clean);
}

test('every item definition has a model entry and every model BMD file exists in Data or Data_S9', () => {
  const shared = JSON.parse(fs.readFileSync(path.join(modelsDir, 'SharedModels.json'), 'utf8'));
  const sharedByName = new Map((shared.models ?? []).map((m) => [m.name, m]));

  const groupFiles = fs.readdirSync(itemsDir).filter((f) => /^Group\d+_.*\.json$/.test(f)).sort();
  assert.ok(groupFiles.length === 16, `Expected 16 Group files, found ${groupFiles.length}`);

  const missingEntries = [];
  const missingFiles = [];

  for (const file of groupFiles) {
    const defs = JSON.parse(fs.readFileSync(path.join(itemsDir, file), 'utf8'));
    const mod = JSON.parse(fs.readFileSync(path.join(modelsDir, file), 'utf8'));
    const modelByNumber = new Map((mod.models ?? []).map((m) => [m.number, m]));

    for (const item of defs.items ?? []) {
      const entry = modelByNumber.get(item.number);
      if (!entry) {
        missingEntries.push(`${defs.group}/${item.number} (${item.name?.en ?? 'unnamed'})`);
        continue;
      }
      const target = entry.model ? sharedByName.get(entry.model) : entry;
      if (!target?.file) {
        missingEntries.push(`${defs.group}/${item.number} (missing file/shared model '${entry.model}')`);
        continue;
      }
      const diskPath = resolveDataFile(target.file);
      if (!fs.existsSync(diskPath)) {
        missingFiles.push(`${defs.group}/${item.number} -> ${target.file}`);
      }
    }
  }

  assert.deepEqual(missingEntries, [], `Items missing model entries: ${missingEntries.join(', ')}`);
  assert.deepEqual(missingFiles, [], `Item model BMD files missing on disk: ${missingFiles.join(', ')}`);
});
