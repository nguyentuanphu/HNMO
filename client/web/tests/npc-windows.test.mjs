import test from 'node:test';
import assert from 'node:assert/strict';
import { installExtraNpcWindows, EXTRA_NPC_WINDOW, openClientNpcDialog, CLIENT_DIALOG_NPC } from '../public/js/ui/npcWindows.js';
import { MIX_NPC_WINDOWS } from '../public/js/ui/mixWindow.js';
import { MixType } from '../public/js/game/mixRecipes.js';
import { write } from '../public/js/net/packets.js';

function fakeInventory() {
  const listeners = [];
  return {
    openWindow: null,
    items: new Map(),
    onChange(fn) {
      listeners.push(fn);
      return () => {
        const i = listeners.indexOf(fn);
        if (i >= 0) listeners.splice(i, 1);
      };
    },
    triggerWindow(kind) {
      this.openWindow = kind;
      for (const fn of [...listeners]) fn('window');
    },
  };
}

test('MIX_NPC_WINDOWS maps 0x07 Pet Trainer, 0x11 Elphis, 0x17 Seed Master, 0x18 Seed Researcher', () => {
  assert.equal(MIX_NPC_WINDOWS[0x07], MixType.TRAINER);
  assert.equal(MIX_NPC_WINDOWS[0x11], MixType.ELPIS);
  assert.equal(MIX_NPC_WINDOWS[0x17], MixType.EXTRACT_SEED);
  assert.equal(MIX_NPC_WINDOWS[0x18], MixType.ATTACH_SOCKET);
});

