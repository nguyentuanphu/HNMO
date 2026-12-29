// Null-safe formatter for S9 Muun bag and Pentagram/Errtel payloads (EN + VI).
// Handles enabled: false and missing/undefined bag or errtels arrays without throwing.
// Zero deps, strict TS.

export type MuunLocale = 'en' | 'vi';
export type ElementalAffinity = 'fire' | 'water' | 'earth' | 'wind' | 'darkness';

export interface MuunEntryPayload {
  id?: string;
  name?: string;
  energy?: number;
  maxEnergy?: number;
  evo?: number;
  maxEvo?: number;
}

export interface MuunBagPayload {
  enabled?: boolean;
  bag?: readonly (MuunEntryPayload | null | undefined)[] | null;
}

export interface ErrtelEntryPayload {
  slot?: number;
  rank?: number;
  name?: string;
  element?: ElementalAffinity | string;
}

export interface PentagramPayload {
  enabled?: boolean;
  name?: string;
  element?: ElementalAffinity | string;
  errtels?: readonly (ErrtelEntryPayload | null | undefined)[] | null;
}

export interface FormattedMuunEntry {
  id: string;
  name: string;
  energyPercent: number;
  energyText: string;
  evoText: string;
}

export interface FormattedMuunBag {
  enabled: boolean;
  count: number;
  statusText: string;
  entries: FormattedMuunEntry[];
}

export interface FormattedErrtelEntry {
  slot: number;
  rank: number;
  name: string;
  elementBadge: string;
}

export interface FormattedPentagram {
  enabled: boolean;
  name: string;
  elementBadge: string;
  errtelCount: number;
  statusText: string;
  errtels: FormattedErrtelEntry[];
}

const ELEMENT_BADGES: Readonly<Record<ElementalAffinity, { en: string; vi: string }>> =
  Object.freeze({
    fire: { en: 'Fire', vi: 'Lửa' },
    water: { en: 'Water', vi: 'Nước' },
    earth: { en: 'Earth', vi: 'Đất' },
    wind: { en: 'Wind', vi: 'Gió' },
    darkness: { en: 'Darkness', vi: 'Bóng Tối' },
  });

export function formatElementBadge(
  element: ElementalAffinity | string | undefined | null,
  locale: MuunLocale,
): string {
  const key = (element ?? '').toLowerCase() as ElementalAffinity;
  const known = ELEMENT_BADGES[key];
  if (known) {
    return known[locale];
  }
  return locale === 'vi' ? 'Không rõ' : 'None';
}

function clampPercent(current: number | undefined, max: number | undefined): number {
  const cur = Number.isFinite(current) ? (current as number) : 0;
  const cap = Number.isFinite(max) ? (max as number) : 0;
  if (cap <= 0) {
    return 0;
  }
  return Math.min(100, Math.max(0, Math.round((cur / cap) * 100)));
}

function safeInt(value: number | undefined, fallback = 0): number {
  if (value === undefined || !Number.isFinite(value)) {
    return fallback;
  }
  return Math.max(0, Math.trunc(value));
}

export function formatMuunBag(
  payload: MuunBagPayload | null | undefined,
  locale: MuunLocale = 'en',
): FormattedMuunBag {
  const isVi = locale === 'vi';
  if (!payload || payload.enabled === false) {
    return {
      enabled: false,
      count: 0,
      statusText: isVi ? 'Hệ thống Muun đang tắt' : 'Muun system unavailable',
      entries: [],
    };
  }

  const rawList = Array.isArray(payload.bag) ? payload.bag : [];
  const entries: FormattedMuunEntry[] = rawList
    .filter((item): item is MuunEntryPayload => item !== null && item !== undefined)
    .map((item, idx) => {
      const energy = safeInt(item.energy);
      const maxEnergy = safeInt(item.maxEnergy, 100);
      const energyPercent = clampPercent(energy, maxEnergy);
      const evo = safeInt(item.evo);
      const maxEvo = Math.max(evo, safeInt(item.maxEvo, 5));
      return {
        id: (item.id ?? `muun-${idx + 1}`).trim(),
        name: (item.name ?? (isVi ? 'Muun chưa rõ' : 'Unknown Muun')).trim(),
        energyPercent,
        energyText: isVi ? `Năng lượng: ${energyPercent}%` : `Energy: ${energyPercent}%`,
        evoText: isVi ? `Tiến hóa: ${evo}/${maxEvo}` : `Evo: ${evo}/${maxEvo}`,
      };
    });

  return {
    enabled: true,
    count: entries.length,
    statusText:
      entries.length === 0
        ? isVi
          ? 'Kho Muun trống'
          : 'Muun bag is empty'
        : isVi
          ? `Muun: ${entries.length}`
          : `Muun: ${entries.length}`,
    entries,
  };
}

export function formatPentagram(
  payload: PentagramPayload | null | undefined,
  locale: MuunLocale = 'en',
): FormattedPentagram {
  const isVi = locale === 'vi';
  if (!payload || payload.enabled === false) {
    return {
      enabled: false,
      name: '',
      elementBadge: formatElementBadge(undefined, locale),
      errtelCount: 0,
      statusText: isVi ? 'Hệ thống Pentagram đang tắt' : 'Pentagram system unavailable',
      errtels: [],
    };
  }

  const rawErrtels = Array.isArray(payload.errtels) ? payload.errtels : [];
  const errtels: FormattedErrtelEntry[] = rawErrtels
    .filter((item): item is ErrtelEntryPayload => item !== null && item !== undefined)
    .map((item, idx) => ({
      slot: safeInt(item.slot, idx + 1),
      rank: Math.min(5, Math.max(1, safeInt(item.rank, 1))),
      name: (item.name ?? (isVi ? 'Errtel trống' : 'Errtel')).trim(),
      elementBadge: formatElementBadge(item.element ?? payload.element, locale),
    }));

  const elementBadge = formatElementBadge(payload.element, locale);
  const name = (payload.name ?? (isVi ? 'Chưa trang bị Pentagram' : 'No Pentagram equipped')).trim();
  const statusText = isVi
    ? `${name} · ${elementBadge} · ${errtels.length} Errtel`
    : `${name} · ${elementBadge} · ${errtels.length} Errtel`;

  return {
    enabled: true,
    name,
    elementBadge,
    errtelCount: errtels.length,
    statusText,
    errtels,
  };
}
