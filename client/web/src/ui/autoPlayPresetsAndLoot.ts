// 1-click AutoPlay Class Presets (all 7 MU classes: DK, DW, ELF, MG, DL, SUM, RF)
// and Smart Loot Filter model, matching logic, EN + VI UI labels, and persistence.
// Zero deps, strict TS.

export type PresetLocale = 'en' | 'vi';

export type MuClassCode = 'DK' | 'DW' | 'ELF' | 'MG' | 'DL' | 'SUM' | 'RF';

export interface AutoPlayClassPreset {
  readonly classCode: MuClassCode;
  readonly nameEn: string;
  readonly nameVi: string;
  readonly primarySkill: string;
  readonly buffs: readonly string[];
  readonly huntRange: number;
  readonly potionHpPercent: number;
  readonly potionMpPercent: number;
}

export const AUTO_PLAY_CLASS_PRESETS: Readonly<Record<MuClassCode, AutoPlayClassPreset>> =
  Object.freeze({
    DK: {
      classCode: 'DK',
      nameEn: 'Dark Knight (Twisting Slash)',
      nameVi: 'Chiến Binh (Xoay Kiếm)',
      primarySkill: 'Twisting Slash',
      buffs: ['Greater Fortitude'],
      huntRange: 4,
      potionHpPercent: 60,
      potionMpPercent: 30,
    },
    DW: {
      classCode: 'DW',
      nameEn: 'Dark Wizard (Evil Spirit)',
      nameVi: 'Phù Thủy (Quỷ Hồn)',
      primarySkill: 'Evil Spirit',
      buffs: ['Mana Shield'],
      huntRange: 7,
      potionHpPercent: 55,
      potionMpPercent: 45,
    },
    ELF: {
      classCode: 'ELF',
      nameEn: 'Fairy Elf (Triple Shot)',
      nameVi: 'Tiên Nữ (Tam Tiễn)',
      primarySkill: 'Triple Shot',
      buffs: ['Greater Defense', 'Greater Damage', 'Heal'],
      huntRange: 8,
      potionHpPercent: 60,
      potionMpPercent: 40,
    },
    MG: {
      classCode: 'MG',
      nameEn: 'Magic Gladiator (Power Slash)',
      nameVi: 'Đấu Sĩ (Chém Ánh Sáng)',
      primarySkill: 'Power Slash',
      buffs: [],
      huntRange: 6,
      potionHpPercent: 55,
      potionMpPercent: 35,
    },
    DL: {
      classCode: 'DL',
      nameEn: 'Dark Lord (Fire Scream)',
      nameVi: 'Chúa Tể (Hỏa Âm)',
      primarySkill: 'Fire Scream',
      buffs: ['Critical Damage'],
      huntRange: 6,
      potionHpPercent: 60,
      potionMpPercent: 40,
    },
    SUM: {
      classCode: 'SUM',
      nameEn: 'Summoner (Chain Lightning)',
      nameVi: 'Thuật Sĩ (Sét Liên Hoàn)',
      primarySkill: 'Chain Lightning',
      buffs: ['Berserker', 'Damage Reflection'],
      huntRange: 7,
      potionHpPercent: 60,
      potionMpPercent: 45,
    },
    RF: {
      classCode: 'RF',
      nameEn: 'Rage Fighter (Dark Side)',
      nameVi: 'Thiết Binh (Ảo Ảnh Liên Hoàn)',
      primarySkill: 'Dark Side',
      buffs: ['Increase Health', 'Ignore Defense'],
      huntRange: 5,
      potionHpPercent: 65,
      potionMpPercent: 30,
    },
  });

export const ALL_CLASS_CODES: readonly MuClassCode[] = Object.freeze([
  'DK',
  'DW',
  'ELF',
  'MG',
  'DL',
  'SUM',
  'RF',
]);

export function getAutoPlayClassPreset(classCode: MuClassCode): AutoPlayClassPreset {
  return AUTO_PLAY_CLASS_PRESETS[classCode];
}

/** Returns class codes available in the given season (Classic 0.97d has no Summoner or Rage Fighter). */
export function getClassCodesForSeason(season: string): readonly MuClassCode[] {
  const s = (season || 's6').toLowerCase();
  if (s === 'classic') return ALL_CLASS_CODES.filter((c) => c !== 'SUM' && c !== 'RF');
  return ALL_CLASS_CODES;
}

export function getClassPresetsForSeason(season: string): readonly AutoPlayClassPreset[] {
  return getClassCodesForSeason(season).map((code) => AUTO_PLAY_CLASS_PRESETS[code]);
}

export interface SmartLootFilter {
  pickJewelBless: boolean;
  pickJewelSoul: boolean;
  pickJewelChaos: boolean;
  pickJewelLife: boolean;
  pickJewelCreation: boolean;
  pickExcellent: boolean;
  minExcellentOptions: 1 | 2 | 3;
  pickAncient: boolean;
  pickBoxOfKundun: boolean;
  pickEventMaterials: boolean;
}

export type LootItemCategory =
  | 'jewel_bless'
  | 'jewel_soul'
  | 'jewel_chaos'
  | 'jewel_life'
  | 'jewel_creation'
  | 'excellent'
  | 'ancient'
  | 'box_of_kundun'
  | 'event_material'
  | 'normal';

export interface LootCandidateItem {
  category: LootItemCategory;
  excellentOptionCount?: number;
}

export interface LootToggleDescriptor {
  key: keyof Omit<SmartLootFilter, 'minExcellentOptions'>;
  label: string;
}

export const LOOT_FILTER_STORAGE_KEY = 'hnmo.autoplay.smartLootFilter';

