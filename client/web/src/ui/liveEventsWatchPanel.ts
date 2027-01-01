// Rows 80 & 81: Web panel for watching live events (read-only).
// Composes existing helpers without duplicating them:
//   - liveEventsAuthGate.ts (evaluateViewerAccess, fail-closed RequireAuthenticatedViewer)
//   - realmSwitcherAndSpectator.ts (normalizeRealmId, isSpectatableOnRealm, Classic 0.97d purity)
//   - liveWatch.ts (mountLiveWatch isolated /live-watch.html iframe)
//   - GET /portal/events/timetable?realm={key} (live server timetable with ETag/304)
// Built with the game's own frame/button artwork (gameArtStyle + gameButtonLook + syncSeasonNineLook).

import { currentLanguage } from '../i18n.js';
import { gameArtStyle, gameButtonLook } from './gameArt.js';
import { evaluateViewerAccess, LIVE_EVENTS_AUTH_LABELS, type LiveEventsViewerPolicy } from './liveEventsAuthGate.js';
import { mountLiveWatch, type LiveWatchOptions } from './liveWatch.js';
import { isSpectatableOnRealm, normalizeRealmId, type RealmId, type SpectatableEventKind } from './realmSwitcherAndSpectator.js';
import { syncSeasonNineLook } from './seasonNineLook.js';

export interface TimetableEventEntry {
  id?: string;
  type?: string;
  name?: string;
  level?: number;
  active?: boolean;
  enabled?: boolean;
  participants?: number;
  startsInSeconds?: number | null;
  spectatorCharacter?: string | null;
}

export interface LiveWatchEventRow {
  id: string;
  kind: SpectatableEventKind;
  name: string;
  level: number;
  active: boolean;
  participants: number;
  startsInSeconds: number | null;
  spectatorCharacter: string | null;
  canWatch: boolean;
}

export interface LiveEventsWatchState {
  realm: RealmId;
  enabled: boolean;
  accessAllowed: boolean;
  accessReason: 'auth-required' | null;
  loading: boolean;
  error: string | null;
  events: LiveWatchEventRow[];
  watchingId: string | null;
  streamUnavailable: boolean;
}

export const LIVE_EVENTS_WATCH_TEXT = Object.freeze({
  title: { en: 'Live Events', vi: 'Sự kiện trực tiếp' },
  disabled: {
    en: 'Live event watching is turned off by this server host.',
    vi: 'Host đang tắt xem sự kiện trực tiếp.',
  },
  refresh: { en: 'Refresh', vi: 'Làm mới' },
  watch: { en: 'Watch live', vi: 'Xem trực tiếp' },
  stop: { en: 'Stop watching', vi: 'Dừng xem' },
  empty: { en: 'No events scheduled for this realm.', vi: 'Chưa có sự kiện nào cho server này.' },
  liveNow: { en: 'LIVE', vi: 'TRỰC TIẾP' },
  upcoming: { en: 'Upcoming', vi: 'Sắp diễn ra' },
  streamUnavailable: {
    en: 'Live event map stream is not running on this server yet.',
    vi: 'Luồng xem trực tiếp bản đồ sự kiện chưa hoạt động trên server này.',
  },
  loadError: {
    en: 'Could not load event timetable.',
    vi: 'Không tải được lịch sự kiện.',
  },
});

const KIND_MAP: Readonly<Record<string, SpectatableEventKind>> = Object.freeze({
  bloodcastle: 'blood-castle',
  'blood-castle': 'blood-castle',
  blood_castle: 'blood-castle',
  devilsquare: 'devil-square',
  'devil-square': 'devil-square',
  devil_square: 'devil-square',
  chaoscastle: 'chaos-castle',
  'chaos-castle': 'chaos-castle',
  chaos_castle: 'chaos-castle',
  illusiontemple: 'illusion-temple',
  'illusion-temple': 'illusion-temple',
  illusion_temple: 'illusion-temple',
  castlesiege: 'castle-siege',
  'castle-siege': 'castle-siege',
  castle_siege: 'castle-siege',
  arena5v5: 'arena-5v5',
  'arena-5v5': 'arena-5v5',
  doppelganger: 'doppelganger',
  imperialguardian: 'imperial-guardian',
  'imperial-guardian': 'imperial-guardian',
  imperial_guardian: 'imperial-guardian',
});

