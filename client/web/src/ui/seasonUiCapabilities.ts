// Multi-season class, equipment slot, and UI capability visibility guards (strict TypeScript).
// Source: multi-season-110-ui-class-item-reference.md (Classic 0.97d, S6.3, S9, Arena).

export type ShippedSeasonId = 'classic' | 's6' | 's9' | 'arena';

export type BaseClassCode = 'DW' | 'DK' | 'Elf' | 'MG' | 'DL' | 'Summoner' | 'RF';

export type SeasonEquipmentSlot =
  | 'weapon-right'
  | 'weapon-left'
  | 'helm'
  | 'armor'
  | 'pants'
  | 'gloves'
  | 'boots'
  | 'wings'
  | 'pet'
  | 'pendant'
  | 'ring-left'
  | 'ring-right'
  | 'pentagram'
  | 'muun';

export type ItemTooltipFeature =
  | 'excellent'
  | 'ancient'
  | 'harmony'
  | 'socket'
  | 'lucky'
  | 'pentagram'
  | 'muun'
  | 'end-time';

export interface SeasonUiCapabilities {
  season: ShippedSeasonId;
  playableClasses: readonly BaseClassCode[];
  maxWingTier: 2 | 3;
  maxLevel: 350 | 400;
  maxMasterLevel: 0 | 200 | 330;
  muHelper: boolean;
  masterTree: boolean;
  harmony: boolean;
  socket: boolean;
  luckyItems: boolean;
  gens: boolean;
  cashShop: boolean;
  pentagram: boolean;
  muun: boolean;
  gremoryCase: boolean;
  endgameAllowed: boolean;
}

const CLASSIC_CLASSES: readonly BaseClassCode[] = ['DW', 'DK', 'Elf', 'MG'];
const FULL_SEVEN_CLASSES: readonly BaseClassCode[] = ['DW', 'DK', 'Elf', 'MG', 'DL', 'Summoner', 'RF'];

const BASE_EQUIPMENT_SLOTS: readonly SeasonEquipmentSlot[] = [
  'weapon-right',
  'weapon-left',
  'helm',
  'armor',
  'pants',
  'gloves',
  'boots',
  'wings',
  'pet',
  'pendant',
  'ring-left',
  'ring-right',
];

export const SEASON_CAPABILITIES: Readonly<Record<ShippedSeasonId, Readonly<SeasonUiCapabilities>>> = {
  classic: {
    season: 'classic',
    playableClasses: CLASSIC_CLASSES,
    maxWingTier: 2,
    maxLevel: 350,
    maxMasterLevel: 0,
    muHelper: false,
    masterTree: false,
    harmony: false,
    socket: false,
    luckyItems: false,
    gens: false,
    cashShop: false,
    pentagram: false,
    muun: false,
    gremoryCase: false,
    endgameAllowed: false,
  },
  s6: {
    season: 's6',
    playableClasses: FULL_SEVEN_CLASSES,
    maxWingTier: 3,
    maxLevel: 400,
    maxMasterLevel: 200,
    muHelper: true,
    masterTree: true,
    harmony: true,
    socket: true,
    luckyItems: true,
    gens: true,
    cashShop: true,
    pentagram: false,
    muun: false,
    gremoryCase: false,
    endgameAllowed: true,
  },
  arena: {
    season: 'arena',
    playableClasses: FULL_SEVEN_CLASSES,
    maxWingTier: 3,
    maxLevel: 400,
    maxMasterLevel: 200,
    muHelper: true,
    masterTree: true,
    harmony: true,
    socket: true,
    luckyItems: true,
    gens: true,
    cashShop: true,
    pentagram: false,
    muun: false,
    gremoryCase: false,
    endgameAllowed: true,
  },
  s9: {
    season: 's9',
    playableClasses: FULL_SEVEN_CLASSES,
    maxWingTier: 3,
    maxLevel: 400,
    maxMasterLevel: 330,
    muHelper: true,
    masterTree: true,
    harmony: true,
    socket: true,
    luckyItems: true,
    gens: true,
    cashShop: true,
    pentagram: true,
    muun: true,
    gremoryCase: true,
    endgameAllowed: true,
  },
};

export const SEASON_FEATURE_LABELS = {
  en: {
    muHelper: 'Auto-Play',
    masterTree: 'Master Skill Tree',
    harmony: 'Harmony Options',
    socket: 'Socket Slots',
    pentagram: 'Pentagram',
    muun: 'Muun',
    gremoryCase: 'Gremory Case',
  },
  vi: {
    muHelper: 'Tự động đánh',
    masterTree: 'Bảng kỹ năng Master',
    harmony: 'Dòng Harmony',
    socket: 'Lỗ khảm Socket',
    pentagram: 'Ngũ hành',
    muun: 'Thú cưng Muun',
    gremoryCase: 'Hộp Gremory',
  },
} as const;

export function getSeasonCapabilities(season: ShippedSeasonId): Readonly<SeasonUiCapabilities> {
  return SEASON_CAPABILITIES[season];
}

export function isClassVisibleOnSeason(season: ShippedSeasonId, classCode: BaseClassCode): boolean {
  return SEASON_CAPABILITIES[season].playableClasses.includes(classCode);
}

export function isWingTierAllowedOnSeason(season: ShippedSeasonId, wingTier: number): boolean {
  if (!Number.isInteger(wingTier) || wingTier < 1) return false;
  return wingTier <= SEASON_CAPABILITIES[season].maxWingTier;
}

export function isEquipmentSlotVisibleOnSeason(
  season: ShippedSeasonId,
  slot: SeasonEquipmentSlot,
): boolean {
  const caps = SEASON_CAPABILITIES[season];
  if (slot === 'pentagram') return caps.pentagram;
  if (slot === 'muun') return caps.muun;
  return BASE_EQUIPMENT_SLOTS.includes(slot);
}

export function getVisibleEquipmentSlots(season: ShippedSeasonId): SeasonEquipmentSlot[] {
  const caps = SEASON_CAPABILITIES[season];
  const slots: SeasonEquipmentSlot[] = [...BASE_EQUIPMENT_SLOTS];
  if (caps.pentagram) slots.push('pentagram');
  if (caps.muun) slots.push('muun');
  return slots;
}

export function filterTooltipFeaturesForSeason(
  season: ShippedSeasonId,
  itemFeatures: readonly ItemTooltipFeature[],
): ItemTooltipFeature[] {
  const caps = SEASON_CAPABILITIES[season];
  return itemFeatures.filter((feature) => {
    if (feature === 'harmony') return caps.harmony;
    if (feature === 'socket') return caps.socket;
    if (feature === 'lucky') return caps.luckyItems;
    if (feature === 'pentagram') return caps.pentagram;
    if (feature === 'muun') return caps.muun;
    return true;
  });
}