/** Returns a localStorage key scoped per realm/season and character name so players keep separate filters. */
export function lootFilterStorageKey(season: string, characterName?: string): string {
  const s = (season || 's6').trim().toLowerCase() || 's6';
  const c = (characterName || '').trim().toLowerCase().replace(/[^a-z0-9_-]/g, '');
  return c ? `${LOOT_FILTER_STORAGE_KEY}.${s}.${c}` : `${LOOT_FILTER_STORAGE_KEY}.${s}`;
}

export const DEFAULT_SMART_LOOT_FILTER: Readonly<SmartLootFilter> = Object.freeze({
  pickJewelBless: true,
  pickJewelSoul: true,
  pickJewelChaos: true,
  pickJewelLife: true,
  pickJewelCreation: true,
  pickExcellent: true,
  minExcellentOptions: 1,
  pickAncient: true,
  pickBoxOfKundun: true,
  pickEventMaterials: true,
});

function clampMinExcellent(raw: unknown): 1 | 2 | 3 {
  if (typeof raw !== 'number' || !Number.isFinite(raw)) {
    return 1;
  }
  const n = Math.trunc(raw);
  if (n >= 3) return 3;
  if (n <= 1) return 1;
  return 2;
}

export function getLootFilterToggles(locale: PresetLocale = 'en'): LootToggleDescriptor[] {
  if (locale === 'vi') {
    return [
      { key: 'pickJewelBless', label: 'Ngọc Ước Nguyện (Bless)' },
      { key: 'pickJewelSoul', label: 'Ngọc Tâm Linh (Soul)' },
      { key: 'pickJewelChaos', label: 'Ngọc Hỗn Nguyên (Chaos)' },
      { key: 'pickJewelLife', label: 'Ngọc Sinh Mệnh (Life)' },
      { key: 'pickJewelCreation', label: 'Ngọc Sáng Tạo (Creation)' },
      { key: 'pickExcellent', label: 'Đồ Hoàn Hảo (Excellent)' },
      { key: 'pickAncient', label: 'Đồ Cổ Đại (Ancient)' },
      { key: 'pickBoxOfKundun', label: 'Hộp Kundun (Box of Kundun)' },
      { key: 'pickEventMaterials', label: 'Nguyên liệu sự kiện' },
    ];
  }
  return [
    { key: 'pickJewelBless', label: 'Jewel of Bless' },
    { key: 'pickJewelSoul', label: 'Jewel of Soul' },
    { key: 'pickJewelChaos', label: 'Jewel of Chaos' },
    { key: 'pickJewelLife', label: 'Jewel of Life' },
    { key: 'pickJewelCreation', label: 'Jewel of Creation' },
    { key: 'pickExcellent', label: 'Excellent Items' },
    { key: 'pickAncient', label: 'Ancient Items' },
    { key: 'pickBoxOfKundun', label: 'Box of Kundun' },
    { key: 'pickEventMaterials', label: 'Event Materials' },
  ];
}

/** Returns Smart Loot Filter toggles valid for the given season (Classic 0.97d has no Ancient items). */
export function getLootFilterTogglesForSeason(locale: PresetLocale = 'en', season = 's6'): LootToggleDescriptor[] {
  const all = getLootFilterToggles(locale);
  if ((season || 's6').toLowerCase() === 'classic') {
    return all.filter((t) => t.key !== 'pickAncient');
  }
  return all;
}

export function shouldPickupLoot(filter: SmartLootFilter, item: LootCandidateItem): boolean {
  switch (item.category) {
    case 'jewel_bless':
      return filter.pickJewelBless;
    case 'jewel_soul':
      return filter.pickJewelSoul;
    case 'jewel_chaos':
      return filter.pickJewelChaos;
    case 'jewel_life':
      return filter.pickJewelLife;
    case 'jewel_creation':
      return filter.pickJewelCreation;
    case 'excellent': {
      if (!filter.pickExcellent) {
        return false;
      }
      const opts = Math.max(
        0,
        Number.isFinite(item.excellentOptionCount) ? Math.trunc(item.excellentOptionCount as number) : 0,
      );
      return opts >= filter.minExcellentOptions;
    }
    case 'ancient':
      return filter.pickAncient;
    case 'box_of_kundun':
      return filter.pickBoxOfKundun;
    case 'event_material':
      return filter.pickEventMaterials;
    case 'normal':
      return false;
  }
}

export function serializeLootFilter(filter: SmartLootFilter): string {
  return JSON.stringify({
    ...filter,
    minExcellentOptions: clampMinExcellent(filter.minExcellentOptions),
  });
}

export function parseLootFilter(raw: string | null | undefined): SmartLootFilter {
  const result: SmartLootFilter = { ...DEFAULT_SMART_LOOT_FILTER };
  if (typeof raw !== 'string' || raw.trim().length === 0) {
    return result;
  }
  try {
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      return result;
    }
    const rec = parsed as Record<string, unknown>;
    const boolKeys: readonly (keyof Omit<SmartLootFilter, 'minExcellentOptions'>)[] = [
      'pickJewelBless',
      'pickJewelSoul',
      'pickJewelChaos',
      'pickJewelLife',
      'pickJewelCreation',
      'pickExcellent',
      'pickAncient',
      'pickBoxOfKundun',
      'pickEventMaterials',
    ];
    for (const k of boolKeys) {
      if (typeof rec[k] === 'boolean') {
        result[k] = rec[k] as boolean;
      }
    }
    result.minExcellentOptions = clampMinExcellent(rec.minExcellentOptions);
  } catch {
    // Corrupted JSON falls back cleanly to defaults.
  }
  return result;
}
