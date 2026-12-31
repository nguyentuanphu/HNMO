import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { loadItemCatalog } from '../public/js/game/items.js';
import { collectSellJunkSlots, runSellJunkQueue } from '../public/js/game/itemUse.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const dataRoot = path.resolve(__dirname, '../../src/bin/Data');

const origFetch = globalThis.fetch;
globalThis.fetch = async (url) => {
  const clean = String(url).split('?')[0];
  if (!clean.startsWith('/data/')) return new Response('{}', { status: 404 });
  const diskPath = path.join(dataRoot, clean.slice('/data/'.length));
  if (!fs.existsSync(diskPath)) return new Response('{}', { status: 404 });
  return new Response(fs.readFileSync(diskPath, 'utf8'), { status: 200 });
};
try {
  await loadItemCatalog();
} finally {
  globalThis.fetch = origFetch;
}

function makeItem(overrides = {}) {
  return {
    group: 0,
    number: 0,
    level: 0,
    durability: 20,
    skill: false,
    luck: false,
    optionLevel: 0,
    optionType: 0,
    excellent: 0,
    ancientSet: 0,
    ancientBonus: 0,
    harmony: 0,
    sockets: [],
    socketBonus: 0,
    raw: new Uint8Array(12),
    ...overrides,
  };
}

test('collectSellJunkSlots keeps plain junk and skips ammunition, bound, locked, socketed, harmony, high-value, banned, and non-bag slots', () => {
  const items = new Map([
    [12, makeItem({ group: 0, number: 0 })],                  // Kris (plain junk) -> SELL
    [13, makeItem({ group: 4, number: 7 })],                  // Bolt (ammunition) -> SKIP
    [14, makeItem({ group: 4, number: 15 })],                 // Arrow (ammunition) -> SKIP
    [15, makeItem({ group: 0, number: 1 })],                  // Short Sword (bound) -> SKIP
    [16, makeItem({ group: 0, number: 2 })],                  // Rapier (locked) -> SKIP
    [17, makeItem({ group: 0, number: 3, sockets: [0xfe] })], // Socketed item -> SKIP
    [18, makeItem({ group: 0, number: 4, harmony: 0x11 })],   // Harmony item -> SKIP
    [19, makeItem({ group: 0, number: 0, excellent: 1 })],    // High value (excellent) -> SKIP
    [20, makeItem({ group: 14, number: 21 })],                // Rena (group > 11 & selling ban) -> SKIP
    [2, makeItem({ group: 0, number: 0 })],                   // Equipped slot -> SKIP
    [76, makeItem({ group: 0, number: 0 })],                  // Personal store slot -> SKIP
  ]);

  const slots = collectSellJunkSlots(items, {
    isBound: (slot) => slot === 15,
    isLocked: (slot) => slot === 16,
  });

  assert.deepEqual(slots, [12]);
});

test('runSellJunkQueue advances to the next item when a sale is refused instead of retrying the same slot', () => {
  const attempted = [];
  const queue = [];
  runSellJunkQueue([12, 13, 14], {
    isShopOpen: () => true,
    hasItem: () => true,
    sell: (slot) => {
      attempted.push(slot);
      return slot !== 12; // slot 12 refused
    },
    schedule: (fn) => queue.push(fn),
  });

  while (queue.length > 0) {
    const next = queue.shift();
    next();
  }

  assert.deepEqual(attempted, [12, 13, 14]);
});
