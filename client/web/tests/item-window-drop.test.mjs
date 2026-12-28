// Covers PickedItem.drop, ItemWindow.click drop paths (jewel/onDropOnItem, move, same-slot, blocked), and ShopWindow.click sell-on-drop.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

const makeEl = () => ({
  style: {},
  dataset: {},
  classList: { add() {}, remove() {}, toggle() {}, contains: () => false },
  append() {},
  appendChild() {},
  closest: () => null,
  querySelectorAll: () => [],
  getBoundingClientRect: () => ({ left: 0, top: 0, width: 200, height: 200, right: 200, bottom: 200 }),
});

globalThis.window = { addEventListener() {}, removeEventListener() {}, innerWidth: 1280, innerHeight: 720, devicePixelRatio: 1 };
globalThis.document = { addEventListener() {}, documentElement: { lang: 'en', classList: { contains: () => false } }, body: makeEl(), createElement: () => makeEl(), querySelectorAll: () => [], querySelector: () => null };
globalThis.Element = class {};
globalThis.HTMLElement = class {};
globalThis.localStorage = { getItem: () => null, setItem() {} };

const { PickedItem, ItemWindow, ShopWindow } = await load('ui/itemWindows.js');
const { Storage } = await load('game/inventory.js');

const makeItem = (name = 'Jewel of Bless', width = 1, height = 1) => ({
  name, width, height, group: 14, number: 13, level: 0, durability: 1,
  excellentFlags: 0, ancientDiscriminator: 0, ancientBonus: 0,
  harmonyOption: 0, harmonyLevel: 0, socketCount: 0, socketOptions: [],
});

function makeWindow({ storage = Storage.INVENTORY, items = new Map(), fits = true } = {}) {
  const moves = [];
  const inventory = {
    pendingMove: false,
    storage: () => items,
    items: () => items,
    fits: () => fits,
    move: (fromStorage, fromSlot, toStorage, toSlot) => moves.push({ fromStorage, fromSlot, toStorage, toSlot }),
    buy() {},
    repair() {},
  };
  const layer = makeEl();
  const picked = new PickedItem(layer);
  const grid = { columns: 8, rows: 8, firstSlot: 12, x: 0, y: 0 };
  const win = new ItemWindow({
    inventory, picked, documentName: 'inventory', grid, storage,
    model: { text_px: 12, grid_cells: [], window_close() {} },
  });
  win.gridOrigin = { x: 0, y: 0 };
  win.gridOriginFor = () => ({ x: 0, y: 0 });
  Object.defineProperty(win, 'size', { get: () => ({ cell: 20, unit: 1 }) });
  win.pointOf = (e) => ({ x: e.clientX, y: e.clientY });
  return { win, picked, moves, inventory };
}

test('PickedItem.drop clears source and hides cursor canvas', () => {
  const picked = new PickedItem(makeEl());
  picked.source = { storage: Storage.INVENTORY, slot: 12, item: makeItem() };
  picked.canvas.style.display = 'block';
  picked.drop();
  assert.equal(picked.source, null);
  assert.equal(picked.canvas.style.display, 'none');
});

test('ItemWindow.click handles onDropOnItem, move to free slot, same-slot drop, and blocked drop', () => {
  const targetItem = makeItem('Sword', 1, 2);
  const items = new Map([[12, targetItem]]);
  const { win, picked, moves } = makeWindow({ items, fits: true });
  let pickedChanges = 0;
  win.onPickedChanged = () => { pickedChanges++; };

  // 1) Dropping onto another item when onDropOnItem handles it: drops without moving.
  let dropOnArgs = null;
  win.onDropOnItem = (from, slot, target) => { dropOnArgs = { from, slot, target }; return true; };
  picked.source = { storage: Storage.INVENTORY, slot: 13, item: makeItem() };
  win.click({ clientX: 5, clientY: 5, target: null });
  assert.equal(picked.source, null);
  assert.equal(dropOnArgs.slot, 12);
  assert.equal(moves.length, 0);
  assert.equal(pickedChanges, 1);

  // 2) Dropping onto a free slot moves the item and drops cursor.
  win.onDropOnItem = undefined;
  picked.source = { storage: Storage.INVENTORY, slot: 13, item: makeItem() };
  win.click({ clientX: 45, clientY: 5, target: null }); // col 2, row 0 -> slot 14
  assert.equal(picked.source, null);
  assert.deepEqual(moves, [{ fromStorage: Storage.INVENTORY, fromSlot: 13, toStorage: Storage.INVENTORY, toSlot: 14 }]);
  assert.equal(pickedChanges, 2);

  // 3) Dropping onto the same slot drops cursor without sending move.
  picked.source = { storage: Storage.INVENTORY, slot: 14, item: makeItem() };
  win.click({ clientX: 45, clientY: 5, target: null });
  assert.equal(picked.source, null);
  assert.equal(moves.length, 1);
  assert.equal(pickedChanges, 3);

  // 4) Dropping when fits() is false keeps item on cursor.
  const blocked = makeWindow({ items: new Map(), fits: false });
  blocked.picked.source = { storage: Storage.INVENTORY, slot: 13, item: makeItem() };
  blocked.win.click({ clientX: 45, clientY: 5, target: null });
  assert.ok(blocked.picked.source !== null);
  assert.equal(blocked.moves.length, 0);
});

test('ShopWindow.click sells only bag items on drop and ignores non-bag items', () => {
  const sold = [];
  const picked = new PickedItem(makeEl());
  const shop = new ShopWindow({
    inventory: { pendingMove: false, items: () => new Map(), fits: () => true, move() {}, buy() {}, repair() {} },
    picked, onClose() {}, onRepairMode() {},
    onSell: (slot, item) => sold.push({ slot, item }),
  });
  shop.gridOrigin = { x: 0, y: 0 };
  Object.defineProperty(shop, 'size', { get: () => ({ cell: 20, unit: 1 }) });
  shop.pointOf = (e) => ({ x: e.clientX, y: e.clientY });

  // Equipment slot (slot < BAG.firstSlot) is ignored.
  picked.source = { storage: Storage.INVENTORY, slot: 0, item: makeItem('Helm') };
  shop.click({ clientX: 5, clientY: 5, target: null });
  assert.equal(sold.length, 0);
  assert.ok(picked.source !== null);

  // Bag slot (>= 12) drops cursor and triggers onSell.
  picked.source = { storage: Storage.INVENTORY, slot: 12, item: makeItem('Potion') };
  shop.click({ clientX: 5, clientY: 5, target: null });
  assert.equal(picked.source, null);
  assert.equal(sold.length, 1);
  assert.equal(sold[0].slot, 12);
});
