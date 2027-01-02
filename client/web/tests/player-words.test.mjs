import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';

const regSrc = fs.readFileSync(new URL('../src/accountRegistration.ts', import.meta.url), 'utf8');
const textsSrc = fs.readFileSync(new URL('../src/accountPageTexts.ts', import.meta.url), 'utf8');
const escrowSrc = fs.readFileSync(new URL('../src/escrowAccount.ts', import.meta.url), 'utf8');
const histSrc = fs.readFileSync(new URL('../src/accountHistory.ts', import.meta.url), 'utf8');

test('player words: welcome coins retry automatically and never ask to press Create account again', () => {
  assert.doesNotMatch(regSrc, /Press "Create account" again|Bấm "Tạo tài khoản" lần nữa/);
  assert.match(regSrc, /Tài khoản đã sẵn sàng, mời bạn đăng nhập/);
  assert.match(regSrc, /return finish\(loginName, password\)/);
});

test('player words: welcome coins only mention coin shop when cashShopEnabled is true', () => {
  assert.match(regSrc, /startingCoinsNoShop/);
  assert.match(regSrc, /cashShopEnabled \? 'startingCoins' : 'startingCoinsNoShop'/);
});

test('player words: My Account uses Safe trades / Giao dịch bảo đảm and Shift+C only on desktop', () => {
  assert.match(textsSrc, /escrow: \['Safe trades', 'Giao dịch bảo đảm'\]/);
  assert.match(textsSrc, /coinEscrow: \['Safe trade \(\{0\}\)', 'Giao dịch bảo đảm \(\{0\}\)'\]/);
  assert.doesNotMatch(textsSrc, /Shift\+C/);
  assert.match(escrowSrc, /pointer: fine/);
  assert.match(escrowSrc, /Safe trades/);
  assert.match(escrowSrc, /Giao dịch bảo đảm/);
  assert.doesNotMatch(escrowSrc.replace(/^\s*\/\/.*$/gm, ''), /Hợp đồng Ký gửi|Escrow Contracts/);
  assert.match(histSrc, /Escrow: \['Safe trade', 'Giao dịch bảo đảm'\]/);
});

test('player words: coin trade history label EN and VI', () => {
  assert.match(textsSrc, /history: \['Coin trade history', 'Lịch sử mua bán coin'\]/);
});
