// First-time mandatory Player Disclaimer modal model & consent guard (EN + VI)
// for Cross-Host Exhibition Arena venues. Only reachable when BOTH Hub and Host
// enable Cross-Host Arena (stays hidden / fail-closed while DEFAULT OFF).
// Zero deps, strict TS.

import type { CrossHostVenueGateResult } from './wave2SchemaContracts.js';

export type DisclaimerLocale = 'en' | 'vi';

export const CROSS_HOST_DISCLAIMER_VERSION = 1;
export const CROSS_HOST_DISCLAIMER_STORAGE_KEY = 'hnmo.crossHost.disclaimerConsent';

export interface DisclaimerSection {
  readonly id: 'temporary-clone' | 'fair-play' | 'as-is-liability';
  readonly heading: string;
  readonly body: string;
}

export interface DisclaimerConsentRecord {
  version: number;
  acceptedAtUtc: string;
  locale: DisclaimerLocale;
}

export interface DisclaimerModalModel {
  visible: boolean;
  title: string;
  sections: readonly DisclaimerSection[];
  checkboxLabel: string;
  confirmLabel: string;
  cancelLabel: string;
  alreadyConsented: boolean;
}

export interface ArenaEntryCheckResult {
  canEnter: boolean;
  reason?: 'gate-closed' | 'consent-required';
  consentRecord?: DisclaimerConsentRecord;
}

export function getDisclaimerSections(locale: DisclaimerLocale): readonly DisclaimerSection[] {
  if (locale === 'vi') {
    return Object.freeze([
      {
        id: 'temporary-clone',
        heading: '1. Bản sao tạm thời',
        body: 'Nhân vật vào đấu trường chỉ là bản sao tạm thời. Không có vật phẩm hay Zen nào được mang về máy chủ gốc và không ảnh hưởng tới nhân vật gốc của bạn.',
      },
      {
        id: 'fair-play',
        heading: '2. Công bằng & Ứng xử',
        body: 'Trận đấu áp dụng chế độ cân bằng chỉ số/trang bị (Equalized). Nghiêm cấm gian lận, lợi dụng lỗi game hoặc quấy rối người chơi khác.',
      },
      {
        id: 'as-is-liability',
        heading: '3. Miễn trừ trách nhiệm cộng đồng',
        body: 'Đấu trường giao lưu được vận hành theo nguyên trạng ("as-is") phục vụ cộng đồng; ban quản trị không chịu trách nhiệm cho sự cố mạng hoặc tranh chấp ngoài trò chơi.',
      },
    ]);
  }

  return Object.freeze([
    {
      id: 'temporary-clone',
      heading: '1. Temporary Clone Only',
      body: 'Your arena entry uses a temporary clone. Zero items or Zen are brought back to your origin server, and your origin character is never affected.',
    },
    {
      id: 'fair-play',
      heading: '2. Fair-Play & Conduct Rules',
      body: 'Matches use Equalized stats and gear. Cheating, exploiting bugs, or harassing other players is strictly prohibited.',
    },
    {
      id: 'as-is-liability',
      heading: '3. Community "As-Is" Disclaimer',
      body: 'Cross-Host Exhibition Arena is provided "as-is" by the community with no warranty for network interruptions or off-game disputes.',
    },
  ]);
}

export function createConsentRecord(
  locale: DisclaimerLocale,
  nowIsoUtc: string = new Date().toISOString(),
): DisclaimerConsentRecord {
  const validIso =
    typeof nowIsoUtc === 'string' && !Number.isNaN(Date.parse(nowIsoUtc))
      ? new Date(Date.parse(nowIsoUtc)).toISOString()
      : new Date().toISOString();

  return {
    version: CROSS_HOST_DISCLAIMER_VERSION,
    acceptedAtUtc: validIso,
    locale,
  };
}

export function serializeConsentRecord(record: DisclaimerConsentRecord): string {
  return JSON.stringify(record);
}

export function parseConsentRecord(
  raw: string | null | undefined,
): DisclaimerConsentRecord | null {
  if (typeof raw !== 'string' || raw.trim().length === 0) {
    return null;
  }
  try {
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      return null;
    }
    const rec = parsed as Record<string, unknown>;
    if (
      typeof rec.version !== 'number' ||
      !Number.isInteger(rec.version) ||
      rec.version < 1
    ) {
      return null;
    }
    if (typeof rec.acceptedAtUtc !== 'string' || Number.isNaN(Date.parse(rec.acceptedAtUtc))) {
      return null;
    }
    const locale: DisclaimerLocale = rec.locale === 'vi' ? 'vi' : 'en';
    return {
      version: rec.version,
      acceptedAtUtc: new Date(Date.parse(rec.acceptedAtUtc)).toISOString(),
      locale,
    };
  } catch {
    return null;
  }
}

export function hasValidCurrentConsent(
  record: DisclaimerConsentRecord | null | undefined,
): boolean {
  return Boolean(record && record.version === CROSS_HOST_DISCLAIMER_VERSION);
}

export function buildDisclaimerModalModel(
  gate: CrossHostVenueGateResult | null | undefined,
  existingConsent: DisclaimerConsentRecord | null | undefined,
  locale: DisclaimerLocale = 'en',
): DisclaimerModalModel {
  const isVi = locale === 'vi';
  const alreadyConsented = hasValidCurrentConsent(existingConsent);
  const visible = Boolean(gate?.clientMenuVisible) && !alreadyConsented;

  return {
    visible,
    title: isVi
      ? 'Lưu ý trước khi vào Đấu Trường Giao Lưu'
      : 'Cross-Host Arena Player Disclaimer',
    sections: getDisclaimerSections(locale),
    checkboxLabel: isVi
      ? 'Tôi đã đọc và đồng ý với các quy định trên.'
      : 'I have read and agree to these rules.',
    confirmLabel: isVi ? 'Xác nhận & Vào đấu trường' : 'Accept & Enter Arena',
    cancelLabel: isVi ? 'Hủy' : 'Cancel',
    alreadyConsented,
  };
}

export function canEnterCrossHostArena(
  gate: CrossHostVenueGateResult | null | undefined,
  existingConsent: DisclaimerConsentRecord | null | undefined,
  checkboxAccepted: boolean,
  locale: DisclaimerLocale = 'en',
  nowIsoUtc?: string,
): ArenaEntryCheckResult {
  if (!gate?.clientMenuVisible) {
    return { canEnter: false, reason: 'gate-closed' };
  }

  if (hasValidCurrentConsent(existingConsent)) {
    return { canEnter: true, consentRecord: existingConsent as DisclaimerConsentRecord };
  }

  if (!checkboxAccepted) {
    return { canEnter: false, reason: 'consent-required' };
  }

  return {
    canEnter: true,
    consentRecord: createConsentRecord(locale, nowIsoUtc),
  };
}
