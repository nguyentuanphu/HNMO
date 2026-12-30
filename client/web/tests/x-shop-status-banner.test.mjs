import assert from 'node:assert/strict';
import test from 'node:test';
import {
  buildXShopStatusBanner,
  filterVisibleCashShopPackages,
  isCashShopPackageAvailable,
} from '../public/js/ui/xShopStatusBanner.js';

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

test('hides host-hidden, inactive, and server-omitted Cash Shop packages so no dead Buy button appears', () => {
  const catalog = [
    { id: 101, hidden: false, visible: true, isActive: true },
    { id: 102, hidden: true, visible: true, isActive: true },
    { id: 103, hidden: false, visible: false, isActive: true },
    { id: 104, hidden: false, visible: true, isActive: false },
    { id: 105 }, // omitted by server active catalog below
  ];
  const serverActiveIds = new Set([101, 102, 103, 104]);

  const visible = filterVisibleCashShopPackages(catalog, serverActiveIds);
  assert.deepEqual(visible.map((p) => p.id), [101]);

  assert.equal(isCashShopPackageAvailable(catalog[0], serverActiveIds), true);
  assert.equal(isCashShopPackageAvailable(catalog[1], serverActiveIds), false);
  assert.equal(isCashShopPackageAvailable(catalog[2], serverActiveIds), false);
  assert.equal(isCashShopPackageAvailable(catalog[3], serverActiveIds), false);
  assert.equal(isCashShopPackageAvailable(catalog[4], serverActiveIds), false);
  assert.equal(isCashShopPackageAvailable(null, serverActiveIds), false);
  assert.deepEqual(filterVisibleCashShopPackages(null, serverActiveIds), []);
});
