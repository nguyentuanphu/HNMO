// A right click on an item in the bag: whatever the server has an effect for is used, and an item which can't be worn or
// dropped is sent to the server as well, which tells what it's for. No item is stuck in the bag without an answer.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

globalThis.fetch = async (url) => {
  // The game's item files, in the client's Data folder.
  const path = String(url).split('?')[0].replace(/^.*\/data\//i, '');
  try { return new Response(await readFile(new URL(`../../src/bin/Data/${path}`, import.meta.url))); } catch { return new Response(null, { status: 404 }); }
};

const { consumeDecision, equipSlotFor, itemType, rightClickBagItem } = await import('../public/js/game/itemUse.js');
const { Talismans } = await import('../public/js/game/talismans.js');
const { allItemDefinitions, loadItemCatalog } = await import('../public/js/game/items.js');
await loadItemCatalog();

const NOBODY = { level: 1, strength: 0, energy: 0, safeZone: false, classIndex: 0 };
const itemOf = (group, number, level = 0) => ({ group, number, level, durability: 1, sockets: [], harmony: 0, excellent: 0, ancientSet: 0 });

/** What a right click does, with an empty equipment unless the worn items are given. */
function click(item, worn = new Map()) {
  const did = [];
  rightClickBagItem(20, item, {
    ...NOBODY,
    message: (text) => did.push(`message ${text}`),
    inventory: { openWindow: null, items: worn, move: () => did.push('wear'), dropToGround: () => did.push('drop') },
    user: { use: () => did.push('use') },
    heroCell: () => ({ x: 1, y: 1 }),
    confirm: async () => { did.push('ask'); return false; },
    choose: async () => { did.push('ask'); return null; },
  });
  return did;
}

const serverFile = (name) => readFile(new URL(`../../../server/src/Persistence/Initialization/VersionSeasonSix/Items/${name}`, import.meta.url), 'utf8');

test('every item with an effect on the server is used by a right click', async () => {
  const source = await serverFile('BuffItems.cs');
  const items = [...source.matchAll(/this\.CreateItem\((\d+), (\d+), /g)].map((match) => [Number(match[1]), Number(match[2])]);
  assert.ok(items.length > 20, `${items.length} items`);
  assert.ok(items.some(([group, number]) => group === 13 && number === 93), 'the Master Seal of Ascension');
  for (const [group, number] of items) assert.deepEqual(click(itemOf(group, number)), ['use'], `${group}:${number}`);
});

test('the charms, which nobody can wear, ask the server, which tells how they work', async () => {
  const source = await serverFile('CashShopCharmItems.cs');
  const charms = [...source.matchAll(/this\.CreateItem\((\d+), (\d+), .*Stats\./g)].map((match) => [Number(match[1]), Number(match[2])]);
  assert.ok(charms.length >= 5);
  for (const [group, number] of charms) assert.deepEqual(click(itemOf(group, number)), ['use'], `${group}:${number}`);
});

test('no item stays without an answer: it is used, worn, dropped, or a question or a message comes', () => {
  // The tickets are taken by the event windows and the talismans by their own class before this.
  const elsewhere = new Set([itemType(13, 18), itemType(13, 29), itemType(13, 46), itemType(13, 47), itemType(13, 51), itemType(13, 61),
    itemType(13, 69), itemType(13, 70), itemType(13, 121), itemType(14, 19)]);
  const silent = [], stuck = [];
  let count = 0;
  for (const { group, definition } of allItemDefinitions()) {
    if (elsewhere.has(itemType(group, definition.number))) continue;
    count++;
    const item = itemOf(group, definition.number);
    const did = click(item);
    if (did.length === 0) silent.push(`${group}:${definition.number}`);
    if (definition.droppable === false && equipSlotFor(item, new Map(), 0) === 'none' && !['use', 'ask'].includes(did[0])) stuck.push(`${group}:${definition.number} ${did}`);
  }
  assert.ok(count > 500, `${count} items`);
  assert.deepEqual(silent, []);
  assert.deepEqual(stuck, []);
});

test('a skill book goes to the server also when something is missing, so the player reads what', () => {
  for (const [group, number] of [[15, 3], [12, 7], [12, 11], [12, 44]]) assert.equal(consumeDecision(itemOf(group, number), { ...NOBODY, message: () => {} }), 'use');
});

test('a Talisman of Resurrection without a place of death asks the server', () => {
  const used = [];
  const talismans = new Talismans({ onPacket: () => {} }, { place: () => ({ map: 0, x: 1, y: 1 }), confirm: async () => false, message: () => {}, use: (slot) => used.push(slot) });
  assert.equal(talismans.tryUse(20, itemOf(13, 69)), true);
  assert.deepEqual(used, [20]);
});

test('an item whose place is taken says what to do', () => {
  const pet = itemOf(13, 80), ring = itemOf(13, 107);
  const full = new Map([[8, pet], [10, ring], [11, ring]]);
  assert.deepEqual(click(pet), ['wear']);
  for (const item of [pet, ring]) assert.deepEqual(click(item, full), ['message Take off the item you wear there first.']);
});
