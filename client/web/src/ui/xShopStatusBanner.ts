// Actionable EN + VI status banner model for Web Cash Shop (X) explaining
// clearly why a purchase is blocked (plugin disabled, outside safezone, or
// insufficient WCoinC / WCoinP / GoblinPoints). Zero deps, strict TS.

import { coinName } from '../coinNames.js';

export type XShopLocale = 'en' | 'vi';

export type XShopCurrency = 'WCoinC' | 'WCoinP' | 'GoblinPoints';

export type XShopBlockReason =
  | 'plugin-disabled'
  | 'outside-safezone'
  | 'insufficient-funds';

export interface XShopStatusInput {
  pluginEnabled: boolean;
  inSafeZone: boolean;
  currency?: XShopCurrency;
  balance?: number;
  price?: number;
}

export interface XShopStatusBanner {
  visible: boolean;
  canPurchase: boolean;
  reason?: XShopBlockReason;
  severity: 'info' | 'warning' | 'error';
  title: string;
  message: string;
  actionHint?: string;
}

function safeInt(value: number | undefined): number {
  if (value === undefined || !Number.isFinite(value)) {
    return 0;
  }
  return Math.max(0, Math.trunc(value));
}

function fmt(n: number): string {
  return safeInt(n)
    .toString()
    .replace(/\B(?=(\d{3})+(?!\d))/g, ',');
}

export function buildXShopStatusBanner(
  input: XShopStatusInput,
  locale: XShopLocale = 'en',
): XShopStatusBanner {
  const isVi = locale === 'vi';

  if (!input.pluginEnabled) {
    return {
      visible: true,
      canPurchase: false,
      reason: 'plugin-disabled',
      severity: 'error',
      title: isVi ? 'Cửa hàng (X) đang tắt' : 'Cash Shop Unavailable',
      message: isVi
        ? 'Máy chủ hiện đang tắt tính năng Cửa hàng (X).'
        : 'The Cash Shop plugin is currently disabled on this server.',
      actionHint: isVi
        ? 'Hãy liên hệ quản trị viên máy chủ để biết lịch mở lại.'
        : 'Check back later or contact the server admin.',
    };
  }

  if (!input.inSafeZone) {
    return {
      visible: true,
      canPurchase: false,
      reason: 'outside-safezone',
      severity: 'warning',
      title: isVi ? 'Cần đứng trong khu an toàn' : 'Safezone Required',
      message: isVi
        ? 'Bạn chỉ có thể mua vật phẩm trong khu vực an toàn (thành).'
        : 'You must be inside a town safezone to purchase from the Cash Shop.',
      actionHint: isVi
        ? 'Hãy quay về Lorencia, Noria hoặc Devias rồi mở lại (X).'
        : 'Return to Lorencia, Noria, or Devias and try again.',
    };
  }

  const price = safeInt(input.price);
  const balance = safeInt(input.balance);
  const currency: XShopCurrency = input.currency ?? 'WCoinC';
  const currencyLabel = coinName(currency);

  if (price > 0 && balance < price) {
    const missing = price - balance;
    return {
      visible: true,
      canPurchase: false,
      reason: 'insufficient-funds',
      severity: 'warning',
      title: isVi ? `Không đủ ${currencyLabel}` : `Insufficient ${currencyLabel}`,
      message: isVi
        ? `Cần ${fmt(price)} ${currencyLabel} nhưng bạn chỉ có ${fmt(balance)} (thiếu ${fmt(missing)}).`
        : `Requires ${fmt(price)} ${currencyLabel}, you have ${fmt(balance)} (short by ${fmt(missing)}).`,
      actionHint: isVi
        ? 'Tham gia sự kiện hoặc kiểm tra số dư tài khoản để bổ sung.'
        : 'Earn more from events or check your account balance.',
    };
  }

  return {
    visible: false,
    canPurchase: true,
    severity: 'info',
    title: '',
    message: '',
  };
}

export interface CashShopCatalogPackage {
  id: number | string;
  hidden?: boolean;
  visible?: boolean;
  isActive?: boolean;
}

/**
 * Returns true only when a Cash Shop package is explicitly active and not hidden
 * by the host, and (when an active catalog ID allowlist is provided by the server)
 * is present in that active catalog. Fail-closed so the X-Shop never renders a
 * dead "Buy" button for hidden or omitted packages.
 */
export function isCashShopPackageAvailable(
  pkg: CashShopCatalogPackage | null | undefined,
  activeCatalogIds?: ReadonlySet<number | string> | readonly (number | string)[] | null,
): boolean {
  if (!pkg) return false;
  if (pkg.hidden === true) return false;
  if (pkg.visible === false) return false;
  if (pkg.isActive === false) return false;

  if (activeCatalogIds !== undefined && activeCatalogIds !== null) {
    if (activeCatalogIds instanceof Set) {
      return activeCatalogIds.has(pkg.id);
    }
    return (activeCatalogIds as readonly (number | string)[]).includes(pkg.id);
  }

  return true;
}

export function filterVisibleCashShopPackages<T extends CashShopCatalogPackage>(
  packages: readonly T[] | null | undefined,
  activeCatalogIds?: ReadonlySet<number | string> | readonly (number | string)[] | null,
): T[] {
  if (!packages || packages.length === 0) return [];
  return packages.filter((pkg) => isCashShopPackageAvailable(pkg, activeCatalogIds));
}
