// Pure view-model for MAFK-AM-01 Mobile AFK Companion (390x844, zero 3D canvas, EN/VI).

export type AfkLocale = 'en' | 'vi';
export type LootFilterMode = 'all' | 'jewels' | 'excellent' | 'ancient';

export const LOOT_FILTER_ORDER: readonly LootFilterMode[] = ['all', 'jewels', 'excellent', 'ancient'];

export interface AfkCompanionItemTooltip {
  nameEn: string;
  nameVi: string;
  upgradeLevel: number;
  hasSkill: boolean;
  hasLuck: boolean;
  additionalOptionLevel: number;
  excellentOptions: readonly string[];
  ancientSetName?: string | null;
  harmonyOption?: string | null;
  classes: readonly string[];
}

export interface AfkLootEntry {
  id: string;
  timestampIso: string;
  sourceLabel: string;
  category: 'jewel' | 'excellent' | 'ancient' | 'normal';
  item: AfkCompanionItemTooltip;
}

export interface AfkAlertPreferences {
  death: boolean;
  bagFull: boolean;
  lowPotions: boolean;
  rareDrop: boolean;
}

export interface AfkCompanionSnapshot {
  characterName: string;
  mapName: string;
  x: number;
  y: number;
  hp: number;
  maxHp: number;
  mp: number;
  maxMp: number;
  sd: number;
  maxSd: number;
  expPerHour: number;
  potionsCount: number;
  bagUsed: number;
  bagTotal: number;
  autoPlayActive: boolean;
  offLevelActive: boolean;
  lootFilter: LootFilterMode;
  lootFeed: readonly AfkLootEntry[];
  alerts: AfkAlertPreferences;
}

export interface AfkCompanionLabels {
  title: string;
  subtitle: string;
  hp: string;
  mp: string;
  sd: string;
  expHr: string;
  potions: string;
  bag: string;
  autoPlayOn: string;
  autoPlayOff: string;
  offLevelOn: string;
  offLevelOff: string;
  btnToggleAuto: string;
  btnSafeTown: string;
  btnToggleOffLevel: string;
  btnLootFilter: string;
  lootFeedTitle: string;
  emptyLoot: string;
  alertsTitle: string;
  alertDeath: string;
  alertBagFull: string;
  alertLowPotions: string;
  alertRareDrop: string;
  tooltipClose: string;
  filterNames: Record<LootFilterMode, string>;
}

export function getAfkCompanionLabels(locale: AfkLocale): AfkCompanionLabels {
  if (locale === 'vi') {
    return {
      title: 'Theo dõi Treo Máy',
      subtitle: 'Nhẹ · Không 3D · Tiết kiệm pin',
      hp: 'HP',
      mp: 'MP',
      sd: 'SD',
      expHr: 'EXP/giờ',
      potions: 'Bình máu',
      bag: 'Túi đồ',
      autoPlayOn: 'Tự đánh: BẬT',
      autoPlayOff: 'Tự đánh: TẮT',
      offLevelOn: 'Treo offline: BẬT',
      offLevelOff: 'Treo offline: TẮT',
      btnToggleAuto: 'Bật/Tắt Tự đánh',
      btnSafeTown: 'Về thành an toàn',
      btnToggleOffLevel: 'Bật/Tắt Treo offline',
      btnLootFilter: 'Lọc nhặt đồ',
      lootFeedTitle: 'Vật phẩm vừa nhặt',
      emptyLoot: 'Chưa có vật phẩm phù hợp bộ lọc.',
      alertsTitle: 'Cảnh báo tức thì (tùy chọn)',
      alertDeath: 'Nhân vật tử vong',
      alertBagFull: 'Túi đồ đầy',
      alertLowPotions: 'Sắp hết bình máu',
      alertRareDrop: 'Nhặt đồ hiếm',
      tooltipClose: 'Đóng',
      filterNames: {
        all: 'Tất cả',
        jewels: 'Ngọc',
        excellent: 'Hoàn hảo',
        ancient: 'Đồ thần',
      },
    };
  }
  return {
    title: 'AFK Companion',
    subtitle: 'Lightweight · Zero 3D · Battery-safe',
    hp: 'HP',
    mp: 'MP',
    sd: 'SD',
    expHr: 'EXP/hr',
    potions: 'Potions',
    bag: 'Bag',
    autoPlayOn: 'AutoPlay: ON',
    autoPlayOff: 'AutoPlay: OFF',
    offLevelOn: 'Off-Level: ON',
    offLevelOff: 'Off-Level: OFF',
    btnToggleAuto: 'Toggle AutoPlay',
    btnSafeTown: 'Safe Town',
    btnToggleOffLevel: 'Toggle Off-Level',
    btnLootFilter: 'Loot Filter',
    lootFeedTitle: 'Live Loot Feed',
    emptyLoot: 'No items match the current filter.',
    alertsTitle: 'Instant Alerts (opt-in)',
    alertDeath: 'Character death',
    alertBagFull: 'Bag full',
    alertLowPotions: 'Low potions',
    alertRareDrop: 'Rare drop',
    tooltipClose: 'Close',
    filterNames: {
      all: 'All',
      jewels: 'Jewels',
      excellent: 'Excellent',
      ancient: 'Ancient',
    },
  };
}

