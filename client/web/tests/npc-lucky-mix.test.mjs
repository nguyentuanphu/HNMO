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
const {
  EXTRA_NPC_WINDOW,
  LUCKY_ITEM_MIX_TYPE,
  LUCKY_ITEM_STORAGE,
  installExtraNpcWindows,
} = await import('../public/js/ui/npcWindows.js');

await loadItemCatalog();

function findItemByTag(tag) {
  for (const { group, definition } of allItemDefinitions()) {
    if ((definition.tags ?? []).includes(tag)) {
      return { group, number: definition.number, name: definition.name };
    }
  }
  return null;
}

function createFakeInventory(items = new Map()) {
  let listener = null;
  return {
    openWindow: null,
    items,
    onChange(fn) { listener = fn; return () => { listener = null; }; },
    open(kind) { this.openWindow = kind; listener?.('window'); },
  };
}

test.after(() => { globalThis.fetch = originalFetch; });

test('EXTRA_NPC_WINDOW.LUCKY_ITEM shows notice and closes when inventory has no lucky items or tickets', async () => {
  const inventory = createFakeInventory();
  const sent = [];
  const messages = [];
  installExtraNpcWindows({
    inventory,
    send: (name, fields) => sent.push({ name, fields }),
    onPacket: () => () => {},
    message: (text) => messages.push(text),
    choose: async () => null,
  });

  inventory.open(EXTRA_NPC_WINDOW.LUCKY_ITEM);
  await new Promise((r) => setTimeout(r, 10));

  assert.equal(messages.length, 1);
  assert.match(messages[0], /David — Lucky Item/);
  assert.deepEqual(sent, [
    { name: 'CraftingDialogCloseRequest', fields: {} },
    { name: 'CloseNpcRequest', fields: {} },
  ]);
});

test('EXTRA_NPC_WINDOW.LUCKY_ITEM exchanges luckyItemTicket (MixType 51) and refines luckyItem (MixType 52)', async () => {
  const ticket = findItemByTag('luckyItemTicket');
  const lucky = findItemByTag('luckyItem');
  assert.ok(ticket && lucky, 'item catalog must contain luckyItemTicket and luckyItem entries');

  const items = new Map([
    [12, { group: ticket.group, number: ticket.number, level: 0 }],
    [13, { group: lucky.group, number: lucky.number, level: 3 }],
  ]);
  const inventory = createFakeInventory(items);
  const sent = [];
  let capturedOptions = [];
  let pickIndex = 0;

  installExtraNpcWindows({
    inventory,
    send: (name, fields) => sent.push({ name, fields }),
    onPacket: () => () => {},
    message: () => {},
    choose: async (_title, options) => {
      capturedOptions = options;
      return pickIndex;
    },
  });

  // Exchange ticket (option 0)
  pickIndex = 0;
  inventory.open(EXTRA_NPC_WINDOW.LUCKY_ITEM);
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(capturedOptions.length, 2);
  assert.deepEqual(sent, [
    { name: 'ItemMoveRequestExtended', fields: { FromStorage: 0, FromSlot: 12, ToStorage: LUCKY_ITEM_STORAGE.TRADE, ToSlot: 0 } },
    { name: 'ChaosMachineMixRequest', fields: { MixType: LUCKY_ITEM_MIX_TYPE.TRADE, SocketSlot: 0 } },
    { name: 'CraftingDialogCloseRequest', fields: {} },
    { name: 'CloseNpcRequest', fields: {} },
  ]);

  // Refine lucky item (option 1)
  sent.length = 0;
  pickIndex = 1;
  inventory.open(EXTRA_NPC_WINDOW.LUCKY_ITEM);
  await new Promise((r) => setTimeout(r, 10));
  assert.deepEqual(sent, [
    { name: 'ItemMoveRequestExtended', fields: { FromStorage: 0, FromSlot: 13, ToStorage: LUCKY_ITEM_STORAGE.REFINERY, ToSlot: 0 } },
    { name: 'ChaosMachineMixRequest', fields: { MixType: LUCKY_ITEM_MIX_TYPE.REFINERY, SocketSlot: 0 } },
    { name: 'CraftingDialogCloseRequest', fields: {} },
    { name: 'CloseNpcRequest', fields: {} },
  ]);
});
