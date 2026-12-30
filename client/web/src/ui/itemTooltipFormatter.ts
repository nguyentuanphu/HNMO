// Deterministic item-tooltip option and color-tier formatter (EN + VI)
// covering +0..+15, Luck, Skill, Excellent (<=6), Ancient, Harmony, Level 380,
// Socket slots (1..5), and S9 Pentagram/Errtel elements (hidden on Classic/S6.3).

export type TooltipLocale = 'en' | 'vi';

export type RealmSeason = 'classic' | 's6.3' | 's9';

export type TooltipTier =
  | 'normal'
  | 'magic'
  | 'rare'
  | 'excellent'
  | 'ancient'
  | 'harmony'
  | 'level380'
  | 'socket'
  | 'elemental';

export const TIER_COLORS: Readonly<Record<TooltipTier, string>> = Object.freeze({
  normal: '#e6e6e6',
  magic: '#6ea8ff',
  rare: '#ffd452',
  excellent: '#4ce07a',
  ancient: '#45d9c8',
  harmony: '#f5b942',
  level380: '#ff96c8',
  socket: '#b58cff',
  elemental: '#ff7043',
});

export type ElementType = 'fire' | 'water' | 'earth' | 'wind' | 'darkness';

export interface SocketSlotOption {
  filled: boolean;
  labelEn?: string;
  labelVi?: string;
}

export interface ErrtelOption {
  rank: number;
  labelEn: string;
  labelVi: string;
}

export interface TooltipOptionInput {
  nameEn: string;
  nameVi: string;
  level: number;
  season: RealmSeason;
  luck?: boolean;
  skill?: boolean;
  excellentOptions?: readonly { en: string; vi: string }[];
  ancientSet?: { nameEn: string; nameVi: string; bonusEn?: string; bonusVi?: string };
  harmonyOption?: { en: string; vi: string };
  level380Options?: readonly { en: string; vi: string }[];
  socketSlots?: readonly SocketSlotOption[];
  pentagramElement?: ElementType;
  errtels?: readonly ErrtelOption[];
}

export interface TooltipLine {
  kind:
    | 'title'
    | 'luck'
    | 'skill'
    | 'excellent'
    | 'ancient'
    | 'harmony'
    | 'level380'
    | 'socket'
    | 'pentagram'
    | 'errtel';
  tier: TooltipTier;
  color: string;
  text: string;
}

export interface FormattedTooltip {
  title: string;
  tier: TooltipTier;
  color: string;
  lines: TooltipLine[];
}

const MAX_ITEM_LEVEL = 15;
const MAX_EXCELLENT_OPTIONS = 6;
const MAX_SOCKET_SLOTS = 5;

const ELEMENT_LABELS: Readonly<Record<ElementType, { en: string; vi: string }>> = Object.freeze({
  fire: { en: 'Fire', vi: 'Lửa' },
  water: { en: 'Water', vi: 'Nước' },
  earth: { en: 'Earth', vi: 'Đất' },
  wind: { en: 'Wind', vi: 'Gió' },
  darkness: { en: 'Darkness', vi: 'Bóng Tối' },
});

function clampInt(value: number, min: number, max: number): number {
  if (!Number.isFinite(value)) {
    return min;
  }
  return Math.min(max, Math.max(min, Math.trunc(value)));
}

function isS9Season(season: RealmSeason): boolean {
  return season === 's9';
}

function resolveItemTier(input: TooltipOptionInput, level: number): TooltipTier {
  if (isS9Season(input.season) && (input.pentagramElement || (input.errtels?.length ?? 0) > 0)) {
    return 'elemental';
  }
  if (input.ancientSet) {
    return 'ancient';
  }
  if ((input.excellentOptions?.length ?? 0) > 0) {
    return 'excellent';
  }
  if ((input.socketSlots?.length ?? 0) > 0) {
    return 'socket';
  }
  if ((input.level380Options?.length ?? 0) > 0) {
    return 'level380';
  }
  if (level >= 10) {
    return 'rare';
  }
  if (level >= 7 || input.luck || input.skill) {
    return 'magic';
  }
  return 'normal';
}

