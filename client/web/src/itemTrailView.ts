// "Soi Server" / Public Item Trail tab model for the host website (EN/VI).
// Strictly 2-layer fail-closed (Hub public_item_trail && Host enabled).
// Zero raw HTML/innerHTML, zero PII/serial exposure, Classic 0.97d purity,
// sticky desktop tooltip preview & mobile slide-up bottom sheet (>= 44px close).
// Zero deps, strict TS.

export type ItemTrailLocale = 'en' | 'vi';
export type ItemTrailEventType =
  | 'pickup'
  | 'drop'
  | 'box'
  | 'craft'
  | 'upgrade'
  | 'resonance'
  | 'boss'
  | 'pk';

export const PUBLIC_ITEM_TRAIL_SWITCH = 'public_item_trail';
export const ITEM_TRAIL_CLOSE_MIN_PX = 44;

export interface ItemTrailCategoryPill {
  id: ItemTrailEventType;
  labelEn: string;
  labelVi: string;
  classicVisible: boolean;
}

export const ITEM_TRAIL_CATEGORIES: readonly ItemTrailCategoryPill[] = [
  { id: 'pickup', labelEn: 'Pickup', labelVi: 'Nhặt', classicVisible: true },
  { id: 'drop', labelEn: 'Drop', labelVi: 'Rơi', classicVisible: true },
  { id: 'box', labelEn: 'Box', labelVi: 'Mở hộp', classicVisible: true },
  { id: 'craft', labelEn: 'Craft', labelVi: 'Ép đồ / Chaos Mix', classicVisible: true },
  { id: 'upgrade', labelEn: 'Upgrade', labelVi: 'Tiến cấp / Đập ngọc', classicVisible: true },
  { id: 'resonance', labelEn: 'Resonance', labelVi: 'Cộng hưởng / Socket', classicVisible: false },
  { id: 'boss', labelEn: 'Boss Kill', labelVi: 'Hạ Boss', classicVisible: true },
  { id: 'pk', labelEn: 'PK', labelVi: 'PK', classicVisible: true },
];

export interface ItemTrailSummary {
  itemGroup: number;
  itemNumber: number;
  itemName: { en: string; vi: string };
  upgradeLevel: number;
  hasSkill: boolean;
  hasLuck: boolean;
  additionalOptionLevel: number;
  excellentOptions: readonly string[];
  ancientSetName: string | null;
  harmonyOption: string | null;
  has380Option: boolean;
  socketOptions: readonly string[];
  classRequirements: readonly string[];
}

export interface ItemTrailEntry {
  timestampUtc: string;
  eventType: ItemTrailEventType;
  characterName: string;
  sourceLabel: string;
  isFunClone: boolean;
  itemSummary: ItemTrailSummary;
}

export function isItemTrailTabVisible(hubSwitchEnabled: boolean, hostEnabled: boolean): boolean {
  return hubSwitchEnabled === true && hostEnabled === true;
}

export function escapeTrailText(raw: string): string {
  return raw
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

function stripDiacritics(input: string): string {
  return input
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/đ/g, 'd')
    .replace(/Đ/g, 'D')
    .toLowerCase();
}

export function sanitizeItemTrailQuery(raw: {
  fromDate?: string;
  toDate?: string;
  character?: string;
  itemQuery?: string;
  eventType?: string;
  maskedNames: boolean;
  retentionDays: number;
}): {
  fromDate: string;
  toDate: string;
  character: string;
  itemQuery: string;
  eventType: ItemTrailEventType | 'all';
} {
  const dateRe = /^\d{4}-\d{2}-\d{2}$/;
  const validEventIds = new Set<string>(ITEM_TRAIL_CATEGORIES.map((c) => c.id));
  const cleanItem = (raw.itemQuery ?? '').replace(/<[^>]*>/g, '').replace(/\.\./g, '').trim().slice(0, 60);
  const cleanChar = raw.maskedNames
    ? '' // block unmasking brute-force when names are masked
    : (raw.character ?? '').replace(/<[^>]*>/g, '').trim().slice(0, 16);

  return {
    fromDate: raw.fromDate && dateRe.test(raw.fromDate) ? raw.fromDate : '',
    toDate: raw.toDate && dateRe.test(raw.toDate) ? raw.toDate : '',
    character: cleanChar,
    itemQuery: cleanItem,
    eventType: raw.eventType && validEventIds.has(raw.eventType) ? (raw.eventType as ItemTrailEventType) : 'all',
  };
}

