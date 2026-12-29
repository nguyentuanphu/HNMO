// Deterministic event countdown and boss-invasion notification queue (EN + VI)
// covering Blood Castle, Devil Square, Chaos Castle, Kalima, Crywolf, and
// Golden/Red Dragon invasions with anti-spam deduplication per (eventId, cycleKey, threshold).
// Zero deps, strict TS.

export type NotificationLocale = 'en' | 'vi';

export type QueueEventId =
  | 'bloodCastle'
  | 'devilSquare'
  | 'chaosCastle'
  | 'kalima'
  | 'crywolf'
  | 'goldenDragon'
  | 'redDragon';

export type AlertThreshold = '5m' | '1m' | 'open';

export interface ThresholdConfig {
  readonly id: AlertThreshold;
  readonly maxRemainingMs: number;
  readonly minutesLabel?: number;
}

export interface EventScheduleInput {
  eventId: string;
  cycleKey: string;
  startsAtMs: number;
  openWindowMs?: number;
}

export interface EventAlert {
  dedupeKey: string;
  eventId: QueueEventId;
  cycleKey: string;
  threshold: AlertThreshold;
  remainingMs: number;
  message: string;
}

export const DEFAULT_THRESHOLDS: readonly ThresholdConfig[] = Object.freeze([
  { id: 'open', maxRemainingMs: 0 },
  { id: '1m', maxRemainingMs: 60_000, minutesLabel: 1 },
  { id: '5m', maxRemainingMs: 5 * 60_000, minutesLabel: 5 },
]);

const EVENT_NAMES: Readonly<Record<QueueEventId, { en: string; vi: string }>> = Object.freeze({
  bloodCastle: { en: 'Blood Castle', vi: 'Blood Castle' },
  devilSquare: { en: 'Devil Square', vi: 'Devil Square' },
  chaosCastle: { en: 'Chaos Castle', vi: 'Chaos Castle' },
  kalima: { en: 'Kalima', vi: 'Kalima' },
  crywolf: { en: 'Crywolf', vi: 'Crywolf' },
  goldenDragon: { en: 'Golden Dragon Invasion', vi: 'Xâm lăng Rồng Vàng' },
  redDragon: { en: 'Red Dragon Invasion', vi: 'Xâm lăng Rồng Đỏ' },
});

function isKnownEventId(id: string): id is QueueEventId {
  return Object.prototype.hasOwnProperty.call(EVENT_NAMES, id);
}

export function formatEventAlertMessage(
  eventId: QueueEventId,
  threshold: AlertThreshold,
  locale: NotificationLocale,
  minutesOverride?: number,
): string {
  const name = EVENT_NAMES[eventId][locale];
  if (threshold === 'open') {
    return locale === 'vi' ? `${name} đang mở!` : `${name} is open now!`;
  }
  const mins = minutesOverride ?? (threshold === '1m' ? 1 : 5);
  return locale === 'vi' ? `${name} mở sau ${mins} phút` : `${name} opens in ${mins}m`;
}

export function makeDedupeKey(
  eventId: QueueEventId,
  cycleKey: string,
  threshold: AlertThreshold,
): string {
  return `${eventId}:${cycleKey}:${threshold}`;
}

export class EventCountdownQueue {
  private readonly seen = new Set<string>();
  private readonly thresholds: readonly ThresholdConfig[];

  constructor(thresholds: readonly ThresholdConfig[] = DEFAULT_THRESHOLDS) {
    // Sort ascending so tighter thresholds ('open', '1m') evaluate before wider ones ('5m').
    this.thresholds = [...thresholds].sort((a, b) => a.maxRemainingMs - b.maxRemainingMs);
  }

  public clear(): void {
    this.seen.clear();
  }

  public hasSent(eventId: QueueEventId, cycleKey: string, threshold: AlertThreshold): boolean {
    return this.seen.has(makeDedupeKey(eventId, cycleKey, threshold));
  }

  public poll(
    schedules: readonly EventScheduleInput[],
    nowMs: number,
    locale: NotificationLocale = 'en',
  ): EventAlert[] {
    if (!Number.isFinite(nowMs)) {
      return [];
    }

    const alerts: EventAlert[] = [];
    for (const entry of schedules) {
      if (!isKnownEventId(entry.eventId)) {
        continue;
      }
      if (!entry.cycleKey || !Number.isFinite(entry.startsAtMs)) {
        continue;
      }

      const openWindowMs = Math.max(0, Math.trunc(entry.openWindowMs ?? 5 * 60_000));
      const deltaMs = entry.startsAtMs - nowMs;

      // Ignore events whose open window already expired (stale / clock-skewed past entries).
      if (deltaMs < -openWindowMs) {
        continue;
      }

      const clampedRemaining = Math.max(0, deltaMs);
      const matched = this.thresholds.find((t) => clampedRemaining <= t.maxRemainingMs);
      if (!matched) {
        continue;
      }

      const key = makeDedupeKey(entry.eventId, entry.cycleKey, matched.id);
      if (this.seen.has(key)) {
        continue;
      }

      this.seen.add(key);
      alerts.push({
        dedupeKey: key,
        eventId: entry.eventId,
        cycleKey: entry.cycleKey,
        threshold: matched.id,
        remainingMs: clampedRemaining,
        message: formatEventAlertMessage(entry.eventId, matched.id, locale, matched.minutesLabel),
      });
    }

    return alerts.sort((a, b) => {
      if (a.remainingMs !== b.remainingMs) {
        return a.remainingMs - b.remainingMs;
      }
      return a.eventId.localeCompare(b.eventId);
    });
  }
}
