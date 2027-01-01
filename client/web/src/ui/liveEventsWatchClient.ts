// Row 81: Web client helper for AE's read-only live event map stream (GET /api/events/live).
// Fail-closed: the "Watch live" button stays hidden unless the server responds HTTP 200 with { enabled: true }.
// Matches AE's LiveEventStreamResponse contract exactly:
// { enabled, activeViewers, maxViewers, events: [{ eventType, gameLevel, state, mapNumber, mapName, participants, monsters }] }.

export const LIVE_EVENT_STREAM_ROUTE = '/api/events/live';
export const LIVE_EVENT_REFRESH_MS = 5000;
export const LIVE_EVENT_MAP_SIZE = 256;

export interface LiveMapDot {
  x: number;
  y: number;
  kind: 'player' | 'self' | 'monster';
  alive: boolean;
  label: string;
}

/**
 * Projects event participants and monsters to pixel coordinates on a square map canvas (0..255).
 * Matches `ui/miniMap.ts` (`heroX = y / 256 * size`, `heroY = x / 256 * size`) so dots align with `WorldN/mini_map.tga`.
 */
export function buildLiveMapDots(
  ev: Pick<LiveEventSnapshotDto, 'participants' | 'monsters'>,
  canvasSize: number,
  ownName?: string | null,
): LiveMapDot[] {
  const dots: LiveMapDot[] = [];
  const scale = canvasSize / LIVE_EVENT_MAP_SIZE;
  const selfLower = ownName?.trim().toLowerCase() ?? '';
  const project = (cellX: number, cellY: number) => ({
    x: Math.max(2, Math.min(canvasSize - 2, cellY * scale)),
    y: Math.max(2, Math.min(canvasSize - 2, cellX * scale)),
  });
  for (const m of ev.monsters) {
    const pos = project(m.x, m.y);
    dots.push({
      x: pos.x,
      y: pos.y,
      kind: 'monster',
      alive: true,
      label: `#${m.number}`,
    });
  }
  for (const p of ev.participants) {
    const pos = project(p.x, p.y);
    const isSelf = selfLower.length > 0 && p.name.trim().toLowerCase() === selfLower;
    dots.push({
      x: pos.x,
      y: pos.y,
      kind: isSelf ? 'self' : 'player',
      alive: p.alive,
      label: p.name,
    });
  }
  return dots;
}

export interface LiveEventParticipant {
  name: string;
  x: number;
  y: number;
  alive: boolean;
}

export interface LiveEventMonster {
  number: number;
  x: number;
  y: number;
}

export interface LiveEventSnapshotDto {
  eventType: string;
  gameLevel: number;
  state: string;
  mapNumber: number;
  mapName: string;
  participants: LiveEventParticipant[];
  monsters: LiveEventMonster[];
  remainingSeconds?: number | null;
}

export interface LiveEventStreamPayload {
  enabled: boolean;
  activeViewers: number;
  maxViewers: number;
  events: LiveEventSnapshotDto[];
  error: 'unauthorized' | 'disabled' | 'viewer_limit_reached' | 'unavailable' | null;
}

const DISABLED_PAYLOAD: LiveEventStreamPayload = Object.freeze({
  enabled: false,
  activeViewers: 0,
  maxViewers: 0,
  events: [],
  error: 'disabled',
});

export function formatLiveEventName(eventType: string, gameLevel: number, vi: boolean): string {
  const key = eventType.trim().toLowerCase().replace(/[\s_-]+/g, '');
  let base: string;
  if (key === 'bloodcastle') base = vi ? 'Huyết Lâu' : 'Blood Castle';
  else if (key === 'devilsquare') base = vi ? 'Quảng Trường Quỷ' : 'Devil Square';
  else if (key === 'chaoscastle') base = vi ? 'Hỗn Nguyên Lâu' : 'Chaos Castle';
  else base = eventType.trim() || (vi ? 'Sự kiện' : 'Event');
  return gameLevel > 0 ? `${base} ${gameLevel}` : base;
}

export function formatLiveEventState(state: string, vi: boolean): string {
  const key = state.trim().toLowerCase();
  if (key === 'playing' || key === 'running' || key === 'started' || key === 'active') {
    return vi ? 'Đang diễn ra' : 'In progress';
  }
  if (key === 'waiting' || key === 'preparing' || key === 'prepare') {
    return vi ? 'Đang chờ bắt đầu' : 'Waiting to start';
  }
  if (key === 'open' || key === 'ready') {
    return vi ? 'Đang mở cổng' : 'Open';
  }
  if (key === 'closed' || key === 'ended' || key === 'finished' || key === 'idle') {
    return vi ? 'Đã kết thúc' : 'Ended';
  }
  return state.trim();
}

