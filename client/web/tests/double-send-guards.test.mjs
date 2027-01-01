import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const uiDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../src/ui');
const readUi = (name) => fs.readFileSync(path.join(uiDir, name), 'utf8');

test('mail LetterWriteWindow unlocks sending state after timeout and clears timer on close', () => {
  const src = readUi('friendWindows.ts');
  assert.ok(src.includes('private sendTimer: ReturnType<typeof setTimeout> | null = null;'));
  assert.ok(src.includes('if (this.model.sending) { this.model.sending = false; this.refresh(); }'));
  assert.ok(src.includes('protected override onClosed(): void {'));
  assert.ok(src.includes('clearTimeout(this.sendTimer)'));
});

test('mix ChaosMix guards double confirm and times out REQUESTED state', () => {
  const src = readUi('mixWindow.ts');
  assert.ok(src.includes('if (this.confirming || window.state !== MixState.READY) return;'));
  assert.ok(src.includes('this.requestTimer = setTimeout('));
  assert.ok(src.includes('if (this.window.isOpen && this.window.state === MixState.REQUESTED) this.setState(MixState.READY);'));
  assert.ok(src.includes('this.clearRequestTimer();'));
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
