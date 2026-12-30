// In-Game Events Table & Click-to-Set Custom Reminder model (EN/VI).
// Default OFF (events_table_reminders == false). Uses serverNowUtc clock-skew
// offset, Classic 0.97d filtering, localStorage persistence (<= 50 entries),
// exactly-once firing, chime mute respect, and opt-in Notification permission.
// Zero deps, strict TS.

export type EventsLocale = 'en' | 'vi';

export const EVENTS_TABLE_REMINDERS_SWITCH = 'events_table_reminders';
export const EVENT_REMINDERS_STORAGE_KEY = 'hnmo.eventReminders.v1';
export const MAX_EVENT_REMINDERS = 50;
export const REMINDER_PRESET_MINUTES: readonly number[] = [5, 10, 15, 30];

export interface TimetableEventEntry {
  eventId: string;
  nameEn: string;
  nameVi: string;
  nextStartUtc: string;
  classicEnabled: boolean;
  isOpenNow?: boolean;
}

export interface EventReminderRecord {
  id: string;
  eventId: string;
  eventNameEn: string;
  eventNameVi: string;
  eventStartUtc: string;
  leadMinutes: number;
  remindAtUtc: string;
  fired: boolean;
}

export interface DueReminderAlert {
  reminderId: string;
  eventId: string;
  title: string;
  message: string;
  playChime: boolean;
  showBrowserNotification: boolean;
}

export function computeServerClockOffsetMs(serverNowUtc: string, clientNowMs: number): number {
  const serverMs = Date.parse(serverNowUtc);
  if (!Number.isFinite(serverMs) || !Number.isFinite(clientNowMs)) return 0;
  return serverMs - clientNowMs;
}

export function formatCountdownMs(remainingMs: number): string {
  const safeSec = Math.max(0, Math.floor(remainingMs / 1000));
  const h = Math.floor(safeSec / 3600);
  const m = Math.floor((safeSec % 3600) / 60);
  const s = safeSec % 60;
  const pad = (n: number): string => String(n).padStart(2, '0');
  return h > 0 ? `${h}:${pad(m)}:${pad(s)}` : `${pad(m)}:${pad(s)}`;
}

export function buildEventsTableView(input: {
  switchEnabled: boolean;
  events: readonly TimetableEventEntry[];
  serverNowUtc: string;
  clientNowMs: number;
  seasonCode: string;
  locale: EventsLocale;
}) {
  const isVi = input.locale === 'vi';
  if (!input.switchEnabled) {
    return {
      visible: false,
      buttonRendered: false,
      hotkeyActive: false,
      title: isVi ? 'Lịch sự kiện' : 'Events',
      rows: [],
    };
  }

  const isClassic = input.seasonCode.toLowerCase() === 'classic';
  const offsetMs = computeServerClockOffsetMs(input.serverNowUtc, input.clientNowMs);
  const effectiveNowMs = input.clientNowMs + offsetMs;

  const rows = input.events
    .filter((ev) => (!isClassic || ev.classicEnabled === true))
    .map((ev) => {
      const startMs = Date.parse(ev.nextStartUtc);
      const remainingMs = Number.isFinite(startMs) ? Math.max(0, startMs - effectiveNowMs) : 0;
      return {
        eventId: ev.eventId,
        name: isVi ? ev.nameVi : ev.nameEn,
        nextStartUtc: ev.nextStartUtc,
        remainingMs,
        countdownText: ev.isOpenNow ? (isVi ? 'Đang mở' : 'Open now') : formatCountdownMs(remainingMs),
        isOpenNow: ev.isOpenNow === true,
      };
    })
    .sort((a, b) => (a.isOpenNow === b.isOpenNow ? a.remainingMs - b.remainingMs : a.isOpenNow ? -1 : 1));

  return {
    visible: true,
    buttonRendered: true,
    hotkeyActive: true,
    title: isVi ? 'Lịch sự kiện (F8)' : 'Events (F8)',
    rows,
  };
}