export function mapEventKind(raw: string | undefined | null): SpectatableEventKind | null {
  if (!raw) return null;
  const key = raw.trim().toLowerCase().replace(/\s+/g, '-');
  return KIND_MAP[key] ?? null;
}

export function formatStartsIn(seconds: number | null | undefined, active: boolean, vi: boolean): string {
  if (active) return vi ? LIVE_EVENTS_WATCH_TEXT.liveNow.vi : LIVE_EVENTS_WATCH_TEXT.liveNow.en;
  if (typeof seconds !== 'number' || !Number.isFinite(seconds) || seconds < 0) {
    return vi ? LIVE_EVENTS_WATCH_TEXT.upcoming.vi : LIVE_EVENTS_WATCH_TEXT.upcoming.en;
  }
  const s = Math.ceil(seconds);
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const rem = s % 60;
  const pad = (n: number) => String(n).padStart(2, '0');
  return h > 0 ? `${h}h ${pad(m)}m` : `${pad(m)}:${pad(rem)}`;
}

export function filterSpectatableEvents(realm: RealmId, rawEntries: readonly TimetableEventEntry[]): LiveWatchEventRow[] {
  const rows: LiveWatchEventRow[] = [];
  for (let i = 0; i < rawEntries.length; i++) {
    const entry = rawEntries[i];
    if (entry.enabled === false) continue;
    const kind = mapEventKind(entry.type ?? entry.id ?? entry.name);
    if (!kind) continue;
    const level = typeof entry.level === 'number' && Number.isInteger(entry.level) && entry.level >= 1 ? entry.level : 1;
    if (!isSpectatableOnRealm(realm, kind, level)) continue;
    const active = Boolean(entry.active);
    const spectatorCharacter = typeof entry.spectatorCharacter === 'string' && entry.spectatorCharacter.trim().length > 0
      ? entry.spectatorCharacter.trim()
      : null;
    rows.push({
      id: entry.id?.trim() || `${kind}-${level}-${i}`,
      kind,
      name: entry.name?.trim() || kind,
      level,
      active,
      participants: typeof entry.participants === 'number' && entry.participants >= 0 ? Math.floor(entry.participants) : 0,
      startsInSeconds: typeof entry.startsInSeconds === 'number' ? entry.startsInSeconds : null,
      spectatorCharacter,
      canWatch: active && spectatorCharacter !== null,
    });
  }
  rows.sort((a, b) => (a.active === b.active ? (a.startsInSeconds ?? Infinity) - (b.startsInSeconds ?? Infinity) : a.active ? -1 : 1));
  return rows;
}

export interface LiveEventsWatchControllerOptions {
  realm: string;
  /** Master host switch (default OFF, fail-closed). */
  enabled?: boolean;
  viewerPolicy?: LiveEventsViewerPolicy;
  isAuthenticated?: () => boolean;
  fetchImpl?: typeof fetch;
  onChange?: (state: LiveEventsWatchState) => void;
}

export class LiveEventsWatchController {
  private readonly realm: RealmId;
  private readonly enabled: boolean;
  private readonly viewerPolicy: LiveEventsViewerPolicy | undefined;
  private readonly isAuthenticated: () => boolean;
  private readonly fetchImpl: typeof fetch;
  private readonly onChange: ((state: LiveEventsWatchState) => void) | undefined;
  private etag: string | null = null;
  private cachedRaw: TimetableEventEntry[] = [];
  private state: LiveEventsWatchState;

  constructor(options: LiveEventsWatchControllerOptions) {
    this.realm = normalizeRealmId(options.realm);
    this.enabled = Boolean(options.enabled);
    this.viewerPolicy = options.viewerPolicy;
    this.isAuthenticated = options.isAuthenticated ?? (() => false);
    this.fetchImpl = options.fetchImpl ?? fetch;
    this.onChange = options.onChange;
    const access = evaluateViewerAccess(this.viewerPolicy, this.isAuthenticated());
    this.state = {
      realm: this.realm,
      enabled: this.enabled,
      accessAllowed: access.allowed,
      accessReason: access.reason,
      loading: false,
      error: null,
      events: [],
      watchingId: null,
      streamUnavailable: false,
    };
  }

  getState(): LiveEventsWatchState {
    return { ...this.state, events: this.state.events.map((e) => ({ ...e })) };
  }

