// Row 81: Web client helper for AE's read-only live event map stream (GET /api/events/live).
// Fail-closed: the "Watch live" button stays hidden unless the server responds HTTP 200 with { enabled: true }.

export const LIVE_EVENT_STREAM_ROUTE = '/api/events/live';

export interface LiveEventParticipant {
  name?: string;
  x?: number;
  y?: number;
}

export interface LiveEventSnapshotDto {
  type?: string;
  level?: number;
  mapName?: string;
  state?: string;
  participants?: number;
  remainingSeconds?: number | null;
  players?: LiveEventParticipant[];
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

export async function fetchLiveEventStream(
  fetchImpl: typeof fetch = fetch,
  query?: { type?: 'BloodCastle' | 'DevilSquare'; level?: number },
): Promise<LiveEventStreamPayload> {
  const params = new URLSearchParams();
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
    return {
      enabled: true,
      activeViewers: typeof data.activeViewers === 'number' && Number.isFinite(data.activeViewers) ? Math.max(0, Math.floor(data.activeViewers)) : 0,
      maxViewers: typeof data.maxViewers === 'number' && Number.isFinite(data.maxViewers) ? Math.max(0, Math.floor(data.maxViewers)) : 0,
      events: Array.isArray(data.events) ? (data.events as LiveEventSnapshotDto[]) : [],
      error: null,
    };
  } catch {
    return { ...DISABLED_PAYLOAD, error: 'unavailable' };
  }
}
