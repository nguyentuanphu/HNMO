// Deterministic Cash Shop receipt, storage-item, and balance formatter (EN + VI).
// Safely parses legacy GiftMessage JSON snapshots without ever exposing raw JSON
// to players, and formats Price changed / NotForSale error banners.
// Zero deps, strict TS.

import { coinName } from '../coinNames.js';

export type CashShopLocale = 'en' | 'vi';

export interface CashShopBalances {
  wcoinC?: number;
  wcoinP?: number;
  goblinPoints?: number;
}

export interface FormattedCashShopBalances {
  wcoinC: string;
  wcoinP: string;
  goblinPoints: string;
  summaryText: string;
}

export interface CashShopErrorBanner {
  code: 'price-changed' | 'not-for-sale' | 'insufficient-funds' | 'unknown';
  title: string;
  message: string;
}

export interface GiftReceiptParsed {
  isLegacyJson: boolean;
  senderName: string;
  itemName: string;
  messageText: string;
}

function formatInt(value: number | undefined): string {
  const safe = Number.isFinite(value) ? Math.max(0, Math.trunc(value as number)) : 0;
  return safe.toString().replace(/\B(?=(\d{3})+(?!\d))/g, ',');
}

function looksLikeJson(raw: string): boolean {
  const t = raw.trim();
  return (t.startsWith('{') && t.endsWith('}')) || (t.startsWith('[') && t.endsWith(']'));
}

export function formatCashShopBalances(
  balances: CashShopBalances | null | undefined,
  locale: CashShopLocale = 'en',
): FormattedCashShopBalances {
  const wcoinC = `${formatInt(balances?.wcoinC)} ${coinName('WCoinC')}`;
  const wcoinP = `${formatInt(balances?.wcoinP)} ${coinName('WCoinP')}`;
  const goblinPoints = `${formatInt(balances?.goblinPoints)} GP`;
  const summaryText =
    locale === 'vi'
      ? `Số dư: ${wcoinC} · ${wcoinP} · ${goblinPoints}`
      : `Balance: ${wcoinC} · ${wcoinP} · ${goblinPoints}`;

  return { wcoinC, wcoinP, goblinPoints, summaryText };
}

export function parseGiftMessage(
  rawMessage: string | null | undefined,
  locale: CashShopLocale = 'en',
): GiftReceiptParsed {
  const isVi = locale === 'vi';
  const fallbackSender = isVi ? 'Hệ thống' : 'System';
  const fallbackItem = isVi ? 'Vật phẩm cửa hàng' : 'Cash Shop Item';
  const fallbackMessage = isVi ? 'Quà tặng từ Cửa hàng.' : 'Gift from the Cash Shop.';

  if (!rawMessage || rawMessage.trim().length === 0) {
    return {
      isLegacyJson: false,
      senderName: fallbackSender,
      itemName: fallbackItem,
      messageText: fallbackMessage,
    };
  }

  const trimmed = rawMessage.trim();
  if (!looksLikeJson(trimmed)) {
    return {
      isLegacyJson: false,
      senderName: fallbackSender,
      itemName: fallbackItem,
      messageText: trimmed,
    };
  }

  try {
    const parsed: unknown = JSON.parse(trimmed);
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      const rec = parsed as Record<string, unknown>;
      const sender =
        typeof rec.sender === 'string' && rec.sender.trim().length > 0
          ? rec.sender.trim()
          : typeof rec.from === 'string' && rec.from.trim().length > 0
            ? rec.from.trim()
            : fallbackSender;
      const itemName =
        typeof rec.itemName === 'string' && rec.itemName.trim().length > 0
          ? rec.itemName.trim()
          : typeof rec.item === 'string' && rec.item.trim().length > 0
            ? rec.item.trim()
            : fallbackItem;
      const note =
        typeof rec.message === 'string' && rec.message.trim().length > 0
          ? rec.message.trim()
          : typeof rec.note === 'string' && rec.note.trim().length > 0
            ? rec.note.trim()
            : isVi
              ? `Bạn nhận được ${itemName} từ ${sender}.`
              : `You received ${itemName} from ${sender}.`;

      return {
        isLegacyJson: true,
        senderName: sender,
        itemName,
        messageText: note,
      };
    }
  } catch {
    // Never expose raw or malformed JSON to players.
  }

  return {
    isLegacyJson: true,
    senderName: fallbackSender,
    itemName: fallbackItem,
    messageText: fallbackMessage,
  };
}

export function formatCashShopError(
  rawCode: string | null | undefined,
  locale: CashShopLocale = 'en',
): CashShopErrorBanner {
  const isVi = locale === 'vi';
  const normalized = (rawCode ?? '').trim().toLowerCase();

  if (normalized === 'pricechanged' || normalized === 'price_changed' || normalized === 'price-changed') {
    return {
      code: 'price-changed',
      title: isVi ? 'Giá vật phẩm đã thay đổi' : 'Price changed',
      message: isVi
        ? 'Giá vừa được cập nhật. Vui lòng làm mới cửa hàng trước khi mua lại.'
        : 'This item price was just updated. Refresh the shop before purchasing again.',
    };
  }

  if (normalized === 'notforsale' || normalized === 'not_for_sale' || normalized === 'not-for-sale') {
    return {
      code: 'not-for-sale',
      title: isVi ? 'Vật phẩm tạm ngừng bán' : 'Price changed / Not for sale',
      message: isVi
        ? 'Vật phẩm này hiện không còn mở bán hoặc giá đã đổi.'
        : 'This item is currently unavailable or its price has changed.',
    };
  }

  if (normalized === 'insufficientfunds' || normalized === 'insufficient_funds') {
    return {
      code: 'insufficient-funds',
      title: isVi ? 'Không đủ số dư' : 'Insufficient balance',
      message: isVi
        ? 'Bạn không đủ WCoinC, WCoinP hoặc Goblin Points cho giao dịch này.'
        : 'You do not have enough WCoinC, WCoinP, or Goblin Points for this purchase.',
    };
  }

  return {
    code: 'unknown',
    title: isVi ? 'Giao dịch không thành công' : 'Purchase failed',
    message: isVi
      ? 'Không thể hoàn tất giao dịch. Vui lòng thử lại sau.'
      : 'Unable to complete this purchase. Please try again later.',
  };
}
