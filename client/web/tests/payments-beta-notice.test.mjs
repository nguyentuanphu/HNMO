import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

test('i309: topup.html shows non-dismissible Beta badge and player notice outside store-mode-hidden blocks', () => {
  const html = fs.readFileSync(path.join(webRoot, 'public/topup.html'), 'utf8');
  const css = fs.readFileSync(path.join(webRoot, 'public/website-shell.css'), 'utf8');
  const bridge = fs.readFileSync(path.join(webRoot, 'src/mobileBridge.ts'), 'utf8');

  assert.match(html, /id="paymentsBetaBadge"[^>]*>Beta</);
  assert.match(html, /id="paymentsBetaNotice"[^>]*role="note"[^>]*data-beta-notice="payments"/);
  assert.match(html, /Payments are in beta\. This server's host runs and is responsible for them; contact the host about any payment\./);

  // Notice must live before #off / #storeModeTopupNotice / #topup so store mode never hides it.
  const noticeIndex = html.indexOf('id="paymentsBetaNotice"');
  assert.ok(noticeIndex > 0 && noticeIndex < html.indexOf('id="storeModeTopupNotice"'));
  assert.ok(noticeIndex < html.indexOf('id="topup"'));

  // Store-mode rules in CSS and mobileBridge.ts must never hide #paymentsBetaNotice or #paymentsBetaBadge.
  assert.doesNotMatch(css, /hnmo-store-mode[^\n]*paymentsBeta/);
  assert.doesNotMatch(bridge, /hnmo-store-mode[^\n]*paymentsBeta/);
  assert.doesNotMatch(bridge, /for\s*\(\s*const\s+id\s+of\s*\[[^\]]*paymentsBeta/);
});

test('i309: topupPage.ts and shared helper contain exact EN/VI player beta wording', () => {
  const topupTs = fs.readFileSync(path.join(webRoot, 'src/topupPage.ts'), 'utf8');
  const helperTs = fs.readFileSync(path.join(webRoot, 'src/paymentsBetaNotice.ts'), 'utf8');

  const expectedEn = "Payments are in beta. This server's host runs and is responsible for them; contact the host about any payment.";
  const expectedVi = 'Tính năng thanh toán đang ở giai đoạn beta. Chủ máy chủ này vận hành và chịu trách nhiệm về thanh toán; hãy liên hệ chủ máy chủ khi có vấn đề về thanh toán.';

  assert.ok(topupTs.includes(expectedEn), 'topupPage.ts must include EN beta wording');
  assert.ok(topupTs.includes(expectedVi), 'topupPage.ts must include VI beta wording');
  assert.ok(helperTs.includes(expectedEn), 'paymentsBetaNotice.ts must include EN beta wording');
  assert.ok(helperTs.includes(expectedVi), 'paymentsBetaNotice.ts must include VI beta wording');
});

test('i309: account Coins, VIP, and Escrow tabs mount Beta badge and player notice', () => {
  const accountPage = fs.readFileSync(path.join(webRoot, 'src/accountPage.ts'), 'utf8');
  const accountVip = fs.readFileSync(path.join(webRoot, 'src/accountVip.ts'), 'utf8');
  const escrowAccount = fs.readFileSync(path.join(webRoot, 'src/escrowAccount.ts'), 'utf8');

  assert.match(accountPage, /accountCoinsBetaNotice/);
  assert.match(accountPage, /createPaymentsBetaBadge\(language\)/);
  assert.match(accountVip, /accountVipBetaNotice/);
  assert.match(accountVip, /createPaymentsBetaBadge\(this\.options\.language\(\)\)/);
  assert.match(escrowAccount, /accountEscrowBetaNotice/);
  assert.match(escrowAccount, /createPaymentsBetaBadge\(lang\(\)\)/);
});
