import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const uiDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../src/ui');
const readUi = (name) => fs.readFileSync(path.join(uiDir, name), 'utf8');

test('mail LetterWriteWindow stays locked until server reply and warns after 6s without unlocking', () => {
  const src = readUi('friendWindows.ts');
  assert.ok(src.includes('if (this.model.sending) return;'));
  assert.ok(src.includes('this.noAnswerTimer = setTimeout('));
  assert.ok(src.includes('No answer from the server.'));
  assert.ok(src.includes('this.clearNoAnswerTimer();'));
  assert.equal(src.includes('this.model.sending = false;'), false, 'must not silently unlock sending on a late server answer');
});

test('mix ChaosMix guards double confirm and warns after 6s without resetting REQUESTED', () => {
  const src = readUi('mixWindow.ts');
  assert.ok(src.includes('if (this.confirming || window.state !== MixState.READY) return;'));
  assert.ok(src.includes('this.noAnswerTimer = setTimeout('));
  assert.ok(src.includes('No answer from the server.'));
  assert.ok(src.includes('this.clearNoAnswerTimer();'));
  const timerBlock = src.slice(src.indexOf('this.noAnswerTimer = setTimeout('), src.indexOf('}, 6000);'));
  assert.equal(timerBlock.includes('setState(MixState.READY)'), false, 'timer must not silently reset REQUESTED to READY on a late server answer');
});

test('vault askMoney guards against overlapping Deposit/Withdraw Zen dialogs', () => {
  const src = readUi('itemWindows.ts');
  assert.ok(src.includes('private askingMoney = false;'));
  assert.ok(src.includes('if (this.askingMoney || !this.vault.isOpen) return;'));
});

test('personalShop guards open, close, offtrade, and buy requests against double click', () => {
  const src = readUi('personalShop.ts');
  assert.ok(src.includes('if (this.myShop.model.open_locked || this.openingStore) return;'));
  assert.ok(src.includes('if (!this.isOpen || this.closingStore) return;'));
  assert.ok(src.includes('if (!this.isOpen || this.startingOffTrade) return;'));
  assert.ok(src.includes('if (!seller || this.buyingItem) return;'));
});

test('trade guards confirmButton and askGold against overlapping dialogs', () => {
  const src = readUi('tradeWindow.ts');
  assert.ok(src.includes('if (!this.mayConfirm() || this.confirming) return;'));
  assert.ok(src.includes('if (this.askingGold || !this.isOpen) return;'));
});

test('NPC ShopWindow debounces repeated same-slot buy and repair-all clicks', () => {
  const src = readUi('itemWindows.ts');
  assert.ok(src.includes('if (slot === this.lastBuySlot && now - this.lastBuyAt < 400) return;'));
  assert.ok(src.includes('if (now - this.lastRepairAllAt < 1500) return;'));
});