export function createEventReminder(
  event: TimetableEventEntry,
  leadMinutes: number,
): EventReminderRecord | null {
  const startMs = Date.parse(event.nextStartUtc);
  if (!Number.isFinite(startMs)) return null;
  const clampedLead = Math.min(120, Math.max(1, Math.trunc(leadMinutes)));
  const remindAtMs = startMs - clampedLead * 60_000;
  return {
    id: `${event.eventId}@${event.nextStartUtc}@${clampedLead}m`,
    eventId: event.eventId,
    eventNameEn: event.nameEn,
    eventNameVi: event.nameVi,
    eventStartUtc: event.nextStartUtc,
    leadMinutes: clampedLead,
    remindAtUtc: new Date(remindAtMs).toISOString(),
    fired: false,
  };
}

export function parseEventReminders(
  rawJson: string | null | undefined,
  nowMs: number,
): EventReminderRecord[] {
  if (typeof rawJson !== 'string' || rawJson.trim().length === 0) return [];
  let parsed: unknown;
  try {
    parsed = JSON.parse(rawJson);
  } catch {
    return [];
  }
  if (!Array.isArray(parsed)) return [];

  const out: EventReminderRecord[] = [];
  for (const item of parsed) {
    if (!item || typeof item !== 'object') continue;
    const r = item as Record<string, unknown>;
    if (
      typeof r.id !== 'string'
      || typeof r.eventId !== 'string'
      || typeof r.eventNameEn !== 'string'
      || typeof r.eventNameVi !== 'string'
      || typeof r.eventStartUtc !== 'string'
      || typeof r.remindAtUtc !== 'string'
      || typeof r.leadMinutes !== 'number'
      || !Number.isFinite(r.leadMinutes)
    ) {
      continue;
    }
    const startMs = Date.parse(r.eventStartUtc);
    if (!Number.isFinite(startMs) || startMs <= nowMs) continue; // prune expired
    out.push({
      id: r.id,
      eventId: r.eventId,
      eventNameEn: r.eventNameEn,
      eventNameVi: r.eventNameVi,
      eventStartUtc: r.eventStartUtc,
      leadMinutes: Math.min(120, Math.max(1, Math.trunc(r.leadMinutes))),
      remindAtUtc: r.remindAtUtc,
      fired: r.fired === true,
    });
    if (out.length >= MAX_EVENT_REMINDERS) break;
  }
  return out;
}

export function serializeEventReminders(reminders: readonly EventReminderRecord[]): string {
  return JSON.stringify(reminders.slice(0, MAX_EVENT_REMINDERS));
}

export function evaluateDueReminders(
  reminders: readonly EventReminderRecord[],
  effectiveNowMs: number,
  options: { audioMuted: boolean; notificationGranted: boolean; locale: EventsLocale },
): { updated: EventReminderRecord[]; alerts: DueReminderAlert[] } {
  const isVi = options.locale === 'vi';
  const updated: EventReminderRecord[] = [];
  const alerts: DueReminderAlert[] = [];

  for (const r of reminders) {
    const remindMs = Date.parse(r.remindAtUtc);
    const startMs = Date.parse(r.eventStartUtc);
    if (!r.fired && Number.isFinite(remindMs) && effectiveNowMs >= remindMs && Number.isFinite(startMs) && effectiveNowMs < startMs) {
      updated.push({ ...r, fired: true });
      const name = isVi ? r.eventNameVi : r.eventNameEn;
      alerts.push({
        reminderId: r.id,
        eventId: r.eventId,
        title: isVi ? `Sắp diễn ra: ${name}` : `Starting soon: ${name}`,
        message: isVi
          ? `${name} sẽ bắt đầu trong ${r.leadMinutes} phút.`
          : `${name} starts in ${r.leadMinutes} minutes.`,
        playChime: !options.audioMuted,
        showBrowserNotification: options.notificationGranted,
      });
    } else {
      updated.push({ ...r });
    }
  }

  return { updated, alerts };
}
