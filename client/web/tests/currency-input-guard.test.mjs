import assert from 'node:assert/strict';
import test from 'node:test';
import {
  CURRENCY_MAX,
  formatCurrencyAmount,
  validateCurrencyInput,
} from '../src/ui/currencyInputGuard.ts';

test('accepts valid unsigned integers and comma-grouped values within cap and balance', () => {
  assert.equal(CURRENCY_MAX.zen, 2_000_000_000);

  const zero = validateCurrencyInput('0', { currency: 'zen', context: 'trade' });
  assert.equal(zero.ok, true);
  assert.equal(zero.value, 0);
  assert.equal(zero.formatted, '0 Zen');

  const maxZen = validateCurrencyInput('2,000,000,000', { currency: 'zen', context: 'vault' });
  assert.equal(maxZen.ok, true);
  assert.equal(maxZen.value, 2_000_000_000);
  assert.equal(maxZen.formatted, '2,000,000,000 Zen');

  const wcoin = validateCurrencyInput('15000', {
    currency: 'wcoinC',
    context: 'shop',
    balance: 20000,
  });
  assert.equal(wcoin.ok, true);
  assert.equal(wcoin.formatted, '15,000 WCoinC');
  assert.equal(formatCurrencyAmount(4200, 'ruud'), '4,200 Ruud');
});

test('rejects negative, NaN, scientific notation, decimals, and malformed inputs', () => {
  const neg = validateCurrencyInput('-100', { currency: 'zen', context: 'trade' });
  assert.equal(neg.ok, false);
  assert.equal(neg.errorCode, 'negative');

  const sci = validateCurrencyInput('1e9', { currency: 'zen', context: 'auction' });
  assert.equal(sci.ok, false);
  assert.equal(sci.errorCode, 'scientific');

  const dec = validateCurrencyInput('10.5', { currency: 'goblinPoints', context: 'shop' });
  assert.equal(dec.ok, false);
  assert.equal(dec.errorCode, 'decimal');

  const nan = validateCurrencyInput(Number.NaN, { currency: 'wcoinP', context: 'shop' });
  assert.equal(nan.ok, false);
  assert.equal(nan.errorCode, 'invalid-number');

  const badGroup = validateCurrencyInput('10,00', { currency: 'zen', context: 'trade' });
  assert.equal(badGroup.ok, false);
  assert.equal(badGroup.errorCode, 'invalid-number');

  const empty = validateCurrencyInput('   ', { currency: 'ruud', context: 'shop' });
  assert.equal(empty.ok, false);
  assert.equal(empty.errorCode, 'empty');
});

test('rejects amounts exceeding max cap or available balance with EN and VI feedback', () => {
  const overCapEn = validateCurrencyInput('2000000001', {
    currency: 'zen',
    context: 'vault',
    locale: 'en',
  });
  assert.equal(overCapEn.ok, false);
  assert.equal(overCapEn.errorCode, 'exceeds-cap');
  assert.ok(overCapEn.message?.includes('maximum limit'));

  const overBalVi = validateCurrencyInput('5000', {
    currency: 'wcoinC',
    context: 'auction',
    balance: 1200,
    locale: 'vi',
  });
  assert.equal(overBalVi.ok, false);
  assert.equal(overBalVi.errorCode, 'exceeds-balance');
  assert.ok(overBalVi.message?.includes('số dư hiện có'));
  assert.ok(overBalVi.message?.includes('1,200'));
});
