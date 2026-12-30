// 1.1.1 Client UX module (EN + VI, pure visual / read-only, zeroGameplayStatChange: true):
// 1. Smart +/- Gear Comparison Tooltip (including 2H vs Main+OffHand swap)
// 2. Live-Server-Config In-Game Drop Guide (isActive === true only, zero static wiki tables)
// 3. Cosmetic Transmog Wardrobe (preservesRealStats: true, PvP real-gear override)
// 4. Classic 0.97d Legendary +15 Transparent / Chrome-Alpha Effect (default OFF, keeps shadow/outline/nameplate)
// Zero deps, strict TS.

export type UxLocale = 'en' | 'vi';

// ---------- 1. Smart +/- Gear Comparison Tooltip ----------

export type GearCompareSlot =
  | 'helm'
  | 'armor'
  | 'pants'
  | 'gloves'
  | 'boots'
  | 'weaponMain'
  | 'weaponOff'
  | 'wings'
  | 'cape'
  | 'pendant'
  | 'ringLeft'
  | 'ringRight';

export interface GearStatsSnapshot {
  slot: GearCompareSlot;
  name: string;
  isTwoHanded?: boolean;
  minDamage?: number;
  maxDamage?: number;
  defense?: number;
  attackSpeed?: number;
  hp?: number;
  mp?: number;
}

export interface StatDeltaLine {
  stat: 'minDamage' | 'maxDamage' | 'defense' | 'attackSpeed' | 'hp' | 'mp';
  label: string;
  delta: number;
  formatted: string; // "+12", "-5", "0"
  polarity: 'upgrade' | 'downgrade' | 'neutral';
}

export interface GearComparisonResult {
  pureVisualOnly: true;
  zeroGameplayStatChange: true;
  replacesTwoSlots: boolean;
  comparedLabel: string;
  lines: StatDeltaLine[];
}

const STAT_LABELS: Readonly<Record<StatDeltaLine['stat'], { en: string; vi: string }>> =
  Object.freeze({
    minDamage: { en: 'Min Damage', vi: 'Sát thương tối thiểu' },
    maxDamage: { en: 'Max Damage', vi: 'Sát thương tối đa' },
    defense: { en: 'Defense', vi: 'Phòng thủ' },
    attackSpeed: { en: 'Attack Speed', vi: 'Tốc độ đánh' },
    hp: { en: 'Max HP', vi: 'Máu tối đa' },
    mp: { en: 'Max MP', vi: 'Mana tối đa' },
  });

const STAT_KEYS: readonly StatDeltaLine['stat'][] = [
  'minDamage',
  'maxDamage',
  'defense',
  'attackSpeed',
  'hp',
  'mp',
];

function num(value: number | undefined): number {
  return Number.isFinite(value) ? Math.trunc(value as number) : 0;
}

export function compareGearStats(
  hovered: GearStatsSnapshot,
  equippedMain: GearStatsSnapshot | null | undefined,
  equippedOff?: GearStatsSnapshot | null | undefined,
  locale: UxLocale = 'en',
): GearComparisonResult {
  const isVi = locale === 'vi';
  const replacesTwoSlots = Boolean(hovered.isTwoHanded && equippedOff);
  const baseline = {
    minDamage: num(equippedMain?.minDamage) + (replacesTwoSlots ? num(equippedOff?.minDamage) : 0),
    maxDamage: num(equippedMain?.maxDamage) + (replacesTwoSlots ? num(equippedOff?.maxDamage) : 0),
    defense: num(equippedMain?.defense) + (replacesTwoSlots ? num(equippedOff?.defense) : 0),
    attackSpeed: num(equippedMain?.attackSpeed) + (replacesTwoSlots ? num(equippedOff?.attackSpeed) : 0),
    hp: num(equippedMain?.hp) + (replacesTwoSlots ? num(equippedOff?.hp) : 0),
    mp: num(equippedMain?.mp) + (replacesTwoSlots ? num(equippedOff?.mp) : 0),
  };

  const lines: StatDeltaLine[] = [];
  for (const key of STAT_KEYS) {
    const hVal = num(hovered[key]);
    const bVal = baseline[key];
    if (hVal === 0 && bVal === 0) {
      continue;
    }
    const delta = hVal - bVal;
    const formatted = delta > 0 ? `+${delta}` : String(delta);
    const polarity = delta > 0 ? 'upgrade' : delta < 0 ? 'downgrade' : 'neutral';
    lines.push({
      stat: key,
      label: STAT_LABELS[key][locale],
      delta,
      formatted,
      polarity,
    });
  }

  let comparedLabel: string;
  if (!equippedMain && !replacesTwoSlots) {
    comparedLabel = isVi ? 'Ô trang bị trống' : 'Empty slot';
  } else if (replacesTwoSlots && equippedMain && equippedOff) {
    comparedLabel = isVi
      ? `So với ${equippedMain.name} + ${equippedOff.name}`
      : `vs ${equippedMain.name} + ${equippedOff.name}`;
  } else if (equippedMain) {
    comparedLabel = isVi ? `So với ${equippedMain.name}` : `vs ${equippedMain.name}`;
  } else {
    comparedLabel = isVi ? `So với ${equippedOff?.name ?? ''}` : `vs ${equippedOff?.name ?? ''}`;
  }

  return {
    pureVisualOnly: true,
    zeroGameplayStatChange: true,
    replacesTwoSlots,
    comparedLabel,
    lines,
  };
}

