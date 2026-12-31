// The windows of an NPC dialog or a trade close when the hero dies, because the server ended the dialog.
import test from 'node:test';
import assert from 'node:assert/strict';
import { ItemWindows } from '../public/js/ui/itemWindows.js';
import { ChaosMachine } from '../public/js/ui/mixWindow.js';
import { LuckyItemMachine } from '../public/js/ui/luckyItemWindow.js';

const win = (isOpen = false) => ({ isOpen, close() { this.isOpen = false; } });

function windows(open) {
  const calls = [];
  const fake = Object.assign(Object.create(ItemWindows.prototype), {
    vault: win(open.vault), shop: win(open.shop), trade: win(open.trade), bag: win(true), extension: win(), tooltip: { hide() {} },
    inventory: { closeVault: () => calls.push('vault'), closeShop: () => calls.push('shop') },
    vaultEnded() {}, onVaultShown() {}, onTradeClosed: () => calls.push('trade'), onBagToggle() {}, onPlaced() {},
    picked: { source: open.picked ? {} : null, drop() { this.source = null; } }, docked: [],
  });
  return { fake, calls };
}

for (const name of ['vault', 'shop', 'trade']) {
  test(`${name} closes when the hero dies, also with an item on the cursor`, () => {
    const { fake, calls } = windows({ [name]: true, picked: true });
    fake.heroDied();
    assert.equal(fake[name].isOpen, false);
    assert.equal(fake.bag.isOpen, false);
    assert.equal(fake.picked.source, null);
    assert.deepEqual(calls, [name]);
  });
}

test('the bag alone and the own store stay open', () => {
  const { fake } = windows({});
  fake.docked.push({ window: win(true), dialog: false, close: () => assert.fail('the own store must stay') });
  fake.heroDied();
  assert.equal(fake.bag.isOpen, true);
});

test('the mix window closes with items in its grid at death, but not by the player', () => {
  const { fake } = windows({});
  const sent = [], inventory = { mix: new Map([[0, {}]]), openWindow: 4 };
  const machine = Object.assign(Object.create(ChaosMachine.prototype), {
    window: { ...win(true), recipes: { clear() {} }, socketChoice: { clear() {} }, mixType: 0 },
    options: { inventory, itemWindows: fake, message() {}, connection: { send: (_, packet) => sent.push(packet) } },
  });
  fake.docked.push({ window: machine.window, dialog: true, close: (ended) => (ended ? machine.ended() : machine.close()) });

  fake.closeAll();
  assert.equal(machine.window.isOpen, true);

  fake.heroDied();
  assert.equal(machine.window.isOpen, false);
  assert.equal(fake.bag.isOpen, false);
  assert.equal(inventory.mix.size, 0);
  assert.equal(inventory.openWindow, null);
  assert.deepEqual(sent, []);
});

test("David's lucky item window closes with items in its grid at death, but not by the player", () => {
  const { fake } = windows({});
  const sent = [], inventory = { mix: new Map([[0, {}]]), openWindow: 0x20 };
  const david = Object.assign(Object.create(LuckyItemMachine.prototype), {
    window: { ...win(true) },
    requested: true,
    finished: true,
    rate: 60,
    options: { inventory, itemWindows: fake, message() {}, connection: { send: (_, packet) => sent.push(packet) } },
  });
  fake.docked.push({ window: david.window, dialog: true, close: (ended) => (ended ? david.ended() : david.close()) });

  fake.closeAll();
  assert.equal(david.window.isOpen, true);

  fake.heroDied();
  assert.equal(david.window.isOpen, false);
  assert.equal(fake.bag.isOpen, false);
  assert.equal(david.requested, false);
  assert.equal(david.finished, false);
  assert.equal(inventory.mix.size, 0);
  assert.equal(inventory.openWindow, null);
  assert.deepEqual(sent, []);
});
