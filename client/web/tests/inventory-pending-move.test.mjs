// Regression tests for Inventory.pendingMove timeout, late packets, and timer isolation.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { Inventory, Storage } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/inventory.js')).href);

// Encodes an extended item (5 bytes: group/numberH, numberL, level, durability, flags=0).
function itemBytes(group, number, level = 0, durability = 100) {
  return [((group & 0x0f) << 4) | ((number >> 8) & 0x0f), number & 0xff, level, durability, 0];
}

// ServerToClient ItemMoved (C3 24 <toStorage> <toSlot> <item...>).
function itemMovedPacket(toStorage, toSlot, group, number, level = 0, durability = 100) {
  const item = itemBytes(group, number, level, durability);
  return new Uint8Array([0xc3, 5 + item.length, 0x24, toStorage, toSlot, ...item]);
}

// ServerToClient ItemMoveRequestFailed (C3 24 FF <item...>).
function itemMoveFailedPacket(group, number, level = 0, durability = 100) {
  const item = itemBytes(group, number, level, durability);
  return new Uint8Array([0xc3, 4 + item.length, 0x24, 0xff, ...item]);
}

function setUp() {
  let listener = () => {};
  const sent = [];
  const connection = {
    onPacket(fn) { listener = fn; return () => {}; },
    send(group, name, fields) { sent.push({ group, name, fields }); },
  };
  const inventory = new Inventory(connection);
  // Seed bag slot 53 with Dark Raven (13/5) and slot 20 with a Sword (0/1).
  inventory.handle(new Uint8Array([0xc3, 10, 0x22, 53, ...itemBytes(13, 5, 0, 255)]));
  inventory.handle(new Uint8Array([0xc3, 10, 0x22, 20, ...itemBytes(0, 1, 3, 50)]));
  return { inventory, sent, feed: (bytes) => listener(bytes) };
}

test('a) ItemMoved arriving after the 3s timeout does not duplicate item at source and target', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const { inventory, feed } = setUp();

  inventory.move(Storage.INVENTORY, 53, Storage.INVENTORY, 1);
  assert.ok(inventory.pendingMove);

  t.mock.timers.tick(3000);
  assert.equal(inventory.pendingMove, null);

  feed(itemMovedPacket(Storage.INVENTORY, 1, 13, 5, 0, 255));
  assert.equal(inventory.items.has(53), false, 'source slot must be removed even after 3s timeout');
  assert.equal(inventory.items.get(1)?.group, 13);
  assert.equal(inventory.items.get(1)?.number, 5);
});

test('b1) old ItemMoved arriving while another move is pending does not clobber the pending move', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const { inventory, feed } = setUp();

  // Move A: 20 -> 21 times out at 3s.
  inventory.move(Storage.INVENTORY, 20, Storage.INVENTORY, 21);
  t.mock.timers.tick(3000);
  assert.equal(inventory.pendingMove, null);

  // Move B: 53 -> 1 is now pending.
  inventory.move(Storage.INVENTORY, 53, Storage.INVENTORY, 1);
  assert.deepEqual(inventory.pendingMove, { fromStorage: 0, fromSlot: 53, toStorage: 0, toSlot: 1 });

  // Late ItemMoved for Move A (toSlot 21) arrives while Move B is pending.
  feed(itemMovedPacket(Storage.INVENTORY, 21, 0, 1, 3, 50));
  assert.equal(inventory.items.has(20), false, 'Move A source slot 20 removed');
  assert.equal(inventory.items.get(21)?.number, 1, 'Move A target slot 21 set');
  assert.equal(inventory.items.has(53), true, 'Move B source slot 53 must remain intact');
  assert.deepEqual(inventory.pendingMove, { fromStorage: 0, fromSlot: 53, toStorage: 0, toSlot: 1 });

  // Now Move B completes normally.
  feed(itemMovedPacket(Storage.INVENTORY, 1, 13, 5, 0, 255));
  assert.equal(inventory.items.has(53), false);
  assert.equal(inventory.items.get(1)?.number, 5);
  assert.equal(inventory.pendingMove, null);
});

test('b2) old ItemMoveRequestFailed arriving while another move is pending does not cancel the pending move', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const { inventory, feed } = setUp();

  // Move A: 20 -> 21 times out at 3s.
  inventory.move(Storage.INVENTORY, 20, Storage.INVENTORY, 21);
  t.mock.timers.tick(3000);

  // Move B: 53 -> 1 is now pending.
  inventory.move(Storage.INVENTORY, 53, Storage.INVENTORY, 1);
  assert.ok(inventory.pendingMove);

  // Late failure for Move A arrives while Move B is pending.
  feed(itemMoveFailedPacket(0, 1, 3, 50));
  assert.deepEqual(inventory.pendingMove, { fromStorage: 0, fromSlot: 53, toStorage: 0, toSlot: 1 });

  // Move B completes without duplicating slot 53.
  feed(itemMovedPacket(Storage.INVENTORY, 1, 13, 5, 0, 255));
  assert.equal(inventory.items.has(53), false);
  assert.equal(inventory.items.get(1)?.number, 5);
  assert.equal(inventory.pendingMove, null);
});

test('c) old 3s timer does not cancel a new move with the same fromSlot', (t) => {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const { inventory, feed } = setUp();

  // Move A: 53 -> 1 fails quickly at t=100ms.
  inventory.move(Storage.INVENTORY, 53, Storage.INVENTORY, 1);
  t.mock.timers.tick(100);
  feed(itemMoveFailedPacket(13, 5, 0, 255));
  assert.equal(inventory.pendingMove, null);

  // Move B: retry 53 -> 1 at t=200ms (same fromSlot 53).
  t.mock.timers.tick(100);
  inventory.move(Storage.INVENTORY, 53, Storage.INVENTORY, 1);
  assert.ok(inventory.pendingMove);

  // At t=3000ms (2800ms into Move B), Move A's old timer would have fired.
  t.mock.timers.tick(2800);
  assert.deepEqual(inventory.pendingMove, { fromStorage: 0, fromSlot: 53, toStorage: 0, toSlot: 1 });

  // Move B completes at t=3100ms.
  t.mock.timers.tick(100);
  feed(itemMovedPacket(Storage.INVENTORY, 1, 13, 5, 0, 255));
  assert.equal(inventory.items.has(53), false);
  assert.equal(inventory.items.get(1)?.number, 5);
  assert.equal(inventory.pendingMove, null);
});
