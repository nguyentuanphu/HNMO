import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { loadItemCatalog } from '../public/js/game/items.js';
import { collectSellJunkEntries, collectSellJunkSlots, runSellJunkQueue } from '../public/js/game/itemUse.js';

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

test('runSellJunkQueue waits when previous sale is still pending (400 ms answer) and sells all 5 items', () => {
  let now = 0;
  const tasks = [];
  let pendingUntil = -1;
  let sellingSlot = null;
  const sold = [];
  const bag = new Set([12, 13, 14, 15, 16]);

  const flushTimers = () => {
    while (tasks.length > 0) {
      tasks.sort((a, b) => a.at - b.at);
      const next = tasks.shift();
      now = next.at;
      if (sellingSlot !== null && now >= pendingUntil) {
        bag.delete(sellingSlot);
        sellingSlot = null;
      }
      next.fn();
    }
  };

  runSellJunkQueue([12, 13, 14, 15, 16], {
    isShopOpen: () => true,
    hasItem: (slot) => bag.has(slot),
    isSellingPending: () => {
      if (sellingSlot !== null && now >= pendingUntil) {
        bag.delete(sellingSlot);
        sellingSlot = null;
      }
      return sellingSlot !== null;
    },
    sell: (slot) => {
      if (sellingSlot !== null) return false;
      sellingSlot = slot;
      pendingUntil = now + 400;
      sold.push(slot);
      return true;
    },
    schedule: (fn, delayMs) => tasks.push({ at: now + delayMs, fn }),
  });

  flushTimers();
  now += 400;
  if (sellingSlot !== null && now >= pendingUntil) {
    bag.delete(sellingSlot);
    sellingSlot = null;
  }
  assert.deepEqual(sold, [12, 13, 14, 15, 16]);
  assert.equal(bag.size, 0);
});

test('runSellJunkQueue advances past a refused item in the middle and sells the other 4 items', () => {
  let now = 0;
  const tasks = [];
  let pendingUntil = -1;
  let sellingSlot = null;
  const attempted = [];
  const sold = [];
  const bag = new Set([12, 13, 14, 15, 16]);

  const settle = () => {
    if (sellingSlot !== null && now >= pendingUntil) {
      if (sellingSlot !== 14) {
        bag.delete(sellingSlot);
        sold.push(sellingSlot);
      }
      sellingSlot = null;
    }
  };

  runSellJunkQueue([12, 13, 14, 15, 16], {
    isShopOpen: () => true,
    hasItem: (slot) => bag.has(slot),
    isSellingPending: () => {
      settle();
      return sellingSlot !== null;
    },
    sell: (slot) => {
      if (sellingSlot !== null) return false;
      attempted.push(slot);
      sellingSlot = slot;
      pendingUntil = now + 200;
      return true;
    },
    schedule: (fn, delayMs) => tasks.push({ at: now + delayMs, fn }),
  });

  while (tasks.length > 0) {
    tasks.sort((a, b) => a.at - b.at);
    const next = tasks.shift();
    now = next.at;
    settle();
    next.fn();
  }
  now += 200;
  settle();

  assert.deepEqual(attempted, [12, 13, 14, 15, 16]);
  assert.deepEqual(sold, [12, 13, 15, 16]);
  assert.deepEqual([...bag], [14]);
});

test('runSellJunkQueue skips a slot whose item was exchanged or locked while waiting', () => {
  let now = 0;
  const tasks = [];
  let pendingUntil = -1;
  let sellingSlot = null;
  const sold = [];
  const bag = new Map([
    [12, makeItem({ group: 0, number: 0 })],
    [13, makeItem({ group: 0, number: 1 })],
    [14, makeItem({ group: 0, number: 2 })],
  ]);
  const locked = new Set();
  const filterOptions = { isLocked: (slot) => locked.has(slot) };
  const entries = collectSellJunkEntries(bag, filterOptions);

  const settle = () => {
    if (sellingSlot !== null && now >= pendingUntil) {
      bag.delete(sellingSlot);
      sellingSlot = null;
    }
  };

  let exchanged = false;
  runSellJunkQueue(entries, {
    isShopOpen: () => true,
    getItem: (slot) => bag.get(slot),
    filterOptions,
    isSellingPending: () => {
      settle();
      if (!exchanged && sellingSlot === 12) {
        exchanged = true;
        // Player exchanges slot 13 for another item while slot 12 is still pending, and locks slot 14.
        bag.set(13, makeItem({ group: 0, number: 3 }));
        locked.add(14);
      }
      return sellingSlot !== null;
    },
    sell: (slot) => {
      if (sellingSlot !== null) return false;
      sellingSlot = slot;
      pendingUntil = now + 200;
      sold.push(slot);
      return true;
    },
    schedule: (fn, delayMs) => tasks.push({ at: now + delayMs, fn }),
  });

  while (tasks.length > 0) {
    tasks.sort((a, b) => a.at - b.at);
    const next = tasks.shift();
    now = next.at;
    settle();
    next.fn();
  }
  now += 200;
  settle();

  assert.deepEqual(sold, [12]);
  assert.equal(bag.has(13), true);
  assert.equal(bag.has(14), true);
});
