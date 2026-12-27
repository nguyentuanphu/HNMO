import test from 'node:test';
import assert from 'node:assert/strict';
import { ItemUser, fruitConsumptionResponseText, rightClickBagItem } from '../public/js/game/itemUse.js';

function createUseHarness() {
  const sent = [];
  const messages = [];
  let listener = null;
  const connection = {
    onPacket(fn) { listener = fn; return () => { listener = null; }; },
    send(dir, name, fields) { sent.push({ dir, name, fields }); },
  };
  const inventory = {
    openWindow: null,
    items: new Map(),
    vault: new Map(),
    firstEmptySlot: () => null,
    move() {},
    dropToGround() {},
  };
  const user = new ItemUser(connection, inventory, (text) => messages.push(text));
  return {
    sent,
    messages,
    inventory,
    user,
    emit: (bytes) => listener?.(new Uint8Array(bytes)),
  };
}

test('Fruit (13:15) asks Increase vs Decrease and sends FruitConsumption 0 or 1 only after choice', async () => {
  const { sent, inventory, user, emit } = createUseHarness();
  const fruit = { group: 13, number: 15, level: 0, durability: 1 };
  inventory.items.set(12, fruit);

  let choiceToReturn = null;
  const ctx = (chooseFn) => ({
    inventory,
    user,
    classIndex: 0,
    level: 50,
    strength: 100,
    energy: 100,
    safeZone: true,
    message: () => {},
    heroCell: () => ({ x: 100, y: 100 }),
    choose: chooseFn,
  });

  // Cancel sends nothing
  rightClickBagItem(12, fruit, ctx(async () => choiceToReturn));
  await new Promise((r) => setTimeout(r, 5));
  assert.equal(sent.length, 0);

  // Increase -> FruitConsumption: 0
  choiceToReturn = 0;
  rightClickBagItem(12, fruit, ctx(async () => choiceToReturn));
  await new Promise((r) => setTimeout(r, 5));
  assert.deepEqual(sent.at(-1), {
    dir: 'ClientToServer',
    name: 'ConsumeItemRequest',
    fields: { ItemSlot: 12, TargetSlot: 0, FruitConsumption: 0 },
  });

  // Free ItemUser with 0x2C response, then test Decrease -> FruitConsumption: 1
  emit([0xc1, 0x07, 0x2c, 0x00, 0x02, 0x00, 0x03]);
  choiceToReturn = 1;
  rightClickBagItem(12, fruit, ctx(async () => choiceToReturn));
  await new Promise((r) => setTimeout(r, 5));
  assert.deepEqual(sent.at(-1), {
    dir: 'ClientToServer',
    name: 'ConsumeItemRequest',
    fields: { ItemSlot: 12, TargetSlot: 0, FruitConsumption: 1 },
  });
});

test('Reset Fruits (13:54..58) and Santa Village (13:66) ask confirm before sending ConsumeItemRequest', async () => {
  const { sent, inventory, user, emit } = createUseHarness();
  let answer = false;
  const makeCtx = () => ({
    inventory,
    user,
    classIndex: 0,
    level: 50,
    strength: 100,
    energy: 100,
    safeZone: true,
    message: () => {},
    heroCell: () => ({ x: 100, y: 100 }),
    confirm: async () => answer,
  });

  for (const number of [54, 58, 66]) {
    const item = { group: 13, number, level: 0, durability: 1 };
    inventory.items.set(14, item);
    answer = false;
    rightClickBagItem(14, item, makeCtx());
    await new Promise((r) => setTimeout(r, 5));
    assert.equal(sent.length, 0);

    answer = true;
    rightClickBagItem(14, item, makeCtx());
    await new Promise((r) => setTimeout(r, 5));
    assert.deepEqual(sent.at(-1), {
      dir: 'ClientToServer',
      name: 'ConsumeItemRequest',
      fields: { ItemSlot: 14, TargetSlot: 0, FruitConsumption: 0 },
    });
    sent.length = 0;
    emit([0xc1, 0x04, 0x28, 14]); // free ItemUser
  }
});

test('ItemUser handles 0x2C FruitConsumptionResponse success and failure messages', () => {
  const { messages, emit } = createUseHarness();
  // 0x00 success (+2 Strength)
  emit([0xc1, 0x07, 0x2c, 0x00, 0x02, 0x00, 0x03]);
  assert.equal(messages.at(-1), 'Fruit stat increased: +2 Strength.');

  // 0x03 decrease (-3 Energy)
  emit([0xc1, 0x07, 0x2c, 0x03, 0x03, 0x00, 0x00]);
  assert.equal(messages.at(-1), 'Fruit stat decreased: -3 Energy.');

  // Failure cases
  assert.match(fruitConsumptionResponseText(0x01, 0, 0), /failed/i);
  assert.match(fruitConsumptionResponseText(0x02, 0, 0), /cannot increase/i);
  assert.match(fruitConsumptionResponseText(0x04, 0, 0), /failed/i);
  assert.match(fruitConsumptionResponseText(0x10, 0, 0), /removed/i);
  assert.match(fruitConsumptionResponseText(0x21, 0, 0), /maximum/i);
  assert.match(fruitConsumptionResponseText(0x26, 0, 0), /default stat value/i);
});