// ---------- 2. Live-Server-Config In-Game Drop Guide ----------

export interface LiveDropEntry {
  itemId: string;
  itemName: string;
  sourceMap: string;
  sourceMonsterOrEvent: string;
  dropRateText: string;
  isActive: boolean;
}

export interface DropGuideView {
  pureVisualOnly: true;
  zeroGameplayStatChange: true;
  query: string;
  entries: LiveDropEntry[];
  emptyMessage?: string;
}

function sanitizeSearchQuery(raw: string | undefined | null): string {
  if (typeof raw !== 'string') {
    return '';
  }
  const stripped = raw.replace(/<[^>]*>/g, '').trim().slice(0, 64);
  if (/github\.com|githubusercontent\.com|gitlab\.com/i.test(stripped)) {
    return '';
  }
  return stripped;
}

export function buildLiveDropGuide(
  liveEntries: readonly LiveDropEntry[] | null | undefined,
  rawQuery?: string | null,
  locale: UxLocale = 'en',
): DropGuideView {
  const query = sanitizeSearchQuery(rawQuery);
  const needle = query.toLowerCase();
  const activeOnly = Array.isArray(liveEntries)
    ? liveEntries.filter((entry) => entry && entry.isActive === true)
    : [];

  const filtered = needle
    ? activeOnly.filter(
        (e) =>
          e.itemName.toLowerCase().includes(needle) ||
          e.sourceMap.toLowerCase().includes(needle) ||
          e.sourceMonsterOrEvent.toLowerCase().includes(needle),
      )
    : activeOnly;

  const emptyMessage =
    filtered.length === 0
      ? locale === 'vi'
        ? 'Không tìm thấy nguồn rơi đang hoạt động.'
        : 'No active drop sources found.'
      : undefined;

  return {
    pureVisualOnly: true,
    zeroGameplayStatChange: true,
    query,
    entries: filtered,
    emptyMessage,
  };
}

// ---------- 3. Cosmetic Transmog Wardrobe ----------

export type TransmogSlot =
  | 'helm'
  | 'armor'
  | 'pants'
  | 'gloves'
  | 'boots'
  | 'weaponMain'
  | 'weaponOff'
  | 'wings'
  | 'cape';

export interface TransmogWardrobeState {
  readonly preservesRealStats: true;
  readonly zeroGameplayStatChange: true;
  readonly pvpRealGearOverride: boolean;
  readonly overridesBySlot: Readonly<Partial<Record<TransmogSlot, string>>>;
}

export function createTransmogWardrobe(
  pvpRealGearOverride = false,
): TransmogWardrobeState {
  return Object.freeze({
    preservesRealStats: true,
    zeroGameplayStatChange: true,
    pvpRealGearOverride,
    overridesBySlot: Object.freeze({}),
  });
}

export function setTransmogSlot(
  state: TransmogWardrobeState,
  slot: TransmogSlot,
  visualItemId: string | null,
): TransmogWardrobeState {
  const next: Partial<Record<TransmogSlot, string>> = { ...state.overridesBySlot };
  if (!visualItemId || visualItemId.trim().length === 0) {
    delete next[slot];
  } else {
    next[slot] = visualItemId.trim();
  }
  return Object.freeze({
    preservesRealStats: true,
    zeroGameplayStatChange: true,
    pvpRealGearOverride: state.pvpRealGearOverride,
    overridesBySlot: Object.freeze(next),
  });
}

export function resolveRenderedItemId(
  state: TransmogWardrobeState,
  slot: TransmogSlot,
  realItemId: string,
  inPvpMatch: boolean,
): string {
  if (inPvpMatch && state.pvpRealGearOverride) {
    return realItemId;
  }
  return state.overridesBySlot[slot] ?? realItemId;
}

// ---------- 4. Classic 0.97d Legendary +15 Transparent / Chrome-Alpha Effect ----------

export interface ClassicPlus15Config {
  enabled: boolean;
}

export interface ClassicPlus15RenderParams {
  enabled: boolean;
  activeOnItem: boolean;
  zeroGameplayStatChange: true;
  chromeAlpha: number;
  keepShadowVisible: true;
  keepOutlineVisible: true;
  keepNameplateVisible: true;
  label: string;
}

export const DEFAULT_CLASSIC_PLUS15_ENABLED = false;

export function resolveClassicPlus15Effect(
  config: ClassicPlus15Config | null | undefined,
  itemLevel: number,
  locale: UxLocale = 'en',
): ClassicPlus15RenderParams {
  const enabled = config?.enabled === true;
  const safeLevel = Number.isFinite(itemLevel) ? Math.trunc(itemLevel) : 0;
  const activeOnItem = enabled && safeLevel >= 15;

  return {
    enabled,
    activeOnItem,
    zeroGameplayStatChange: true,
    chromeAlpha: activeOnItem ? 0.42 : 1.0,
    keepShadowVisible: true,
    keepOutlineVisible: true,
    keepNameplateVisible: true,
    label:
      locale === 'vi'
        ? 'Hiệu ứng +15 Trong Suốt (Classic 0.97d)'
        : 'Classic 0.97d +15 Chrome-Alpha Effect',
  };
}
