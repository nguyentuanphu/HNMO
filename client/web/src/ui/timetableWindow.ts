// HNMO Event & Boss Timetable window (H key, touch "more" menu, and (i) guide button).
// Displays events, invasions (Golden, Red Dragon, White Wizard, Rabbits, Snowmen, Find the GM),
// and world bosses with Sydney + player local times, countdown, map, and drops.

import { currentLanguage } from '../i18n.js';
import { getHostTimeZone } from '../hostTimeZone.js';
import { read, type PacketValues } from '../net/packets.js';
import {
  EVENT_REMINDERS_STORAGE_KEY,
  MAX_EVENT_REMINDERS,
  REMINDER_PRESET_MINUTES,
  createEventReminder,
  evaluateDueReminders,
  parseEventReminders,
  reconcileRemindersWithTimetable,
  serializeEventReminders,
  type DueReminderAlert,
  type EventReminderRecord,
} from './eventsTimetableModal.js';
import { currentSeason } from '../dataRoot.js';
import { HnmoModalPanel } from './hnmoPanel.js';
import { loadingLine, refusedInArena } from './serverAnswer.js';

export interface TimetableEntryState {
  id: string;
  category: 'event' | 'invasion' | 'boss' | 'custom';
  nameEn: string;
  nameVi: string;
  mapsEn: string;
  mapsVi: string;
  dropsEn: string;
  dropsVi: string;
  schedule: string;
  durationMin: number;
  active: boolean;
  nextStart: number | null;
  endsAt: number | null;
}

export interface FindGmWinnerState {
  name: string;
  map: string;
  coins: number;
  coinType: string;
  zen: number;
  at: number;
}

export interface TimetableStatePayload {
  v: number;
  off?: boolean;
  now: number;
  timeZone: string;
  entries: TimetableEntryState[];
  findGmWinners?: FindGmWinnerState[];
}

export interface TimetableWindowOptions {
  send: (name: string, fields: PacketValues) => void;
  onOpenAlerts?: () => void;
  isAudioMuted?: () => boolean;
  onReminderAlert?: (alert: DueReminderAlert) => void;
}

const ACTION_REQUEST = 1;

function L(en: string, vi: string): string {
  return currentLanguage() === 'vi' ? vi : en;
}

function locale(): string {
  return currentLanguage() === 'vi' ? 'vi-VN' : 'en-AU';
}

function formatClock(atMs: number, timeZone?: string): string {
  return new Intl.DateTimeFormat(locale(), {
    weekday: 'short',
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
    ...(timeZone ? { timeZone } : {}),
  }).format(atMs);
}

function formatCountdown(nowMs: number, targetMs: number): string {
  const sec = Math.max(0, Math.round((targetMs - nowMs) / 1000));
  const h = Math.floor(sec / 3600);
  const m = Math.floor((sec % 3600) / 60);
  if (h > 0) return L(`${h}h ${m}m`, `${h}g ${m}p`);
  return `${m}:${String(sec % 60).padStart(2, '0')}`;
}

function el<K extends keyof HTMLElementTagNameMap>(
  tag: K,
  text?: string,
  className?: string,
): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

export class TimetableWindow {
  private readonly panel: HnmoModalPanel;
  private state: TimetableStatePayload | null = null;
  private filter: 'all' | 'event' | 'invasion' | 'boss' = 'all';
  private skew = 0;
  private timer: number | null = null;
  private reminderTimer: number | null = null;
  private pendingRequests = 0;
  private reminders: EventReminderRecord[] = [];

  constructor(private readonly options: TimetableWindowOptions) {
    this.panel = new HnmoModalPanel('hnmoTimetable', '', () => this.render());
    this.panel.onClose(() => {
      if (this.timer !== null) {
        window.clearInterval(this.timer);
        this.timer = null;
      }
    });
  }

  get isOpen(): boolean {
    return this.panel.isOpen;
  }

  /** Number of in-flight server timetable requests awaiting a response. */
  get pending(): number {
    return this.pendingRequests;
  }