  async refresh(): Promise<LiveEventsWatchState> {
    const access = evaluateViewerAccess(this.viewerPolicy, this.isAuthenticated());
    this.state.accessAllowed = access.allowed;
    this.state.accessReason = access.reason;
    if (!this.enabled || !access.allowed) {
      this.state.events = [];
      this.state.error = null;
      this.state.loading = false;
      this.emit();
      return this.getState();
    }

    this.state.loading = true;
    this.state.error = null;
    this.emit();

    try {
      const headers: Record<string, string> = {};
      if (this.etag) headers['If-None-Match'] = this.etag;
      const res = await this.fetchImpl(`/portal/events/timetable?realm=${encodeURIComponent(this.realm)}`, { headers });
      if (res.status === 304) {
        this.state.events = filterSpectatableEvents(this.realm, this.cachedRaw);
        return this.getState();
      }
      if (!res.ok) {
        this.state.error = 'load-error';
        return this.getState();
      }
      const nextEtag = res.headers?.get?.('etag') ?? res.headers?.get?.('ETag') ?? null;
      if (nextEtag) this.etag = nextEtag;
      const body = (await res.json()) as { events?: TimetableEventEntry[] } | TimetableEventEntry[];
      const list = Array.isArray(body) ? body : (Array.isArray(body?.events) ? body.events : []);
      this.cachedRaw = list;
      this.state.events = filterSpectatableEvents(this.realm, list);
    } catch {
      this.state.error = 'load-error';
    } finally {
      this.state.loading = false;
      this.emit();
    }
    return this.getState();
  }

  selectWatch(eventId: string): LiveWatchEventRow | null {
    if (!this.enabled || !this.state.accessAllowed) return null;
    const row = this.state.events.find((e) => e.id === eventId);
    if (!row || !row.active) return null;
    if (!row.spectatorCharacter) {
      this.state.watchingId = null;
      this.state.streamUnavailable = true;
      this.emit();
      return null;
    }
    this.state.streamUnavailable = false;
    this.state.watchingId = row.id;
    this.emit();
    return row;
  }

  stopWatching(): void {
    this.state.watchingId = null;
    this.state.streamUnavailable = false;
    this.emit();
  }

  private emit(): void {
    this.onChange?.(this.getState());
  }
}

const PANEL_LAYOUT_CSS = `
.hnmo-lev-panel {
  position: relative;
  padding: 6px 8px;
  font-size: 11px;
  line-height: 1.35;
  color: #e6dfd2;
  background: transparent;
}
.hnmo-lev-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  margin-bottom: 6px;
}
.hnmo-lev-title {
  font-weight: bold;
  color: #f0d8a8;
}
.hnmo-lev-note {
  color: #d6c8ad;
  margin: 4px 0;
}
.hnmo-lev-warn {
  color: #f0b86c;
  margin: 4px 0;
}
.hnmo-lev-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  margin-top: 4px;
}
.hnmo-lev-btn {
  padding: 0 7px;
  font-size: 10px;
  color: #f3e8d2;
}
.hnmo-lev-stage {
  margin-top: 6px;
  min-height: 220px;
}
`;

const PANEL_ART_RCSS = `
.hnmo-lev-panel {
  decorator: tiled-box(hnmo-frame-tl, hnmo-frame-t, hnmo-frame-tr, hnmo-frame-l, hnmo-frame-c, hnmo-frame-r, hnmo-frame-bl, hnmo-frame-b, hnmo-frame-br);
}
${gameButtonLook('.hnmo-lev-btn')}
`;

export class LiveEventsWatchPanel {
  private readonly root: HTMLDivElement;
  private readonly layoutStyle: HTMLStyleElement;
  private readonly artStyle: HTMLStyleElement;
  private readonly stage: HTMLDivElement;
  private readonly controller: LiveEventsWatchController;
  private watchHandle: { dispose(): void } | null = null;

  constructor(options: LiveEventsWatchControllerOptions) {
    this.layoutStyle = document.createElement('style');
    this.layoutStyle.textContent = PANEL_LAYOUT_CSS;
    this.artStyle = gameArtStyle(PANEL_ART_RCSS);
    this.root = document.createElement('div');
    this.root.className = 'hnmo-lev-panel hnmo-frame';
    this.stage = document.createElement('div');
    this.stage.className = 'hnmo-lev-stage';
    this.controller = new LiveEventsWatchController({
      ...options,
      onChange: (state) => {
        options.onChange?.(state);
        this.render(state);
      },
    });
  }

