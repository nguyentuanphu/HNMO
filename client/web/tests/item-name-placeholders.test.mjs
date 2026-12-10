// Unit test verifying item name placeholders (G3: {skill} in Orb of Summoning, {monster} in Transformation Ring)
// resolve against real Data/ files so no literal "{...}" placeholder remains in any item's display name.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const dataRoot = path.resolve(__dirname, '../../../client/src/bin/Data');

function resolveDataFile(urlPath) {
  const rel = urlPath.replace(/^\/data\//, '');
  const exact = path.join(dataRoot, rel);
  if (fs.existsSync(exact)) return exact;
  // Case-insensitive segment walk for Linux/Windows parity
  let cur = dataRoot;
  for (const part of rel.split('/')) {
    if (!part) continue;
    const entries = fs.readdirSync(cur);
    const match = entries.find((e) => e.toLowerCase() === part.toLowerCase());
    if (!match) return null;
    cur = path.join(cur, match);
  }
  return cur;
}

const origFetch = globalThis.fetch;
globalThis.fetch = async (input) => {
  const url = typeof input === 'string' ? input : input.url;
  const pathname = new URL(url, 'http://localhost').pathname;
  if (pathname.startsWith('/data/')) {
    const file = resolveDataFile(pathname);
    if (!file || !fs.existsSync(file)) {
      return new Response('Not found', { status: 404 });
    }
    const buf = fs.readFileSync(file);
    return new Response(buf, { status: 200 });
  }
  throw new Error(`Unexpected fetch in unit test: ${url}`);
};

const { loadItemCatalog, allItemDefinitions } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/items.js')).href);
const { loadTooltipData, itemNameText } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/itemTooltip.js')).href);

const makeItem = (group, number, level) => ({
  group, number, level, durability: 1, luck: false, skill: false, guardian: false,
  optionLevel: 0, optionType: 0, excellent: 0, ancientSet: 0, ancientBonus: 0,
  harmony: 0, sockets: [], socketBonus: 0xff, length: 12, width: 1, height: 1,
});

test('G3: every item name resolves without unexpanded {placeholder} tokens (Orb of Summoning & all items)', async () => {
  try {
    await Promise.all([loadItemCatalog(), loadTooltipData()]);
    const all = [...allItemDefinitions()];
    const orb = all.find(({ group, definition }) => group === 12 && definition.number === 11);
    assert.ok(orb, 'Orb of Summoning (12, 11) should exist in catalog');
    const orbNames = [];
    for (let level = 0; level <= 6; level++) {
      const name = itemNameText(makeItem(12, 11, level));
      assert.ok(!/\{[^}]+\}/.test(name), `Orb of Summoning +${level} still has placeholder: ${name}`);
      orbNames.push(name);
    }
    assert.match(orbNames[0], /Goblin/i);

    const unresolved = [];
    for (const { group, definition } of all) {
      for (let level = 0; level <= 15; level++) {
        const name = itemNameText(makeItem(group, definition.number, level));
        if (/\{[^}]+\}/.test(name)) {
          unresolved.push(`${group}:${definition.number}+${level} -> ${name}`);
        }
      }
    }
    assert.deepEqual(unresolved, [], `Unresolved placeholders in item names: ${unresolved.join(', ')}`);
  } finally {
    globalThis.fetch = origFetch;
  }
});
