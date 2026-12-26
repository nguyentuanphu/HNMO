// The ancient sets and socket values of an item's tooltip come from the season of the world being played: Season 9 has
// 14 sets more than Season 6.3 and other values for two socket options, Classic has no sets.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const roots = [path.resolve(here, '../public/data'), path.resolve(here, '../../../client/src/bin/Data')];

function find(root, relative) {
  let current = root;
  for (const part of relative.split('/').filter(Boolean)) {
    const match = fs.existsSync(current) && fs.readdirSync(current).find((entry) => entry.toLowerCase() === part.toLowerCase());
    if (!match) return null;
    current = path.join(current, match);
  }
  return current;
}

const originalFetch = globalThis.fetch;
globalThis.fetch = async (input) => {
  const { pathname } = new URL(typeof input === 'string' ? input : input.url, 'http://localhost');
  const file = pathname.startsWith('/data/') ? roots.map((root) => find(root, pathname.slice('/data/'.length))).find(Boolean) : null;
  return file ? new Response(fs.readFileSync(file)) : new Response('Not found', { status: 404 });
};

const load = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);
const { setSeason } = await load('dataRoot.js');
const { loadItemCatalog } = await load('game/items.js');
const { loadTooltipData, itemSetName, socketOptionText, tooltipLines } = await load('game/itemTooltip.js');

const item = (group, number, ancientSet) => ({
  group, number, level: 0, durability: 1, luck: false, skill: false, guardian: false,
  optionLevel: 0, optionType: 0, excellent: 0, ancientSet, ancientBonus: 0,
  harmony: 0, sockets: [], socketBonus: 0xff, length: 12, width: 1, height: 1,
});

/** Picks a world as the game does: the tooltip data stays from the world played before. */
async function play(season) {
  setSeason(season);
  await Promise.all([loadItemCatalog(), loadTooltipData()]);
}

test.after(() => { globalThis.fetch = originalFetch; });

test('each season has its own sets, also after changing the world', async () => {
  for (const season of ['s6', 's9', 'classic', 's9', 's6']) {
    await play(season);
    const names = [item(6, 12, 1), item(13, 13, 2), item(0, 17, 1), item(7, 5, 1), item(9, 1, 2)].map(itemSetName);
    const expected = {
      s6: [null, null, null, "Warrior's ", "Vicious's "],
      s9: ["Mahes's ", "Apis's ", "Bragi's ", "Warrior's ", "Vicious's "],
      classic: [null, null, null, null, null],
    };
    assert.deepEqual(names, expected[season], season);
  }
});

test('the tooltip of a Season 9 set piece names the set', async () => {
  await play('s9');
  const lines = tooltipLines(item(6, 12, 1)).map((entry) => entry.text);
  assert.ok(lines.some((text) => text?.startsWith("Mahes's ")), lines.join('|'));
  assert.ok(lines.includes('Set Item option info'), lines.join('|'));
});

test('the two AG options of the wind sockets have the values of their season', async () => {
  const texts = () => [25, 26].map((seed) => [0, 4].map((level) => Number(/(\d+)\D*$/.exec(socketOptionText(seed + level * 50, null))?.[1])));
  await play('s6');
  assert.deepEqual(texts(), [[25, 50], [3, 15]]);
  await play('s9');
  assert.deepEqual(texts(), [[50, 130], [5, 13]]);
  assert.match(socketOptionText(11, null), /30/, 'the other options are the same');
});

test('the shield protection of the water sockets is what the server gives at every sphere level', async () => {
  const texts = () => [0, 1, 2, 3, 4].map((level) => Number(/(\d+)\D*$/.exec(socketOptionText(12 + level * 50, null))?.[1]));
  await play('s6');
  assert.deepEqual(texts(), [7, 10, 15, 20, 20]);
  await play('s9');
  assert.deepEqual(texts(), [7, 10, 15, 20, 30]);
});