  mount(parent: HTMLElement): void {
    const owner = parent.getRootNode() as ShadowRoot | Document;
    if (!this.layoutStyle.isConnected) owner.appendChild(this.layoutStyle);
    if (!this.artStyle.isConnected) owner.appendChild(this.artStyle);
    syncSeasonNineLook(this.root);
    if (!this.root.isConnected) parent.appendChild(this.root);
    this.render(this.controller.getState());
    void this.controller.refresh();
  }

  dispose(): void {
    this.watchHandle?.dispose();
    this.watchHandle = null;
    this.layoutStyle.remove();
    this.artStyle.remove();
    this.root.remove();
  }

  private render(state: LiveEventsWatchState): void {
    const vi = currentLanguage() === 'vi';
    const tx = (p: { en: string; vi: string }) => (vi ? p.vi : p.en);
    this.root.innerHTML = '';

    const head = document.createElement('div');
    head.className = 'hnmo-lev-head';
    const title = document.createElement('span');
    title.className = 'hnmo-lev-title';
    title.textContent = tx(LIVE_EVENTS_WATCH_TEXT.title);
    head.appendChild(title);

    if (state.enabled && state.accessAllowed) {
      const refreshBtn = document.createElement('button');
      refreshBtn.type = 'button';
      refreshBtn.className = 'hnmo-lev-btn hnmo-btn';
      refreshBtn.textContent = tx(LIVE_EVENTS_WATCH_TEXT.refresh);
      refreshBtn.addEventListener('click', () => { void this.controller.refresh(); });
      head.appendChild(refreshBtn);
    }
    this.root.appendChild(head);

    if (!state.enabled) {
      const note = document.createElement('div');
      note.className = 'hnmo-lev-note';
      note.textContent = tx(LIVE_EVENTS_WATCH_TEXT.disabled);
      this.root.appendChild(note);
      return;
    }

    if (!state.accessAllowed) {
      const gate = document.createElement('div');
      gate.className = 'hnmo-lev-warn';
      gate.textContent = vi ? LIVE_EVENTS_AUTH_LABELS.vi.gateTitle : LIVE_EVENTS_AUTH_LABELS.en.gateTitle;
      this.root.appendChild(gate);
      return;
    }

    if (state.error) {
      const err = document.createElement('div');
      err.className = 'hnmo-lev-warn';
      err.textContent = tx(LIVE_EVENTS_WATCH_TEXT.loadError);
      this.root.appendChild(err);
    }

    if (state.streamUnavailable) {
      const warn = document.createElement('div');
      warn.className = 'hnmo-lev-warn';
      warn.textContent = tx(LIVE_EVENTS_WATCH_TEXT.streamUnavailable);
      this.root.appendChild(warn);
    }

    if (state.events.length === 0 && !state.loading) {
      const empty = document.createElement('div');
      empty.className = 'hnmo-lev-note';
      empty.textContent = tx(LIVE_EVENTS_WATCH_TEXT.empty);
      this.root.appendChild(empty);
      return;
    }

    for (const ev of state.events) {
      const row = document.createElement('div');
      row.className = 'hnmo-lev-row';
      const label = document.createElement('span');
      const timer = formatStartsIn(ev.startsInSeconds, ev.active, vi);
      label.textContent = `${ev.name} · ${timer}`;
      row.appendChild(label);

      if (ev.active) {
        const btn = document.createElement('button');
        btn.type = 'button';
        btn.className = 'hnmo-lev-btn hnmo-btn';
        const isWatching = state.watchingId === ev.id;
        btn.textContent = tx(isWatching ? LIVE_EVENTS_WATCH_TEXT.stop : LIVE_EVENTS_WATCH_TEXT.watch);
        btn.addEventListener('click', () => {
          if (isWatching) {
            this.watchHandle?.dispose();
            this.watchHandle = null;
            this.controller.stopWatching();
            return;
          }
          const picked = this.controller.selectWatch(ev.id);
          if (picked && picked.spectatorCharacter) {
            this.watchHandle?.dispose();
            const opts: LiveWatchOptions = {
              realm: state.realm,
              character: picked.spectatorCharacter,
              getLanguage: () => (currentLanguage() === 'vi' ? 'vi' : 'en'),
              onEnd: () => {
                this.watchHandle = null;
                this.controller.stopWatching();
              },
            };
            this.watchHandle = mountLiveWatch(this.stage, opts);
          }
        });
        row.appendChild(btn);
      }
      this.root.appendChild(row);
    }

    if (state.watchingId) {
      this.root.appendChild(this.stage);
    }
  }
}
