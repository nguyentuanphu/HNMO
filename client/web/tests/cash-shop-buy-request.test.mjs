import assert from 'node:assert/strict';
import test from 'node:test';
import {
  buildCashShopBuyRequest,
  normalizeShownItemCode,
  scriptCoinTypeToName,
  validateBuyRequestAgainstServer,
} from '../src/ui/cashShopBuyRequest.ts';

test('single-option package builds valid CashShopItemBuyRequest and flags itemCode mismatch as NotForSale', () => {
  const pack = {
    seq: 10,
    displaySeq: 2,
    cashType: 508, // WCoinC
    itemCode: (14 * 512) + 53, // SD potion / jewel code
    priceCount: 1,
    priceSeqs: [1001],
    isBundle: false,
  };
  const option = { priceSeq: 0, itemCode: pack.itemCode, cashType: 508 };
  const req = buildCashShopBuyRequest(pack, option);

  assert.deepEqual(req, {
    PackageMainIndex: 10,
    Category: 2,
    ProductMainIndex: 0,
    ItemIndex: pack.itemCode,
    CoinIndex: 508,
    MileageFlag: 0,
  });

  const serverSingle = {
    packageSequence: 10,
    coinType: 'WCoinC',
    isBundle: false,
    isForSale: true,
    products: [{ priceSequence: 1001, itemCode: pack.itemCode, price: 50 }],
  };
  assert.equal(validateBuyRequestAgainstServer(req, serverSingle), 'Success');

  // If client script itemCode differs from server ItemDefinition, IsShownItem rejects with NotForSale.
  const serverMismatchedItem = {
    ...serverSingle,
    products: [{ priceSequence: 1001, itemCode: (14 * 512) + 99, price: 50 }],
  };
  assert.equal(validateBuyRequestAgainstServer(req, serverMismatchedItem), 'NotForSale');

  // Missing script itemCode (-1 -> 0xFFFF -> null) bypasses IsShownItem cleanly.
  const reqMissingCode = buildCashShopBuyRequest(pack, { ...option, itemCode: -1 });
  assert.equal(reqMissingCode.ItemIndex, 0xffff);
  assert.equal(normalizeShownItemCode(reqMissingCode.ItemIndex), null);
  assert.equal(validateBuyRequestAgainstServer(reqMissingCode, serverMismatchedItem), 'Success');
});

test('multi-option package sends exact ProductMainIndex, ItemIndex, and CoinIndex', () => {
  const seal7DayCode = (13 * 512) + 43;
  const pack = {
    seq: 20,
    displaySeq: 4,
    cashType: 509, // WCoinP
    itemCode: 0,
    priceCount: 3,
    priceSeqs: [2001, 2002, 2003],
    isBundle: false,
  };
  const chosenOption = { priceSeq: 2002, itemCode: seal7DayCode, cashType: 509 };
  const req = buildCashShopBuyRequest(pack, chosenOption);

  assert.deepEqual(req, {
    PackageMainIndex: 20,
    Category: 4,
    ProductMainIndex: 2002,
    ItemIndex: seal7DayCode,
    CoinIndex: 509,
    MileageFlag: 0,
  });

  const serverMulti = {
    packageSequence: 20,
    coinType: 'WCoinP',
    isBundle: false,
    isForSale: true,
    products: [
      { priceSequence: 2001, itemCode: seal7DayCode, price: 100 },
      { priceSequence: 2002, itemCode: seal7DayCode, price: 500 },
      { priceSequence: 2003, itemCode: seal7DayCode, price: 1500 },
    ],
  };
  assert.equal(validateBuyRequestAgainstServer(req, serverMulti), 'Success');

  // Sending ProductMainIndex = 0 for a multi-option package fails InvalidPriceOption.
  const badZeroOption = { ...req, ProductMainIndex: 0 };
  assert.equal(validateBuyRequestAgainstServer(badZeroOption, serverMulti), 'InvalidPriceOption');

  // CoinIndex mismatch (e.g. script fallback when host switched package to WCoinC) fails WrongCoinType.
  const badCoin = { ...req, CoinIndex: 508 };
  assert.equal(validateBuyRequestAgainstServer(badCoin, serverMulti), 'WrongCoinType');
  assert.equal(scriptCoinTypeToName(999), null);
});

test('bundle package ignores IsShownItem and buys all bundled products with ProductMainIndex=0', () => {
  const pack = {
    seq: 30,
    displaySeq: 7,
    cashType: 0, // GoblinPoints
    itemCode: (14 * 512) + 13,
    priceCount: 1,
    priceSeqs: [3001],
    isBundle: true,
  };
  const req = buildCashShopBuyRequest(pack, { priceSeq: 3001, itemCode: -1, cashType: 0 });

  assert.deepEqual(req, {
    PackageMainIndex: 30,
    Category: 7,
    ProductMainIndex: 0,
    ItemIndex: pack.itemCode,
    CoinIndex: 0,
    MileageFlag: 0,
  });

  const serverBundle = {
    packageSequence: 30,
    coinType: 'GoblinPoints',
    isBundle: true,
    isForSale: true,
    products: [
      { priceSequence: 3001, itemCode: (14 * 512) + 14, price: 0 },
      { priceSequence: 3002, itemCode: (14 * 512) + 16, price: 0 },
    ],
  };
  assert.equal(validateBuyRequestAgainstServer(req, serverBundle), 'Success');

  // Empty bundle fails InvalidPriceOption.
  assert.equal(
    validateBuyRequestAgainstServer(req, { ...serverBundle, products: [] }),
    'InvalidPriceOption',
  );
});
