// Deterministic formatter (EN + VI) for Multi-Page Vault (ActivePage badges,
// VIP-locked page hints, safe clamping) and Rich Market Listing Cards (Ancient set,
// Excellent options, Skill/Luck, Pentagram element/Errtels, Pet EXP, access fees).
// Zero deps, strict TS.

import { coinName } from '../coinNames.js';

export type VaultMarketLocale = 'en' | 'vi';

export interface VaultPageState {
  activePage: number;
  totalPages: number;
  unlockedPages: number;
}

export interface FormattedVaultPageTab {
  page: number;
  isActive: boolean;
  isLocked: boolean;
  badgeText: string;
  lockHint?: string;
}

export interface FormattedVaultPager {
  activePage: number;
  totalPages: number;
  activeBadge: string;
  tabs: FormattedVaultPageTab[];
}

export interface MarketListingInput {
  itemName: string;
  level?: number;
  price: number;
  currency?: string;
  feePercent?: number;
  ancientSetName?: string;
  excellentOptions?: readonly string[];
  hasSkill?: boolean;
  hasLuck?: boolean;
  pentagramElement?: string;
  errtelCount?: number;
  petExp?: number;
  petMaxExp?: number;
}

export interface FormattedMarketCard {
  title: string;
  badges: string[];
  details: string[];
  priceText: string;
  feeSummaryText: string;
}

function clampInt(value: number | undefined, min: number, max: number): number {
  if (value === undefined || !Number.isFinite(value)) {
    return min;
  }
  return Math.min(max, Math.max(min, Math.trunc(value)));
}

function formatNumber(n: number): string {
  return Math.max(0, Math.trunc(n))
    .toString()
    .replace(/\B(?=(\d{3})+(?!\d))/g, ',');
}

export function formatVaultPager(
  state: VaultPageState,
  locale: VaultMarketLocale = 'en',
): FormattedVaultPager {
  const isVi = locale === 'vi';
  const totalPages = clampInt(state.totalPages, 1, 20);
  const unlockedPages = clampInt(state.unlockedPages, 1, totalPages);
  const activePage = clampInt(state.activePage, 1, totalPages);

  const tabs: FormattedVaultPageTab[] = [];
  for (let p = 1; p <= totalPages; p++) {
    const isLocked = p > unlockedPages;
    const isActive = p === activePage;
    tabs.push({
      page: p,
      isActive,
      isLocked,
      badgeText: isLocked
        ? isVi
          ? `Trang ${p} (VIP)`
          : `Page ${p} (VIP)`
        : isVi
          ? `Trang ${p}`
          : `Page ${p}`,
      lockHint: isLocked
        ? isVi
          ? 'Cần mở rộng kho hoặc VIP để dùng trang này.'
          : 'Requires VIP or Vault expansion to unlock this page.'
        : undefined,
    });
  }

  return {
    activePage,
    totalPages,
    activeBadge: isVi
      ? `Đang xem: Trang ${activePage}/${totalPages}`
      : `ActivePage: ${activePage}/${totalPages}`,
    tabs,
  };
}

export function formatRichMarketCard(
  input: MarketListingInput,
  locale: VaultMarketLocale = 'en',
): FormattedMarketCard {
  const isVi = locale === 'vi';
  const level = clampInt(input.level, 0, 15);
  const baseName = input.itemName.trim();
  const title = level > 0 ? `${baseName} +${level}` : baseName;

  const badges: string[] = [];
  if (input.ancientSetName && input.ancientSetName.trim().length > 0) {
    badges.push(
      isVi
        ? `Cổ Đại: ${input.ancientSetName.trim()}`
        : `Ancient: ${input.ancientSetName.trim()}`,
    );
  }
  if (input.hasSkill) {
    badges.push(isVi ? 'Kỹ năng' : 'Skill');
  }
  if (input.hasLuck) {
    badges.push(isVi ? 'May mắn' : 'Luck');
  }
  if (input.pentagramElement && input.pentagramElement.trim().length > 0) {
    const errtels = clampInt(input.errtelCount, 0, 5);
    badges.push(`${input.pentagramElement.trim()} · ${errtels} Errtel`);
  }

  const details: string[] = [];
  if (input.excellentOptions && input.excellentOptions.length > 0) {
    for (const opt of input.excellentOptions.slice(0, 6)) {
      const cleaned = opt.trim();
      if (cleaned.length > 0) {
        details.push(cleaned);
      }
    }
  }
  if (input.petExp !== undefined && Number.isFinite(input.petExp)) {
    const curExp = Math.max(0, Math.trunc(input.petExp));
    const maxExp =
      input.petMaxExp !== undefined && Number.isFinite(input.petMaxExp) && input.petMaxExp > 0
        ? Math.max(curExp, Math.trunc(input.petMaxExp))
        : 0;
    details.push(
      maxExp > 0
        ? `Pet EXP: ${formatNumber(curExp)}/${formatNumber(maxExp)}`
        : `Pet EXP: ${formatNumber(curExp)}`,
    );
  }

  const price = Math.max(0, Number.isFinite(input.price) ? Math.trunc(input.price) : 0);
  const currencyLabel = coinName((input.currency ?? 'WCoinC').trim());
  const feePct = clampInt(input.feePercent, 0, 50);
  const feeAmount = Math.floor((price * feePct) / 100);
  const sellerReceives = Math.max(0, price - feeAmount);

  const priceText = `${formatNumber(price)} ${currencyLabel}`;
  const feeSummaryText = isVi
    ? `Phí ${feePct}% (${formatNumber(feeAmount)} ${currencyLabel}) · Người bán nhận ${formatNumber(sellerReceives)} ${currencyLabel}`
    : `Fee ${feePct}% (${formatNumber(feeAmount)} ${currencyLabel}) · Seller receives ${formatNumber(sellerReceives)} ${currencyLabel}`;

  return {
    title,
    badges,
    details,
    priceText,
    feeSummaryText,
  };
}
