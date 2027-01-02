import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

const webRoot = resolve(import.meta.dirname, '..');
const { Inventory } = await import('../public/js/game/inventory.js');

function makeConnection() {
  const sent = [];
  let handler = () => {};
  return {
    sent,
    emit(bytes) { handler(new Uint8Array(bytes)); },
    connection: {
      onPacket(fn) { handler = fn; return () => {}; },
      send(_dir, packet, data) { sent.push({ packet, data }); },
    },
  };
}

test('Inventory.moveMoney blocks duplicate send until 0x81 VaultMoneyUpdate', () => {
  const { connection, sent, emit } = makeConnection();
  const inv = new Inventory(connection, { money: 1000 });
  inv.moveMoney(true, 100);
  inv.moveMoney(true, 200);
  assert.equal(sent.length, 1);
  assert.equal(sent[0].packet, 'VaultMoveMoneyRequest');
  // C1 len 0x81 result vaultMoney(4) invMoney(4)
  emit([0xc1, 12, 0x81, 1, 100, 0, 0, 0, 132, 3, 0, 0]);
  inv.moveMoney(true, 50);
  assert.equal(sent.length, 2);
});

test('Inventory.buy blocks duplicate send until 0x32 NpcItemBuyFailed', () => {
  const { connection, sent, emit } = makeConnection();
  const inv = new Inventory(connection);
  inv.buy(1);
  inv.buy(2);
  assert.equal(sent.length, 1);
  assert.equal(sent[0].packet, 'BuyItemFromNpcRequest');
  emit([0xc1, 4, 0x32, 0xff]);
  inv.buy(3);
  assert.equal(sent.length, 2);
});

test('Inventory.repair blocks duplicate send until 0x34 ItemRepairResponse', () => {
  const { connection, sent, emit } = makeConnection();
  const inv = new Inventory(connection);
  inv.repair(0xff, false);
  inv.repair(0, false);
  assert.equal(sent.length, 1);
  assert.equal(sent[0].packet, 'ItemRepair');
  emit([0xc1, 8, 0x34, 0, 0, 0, 0, 0]);
  inv.repair(1, false);
  assert.equal(sent.length, 2);
});

test('tradeWindow and personalShop guard in-flight sends with 6s fallback timers', () => {
  const tradeSrc = readFileSync(resolve(webRoot, 'src/ui/tradeWindow.ts'), 'utf8');
  assert.match(tradeSrc, /this\.sendingTradeRequest = true;/);
  assert.match(tradeSrc, /this\.cancelling = true;/);
  assert.match(tradeSrc, /this\.moneyPending = true;/);
  assert.match(tradeSrc, /code === 0x37[\s\S]{0,120}this\.clearPending\('request'\)/);
  assert.match(tradeSrc, /code === 0x3a[\s\S]{0,120}this\.clearPending\('money'\)/);
  assert.match(tradeSrc, /code === 0x3d[\s\S]{0,120}this\.clearPending\('cancel'\)/);

  const shopSrc = readFileSync(resolve(webRoot, 'src/ui/personalShop.ts'), 'utf8');
  assert.match(shopSrc, /this\.pricingPending = true;/);
  assert.match(shopSrc, /this\.listingStore = true;/);
  assert.match(shopSrc, /if \(!sent\) this\.clearPending\('buy'\);/);
  assert.match(shopSrc, /sub === 0x01[\s\S]{0,140}this\.clearPending\('price'\)/);
  assert.match(shopSrc, /sub === 0x05[\s\S]{0,80}this\.clearPending\('list'\)/);
  assert.match(shopSrc, /sub === 0x06[\s\S]{0,80}this\.clearPending\('buy'\)/);
});