export function buildItemTrailView(input: {
  hubSwitchEnabled: boolean;
  hostEnabled: boolean;
  realm: 's6' | 's9' | 'classic' | 'arena';
  maskedNames: boolean;
  items: readonly ItemTrailEntry[];
  eventFilter: ItemTrailEventType | 'all';
  itemQuery: string;
  viewportWidth: number;
  selectedIndex: number | null;
  locale: ItemTrailLocale;
}) {
  const isVi = input.locale === 'vi';
  if (!isItemTrailTabVisible(input.hubSwitchEnabled, input.hostEnabled)) {
    return {
      visible: false,
      navTabRendered: false,
      title: isVi ? 'Soi Server' : 'Item Trail',
      characterFilterDisabled: input.maskedNames,
      pills: [],
      rows: [],
      tooltipMode: input.viewportWidth <= 768 ? 'bottom-sheet' : 'sticky-side',
      closeButtonMinPx: ITEM_TRAIL_CLOSE_MIN_PX,
      preview: null,
    };
  }

  const isClassic = input.realm === 'classic';
  const pills = ITEM_TRAIL_CATEGORIES
    .filter((c) => (!isClassic || c.classicVisible))
    .map((c) => ({
      id: c.id,
      label: isVi ? c.labelVi : c.labelEn,
      active: input.eventFilter === c.id,
    }));

  const normalizedQuery = stripDiacritics(input.itemQuery.trim());
  const rows = input.items
    .filter((entry) => {
      if (isClassic && entry.eventType === 'resonance') return false;
      if (input.eventFilter !== 'all' && entry.eventType !== input.eventFilter) return false;
      if (normalizedQuery) {
        const nameEn = stripDiacritics(entry.itemSummary.itemName.en);
        const nameVi = stripDiacritics(entry.itemSummary.itemName.vi);
        if (!nameEn.includes(normalizedQuery) && !nameVi.includes(normalizedQuery)) return false;
      }
      return true;
    })
    .map((entry) => {
      const s = entry.itemSummary;
      return {
        timestampUtc: entry.timestampUtc,
        eventType: entry.eventType,
        characterName: escapeTrailText(entry.characterName),
        sourceLabel: escapeTrailText(entry.sourceLabel),
        funCloneBadge: entry.isFunClone ? (isVi ? '[Vui/Bản sao]' : '[Fun/Clone]') : null,
        itemName: escapeTrailText(isVi ? s.itemName.vi : s.itemName.en),
        upgradeLevel: Math.min(15, Math.max(0, Math.trunc(s.upgradeLevel))),
        hasSkill: s.hasSkill,
        hasLuck: s.hasLuck,
        additionalOptionLevel: s.additionalOptionLevel,
        excellentOptions: [...s.excellentOptions],
        ancientSetName: s.ancientSetName ? escapeTrailText(s.ancientSetName) : null,
        harmonyOption: isClassic ? null : s.harmonyOption,
        has380Option: isClassic ? false : s.has380Option,
        socketOptions: isClassic ? [] : [...s.socketOptions],
        classRequirements: [...s.classRequirements],
      };
    });

  const idx = input.selectedIndex;
  const preview = idx !== null && idx >= 0 && idx < rows.length ? rows[idx] : null;

  return {
    visible: true,
    navTabRendered: true,
    title: isVi ? 'Soi Server / Lịch sử vật phẩm' : 'Item Trail / Server Lookup',
    characterFilterDisabled: input.maskedNames,
    pills,
    rows,
    tooltipMode: input.viewportWidth <= 768 ? 'bottom-sheet' : 'sticky-side',
    closeButtonMinPx: ITEM_TRAIL_CLOSE_MIN_PX,
    preview,
  };
}
