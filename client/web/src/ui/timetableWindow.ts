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
import { loadMiniMapData } from '../game/miniMapData.js';
import { fetchLiveEventRooms, liveEventEndMessage, matchEventRoom, type EventRoomSummary } from '../live/spectatorLink.js';
import { HnmoModalPanel } from './hnmoPanel.js';
import { mountLiveWatch } from './liveWatch.js';
import {
  buildLiveMapDots,
  fetchLiveEventStream,
  formatLiveEventName,
  formatLiveEventState,
  LIVE_EVENT_REFRESH_MS,
  type LiveEventSnapshotDto,
  type LiveEventStreamPayload,
} from './liveEventsWatchClient.js';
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
  ownCharacterName?: () => string | null;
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
  private liveStream: LiveEventStreamPayload | null = null;
  private viewingLiveEvents = false;
  private liveStreamToken = 0;
  private liveRefreshTimer: number | null = null;
  private readonly liveMapImages = new Map<string, HTMLImageElement | null>();
  private readonly liveMapLoading = new Set<string>();
  private readonly onVisibilityChange = (): void => {
    if (document.visibilityState === 'hidden') this.stopLiveRefresh();
    else if (this.panel.isOpen && this.viewingLiveEvents) this.startLiveRefresh();
  };

  constructor(private readonly options: TimetableWindowOptions) {
    this.panel = new HnmoModalPanel('hnmoTimetable', '', () => this.render());
    this.panel.onClose(() => {
      this.liveStreamToken++;
      this.viewingLiveEvents = false;
      this.stopLive3D();
      this.stopLiveRefresh();
      document.removeEventListener('visibilitychange', this.onVisibilityChange);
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
    document.addEventListener('visibilitychange', this.onVisibilityChange);
    void this.refreshLiveStream(true);
    this.render();
    if (this.timer === null) {
      this.timer = window.setInterval(() => {
        if (this.panel.isOpen) this.render();
      }, 1000);
    }
  }

  private startLiveRefresh(): void {
    this.stopLiveRefresh();
    if (!this.panel.isOpen || !this.viewingLiveEvents || document.visibilityState === 'hidden') return;
    this.liveRefreshTimer = window.setInterval(() => {
      if (!this.panel.isOpen || !this.viewingLiveEvents || document.visibilityState === 'hidden') {
        this.stopLiveRefresh();
        return;
      }
      void this.refreshLiveStream();
    }, LIVE_EVENT_REFRESH_MS);
  }

  private stopLiveRefresh(): void {
    if (this.liveRefreshTimer !== null) {
      window.clearInterval(this.liveRefreshTimer);
      this.liveRefreshTimer = null;
    }
  }

  private async refreshLiveStream(probeOnly = false): Promise<void> {
    const token = ++this.liveStreamToken;
    const payload = await fetchLiveEventStream(fetch, probeOnly ? { probe: true } : undefined);
    if (token !== this.liveStreamToken || !this.panel.isOpen) return;
    this.liveStream = payload;
    // Keep the button visible and show the limit message on HTTP 429; hide on any other disabled state.
    if (!payload.enabled && payload.error !== 'viewer_limit_reached') {
      this.viewingLiveEvents = false;
      this.stopLive3D();
      this.stopLiveRefresh();
    }
    this.render();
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
    const root = this.panel.body;
    if (!this.listHost || this.listHost.parentElement !== root) {
      this.listHost = el('div');
      root.append(this.listHost);
    }
    if (this.liveWatchHost && (!this.viewingLiveEvents || !this.liveWatchRoomId)) {
      this.liveWatchHost.remove();
    }
    const body = this.listHost;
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
    const canShowLiveBtn = Boolean(this.liveStream?.enabled || this.liveStream?.error === 'viewer_limit_reached');
    if (canShowLiveBtn) {
      const watchBtn = el('button', L('Watch live', 'Xem trực tiếp'), this.viewingLiveEvents ? 'hnmo-btn hnmo-btn-primary' : 'hnmo-btn');
      watchBtn.id = 'hnmo_timetable_watch_live';
      watchBtn.type = 'button';
      watchBtn.addEventListener('click', () => {
        this.viewingLiveEvents = !this.viewingLiveEvents;
        if (this.viewingLiveEvents) {
          void this.refreshLiveStream();
          this.startLiveRefresh();
        } else {
          this.stopLive3D();
          this.stopLiveRefresh();
        }
        this.render();
      });
      tabs.append(watchBtn);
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

    if (this.viewingLiveEvents && this.liveStream && (this.liveStream.enabled || this.liveStream.error === 'viewer_limit_reached')) {
      this.renderLiveEvents(body, this.liveStream);
      return;
    }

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

  private listHost: HTMLElement | null = null;
  private liveWatchHost: HTMLElement | null = null;
  private liveWatchHandle: { dispose(): void } | null = null;
  private liveWatchRoomId: string | null = null;
  private liveWatchError: string | null = null;
  private liveRooms: EventRoomSummary[] = [];
  private liveRoomsFetched = false;

  private stopLive3D(): void {
    this.liveWatchHandle?.dispose();
    this.liveWatchHandle = null;
    this.liveWatchHost?.remove();
    this.liveWatchHost = null;
    this.liveWatchRoomId = null;
    this.liveWatchError = null;
  }

  private ensureLive3DViewer(roomId: string, title: string): void {
    if (this.liveWatchRoomId === roomId && this.liveWatchHandle && this.liveWatchHost) {
      // Keep the existing iframe/WebGL/WS mounted untouched across render() refreshes.
      if (this.liveWatchHost.parentElement !== this.panel.body) {
        this.panel.body.insertBefore(this.liveWatchHost, this.listHost);
      }
      return;
    }
    this.stopLive3D();
    this.liveWatchRoomId = roomId;
    this.liveWatchError = null;
    const viewerHost = el('div');
    viewerHost.className = 'hnmo-live-event-3d-host';
    Object.assign(viewerHost.style, {
      width: '100%',
      aspectRatio: '16 / 9',
      minHeight: '180px',
      maxHeight: 'calc(100vh - 110px)',
      marginTop: '6px',
      marginBottom: '6px',
      background: '#000',
      borderRadius: '4px',
      overflow: 'hidden',
    });
    this.liveWatchHost = viewerHost;
    this.panel.body.insertBefore(viewerHost, this.listHost);
    this.liveWatchHandle = mountLiveWatch(viewerHost, {
      realm: currentSeason(),
      character: '',
      mode: 'event',
      roomId,
      eventTitle: title,
      getLanguage: () => (currentLanguage() === 'vi' ? 'vi' : 'en'),
      onEnd: (reason) => {
        this.liveWatchHandle = null;
        this.liveWatchHost?.remove();
        this.liveWatchHost = null;
        this.liveWatchRoomId = null;
        this.liveWatchError = reason ?? 'closed';
        this.render();
      },
    });
  }

  private async ensureLiveRooms(): Promise<void> {
    if (this.liveRoomsFetched) return;
    this.liveRoomsFetched = true;
    const res = await fetchLiveEventRooms(currentSeason());
    if (res.enabled && res.rooms.length > 0) {
      this.liveRooms = res.rooms;
      if (this.viewingLiveEvents) this.render();
    }
  }

  private renderLiveEvents(body: HTMLElement, stream: LiveEventStreamPayload): void {
    const header = el('div', undefined, 'hnmo-card');
    header.append(
      el('strong', L('Live Event Stream (read-only)', 'Xem sự kiện trực tiếp (chỉ đọc)')),
      el(
        'div',
        L(
          `Viewers: ${stream.activeViewers}/${stream.maxViewers} · Blood Castle & Devil Square`,
          `Người xem: ${stream.activeViewers}/${stream.maxViewers} · Huyết Lâu & Quảng Trường Quỷ`,
        ),
        'hnmo-muted',
      ),
    );
    const actions = el('div');
    actions.style.display = 'flex';
    actions.style.gap = '6px';
    actions.style.marginTop = '6px';
    const refreshBtn = el('button', L('Refresh', 'Làm mới'), 'hnmo-btn');
    refreshBtn.type = 'button';
    refreshBtn.addEventListener('click', () => {
      this.liveRoomsFetched = false;
      void this.ensureLiveRooms();
      void this.refreshLiveStream();
    });
    const backBtn = el('button', L('Back to timetable', 'Quay lại lịch'), 'hnmo-btn');
    backBtn.type = 'button';
    backBtn.addEventListener('click', () => {
      this.stopLive3D();
      this.viewingLiveEvents = false;
      this.stopLiveRefresh();
      this.render();
    });
    actions.append(refreshBtn, backBtn);
    header.append(actions);
    body.append(header);

    if (stream.error === 'viewer_limit_reached') {
      const limitMsg = el(
        'p',
        L('Viewer limit reached, try again later.', 'Đã đạt giới hạn người xem, vui lòng thử lại sau.'),
        'hnmo-muted',
      );
      limitMsg.id = 'hnmo_timetable_watch_limit';
      body.append(limitMsg);
      return;
    }

    if (stream.events.length === 0) {
      body.append(el('p', L('No active Blood Castle or Devil Square maps right now.', 'Hiện không có bản đồ Huyết Lâu hoặc Quảng Trường Quỷ nào đang chạy.'), 'hnmo-muted'));
      return;
    }

    if (!this.liveRoomsFetched) void this.ensureLiveRooms();

    const ownName = this.options.ownCharacterName?.() ?? null;
    for (const ev of stream.events) {
      const vi = currentLanguage() === 'vi';
      const card = el('div', undefined, 'hnmo-card');
      const title = formatLiveEventName(ev.eventType, ev.gameLevel, vi);
      card.append(el('strong', title));
      const info: string[] = [];
      if (ev.state) info.push(formatLiveEventState(ev.state, vi));
      const totalPlayers = ev.participants.length;
      const alivePlayers = ev.participants.filter((p) => p.alive).length;
      info.push(
        alivePlayers === totalPlayers
          ? L(`${totalPlayers} players`, `${totalPlayers} người chơi`)
          : L(`${alivePlayers}/${totalPlayers} players alive`, `${alivePlayers}/${totalPlayers} người chơi còn sống`),
      );
      if (ev.monsters.length > 0) {
        info.push(L(`${ev.monsters.length} monsters`, `${ev.monsters.length} quái`));
      }
      if (typeof ev.remainingSeconds === 'number' && ev.remainingSeconds >= 0) {
        const m = Math.floor(ev.remainingSeconds / 60);
        const s = Math.floor(ev.remainingSeconds % 60);
        info.push(`${m}:${String(s).padStart(2, '0')}`);
      }
      if (info.length > 0) card.append(el('div', info.join(' · '), 'hnmo-muted'));
      const matchedRoom = matchEventRoom(this.liveRooms, ev as LiveEventSnapshotDto & { serverId?: number });
      const roomId = matchedRoom?.roomId ?? null;
      if (roomId) {
        const btnRow = el('div');
        Object.assign(btnRow.style, { display: 'flex', gap: '6px', marginTop: '6px', alignItems: 'center' });
        const watch3dBtn = el(
          'button',
          this.liveWatchRoomId === roomId ? L('Watching 3D', 'Đang xem 3D') : L('Watch live (3D)', 'Xem trực tiếp (3D)'),
          this.liveWatchRoomId === roomId ? 'hnmo-btn hnmo-btn-primary' : 'hnmo-btn',
        );
        watch3dBtn.type = 'button';
        watch3dBtn.addEventListener('click', () => {
          if (this.liveWatchRoomId === roomId) {
            this.stopLive3D();
          } else {
            this.ensureLive3DViewer(roomId, title);
          }
          this.render();
        });
        btnRow.append(watch3dBtn);
        card.append(btnRow);
      }

      if (this.liveWatchError && this.liveWatchRoomId === null) {
        card.append(el('div', liveEventEndMessage(this.liveWatchError, vi ? 'vi' : 'en'), 'hnmo-muted'));
      }

      card.append(this.createLiveMapCanvas(ev, ownName));
      body.append(card);
    }
  }

  private createLiveMapCanvas(ev: LiveEventSnapshotDto, ownName: string | null): HTMLCanvasElement {
    const size = 160;
    const canvas = document.createElement('canvas');
    canvas.className = 'hnmo-live-event-map';
    canvas.width = size;
    canvas.height = size;
    Object.assign(canvas.style, {
      display: 'block',
      width: `${size}px`,
      height: `${size}px`,
      marginTop: '6px',
    });
    const ctx = canvas.getContext?.('2d');
    if (!ctx) return canvas;
    const drawDots = () => {
      const dots = buildLiveMapDots(ev, size, ownName);
      for (const dot of dots) {
        ctx.save();
        if (dot.kind === 'monster') {
          ctx.fillStyle = '#e04f4f';
          ctx.beginPath();
          ctx.arc(dot.x, dot.y, 2.2, 0, Math.PI * 2);
          ctx.fill();
        } else if (dot.kind === 'self') {
          ctx.globalAlpha = dot.alive ? 1 : 0.45;
          ctx.fillStyle = '#ffd54a';
          ctx.strokeStyle = '#000000';
          ctx.lineWidth = 1.2;
          ctx.beginPath();
          ctx.arc(dot.x, dot.y, 4, 0, Math.PI * 2);
          ctx.fill();
          ctx.stroke();
        } else {
          ctx.globalAlpha = dot.alive ? 1 : 0.35;
          ctx.fillStyle = '#4ad8ff';
          ctx.beginPath();
          ctx.arc(dot.x, dot.y, 3, 0, Math.PI * 2);
          ctx.fill();
        }
        ctx.restore();
      }
    };
    const paint = (img: HTMLImageElement | null) => {
      ctx.clearRect(0, 0, size, size);
      if (img) {
        ctx.drawImage(img, 0, 0, size, size);
      } else {
        ctx.fillStyle = '#141920';
        ctx.fillRect(0, 0, size, size);
      }
      ctx.strokeStyle = '#4d4029';
      ctx.lineWidth = 1;
      ctx.strokeRect(0.5, 0.5, size - 1, size - 1);
      drawDots();
    };
    const cacheKey = `${currentSeason()}:${ev.mapNumber}`;
    if (this.liveMapImages.has(cacheKey)) {
      paint(this.liveMapImages.get(cacheKey) ?? null);
      return canvas;
    }
    paint(null);
    if (!this.liveMapLoading.has(cacheKey)) {
      this.liveMapLoading.add(cacheKey);
      void loadMiniMapData(ev.mapNumber)
        .then((data) => {
          const urls = [data?.pictureUrl, data?.naviMapUrl].filter((u): u is string => Boolean(u));
          if (urls.length === 0) {
            this.liveMapImages.set(cacheKey, null);
            return;
          }
          const tryNext = (index: number) => {
            if (index >= urls.length) {
              this.liveMapImages.set(cacheKey, null);
              return;
            }
            const img = new Image();
            img.onload = () => {
              this.liveMapImages.set(cacheKey, img);
              if (this.panel.isOpen && this.viewingLiveEvents) this.render();
            };
            img.onerror = () => tryNext(index + 1);
            img.src = urls[index];
          };
          tryNext(0);
        })
        .catch(() => {
          this.liveMapImages.set(cacheKey, null);
        })
        .finally(() => {
          this.liveMapLoading.delete(cacheKey);
        });
    }
    return canvas;
  }
}
