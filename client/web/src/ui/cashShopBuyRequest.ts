// Pure CashShopItemBuyRequest payload builder and server-contract validator
// aligned with CashShopActions.PurchaseAsync, CashShopItemCodeExtensions,
// and CashShopCoinTypeExtensions for single-option, multi-option, and bundle
// packages. Zero deps, strict TS.

export type CashShopCoinTypeName = 'WCoinC' | 'WCoinP' | 'GoblinPoints';

export interface CashShopBuyRequestPayload {
  PackageMainIndex: number;
  Category: number;
  ProductMainIndex: number;
  ItemIndex: number;
  CoinIndex: number;
  MileageFlag: number;
}

export interface CashShopBuyPackageRef {
  seq: number;
  displaySeq: number;
  cashType: number;
  itemCode: number;
  priceCount: number;
  priceSeqs: readonly number[];
  isBundle?: boolean;
}

export interface CashShopBuyOptionRef {
  priceSeq: number;
  itemCode: number;
  cashType: number;
}

const VALID_SCRIPT_COIN_TYPES: ReadonlyMap<number, CashShopCoinTypeName> = new Map([
  [508, 'WCoinC'],
  [509, 'WCoinP'],
  [0, 'GoblinPoints'],
]);

/** Mirrors CashShopCoinTypeExtensions.ToCashShopCoinType. */
export function scriptCoinTypeToName(coinIndex: number): CashShopCoinTypeName | null {
  return VALID_SCRIPT_COIN_TYPES.get(coinIndex) ?? null;
}

/** Mirrors CashShopItemCodeExtensions.ToShownItemCode (0 or 65535 -> null). */
export function normalizeShownItemCode(itemCode: number): number | null {
  const masked = itemCode & 0xffff;
  return masked === 0 || masked === 0xffff ? null : masked;
}

/**
 * Builds a CashShopItemBuyRequest matching client/web/src/ui/cashShop.ts
 * confirmBuy():
 * - Single-option non-bundle: ProductMainIndex = 0 (or explicit priceSeq when provided).
 * - Multi-option non-bundle: ProductMainIndex = chosen option.priceSeq.
 * - Bundle: ProductMainIndex = 0; ItemIndex = pack.itemCode & 0xffff (server ignores
 *   IsShownItem when package.IsBundle is true).
 */
export function buildCashShopBuyRequest(
  pack: CashShopBuyPackageRef,
  option: CashShopBuyOptionRef,
): CashShopBuyRequestPayload {
  const isBundle = pack.isBundle === true;
  const productMainIndex = isBundle
    ? 0
    : pack.priceCount > 1
      ? option.priceSeq
      : option.priceSeq || 0;

  return {
    PackageMainIndex: pack.seq,
    Category: pack.displaySeq,
    ProductMainIndex: productMainIndex,
    ItemIndex: (isBundle ? pack.itemCode : option.itemCode) & 0xffff,
    CoinIndex: option.cashType,
    MileageFlag: 0,
  };
}

export interface ServerPackageFixture {
  packageSequence: number;
  coinType: CashShopCoinTypeName;
  isBundle: boolean;
  isForSale: boolean;
  products: readonly {
    priceSequence: number;
    itemCode: number | null;
    price: number;
  }[];
}

export type SimulatedPurchaseResult =
  | 'Success'
  | 'PackageNotFound'
  | 'WrongCoinType'
  | 'InvalidPriceOption'
  | 'NotForSale';

/**
 * Mirrors CashShopActions.PurchaseAsync core validation steps (coin type,
 * TryGetProducts, IsForSale, and IsShownItem) so unit tests can assert exact
 * client <-> server parity across all 3 package shapes.
 */
export function validateBuyRequestAgainstServer(
  req: CashShopBuyRequestPayload,
  serverPack: ServerPackageFixture | null,
): SimulatedPurchaseResult {
  if (!serverPack || serverPack.packageSequence !== req.PackageMainIndex) {
    return 'PackageNotFound';
  }

  const coinType = scriptCoinTypeToName(req.CoinIndex);
  if (coinType !== serverPack.coinType) {
    return 'WrongCoinType';
  }

  let matchedProducts: readonly { priceSequence: number; itemCode: number | null; price: number }[];
  if (serverPack.isBundle) {
    if (serverPack.products.length === 0) return 'InvalidPriceOption';
    matchedProducts = serverPack.products;
  } else {
    const matches = req.ProductMainIndex === 0 && serverPack.products.length === 1
      ? serverPack.products
      : serverPack.products.filter((p) => p.priceSequence === req.ProductMainIndex);
    if (matches.length !== 1) return 'InvalidPriceOption';
    matchedProducts = matches;
  }

  if (!serverPack.isForSale) {
    return 'NotForSale';
  }

  const shownItemCode = normalizeShownItemCode(req.ItemIndex);
  if (shownItemCode !== null && !serverPack.isBundle) {
    const allMatch = matchedProducts.every((p) => p.itemCode !== null && p.itemCode === shownItemCode);
    if (!allMatch) return 'NotForSale';
  }

  return 'Success';
}