  start(): void {
    this.loadReminders();
    if (refusedInArena(true)) return;
    this.request();
    if (this.reminderTimer === null) {
      this.reminderTimer = window.setInterval(() => this.checkDueReminders(), 5000);
    }
  }

  private loadReminders(): void {
    try {
      const raw = window.localStorage?.getItem(EVENT_REMINDERS_STORAGE_KEY);
      // Do not prune by local clock before the first server answer arrives.
      this.reminders = parseEventReminders(raw);
    } catch {
      this.reminders = [];
    }
  }

  private saveReminders(): void {
    try {
      window.localStorage?.setItem(EVENT_REMINDERS_STORAGE_KEY, serializeEventReminders(this.reminders));
    } catch {
      // Ignore storage quota or private-mode restrictions.
    }
  }

  private toggleReminder(entry: TimetableEntryState, leadMinutes: number): void {
    if (!entry.nextStart) return;
    const nowMs = Date.now() + this.skew;
    if (entry.nextStart - nowMs <= leadMinutes * 60_000) return;
    const season = currentSeason();
    const nextStartUtc = new Date(entry.nextStart).toISOString();
    const record = createEventReminder(
      {
        eventId: entry.id,
        nameEn: entry.nameEn,
        nameVi: entry.nameVi,
        nextStartUtc,
        classicEnabled: true,
        isOpenNow: entry.active,
      },
      leadMinutes,
      season,
    );
    if (!record) return;
    const existingIdx = this.reminders.findIndex((r) => r.id === record.id);
    if (existingIdx >= 0) {
      this.reminders.splice(existingIdx, 1);
    } else {
      if (this.reminders.length >= MAX_EVENT_REMINDERS) {
        this.reminders.shift();
      }
      this.reminders.push(record);
      if (typeof Notification !== 'undefined' && Notification.permission === 'default') {
        void Notification.requestPermission().catch(() => undefined);
      }
    }
    this.saveReminders();
    this.render();
  }

  private reconcileWithState(): void {
    if (!this.state) return;
    const nowMs = Date.now() + this.skew;
    const season = currentSeason();
    const reconciled = reconcileRemindersWithTimetable(this.reminders, {
      seasonCode: season,
      off: this.state.off === true,
      entries: (this.state.entries ?? []).map((e) => ({
        eventId: e.id,
        active: e.active,
        nextStartUtc: e.nextStart ? new Date(e.nextStart).toISOString() : null,
      })),
      effectiveNowMs: nowMs,
    });
    if (JSON.stringify(reconciled) !== JSON.stringify(this.reminders)) {
      this.reminders = reconciled;
      this.saveReminders();
    }
  }

  private checkDueReminders(): void {
    // Wait for first server answer so server clock skew and cancelled/moved events are known.
    if (!this.state || this.state.off === true || refusedInArena(true)) return;
    if (this.reminders.length === 0) return;
    this.reconcileWithState();
    const nowMs = Date.now() + this.skew;
    const season = currentSeason();
    const lang = currentLanguage() === 'vi' ? 'vi' : 'en';
    const notificationGranted = typeof Notification !== 'undefined' && Notification.permission === 'granted';
    const { updated, alerts } = evaluateDueReminders(this.reminders, nowMs, {
      audioMuted: this.options.isAudioMuted?.() ?? false,
      notificationGranted,
      locale: lang,
      seasonCode: season,
    });
    const pruned = updated.filter((r) => {
      if (r.seasonCode && r.seasonCode !== season) return true;
      const startMs = Date.parse(r.eventStartUtc);
      return Number.isFinite(startMs) && startMs > nowMs;
    });
    if (alerts.length > 0 || pruned.length !== this.reminders.length) {
      this.reminders = pruned;
      this.saveReminders();
    }
    for (const alert of alerts) {
      this.options.onReminderAlert?.(alert);
      if (alert.showBrowserNotification && typeof Notification !== 'undefined') {
        try {
          new Notification(alert.title, { body: alert.message });
        } catch {
          // Ignore environments blocking Notification constructor.
        }
      }
    }
  }

  request(): void {
    this.pendingRequests++;
    this.options.send('HnmoTimetableCommand', { Action: ACTION_REQUEST, Argument: '' });
  }

