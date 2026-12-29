// David's window: the exchange of lucky tickets and the refining of lucky armors (CLuckyItemWnd).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

globalThis.fetch = async (url) => {
  // The game's item files, in the client's Data folder.
  const path = String(url).split('?')[0].replace(/^.*\/data\//i, '');
  try { return new Response(await readFile(new URL(`../../src/bin/Data/${path}`, import.meta.url))); } catch { return new Response(null, { status: 404 }); }
};

const { LuckyItemMachine, LuckyItemWork, LUCKY_ITEM_WINDOW, luckyItemLines, isLuckyItemFor } = await import('../public/js/ui/luckyItemWindow.js');
const { isMixStorage } = await import('../public/js/game/inventory.js');
const { loadItemCatalog } = await import('../public/js/game/items.js');
await loadItemCatalog();

const helm = { group: 7, number: 62, durability: 255, width: 2, height: 2 };
const ticket = { group: 13, number: 135, durability: 1, width: 1, height: 1 };

async function setUp(choice) {
  const sent = [], messages = [], handlers = [], changes = [];
  const calls = [];
  let docked = null;
  let dockedDialog = null;
  const inventory = {
    openWindow: LUCKY_ITEM_WINDOW, pendingMove: null, items: new Map(), mix: new Map(), money: 0, room: 12,
    onChange: (fn) => { changes.push(fn); return () => {}; },
    firstEmptySlot(items) { return items === this.mix ? 0 : this.room; },
    move: (...move) => sent.push(['move', ...move]),
    storage() { return this.mix; },
  };
  const bag = { open: async () => {}, close: () => {}, interceptRightClick: undefined };
  const itemWindows = {
    picked: { source: null }, bag, parent: null, closeGeneration: 0,
    willOpenSecondary: () => calls.push('willOpenSecondary'),
    placeAll() {}, closeAll() {},
    dock: (_window, close, dialog) => { docked = close; dockedDialog = dialog; },
  };
  const machine = new LuckyItemMachine({
    connection: { send: (_direction, name, fields) => sent.push([name, fields]), onPacket: (fn) => { handlers.push(fn); return () => {}; } },
    inventory, itemWindows, message: (text) => messages.push(text), confirm: async () => true, choose: async () => choice, prepare: async () => {},
    beforeOpen: () => calls.push('beforeOpen'),
  });
  // The document needs a browser: only whether it is open counts here.
  let open = false;
  Object.defineProperty(machine.window, 'isOpen', { get: () => open });
  machine.window.open = async () => { open = true; };
  machine.window.close = () => { open = false; };
  machine.window.refresh = () => {};
  const changed = (what) => changes.forEach((fn) => fn(what));
  changed('window');
  await new Promise((resolve) => setTimeout(resolve, 5));
  return { machine, inventory, sent, messages, calls, changed, bag, dockedDialog, close: (ended = false) => docked(ended), receive: (...bytes) => handlers.forEach((fn) => fn(Uint8Array.from(bytes))) };
}

const preview = (mix, rate) => [0xc1, 12, 0x88, mix, rate, 0, 0, 0, 0, 0, 0, 0];

test('both storages of David are grids of the mix window', () => {
  assert.ok(isMixStorage(15) && isMixStorage(16));
  assert.ok(!isMixStorage(17));
});

test('tickets are exchanged, lucky armors are refined, nothing else', () => {
  assert.ok(isLuckyItemFor(LuckyItemWork.EXCHANGE, ticket) && !isLuckyItemFor(LuckyItemWork.EXCHANGE, helm));
  assert.ok(isLuckyItemFor(LuckyItemWork.REFINE, helm) && !isLuckyItemFor(LuckyItemWork.REFINE, ticket));
  assert.ok(!isLuckyItemFor(LuckyItemWork.REFINE, { group: 7, number: 1 }));
});

test('Close tells the server', async () => {
  const { sent, inventory, machine } = await setUp(null);
  assert.deepEqual(sent, [['CraftingDialogCloseRequest', {}]]);
  assert.equal(inventory.openWindow, null);
  assert.equal(machine.isOpen, false);
});

test('refining shows the rate of the server and asks for mix 52', async () => {
  const { machine, inventory, sent, messages, changed, bag, receive, close } = await setUp(1);
  assert.equal(machine.window.storageKind, 16);
  bag.interceptRightClick(20, ticket);
  assert.equal(sent.length, 0);
  bag.interceptRightClick(20, helm);
  assert.deepEqual(sent.pop(), ['move', 0, 20, 16, 0]);
  await machine.mix();
  assert.equal(messages.pop(), 'Items for combination system is lacking.');

  inventory.mix.set(0, helm);
  changed('inventory');
  receive(...preview(52, 60));
  assert.equal(machine.window.model.text_lines[1].text, 'Refining Success rate: 60%');
  assert.equal(close(), false);
  messages.length = 0;
  inventory.room = null;
  await machine.mix();
  assert.equal(messages.pop(), 'Inventory space is insufficient.');
  inventory.room = 12;
  await machine.mix();
  assert.deepEqual(sent, [['ChaosMachineMixRequest', { MixType: 52, SocketSlot: 0 }]]);
  assert.equal(machine.window.model.mix_visible, false);
  await machine.mix();
  assert.equal(sent.length, 1);

  // Failed: the armor is gone, the message says so, and the window can be closed.
  receive(0xc1, 4, 0x86, 0);
  assert.equal(inventory.mix.size, 0);
  assert.deepEqual(messages, ['Refining has failed..']);
  assert.equal(close(), true);
  assert.deepEqual(sent.at(-1), ['CraftingDialogCloseRequest', {}]);
});

test('a refused refining keeps the armor and may be tried again', async () => {
  const { machine, inventory, sent, messages, receive } = await setUp(1);
  inventory.mix.set(0, helm);
  await machine.mix();
  receive(0xc1, 4, 0x86, 7);
  assert.equal(inventory.mix.size, 1);
  assert.equal(messages.length, 1);
  assert.equal(machine.window.model.mix_visible, true);
  await machine.mix();
  assert.equal(sent.length, 2);
});

test('the rate leaves with the armor', async () => {
  const { machine, inventory, changed, receive } = await setUp(1);
  inventory.mix.set(0, helm);
  receive(...preview(52, 10));
  inventory.mix.clear();
  changed('inventory');
  assert.equal(machine.window.model.text_lines[1].text, '');
});

test('the exchange asks for mix 51 and tells the end', async () => {
  const { machine, inventory, sent, receive } = await setUp(0);
  assert.equal(machine.window.storageKind, 15);
  inventory.mix.set(0, ticket);
  receive(...preview(51, 100));
  assert.ok(!machine.window.model.text_lines.some(({ text }) => text.includes('%')));
  await machine.mix();
  assert.deepEqual(sent, [['ChaosMachineMixRequest', { MixType: 51, SocketSlot: 0 }]]);
  receive(0xc1, 4, 0x86, 1);
  assert.equal(machine.finished, true);
  assert.deepEqual(machine.window.model.text_lines, luckyItemLines(LuckyItemWork.EXCHANGE, null, true));
});

test('David notifies beforeOpen and closes on server-ended dialog even with an item in the grid', async () => {
  const { machine, inventory, sent, calls, dockedDialog, close } = await setUp(1);
  assert.equal(dockedDialog, true);
  assert.deepEqual(calls, ['beforeOpen', 'willOpenSecondary']);
  inventory.mix.set(0, helm);
  assert.equal(close(false), false);
  assert.equal(machine.isOpen, true);
  assert.equal(close(true), true);
  assert.equal(machine.isOpen, false);
  assert.equal(inventory.mix.size, 0);
  assert.equal(inventory.openWindow, null);
  assert.deepEqual(sent, []);
});