function parseParticipant(raw: unknown): LiveEventParticipant | null {
  if (!raw || typeof raw !== 'object') return null;
  const p = raw as Partial<Record<keyof LiveEventParticipant, unknown>>;
  if (typeof p.name !== 'string') return null;
  return {
    name: p.name,
    x: typeof p.x === 'number' && Number.isFinite(p.x) ? Math.floor(p.x) : 0,
    y: typeof p.y === 'number' && Number.isFinite(p.y) ? Math.floor(p.y) : 0,
    alive: p.alive !== false,
  };
}

function parseMonster(raw: unknown): LiveEventMonster | null {
  if (!raw || typeof raw !== 'object') return null;
  const m = raw as Partial<Record<keyof LiveEventMonster, unknown>>;
  return {
    number: typeof m.number === 'number' && Number.isFinite(m.number) ? Math.floor(m.number) : 0,
    x: typeof m.x === 'number' && Number.isFinite(m.x) ? Math.floor(m.x) : 0,
    y: typeof m.y === 'number' && Number.isFinite(m.y) ? Math.floor(m.y) : 0,
  };
}

function parseEventSnapshot(raw: unknown): LiveEventSnapshotDto | null {
  if (!raw || typeof raw !== 'object') return null;
  const e = raw as Record<string, unknown>;
  const eventType = typeof e.eventType === 'string' ? e.eventType : '';
  const gameLevel = typeof e.gameLevel === 'number' && Number.isFinite(e.gameLevel) ? Math.floor(e.gameLevel) : 0;
  const state = typeof e.state === 'string' ? e.state : '';
  const mapNumber = typeof e.mapNumber === 'number' && Number.isFinite(e.mapNumber) ? Math.floor(e.mapNumber) : 0;
  const mapName = typeof e.mapName === 'string' ? e.mapName : '';
  const participants = Array.isArray(e.participants)
    ? e.participants.map(parseParticipant).filter((p): p is LiveEventParticipant => p !== null)
    : [];
  const monsters = Array.isArray(e.monsters)
    ? e.monsters.map(parseMonster).filter((m): m is LiveEventMonster => m !== null)
    : [];
  const remainingSeconds = typeof e.remainingSeconds === 'number' && Number.isFinite(e.remainingSeconds)
    ? e.remainingSeconds
    : null;
  return { eventType, gameLevel, state, mapNumber, mapName, participants, monsters, remainingSeconds };
}

export async function fetchLiveEventStream(
  fetchImpl: typeof fetch = fetch,
  query?: { type?: 'BloodCastle' | 'DevilSquare'; level?: number; probe?: boolean },
): Promise<LiveEventStreamPayload> {
  const params = new URLSearchParams();
  if (query?.probe) params.set('probe', '1');
  if (query?.type) params.set('type', query.type);
  if (typeof query?.level === 'number' && Number.isInteger(query.level) && query.level > 0) {
    params.set('level', String(query.level));
  }
  const qs = params.toString();
  const url = qs ? `${LIVE_EVENT_STREAM_ROUTE}?${qs}` : LIVE_EVENT_STREAM_ROUTE;
  try {
    const res = await fetchImpl(url, { credentials: 'same-origin' });
    if (res.status === 401) return { ...DISABLED_PAYLOAD, error: 'unauthorized' };
    if (res.status === 403) return { ...DISABLED_PAYLOAD, error: 'disabled' };
    if (res.status === 429) return { ...DISABLED_PAYLOAD, error: 'viewer_limit_reached' };
    if (!res.ok) return { ...DISABLED_PAYLOAD, error: 'unavailable' };
    const data = (await res.json()) as Partial<{
      enabled: unknown;
      activeViewers: unknown;
      maxViewers: unknown;
      events: unknown;
    }>;
    if (data?.enabled !== true) {
      return { ...DISABLED_PAYLOAD, error: 'disabled' };
    }
    const events = Array.isArray(data.events)
      ? data.events.map(parseEventSnapshot).filter((e): e is LiveEventSnapshotDto => e !== null)
      : [];
    return {
      enabled: true,
      activeViewers: typeof data.activeViewers === 'number' && Number.isFinite(data.activeViewers) ? Math.max(0, Math.floor(data.activeViewers)) : 0,
      maxViewers: typeof data.maxViewers === 'number' && Number.isFinite(data.maxViewers) ? Math.max(0, Math.floor(data.maxViewers)) : 0,
      events,
      error: null,
    };
  } catch {
    return { ...DISABLED_PAYLOAD, error: 'unavailable' };
  }
}