export function defaultAfkAlerts(): AfkAlertPreferences {
  // Opt-in strictly OFF by default.
  return { death: false, bagFull: false, lowPotions: false, rareDrop: false };
}

export function percent(value: number, max: number): number {
  if (!Number.isFinite(value) || !Number.isFinite(max) || max <= 0) return 0;
  return Math.max(0, Math.min(100, Math.round((value / max) * 100)));
}

export function nextLootFilter(current: LootFilterMode): LootFilterMode {
  const idx = LOOT_FILTER_ORDER.indexOf(current);
  return LOOT_FILTER_ORDER[(idx + 1) % LOOT_FILTER_ORDER.length];
}

export function filterLootFeed(
  entries: readonly AfkLootEntry[],
  mode: LootFilterMode,
): AfkLootEntry[] {
  if (mode === 'all') return [...entries];
  if (mode === 'jewels') return entries.filter((e) => e.category === 'jewel');
  if (mode === 'excellent') return entries.filter((e) => e.category === 'excellent');
  return entries.filter((e) => e.category === 'ancient');
}

export function formatExpPerHour(value: number): string {
  if (!Number.isFinite(value) || value <= 0) return '0';
  if (value >= 1_000_000) return `${(value / 1_000_000).toFixed(2)}M`;
  if (value >= 1_000) return `${(value / 1_000).toFixed(1)}K`;
  return String(Math.round(value));
}

export function formatItemTooltipLines(
  item: AfkCompanionItemTooltip,
  locale: AfkLocale,
): { title: string; meta: string; excellent: string[]; harmony: string | null; ancient: string | null; classes: string } {
  const baseName = locale === 'vi' ? item.nameVi : item.nameEn;
  const title = item.upgradeLevel > 0 ? `${baseName} +${item.upgradeLevel}` : baseName;
  const flags: string[] = [];
  if (item.hasSkill) flags.push('Skill');
  if (item.hasLuck) flags.push('Luck');
  if (item.additionalOptionLevel > 0) flags.push(`+${item.additionalOptionLevel * 4}`);
  return {
    title,
    meta: flags.join(' · '),
    excellent: [...item.excellentOptions],
    harmony: item.harmonyOption ?? null,
    ancient: item.ancientSetName ?? null,
    classes: item.classes.join(', '),
  };
}

export function createSampleAfkSnapshot(): AfkCompanionSnapshot {
  return {
    characterName: 'KnightDemo',
    mapName: 'Lorencia',
    x: 142,
    y: 128,
    hp: 1480,
    maxHp: 1850,
    mp: 410,
    maxMp: 600,
    sd: 920,
    maxSd: 1200,
    expPerHour: 12_480_000,
    potionsCount: 42,
    bagUsed: 28,
    bagTotal: 64,
    autoPlayActive: true,
    offLevelActive: false,
    lootFilter: 'all',
    alerts: defaultAfkAlerts(),
    lootFeed: [
      {
        id: 'loot-1',
        timestampIso: '2026-12-31T01:20:00Z',
        sourceLabel: 'Box of Kundun +5',
        category: 'excellent',
        item: {
          nameEn: 'Sword of Destruction',
          nameVi: 'Kiếm Hủy Diệt',
          upgradeLevel: 13,
          hasSkill: true,
          hasLuck: true,
          additionalOptionLevel: 4,
          excellentOptions: ['Excellent Damage Rate +10%', 'Increase Damage +2%'],
          harmonyOption: 'Min Attack Power +12',
          classes: ['BK', 'MG'],
        },
      },
      {
        id: 'loot-2',
        timestampIso: '2026-12-31T01:17:00Z',
        sourceLabel: 'Golden Budge Dragon',
        category: 'jewel',
        item: {
          nameEn: 'Jewel of Bless',
          nameVi: 'Ngọc Ước Nguyện',
          upgradeLevel: 0,
          hasSkill: false,
          hasLuck: false,
          additionalOptionLevel: 0,
          excellentOptions: [],
          classes: ['ALL'],
        },
      },
      {
        id: 'loot-3',
        timestampIso: '2026-12-31T01:12:00Z',
        sourceLabel: 'Kundun',
        category: 'ancient',
        item: {
          nameEn: 'Hyon Dragon Helm',
          nameVi: 'Mũ Rồng Hyon',
          upgradeLevel: 9,
          hasSkill: false,
          hasLuck: true,
          additionalOptionLevel: 2,
          excellentOptions: [],
          ancientSetName: 'Hyon',
          classes: ['BK'],
        },
      },
    ],
  };
}
