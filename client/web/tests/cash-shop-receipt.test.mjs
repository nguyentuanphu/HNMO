import assert from 'node:assert/strict';
import test from 'node:test';
import {
  formatCashShopBalances,
  formatCashShopError,
  parseGiftMessage,
} from '../public/js/ui/cashShopReceiptFormatter.js';

test('safely parses legacy GiftMessage JSON snapshots and never exposes raw JSON', () => {
  const validJson = JSON.stringify({
    sender: 'Alice',
    itemName: 'Panda Ring',
    message: 'Enjoy the event!',
  });
  const parsed = parseGiftMessage(validJson, 'en');
  assert.equal(parsed.isLegacyJson, true);
  assert.equal(parsed.senderName, 'Alice');
  assert.equal(parsed.itemName, 'Panda Ring');
  assert.equal(parsed.messageText, 'Enjoy the event!');
  assert.equal(parsed.messageText.includes('{'), false);

  const malformedJson = '{"sender":"Bob", broken';
  const safeMalformed = parseGiftMessage(malformedJson, 'vi');
  assert.equal(safeMalformed.isLegacyJson, false); // does not end with '}'
  assert.equal(typeof safeMalformed.messageText, 'string');

  const closedMalformed = '{"sender":"Bob", "broken": }';
  const safeClosed = parseGiftMessage(closedMalformed, 'en');
  assert.equal(safeClosed.isLegacyJson, true);
  assert.equal(safeClosed.messageText.includes('{'), false);
  assert.equal(safeClosed.messageText, 'Gift from the Cash Shop.');

  const noNoteJson = JSON.stringify({ from: 'Admin', item: 'Bless Pack' });
  const synth = parseGiftMessage(noNoteJson, 'vi');
  assert.equal(synth.messageText, 'Bạn nhận được Bless Pack từ Admin.');
});

test('formats WCoinC, WCoinP, and GoblinPoints balances cleanly in EN and VI', () => {
  const en = formatCashShopBalances(
    { wcoinC: 12500, wcoinP: 340, goblinPoints: 98000 },
    'en',
  );
  assert.equal(en.wcoinC, '12,500 W Coin (C)');
  assert.equal(en.wcoinP, '340 W Coin (P)');
  assert.equal(en.goblinPoints, '98,000 GP');
  assert.equal(en.summaryText, 'Balance: 12,500 W Coin (C) · 340 W Coin (P) · 98,000 GP');

  const viEmpty = formatCashShopBalances(undefined, 'vi');
  assert.equal(viEmpty.summaryText, 'Số dư: 0 W Coin (C) · 0 W Coin (P) · 0 GP');
});

test('formats EN and VI Price changed / NotForSale error banners', () => {
  const priceEn = formatCashShopError('PriceChanged', 'en');
  assert.equal(priceEn.code, 'price-changed');
  assert.equal(priceEn.title, 'Price changed');

  const nfsVi = formatCashShopError('NotForSale', 'vi');
  assert.equal(nfsVi.code, 'not-for-sale');
  assert.ok(nfsVi.message.includes('giá đã đổi'));

  const nfsEn = formatCashShopError('NotForSale', 'en');
  assert.ok(nfsEn.title.includes('Price changed'));

  const fallback = formatCashShopError('OtherError', 'en');
  assert.equal(fallback.code, 'unknown');
});
