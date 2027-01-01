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

export const CLASSIC_CLASS_CODES: readonly MuClassCode[] = Object.freeze(['DK', 'DW', 'ELF', 'MG']);

/** Returns the Auto Play class presets available for the given realm (Classic 0.97d leaves out DL/SUM/RF). */
export function getAutoPlayClassPresetsForRealm(realm?: string): AutoPlayClassPreset[] {
  const isClassic = (realm ?? '').trim().toLowerCase() === 'classic';
  const codes = isClassic ? CLASSIC_CLASS_CODES : ALL_CLASS_CODES;
  return codes.map((code) => AUTO_PLAY_CLASS_PRESETS[code]);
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

const CLASSIC_EXCLUDED_LOOT_KEYS: ReadonlySet<keyof Omit<SmartLootFilter, 'minExcellentOptions'>> = new Set([
  'pickAncient',
  'pickJewelCreation',
]);

const CLASSIC_EXCLUDED_CATEGORIES: ReadonlySet<LootItemCategory> = new Set([
  'ancient',
  'jewel_creation',
]);

/** Builds a per-character, per-realm storage key for Auto Play smart loot templates. */
export function lootFilterStorageKey(character: string, realm: string = 's6'): string {
  const cleanChar = character.trim();
  const cleanRealm = (realm ?? 's6').trim().toLowerCase() || 's6';
  if (!cleanChar) return LOOT_FILTER_STORAGE_KEY;
  return `${LOOT_FILTER_STORAGE_KEY}.${cleanRealm}.${cleanChar}`;
}

/** Forces Classic 0.97d-unavailable item kinds off when saving/loading on Classic. */
export function normalizeLootFilterForRealm(filter: SmartLootFilter, realm?: string): SmartLootFilter {
  const isClassic = (realm ?? '').trim().toLowerCase() === 'classic';
  const next: SmartLootFilter = {
    ...filter,
    minExcellentOptions: clampMinExcellent(filter.minExcellentOptions),
  };
  if (isClassic) {
    next.pickAncient = false;
    next.pickJewelCreation = false;
  }
  return next;
}

export interface LootFilterStorageLike {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

/** Loads a character's saved Auto Play loot template (never leaks another character's settings). */
export function loadCharacterLootFilter(
  character: string,
  realm: string = 's6',
  storage?: LootFilterStorageLike | null,
): SmartLootFilter {
  const store = storage ?? (typeof localStorage !== 'undefined' ? localStorage : null);
  const raw = store?.getItem(lootFilterStorageKey(character, realm)) ?? null;
  return normalizeLootFilterForRealm(parseLootFilter(raw), realm);
}

/** Saves a character's Auto Play loot template under its own realm + character key. */
export function saveCharacterLootFilter(
  character: string,
  realm: string = 's6',
  filter: SmartLootFilter,
  storage?: LootFilterStorageLike | null,
): SmartLootFilter {
  const normalized = normalizeLootFilterForRealm(filter, realm);
  const store = storage ?? (typeof localStorage !== 'undefined' ? localStorage : null);
  store?.setItem(lootFilterStorageKey(character, realm), serializeLootFilter(normalized));
  return normalized;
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

export function getLootFilterToggles(locale: PresetLocale = 'en', realm?: string): LootToggleDescriptor[] {
  const isClassic = (realm ?? '').trim().toLowerCase() === 'classic';
  const list: LootToggleDescriptor[] = locale === 'vi'
    ? [
        { key: 'pickJewelBless', label: 'Ngọc Ước Nguyện (Bless)' },
        { key: 'pickJewelSoul', label: 'Ngọc Tâm Linh (Soul)' },
        { key: 'pickJewelChaos', label: 'Ngọc Hỗn Nguyên (Chaos)' },
        { key: 'pickJewelLife', label: 'Ngọc Sinh Mệnh (Life)' },
        { key: 'pickJewelCreation', label: 'Ngọc Sáng Tạo (Creation)' },
        { key: 'pickExcellent', label: 'Đồ Hoàn Hảo (Excellent)' },
        { key: 'pickAncient', label: 'Đồ Cổ Đại (Ancient)' },
        { key: 'pickBoxOfKundun', label: 'Hộp Kundun (Box of Kundun)' },
        { key: 'pickEventMaterials', label: 'Nguyên liệu sự kiện' },
      ]
    : [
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
  return isClassic ? list.filter((t) => !CLASSIC_EXCLUDED_LOOT_KEYS.has(t.key)) : list;
}

export function shouldPickupLoot(filter: SmartLootFilter, item: LootCandidateItem, realm?: string): boolean {
  if ((realm ?? '').trim().toLowerCase() === 'classic' && CLASSIC_EXCLUDED_CATEGORIES.has(item.category)) {
    return false;
  }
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
