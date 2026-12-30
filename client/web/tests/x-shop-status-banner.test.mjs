import assert from 'node:assert/strict';
import test from 'node:test';
import { buildXShopStatusBanner } from '../public/js/ui/xShopStatusBanner.js';

test('explains plugin-disabled, outside-safezone, and insufficient funds clearly in EN and VI', () => {
  const disabledEn = buildXShopStatusBanner(
    { pluginEnabled: false, inSafeZone: true, currency: 'WCoinC', balance: 1000, price: 100 },
    'en',
  );
  assert.equal(disabledEn.visible, true);
  assert.equal(disabledEn.canPurchase, false);
  assert.equal(disabledEn.reason, 'plugin-disabled');
  assert.equal(disabledEn.severity, 'error');
  assert.ok(disabledEn.message.includes('disabled'));

  const safeZoneVi = buildXShopStatusBanner(
    { pluginEnabled: true, inSafeZone: false, currency: 'WCoinP', balance: 500, price: 100 },
    'vi',
  );
  assert.equal(safeZoneVi.visible, true);
  assert.equal(safeZoneVi.canPurchase, false);
  assert.equal(safeZoneVi.reason, 'outside-safezone');
  assert.ok(safeZoneVi.title.includes('khu an toàn'));

  const poorEn = buildXShopStatusBanner(
    { pluginEnabled: true, inSafeZone: true, currency: 'GoblinPoints', balance: 250, price: 1000 },
    'en',
  );
  assert.equal(poorEn.visible, true);
  assert.equal(poorEn.canPurchase, false);
  assert.equal(poorEn.reason, 'insufficient-funds');
  assert.ok(poorEn.message.includes('short by 750'));

  const poorVi = buildXShopStatusBanner(
    { pluginEnabled: true, inSafeZone: true, currency: 'WCoinC', balance: 100, price: 500 },
    'vi',
  );
  assert.ok(poorVi.message.includes('thiếu 400'));
});

test('hides banner and permits purchase when plugin is enabled, in safezone, and funded', () => {
  const ok = buildXShopStatusBanner(
    { pluginEnabled: true, inSafeZone: true, currency: 'WCoinC', balance: 500, price: 500 },
    'en',
  );
  assert.equal(ok.visible, false);
  assert.equal(ok.canPurchase, true);
  assert.equal(ok.reason, undefined);
});