  open(): void {
    if (refusedInArena()) return;
    this.panel.open();
    this.request();
    this.render();
    if (this.timer === null) {
      this.timer = window.setInterval(() => {
        if (this.panel.isOpen) this.render();
      }, 1000);
    }
  }

  close(): void {
    this.panel.close();
  }

  toggle(): void {
    if (this.panel.isOpen) this.close();
    else this.open();
  }

  handle(bytes: Uint8Array): boolean {
    if (bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x33) return false;
    if (this.pendingRequests > 0) this.pendingRequests--;
    const { Json } = read<{ Json: string }>('ServerToClient', 'HnmoTimetableState', bytes);
    if (!Json) return true;
    try {
      const parsed = JSON.parse(Json) as TimetableStatePayload;
      if (typeof parsed !== 'object' || parsed === null) return true;
      this.state = parsed;
      if (typeof parsed.now === 'number') {
        this.skew = parsed.now - Date.now();
      }
      this.checkDueReminders();
      if (this.panel.isOpen) this.render();
    } catch {
      // Ignore malformed JSON.
    }
    return true;
  }

  render(): void {
    this.panel.setTitle(L('Event & Boss Timetable (H)', 'Lịch sự kiện & Boss (H)'));
    const body = this.panel.body;
    body.replaceChildren();

    const s = this.state;
    if (!s) {
      body.append(loadingLine(el('p', L('Loading timetable...', 'Đang tải lịch...'), 'hnmo-muted')));
      return;
    }

    if (s.off) {
      body.append(
        el(
          'p',
          L(
            'Event & Boss Timetable is not enabled by the host.',
            'Host chưa mở lịch sự kiện.',
          ),
          'hnmo-muted',
        ),
      );
      return;
    }

    const nowMs = Date.now() + this.skew;
    const localTz = Intl.DateTimeFormat().resolvedOptions().timeZone;
    const hostTz = s.timeZone || getHostTimeZone();
    body.append(
      el(
        'div',
        L(
          `Times show Sydney time (${hostTz}) and your local time (${localTz}).`,
          `Hiển thị giờ Sydney (${hostTz}) và giờ thiết bị của bạn (${localTz}).`,
        ),
        'hnmo-muted',
      ),
    );

    const tabs = el('div');
    tabs.style.display = 'flex';
    tabs.style.flexWrap = 'wrap';
    tabs.style.gap = '6px';
    const categories: { key: 'all' | 'event' | 'invasion' | 'boss'; label: string }[] = [
      { key: 'all', label: L('All', 'Tất cả') },
      { key: 'event', label: L('Events', 'Sự kiện') },
      { key: 'invasion', label: L('Invasions', 'Xâm lăng') },
      { key: 'boss', label: L('Bosses', 'Boss') },
    ];
    for (const cat of categories) {
      const btn = el('button', cat.label, cat.key === this.filter ? 'hnmo-btn hnmo-btn-primary' : 'hnmo-btn');
      btn.type = 'button';
      btn.addEventListener('click', () => {
        this.filter = cat.key;
        this.render();
      });
      tabs.append(btn);
    }
    if (this.options.onOpenAlerts) {
      const alertsBtn = el('button', L('Browser Alerts', 'Thông Báo'), 'hnmo-btn');
      alertsBtn.type = 'button';
      alertsBtn.style.marginLeft = 'auto';
      alertsBtn.addEventListener('click', () => this.options.onOpenAlerts?.());
      tabs.append(alertsBtn);
    }
    const refreshBtn = el('button', L('Refresh', 'Làm mới'), 'hnmo-btn');
    refreshBtn.type = 'button';
    if (!this.options.onOpenAlerts) refreshBtn.style.marginLeft = 'auto';
    refreshBtn.addEventListener('click', () => this.request());
    tabs.append(refreshBtn);
    body.append(tabs);

    const filtered = (s.entries ?? []).filter((e) => this.filter === 'all' || e.category === this.filter);
    if (!filtered.length) {
      body.append(el('p', L('No scheduled events in this category.', 'Không có sự kiện nào trong mục này.'), 'hnmo-muted'));
    }

    for (const entry of filtered) {
      const card = el('div', undefined, 'hnmo-card');
      const header = el('div');
      header.style.display = 'flex';
      header.style.justifyContent = 'space-between';
      header.style.gap = '8px';

      const title = el('strong', L(entry.nameEn, entry.nameVi));
      const badge = entry.active
        ? el(
            'span',
            entry.endsAt
              ? L(`ACTIVE · ${formatCountdown(nowMs, entry.endsAt)} left`, `ĐANG CHẠY · còn ${formatCountdown(nowMs, entry.endsAt)}`)
              : L('ACTIVE NOW', 'ĐANG DIỄN RA'),
            'hnmo-ok',
          )
        : entry.nextStart
          ? el('span', `${L('In', 'Còn')} ${formatCountdown(nowMs, entry.nextStart)}`, 'hnmo-warn')
          : el('span', '—', 'hnmo-muted');

      header.append(title, badge);
      card.append(header);

      if (entry.nextStart) {
        const sydneyStr = formatClock(entry.nextStart, hostTz);
        const localStr = formatClock(entry.nextStart);
        card.append(
          el(
            'div',
            `${L('Next', 'Lần tới')}: ${sydneyStr} (${L('Sydney', 'Sydney')}) · ${localStr} (${L('Yours', 'Máy bạn')})`,
          ),
        );
      }

      card.append(el('div', `${L('Map', 'Bản đồ')}: ${L(entry.mapsEn, entry.mapsVi)}`, 'hnmo-muted'));
      if (entry.dropsEn || entry.dropsVi) {
        card.append(el('div', `${L('Drops', 'Rơi đồ')}: ${L(entry.dropsEn, entry.dropsVi)}`));
      }
      if (entry.schedule) {
        card.append(el('div', `${L('Daily schedule (Sydney)', 'Lịch hàng ngày (Sydney)')}: ${entry.schedule}`, 'hnmo-muted'));
      }

      if (!entry.active && entry.nextStart) {
        const msLeft = entry.nextStart - (Date.now() + this.skew);
        const eligiblePresets = REMINDER_PRESET_MINUTES.filter((mins) => msLeft > mins * 60_000);
        if (eligiblePresets.length > 0) {
          const nextStartUtc = new Date(entry.nextStart).toISOString();
          const season = currentSeason();
          const remindRow = el('div');
          Object.assign(remindRow.style, {
            display: 'flex',
            flexWrap: 'wrap',
            alignItems: 'center',
            gap: '4px',
            marginTop: '6px',
            maxWidth: '100%',
            boxSizing: 'border-box',
          });
          remindRow.append(el('span', L('Remind:', 'Nhắc:'), 'hnmo-muted'));
          for (const mins of eligiblePresets) {
            const expectedId = `${season}:${entry.id}@${nextStartUtc}@${mins}m`;
            const armed = this.reminders.some((r) => r.id === expectedId && !r.fired);
            const btn = el(
              'button',
              L(`${mins}m`, `${mins}p`),
              armed ? 'hnmo-btn hnmo-btn-primary' : 'hnmo-btn',
            );
            btn.type = 'button';
            btn.style.flex = '0 0 auto';
            btn.setAttribute('aria-pressed', armed ? 'true' : 'false');
            btn.addEventListener('click', () => this.toggleReminder(entry, mins));
            remindRow.append(btn);
          }
          card.append(remindRow);
        }
      }

      body.append(card);
    }

    if (s.findGmWinners && s.findGmWinners.length > 0) {
      const winnersCard = el('div', undefined, 'hnmo-card');
      winnersCard.append(el('strong', L('Recent Find the GM winners', 'Người thắng Truy tìm GM gần đây')));
      for (const w of s.findGmWinners.slice(0, 5)) {
        winnersCard.append(
          el(
            'div',
            `${w.name} — ${w.map} (${formatClock(w.at, hostTz)})`,
            'hnmo-muted',
          ),
        );
      }
      body.append(winnersCard);
    }
  }
}
