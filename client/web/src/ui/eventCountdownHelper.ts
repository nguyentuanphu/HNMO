// Deterministic event-countdown formatter with server-vs-client clock offset,
// open-window badges, and season-appropriate filtering (EN + VI).
// Zero deps, strict TS.

export type EventSeason = 'classic' | 's6.3' | 's9';
export type EventLocale = 'en' | 'vi';

export interface ScheduledEventDef {
  readonly id:
    | 'bloodCastle'
    | 'devilSquare'
    | 'chaosCastle'
    | 'illusionTemple'
    | 'worldBoss'
    | 'darkElf412';
  readonly nameEn: string;
  readonly nameVi: string;
  readonly minSeason: EventSeason;
  readonly intervalMs: number;
  readonly offsetMs: number;
  readonly openWindowMs: number;
}

export interface EventCountdownEntry {
  id: ScheduledEventDef['id'];
  name: string;
  isOpen: boolean;
  remainingMs: number;
  badgeText: string;
  nextStartServerMs: number;
}

const HOUR_MS = 60 * 60 * 1000;
const MINUTE_MS = 60 * 1000;

const SEASON_RANK: Readonly<Record<EventSeason, number>> = Object.freeze({
  classic: 0,
  's6.3': 1,
  s9: 2,
});

export const SCHEDULED_EVENTS: readonly ScheduledEventDef[] = Object.freeze([
  {
    id: 'bloodCastle',
    nameEn: 'Blood Castle',
    nameVi: 'Lâu Đài Máu',
    minSeason: 'classic',
    intervalMs: 2 * HOUR_MS,
    offsetMs: 0,
    openWindowMs: 5 * MINUTE_MS,
  },
  {
    id: 'devilSquare',
    nameEn: 'Devil Square',
    nameVi: 'Quảng Trường Quỷ',
    minSeason: 'classic',
    intervalMs: 2 * HOUR_MS,
    offsetMs: 30 * MINUTE_MS,
    openWindowMs: 5 * MINUTE_MS,
  },
  {
    id: 'chaosCastle',
    nameEn: 'Chaos Castle',
    nameVi: 'Lâu Đài Hỗn Nguyên',
    minSeason: 'classic',
    intervalMs: 2 * HOUR_MS,
    offsetMs: 60 * MINUTE_MS,
    openWindowMs: 5 * MINUTE_MS,
  },
  {
    id: 'illusionTemple',
    nameEn: 'Illusion Temple',
    nameVi: 'Đền Ảo Ảnh',
    minSeason: 's6.3',
    intervalMs: 2 * HOUR_MS,
    offsetMs: 90 * MINUTE_MS,
    openWindowMs: 5 * MINUTE_MS,
  },
  {
    id: 'worldBoss',
    nameEn: 'World Boss',
    nameVi: 'Trùm Thế Giới',
    minSeason: 's6.3',
    intervalMs: 4 * HOUR_MS,
    offsetMs: 15 * MINUTE_MS,
    openWindowMs: 10 * MINUTE_MS,
  },
  {
    id: 'darkElf412',
    nameEn: 'Dark Elf (412)',
    nameVi: 'Dark Elf (412)',
    minSeason: 's9',
    intervalMs: 3 * HOUR_MS,
    offsetMs: 0,
    openWindowMs: 10 * MINUTE_MS,
  },
]);

export function computeServerNowMs(clientNowMs: number, serverOffsetMs: number): number {
  const base = Number.isFinite(clientNowMs) ? clientNowMs : 0;
  const offset = Number.isFinite(serverOffsetMs) ? serverOffsetMs : 0;
  return base + offset;
}

export function formatCountdownDuration(ms: number): string {
  const totalSec = Math.max(0, Math.ceil(ms / 1000));
  const hours = Math.floor(totalSec / 3600);
  const minutes = Math.floor((totalSec % 3600) / 60);
  const seconds = totalSec % 60;
  const pad = (n: number) => String(n).padStart(2, '0');
  if (hours > 0) {
    return `${pad(hours)}:${pad(minutes)}:${pad(seconds)}`;
  }
  return `${pad(minutes)}:${pad(seconds)}`;
}

export function getUpcomingEvents(
  clientNowMs: number,
  serverOffsetMs: number,
  season: EventSeason,
  locale: EventLocale,
): EventCountdownEntry[] {
  const serverNow = computeServerNowMs(clientNowMs, serverOffsetMs);
  const isVi = locale === 'vi';

  const entries = SCHEDULED_EVENTS.filter(
    (ev) => SEASON_RANK[season] >= SEASON_RANK[ev.minSeason],
  ).map((ev): EventCountdownEntry => {
    const shifted = serverNow - ev.offsetMs;
    const mod = ((shifted % ev.intervalMs) + ev.intervalMs) % ev.intervalMs;
    const isOpen = mod < ev.openWindowMs;
    const remainingMs = isOpen ? ev.openWindowMs - mod : ev.intervalMs - mod;
    const nextStartServerMs = isOpen ? serverNow - mod : serverNow + remainingMs;
    const badgeText = isOpen
      ? isVi
        ? 'Đang mở'
        : 'Open now'
      : formatCountdownDuration(remainingMs);

    return {
      id: ev.id,
      name: isVi ? ev.nameVi : ev.nameEn,
      isOpen,
      remainingMs,
      badgeText,
      nextStartServerMs,
    };
  });

  return entries.sort((a, b) => {
    if (a.isOpen !== b.isOpen) {
      return a.isOpen ? -1 : 1;
    }
    return a.remainingMs - b.remainingMs;
  });
}