test('installExtraNpcWindows handles 0x09 Lahap, 0x19 Stat Re-Initializer, 0x25 Julia, and C1 94 Golden Archer', async () => {
  const inventory = fakeInventory();
  const sent = [];
  const messages = [];
  let packetHandler = null;
  let confirmResult = true;
  let chooseResult = 0;
  const answers = [];
  const shown = [];

  const dispose = installExtraNpcWindows({
    inventory,
    send: (name, fields) => sent.push({ name, fields }),
    onPacket: (fn) => { packetHandler = fn; return () => {}; },
    message: (text) => messages.push(text),
    confirm: async () => confirmResult,
    choose: async (title, options) => { shown.push(options.map((option) => option.label)); return answers.length ? answers.shift() : chooseResult; },
    itemName: (group, number) => `${group}/${number}`,
  });

  // 0x25 Julia -> EnterMarketPlaceRequest on confirm, CloseNpcRequest on cancel
  confirmResult = true;
  inventory.triggerWindow(EXTRA_NPC_WINDOW.JULIA);
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(sent.at(-1).name, 'EnterMarketPlaceRequest');
  assert.equal(inventory.openWindow, null);

  confirmResult = false;
  inventory.triggerWindow(EXTRA_NPC_WINDOW.JULIA);
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(sent.at(-1).name, 'CloseNpcRequest');
  assert.equal(inventory.openWindow, null);

  // 0x09 Lahap: combining is offered for each jewel with 10 pieces, stacks counted by their durability.
  const lahap = async (...choices) => {
    answers.push(...choices);
    shown.length = 0;
    inventory.triggerWindow(EXTRA_NPC_WINDOW.LAHAP);
    await new Promise((r) => setTimeout(r, 10));
    assert.equal(sent.at(-1).name, 'CloseNpcRequest');
    assert.equal(inventory.openWindow, null);
    return sent.at(-2);
  };
  const item = (group, number, durability, level = 0) => ({ group, number, durability, level });
  confirmResult = true;
  inventory.items = new Map([
    [12, item(14, 13, 9)], // 9 Bless: too few
    [13, item(14, 42, 20)], [14, item(14, 42, 5)], // 25 Harmony
    [15, item(12, 15, 30)], // 30 Chaos
    [20, item(12, 143, 1, 2)], // a bundle of 30 higher refining stones
    [204, item(14, 13, 50)], // in the personal store
  ]);
  assert.deepEqual(await lahap(0, 0, 1), { name: 'LahapJewelMixRequest', fields: { Operation: 0, Item: 6, MixingStackSize: 1, UnmixingSourceSlot: 0 } });
  assert.deepEqual(shown[1], ['14/42 (25)', '12/15 (30)']);
  assert.equal(shown[2].length, 2);
  assert.match(shown[2][1], /1,000,000/);

  // Taking a bundle apart names its slot and kind.
  assert.deepEqual(await lahap(1, 0), { name: 'LahapJewelMixRequest', fields: { Operation: 1, Item: 9, MixingStackSize: 2, UnmixingSourceSlot: 20 } });
  assert.deepEqual(shown[1], ['14/44 x 30']);

  // Without a yes, or without jewels, nothing is sent but the close.
  const requests = () => sent.filter((packet) => packet.name === 'LahapJewelMixRequest').length;
  confirmResult = false;
  await lahap(0, 0, 0);
  assert.equal(requests(), 2);
  confirmResult = true;
  inventory.items = new Map();
  await lahap(0);
  await lahap(1);
  assert.equal(requests(), 2);
  assert.equal(messages.splice(0).length, 2);

  // 0x19 -> notice + CloseNpcRequest
  inventory.triggerWindow(EXTRA_NPC_WINDOW.STAT_REINITIALIZER);
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(sent.at(-1).name, 'CloseNpcRequest');

  assert.equal(messages.length, 1);

  // 0x26 David is luckyItemWindow.ts's.
  const before = sent.length;
  inventory.triggerWindow(0x26);
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(sent.length, before);

  // Golden Archer (C1 94 EventChipRegistrationResult)
  chooseResult = 0;
  packetHandler(write('ServerToClient', 'EventChipRegistrationResult', {
    Result: 0, RegisteredCount: 5, RemainingInventoryCount: 2, MutoNumber2: 0xffff, MutoNumber3: 0xffff,
  }));
  await new Promise((r) => setTimeout(r, 10));
  assert.deepEqual(sent.at(-1), { name: 'EventChipRegistrationRequest', fields: { Type: 0, ItemIndex: 0 } });

  chooseResult = null;
  packetHandler(write('ServerToClient', 'EventChipRegistrationResult', {
    Result: 0, RegisteredCount: 6, RemainingInventoryCount: 1, MutoNumber2: 0xffff, MutoNumber3: 0xffff,
  }));
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(sent.at(-1).name, 'EventChipExitDialog');

  dispose();
});

test('openClientNpcDialog handles Werewolf Quarrel (407) and Gatekeeper (408) confirm dialogs', async () => {
  const sent = [];
  const messages = [];
  const inventory = { openWindow: null, onChange: () => () => {} };
  let confirmReply = true;
  let money = 5_000_000;
  const opts = {
    inventory,
    send: (name, fields) => sent.push({ name, fields }),
    message: (text) => messages.push(text),
    confirm: async () => confirmReply,
    heroMoney: () => money,
  };

  assert.equal(await openClientNpcDialog(CLIENT_DIALOG_NPC.QUARREL, opts), true);
  assert.equal(sent.at(-1).name, 'EnterOnWerewolfRequest');

  money = 100;
  assert.equal(await openClientNpcDialog(CLIENT_DIALOG_NPC.QUARREL, opts), true);
  assert.equal(sent.at(-1).name, 'CloseNpcRequest');
  assert.match(messages.at(-1), /3,000,000/);

  confirmReply = false;
  assert.equal(await openClientNpcDialog(CLIENT_DIALOG_NPC.GATEKEEPER, opts), true);
  assert.equal(sent.at(-1).name, 'CloseNpcRequest');

  confirmReply = true;
  assert.equal(await openClientNpcDialog(CLIENT_DIALOG_NPC.GATEKEEPER, opts), true);
  assert.equal(sent.at(-1).name, 'EnterOnGatekeeperRequest');

  assert.equal(await openClientNpcDialog(255, opts), false);
});