export function formatItemTooltip(
  input: TooltipOptionInput,
  locale: TooltipLocale,
): FormattedTooltip {
  const isVi = locale === 'vi';
  const level = clampInt(input.level, 0, MAX_ITEM_LEVEL);
  const baseName = (isVi ? input.nameVi : input.nameEn).trim();
  const title = level > 0 ? `${baseName} +${level}` : baseName;
  const tier = resolveItemTier(input, level);
  const color = TIER_COLORS[tier];
  const lines: TooltipLine[] = [{ kind: 'title', tier, color, text: title }];

  if (input.skill) {
    lines.push({
      kind: 'skill',
      tier: 'magic',
      color: TIER_COLORS.magic,
      text: isVi ? 'Kỹ năng (Skill)' : 'Skill',
    });
  }

  if (input.luck) {
    lines.push({
      kind: 'luck',
      tier: 'magic',
      color: TIER_COLORS.magic,
      text: isVi ? 'May mắn (tỉ lệ ép +25%, chí mạng +5%)' : 'Luck (success +25%, critical +5%)',
    });
  }

  if (input.excellentOptions && input.excellentOptions.length > 0) {
    const capped = input.excellentOptions.slice(0, MAX_EXCELLENT_OPTIONS);
    for (const opt of capped) {
      lines.push({
        kind: 'excellent',
        tier: 'excellent',
        color: TIER_COLORS.excellent,
        text: (isVi ? opt.vi : opt.en).trim(),
      });
    }
  }

  if (input.ancientSet) {
    const setName = (isVi ? input.ancientSet.nameVi : input.ancientSet.nameEn).trim();
    const bonus = isVi ? input.ancientSet.bonusVi : input.ancientSet.bonusEn;
    lines.push({
      kind: 'ancient',
      tier: 'ancient',
      color: TIER_COLORS.ancient,
      text: bonus
        ? isVi
          ? `Bộ Cổ Đại: ${setName} (${bonus.trim()})`
          : `Ancient Set: ${setName} (${bonus.trim()})`
        : isVi
          ? `Bộ Cổ Đại: ${setName}`
          : `Ancient Set: ${setName}`,
    });
  }

  if (input.harmonyOption) {
    const text = (isVi ? input.harmonyOption.vi : input.harmonyOption.en).trim();
    lines.push({
      kind: 'harmony',
      tier: 'harmony',
      color: TIER_COLORS.harmony,
      text: isVi ? `Đá Tạo Hóa: ${text}` : `Harmony: ${text}`,
    });
  }

  if (input.level380Options && input.level380Options.length > 0) {
    for (const opt of input.level380Options) {
      const text = (isVi ? opt.vi : opt.en).trim();
      lines.push({
        kind: 'level380',
        tier: 'level380',
        color: TIER_COLORS.level380,
        text: isVi ? `Cấp 380: ${text}` : `Lv.380: ${text}`,
      });
    }
  }

  if (input.socketSlots && input.socketSlots.length > 0) {
    const slots = input.socketSlots.slice(0, MAX_SOCKET_SLOTS);
    slots.forEach((slot, index) => {
      const slotNo = index + 1;
      const content = slot.filled
        ? (isVi ? slot.labelVi ?? slot.labelEn : slot.labelEn ?? slot.labelVi)?.trim() ||
          (isVi ? 'Đã khảm' : 'Seeded')
        : isVi
          ? 'Trống'
          : 'Empty';
      lines.push({
        kind: 'socket',
        tier: 'socket',
        color: TIER_COLORS.socket,
        text: isVi ? `Lỗ Socket ${slotNo}: ${content}` : `Socket ${slotNo}: ${content}`,
      });
    });
  }

  if (isS9Season(input.season)) {
    if (input.pentagramElement) {
      const el = ELEMENT_LABELS[input.pentagramElement];
      lines.push({
        kind: 'pentagram',
        tier: 'elemental',
        color: TIER_COLORS.elemental,
        text: isVi ? `Nguyên tố Pentagram: ${el.vi}` : `Pentagram Element: ${el.en}`,
      });
    }
    if (input.errtels && input.errtels.length > 0) {
      for (const errtel of input.errtels) {
        const rank = clampInt(errtel.rank, 1, 5);
        const label = (isVi ? errtel.labelVi : errtel.labelEn).trim();
        lines.push({
          kind: 'errtel',
          tier: 'elemental',
          color: TIER_COLORS.elemental,
          text: isVi ? `Errtel Hạng ${rank}: ${label}` : `Errtel Rank ${rank}: ${label}`,
        });
      }
    }
  }

  return { title, tier, color, lines };
}
