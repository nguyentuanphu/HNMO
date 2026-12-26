// The options of the Jewel of Harmony at the levels 14 and 15 aren't in the game's file: both clients bring the server's values.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

const read = (path) => readFileSync(new URL(path, import.meta.url), 'utf8');
const pairs = (text) => [...text.matchAll(/[[{(]?(\d+), (\d+)[\]})]/g)].map((m) => [Number(m[1]), Number(m[2])]);

test('the levels 14 and 15 are the ones of the server in both clients', () => {
  const plugIn = read('../../../server/src/Persistence/Initialization/Updates/HarmonyLevels14And15UpdatePlugIn.cs');
  const server = ['physical', 'staff', 'defense'].map((kind) => {
    const rows = [...plugIn.matchAll(new RegExp(`\\(${kind}, (\\d+), ([\\d.]+)f?, ([\\d.]+)f?\\)`, 'g'))];
    // A value below one is a part of one, shown as percent.
    const shown = (value) => (Number(value) < 1 ? Math.round(Number(value) * 100) : Number(value));
    return rows.sort((a, b) => a[1] - b[1]).map((m) => [shown(m[2]), shown(m[3])]);
  });
  assert.deepEqual(server.map((kind) => kind.length), [10, 8, 8]);

  const header = read('../../src/source/UI/Inventory/HarmonyTopLevels.h');
  const desktop = header.slice(header.indexOf('[3][10] = {')).split('\n').slice(1, 4).map(pairs);
  assert.deepEqual(desktop, server);
  const source = read('../src/game/itemTooltip.ts');
  const web = source.slice(source.indexOf('HARMONY_TOP_LEVELS: ')).split('\n').slice(1, 4).map(pairs);
  assert.deepEqual(web, server);
});
