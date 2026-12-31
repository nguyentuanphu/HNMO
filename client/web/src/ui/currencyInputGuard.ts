// Deterministic currency input validator and formatter for Zen (0..2,000,000,000),
// WCoinC, WCoinP, GoblinPoints, and Ruud across Trade, Vault, Shop, and Auction inputs.
// Zero deps, strict TS.

export type CurrencyKind = 'zen' | 'wcoinC' | 'wcoinP' | 'goblinPoints' | 'ruud';
export type CurrencyContext = 'trade' | 'vault' | 'shop' | 'auction';
export type CurrencyLocale = 'en' | 'vi';

export const CURRENCY_MAX: Readonly<Record<CurrencyKind, number>> = Object.freeze({
  zen: 2_000_000_000,
  wcoinC: 2_000_000_000,
  wcoinP: 2_000_000_000,
  goblinPoints: 2_000_000_000,
  ruud: 2_000_000_000,
});

export const CURRENCY_LABELS: Readonly<Record<CurrencyKind, { en: string; vi: string }>> =
  Object.freeze({
    zen: { en: 'Zen', vi: 'Zen' },
    wcoinC: { en: 'WCoinC', vi: 'WCoinC' },
    wcoinP: { en: 'WCoinP', vi: 'WCoinP' },
    goblinPoints: { en: 'GoblinPoints', vi: 'GoblinPoints' },
    ruud: { en: 'Ruud', vi: 'Ruud' },
  });

export type CurrencyErrorCode =
  | 'empty'
  | 'negative'
  | 'decimal'
  | 'scientific'
  | 'invalid-number'
  | 'exceeds-cap'
  | 'exceeds-balance';

export interface CurrencyValidationResult {
  ok: boolean;
  value?: number;
  formatted?: string;
  errorCode?: CurrencyErrorCode;
  message?: string;
}

export interface CurrencyValidationOptions {
  currency: CurrencyKind;
  context: CurrencyContext;
  balance?: number;
  locale?: CurrencyLocale;
  allowZero?: boolean;
}

const STRICT_UNSIGNED_INT = /^\d+$/;
const GROUPED_UNSIGNED_INT = /^\d{1,3}(?:,\d{3})+$/;

export function formatCurrencyAmount(value: number, currency: CurrencyKind): string {
  const safe = Number.isFinite(value) ? Math.max(0, Math.trunc(value)) : 0;
  const formatted = safe.toString().replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  return `${formatted} ${CURRENCY_LABELS[currency].en}`;
}

function localizedError(
  code: CurrencyErrorCode,
  currency: CurrencyKind,
  context: CurrencyContext,
  locale: CurrencyLocale,
  maxCap: number,
  balance?: number,
): string {
  const label = CURRENCY_LABELS[currency][locale];
  const capStr = maxCap.toString().replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  const balStr =
    balance !== undefined
      ? Math.max(0, Math.trunc(balance))
          .toString()
          .replace(/\B(?=(\d{3})+(?!\d))/g, ',')
      : '';

  if (locale === 'vi') {
    switch (code) {
      case 'empty':
        return `Vui lòng nhập số ${label} (${context}).`;
      case 'negative':
        return `Số ${label} không được âm.`;
      case 'decimal':
        return `Số ${label} phải là số nguyên (không dùng số thập phân).`;
      case 'scientific':
        return `Không chấp nhận ký hiệu khoa học cho ${label}.`;
      case 'invalid-number':
        return `Giá trị ${label} không hợp lệ.`;
      case 'exceeds-cap':
        return `Số ${label} vượt giới hạn tối đa (${capStr}).`;
      case 'exceeds-balance':
        return `Số ${label} vượt quá số dư hiện có (${balStr}).`;
    }
  }

  switch (code) {
    case 'empty':
      return `Enter a ${label} amount (${context}).`;
    case 'negative':
      return `${label} amount cannot be negative.`;
    case 'decimal':
      return `${label} amount must be a whole number (no decimals).`;
    case 'scientific':
      return `Scientific notation is not allowed for ${label}.`;
    case 'invalid-number':
      return `Invalid ${label} amount.`;
    case 'exceeds-cap':
      return `${label} amount exceeds the maximum limit (${capStr}).`;
    case 'exceeds-balance':
      return `${label} amount exceeds your available balance (${balStr}).`;
  }
}

export function validateCurrencyInput(
  rawInput: string | number,
  options: CurrencyValidationOptions,
): CurrencyValidationResult {
  const locale: CurrencyLocale = options.locale ?? 'en';
  const maxCap = CURRENCY_MAX[options.currency];
  const allowZero = options.allowZero ?? true;

  const rawStr = typeof rawInput === 'number' ? String(rawInput) : rawInput;
  const trimmed = rawStr.trim();

  if (trimmed.length === 0) {
    return {
      ok: false,
      errorCode: 'empty',
      message: localizedError('empty', options.currency, options.context, locale, maxCap),
    };
  }

  if (trimmed.startsWith('-')) {
    return {
      ok: false,
      errorCode: 'negative',
      message: localizedError('negative', options.currency, options.context, locale, maxCap),
    };
  }

  if (/[eE]/.test(trimmed)) {
    return {
      ok: false,
      errorCode: 'scientific',
      message: localizedError('scientific', options.currency, options.context, locale, maxCap),
    };
  }

  if (trimmed.includes('.')) {
    return {
      ok: false,
      errorCode: 'decimal',
      message: localizedError('decimal', options.currency, options.context, locale, maxCap),
    };
  }

  if (!STRICT_UNSIGNED_INT.test(trimmed) && !GROUPED_UNSIGNED_INT.test(trimmed)) {
    return {
      ok: false,
      errorCode: 'invalid-number',
      message: localizedError('invalid-number', options.currency, options.context, locale, maxCap),
    };
  }

  const numericStr = trimmed.replace(/,/g, '');
  const value = Number(numericStr);
  if (!Number.isSafeInteger(value) || value < 0 || (!allowZero && value === 0)) {
    return {
      ok: false,
      errorCode: 'invalid-number',
      message: localizedError('invalid-number', options.currency, options.context, locale, maxCap),
    };
  }

  if (value > maxCap) {
    return {
      ok: false,
      errorCode: 'exceeds-cap',
      message: localizedError('exceeds-cap', options.currency, options.context, locale, maxCap),
    };
  }

  if (
    options.balance !== undefined &&
    Number.isFinite(options.balance) &&
    value > Math.max(0, Math.trunc(options.balance))
  ) {
    return {
      ok: false,
      errorCode: 'exceeds-balance',
      message: localizedError(
        'exceeds-balance',
        options.currency,
        options.context,
        locale,
        maxCap,
        options.balance,
      ),
    };
  }

  return {
    ok: true,
    value,
    formatted: formatCurrencyAmount(value, options.currency),
  };
}
