import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const dataDirectory = path.resolve(here, '../../src/bin/Data');
const originalFetch = globalThis.fetch;

globalThis.fetch = async (url) => {
  const match = /^\/data\/(.+)$/.exec(String(url));
  if (!match) return { ok: false, status: 404, json: async () => null, arrayBuffer: async () => new ArrayBuffer(0) };
  try {
    const buf = await readFile(path.join(dataDirectory, match[1]));
    return {
      ok: true,
      status: 200,
      json: async () => JSON.parse(buf.toString('utf8').replace(/^\uFEFF/, '')),
      arrayBuffer: async () => buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength),
    };
  } catch {
    return { ok: false, status: 404, json: async () => null, arrayBuffer: async () => new ArrayBuffer(0) };
  }
};

const { loadItemCatalog, allItemDefinitions } = await import('../public/js/game/items.js');
const { LuckyItemMachine, LuckyItemWork, LUCKY_ITEM_WINDOW, LUCKY_ITEM_WORKS } = await import('../public/js/ui/luckyItemWindow.js');

await loadItemCatalog();

function findItemByTag(tag) {
  for (const { group, definition } of allItemDefinitions()) {
    if ((definition.tags ?? []).includes(tag)) {
      return { group, number: definition.number, name: definition.name };
    }
  }
  return null;
}

async function createLuckySetup(choice) {
  const sent = [];
  const moves = [];
  const messages = [];
  let listener = null;
  const inventory = {
    openWindow: LUCKY_ITEM_WINDOW,
    pendingMove: null,
    items: new Map(),
    mix: new Map(),
    money: 0,
    onChange(fn) { listener = fn; return () => { listener = null; }; },
    firstEmptySlot(storageMap) { return storageMap === this.mix ? 0 : 14; },
    move: (fromStorage, fromSlot, toStorage, toSlot) => moves.push({ FromStorage: fromStorage, FromSlot: fromSlot, ToStorage: toStorage, ToSlot: toSlot }),
  };
  const bag = { open: async () => {}, close: () => {}, interceptRightClick: undefined };
  const itemWindows = {
    picked: { source: null },
    bag,
    parent: null,
    closeGeneration: 0,
    willOpenSecondary() {},
    placeAll() {},
    closeAll() {},
    dock() {},
  };
  const machine = new LuckyItemMachine({
    connection: { send: (_dir, name, fields) => sent.push({ name, fields }), onPacket: () => () => {} },
    inventory,
    itemWindows,
    message: (text) => messages.push(text),
    confirm: async () => true,
    choose: async () => choice,
    prepare: async () => {},
  });
  let isOpen = false;
  Object.defineProperty(machine.window, 'isOpen', { get: () => isOpen });
  machine.window.open = async () => { isOpen = true; };
  machine.window.close = () => { isOpen = false; };
  machine.window.refresh = () => {};

  listener?.('window');
  await new Promise((r) => setTimeout(r, 15));
  return { machine, inventory, bag, sent, moves, messages };
}

test.after(() => { globalThis.fetch = originalFetch; });

test('LUCKY_ITEM_WINDOW closes on cancel and reports lacking item when mixing empty grid', async () => {
  const cancelled = await createLuckySetup(null);
  assert.deepEqual(cancelled.sent, [{ name: 'CraftingDialogCloseRequest', fields: {} }]);
  assert.equal(cancelled.inventory.openWindow, null);

  const emptyMix = await createLuckySetup(0);
  await emptyMix.machine.mix();
  assert.equal(emptyMix.messages.pop(), 'Items for combination system is lacking.');
  assert.equal(emptyMix.sent.length, 0);
  assert.equal(emptyMix.machine.close(), true);
  assert.deepEqual(emptyMix.sent, [{ name: 'CraftingDialogCloseRequest', fields: {} }]);
});

test('LUCKY_ITEM_WINDOW exchanges luckyItemTicket (MixType 51) and refines luckyItem (MixType 52)', async () => {
  const ticket = findItemByTag('luckyItemTicket');
  const lucky = findItemByTag('luckyItem');
  assert.ok(ticket && lucky, 'item catalog must contain luckyItemTicket and luckyItem entries');

  // Exchange ticket (option 0 -> storage 15, mixType 51)
  const exchange = await createLuckySetup(0);
  const ticketItem = { group: ticket.group, number: ticket.number, level: 0, durability: 1, width: 1, height: 1 };
  exchange.bag.interceptRightClick(12, ticketItem);
  assert.deepEqual(exchange.moves, [
    { FromStorage: 0, FromSlot: 12, ToStorage: LUCKY_ITEM_WORKS[LuckyItemWork.EXCHANGE].storage, ToSlot: 0 },
  ]);
  exchange.inventory.mix.set(0, ticketItem);
  await exchange.machine.mix();
  assert.deepEqual(exchange.sent, [
    { name: 'ChaosMachineMixRequest', fields: { MixType: LUCKY_ITEM_WORKS[LuckyItemWork.EXCHANGE].mix, SocketSlot: 0 } },
  ]);

  // Refine lucky item (option 1 -> storage 16, mixType 52)
  const refine = await createLuckySetup(1);
  const luckyItem = { group: lucky.group, number: lucky.number, level: 3, durability: 255, width: 2, height: 2 };
  refine.bag.interceptRightClick(13, luckyItem);
  assert.deepEqual(refine.moves, [
    { FromStorage: 0, FromSlot: 13, ToStorage: LUCKY_ITEM_WORKS[LuckyItemWork.REFINE].storage, ToSlot: 0 },
  ]);
  refine.inventory.mix.set(0, luckyItem);
  await refine.machine.mix();
  assert.deepEqual(refine.sent, [
    { name: 'ChaosMachineMixRequest', fields: { MixType: LUCKY_ITEM_WORKS[LuckyItemWork.REFINE].mix, SocketSlot: 0 } },
  ]);
});
