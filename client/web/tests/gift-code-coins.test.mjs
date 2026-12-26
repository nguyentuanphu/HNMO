import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { giftCodeCoinsNote, giftCodeIdentityText } from '../public/js/giftCodeIdentity.js';
import { statusMessage } from '../public/js/giftBoxTexts.js';

test('a gift code tells in both languages when its coins cannot be given', () => {
  assert.equal(giftCodeCoinsNote(undefined, 'en'), '');
  assert.equal(giftCodeCoinsNote(false, 'vi'), '');
  assert.match(giftCodeCoinsNote(true, 'en'), /^ Coins aren't available right now/);
  assert.match(giftCodeCoinsNote(true, 'vi'), /^ Hiện chưa thể phát coin/);
  assert.match(giftCodeIdentityText('CoinsNotAvailable', 'en'), /The code wasn't used\.$/);
  assert.match(giftCodeIdentityText('CoinsNotAvailable', 'vi'), /chưa bị tính là đã dùng\.$/);
});

test('the account page and the game window both add that note', () => {
  for (const file of ['../public/account.html', '../src/ui/giftCodesWindow.ts']) {
    assert.match(readFileSync(new URL(file, import.meta.url), 'utf8'), /giftCodeCoinsNote\((answer|event)\.coinsLeftOut/);
  }
});

test('a gift letter with coins tells that it waits', () => {
  assert.match(statusMessage('en', 'CoinsNotAvailable'), /This letter waits with everything in it/);
  assert.match(statusMessage('vi', 'CoinsNotAvailable'), /không hết hạn trong lúc chờ\.$/);
});
