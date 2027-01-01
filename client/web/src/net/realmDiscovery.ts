// Discovery of the optional realms next to Season 6.3 (Season 9 and the Arena) from the web server's
// /data/seasons.json, shared by the server choice (plain list and World 74 window) and the Arena window.
//
// Each optional realm is in one of four states:
//   loading  - nothing is known yet (or a retry is under way): "Checking...", never read as "closed";
//   active   - valid metadata: a connect port that may be dialed;
//   disabled - a 200 answer that says null/false for the realm: it is closed;
//   unknown  - timeout, offline, 404/5xx, unreadable JSON, a schema without `connect`, a bad or duplicate port:
//              the reason is shown with a Retry button, and nothing is dialed from this state.
//
// One refresh runs at a time (single flight) for every caller: at most 3 tries of 2.5 s with 250 and 750 ms between
// them (about 8.5 s), only timeouts, network failures, 408 and 5xx are tried again (a 404 or an answer in the wrong
// shape ends the attempt: Retry still works). A good answer is fresh for 5 s. The last good answer may still be SHOWN
// for 60 s after a failed refresh (marked stale) but is never used to dial or travel: `requireFresh` is what a
// travel or a world choice of another realm asks first.

export type RealmKey = 's9' | 'arena' | 'classic';
export const REALM_KEYS: readonly RealmKey[] = ['s9', 'arena', 'classic'];
const REQUIRED_REALM_KEYS: readonly ('s9' | 'arena')[] = ['s9', 'arena'];

export type FailureKind = 'timeout' | 'offline' | 'network' | 'http' | 'bad-json' | 'bad-schema' | 'bad-port' | 'duplicate-port' | 'servers';

/** Why a realm is unknown. `status` is the HTTP status of an `http` failure. */
export interface RealmReason {
  kind: FailureKind;
  status?: number;
}

export type RealmState = 'loading' | 'active' | 'disabled' | 'unknown';

/** What the UI shows of a realm. */
export interface RealmView {
  state: RealmState;
  /** The connect port (state 'active' only). */
  port?: number;
  /** The view comes from an older answer kept for display after a failed refresh: never dial it. */
  stale: boolean;
  /** Why the realm is unknown (also set on a stale view: why the refresh failed). */
  reason?: RealmReason;
}

/** What one answer says of one realm. */
export type RealmObservation = { kind: 'active'; port: number } | { kind: 'disabled' } | { kind: 'unknown'; reason: RealmReason };

export type FreshResult =
  | { fresh: true; realms: Partial<Record<RealmKey, RealmObservation>>; seasonSix?: RealmObservation }
  | { fresh: false; reason: RealmReason };

export interface DiscoveryClock {
  now(): number;
  /** Runs `fn` after `ms`; returns the cancel. */
  after(ms: number, fn: () => void): () => void;
}

export interface DiscoveryOptions {
  fetchFn?: (url: string, init: RequestInit) => Promise<Response>;
  clock?: DiscoveryClock;
  isOnline?: () => boolean;
  /** Where 'online' and 'focus' come from (tests pass their own; default: window). */
  events?: EventTarget | null;
  /** 0..1 for the refresh interval's jitter (tests). */
  random?: () => number;
}

export const SEASONS_URL = '/data/seasons.json';
export const MAX_TRIES = 3;
export const TRY_TIMEOUT_MS = 2500;
export const BACKOFF_MS: readonly number[] = [250, 750];
export const FRESH_TTL_MS = 5000;
export const STALE_DISPLAY_MS = 60_000;
/** How often a player who waits for the host's data move asks again. */
export const MOVING_DATA_POLL_MS = 3000;
/** While a UI is open the answer is asked again every 10 to 15 s. */
export const WATCH_MIN_MS = 10_000;
export const WATCH_SPREAD_MS = 5000;

const systemClock: DiscoveryClock = {
  now: () => Date.now(),
  after: (ms, fn) => {
    const id = setTimeout(fn, ms);
    return () => { clearTimeout(id); };
  },
};

/** The retryable failures: a slow or unreachable server (timeout, network), 408 and 5xx. */
export function isRetryable(reason: RealmReason): boolean {
  if (reason.kind === 'timeout' || reason.kind === 'network') return true;
  return reason.kind === 'http' && (reason.status === 408 || (reason.status !== undefined && reason.status >= 500));
}

/** A connect port: an integer from 1 to 65535. */
export function validPort(value: unknown): value is number {
  return typeof value === 'number' && Number.isInteger(value) && value >= 1 && value <= 65535;
}

/** Reads Season 6.3's status from `/data/seasons.json`. */
export function parseSeasonSix(data: unknown): RealmObservation {
  if (typeof data !== 'object' || data === null || Array.isArray(data)) return { kind: 'unknown', reason: { kind: 'bad-schema' } };
  const top = data as Record<string, unknown>;
  const connect = top.connect;
  if (typeof connect !== 'object' || connect === null || Array.isArray(connect)) return { kind: 'unknown', reason: { kind: 'bad-schema' } };
  const record = connect as Record<string, unknown>;
  if (top.s6 === false || record.s6 === null || record.s6 === false) return { kind: 'disabled' };
  if (validPort(record.s6)) return { kind: 'active', port: record.s6 };
  if (!('s6' in record)) return { kind: 'disabled' };
  return { kind: 'unknown', reason: { kind: 'bad-port' } };
}

/**
 * How much of the host's data is moved, in percent, while every game stays closed for it (the first start after an
 * update); null otherwise. The games' ports are in the answer meanwhile, but nothing listens there yet.
 */
export function parseMovingData(data: unknown): number | null {
  const value = typeof data === 'object' && data !== null ? (data as { movingData?: unknown }).movingData : undefined;
  return typeof value === 'number' && Number.isFinite(value) ? Math.min(100, Math.max(0, Math.round(value))) : null;
}

/** The player's text for it. */
export function movingDataText(percent: number, vi: boolean): string {
  return vi
    ? `Máy chủ đang chuyển dữ liệu game sau bản cập nhật (${percent}%). Mọi game tạm đóng và sẽ tự mở lại khi xong.`
    : `The server is moving its game data after an update (${percent}%). All games are closed and open again when it's done.`;
}

/**
 * Reads an answer's body. The `connect` object must be there; per realm null/false is "closed", a valid port is "open",
 * anything else (missing key, wrong type, port out of range) is unknown; two realms (or a realm and Season 6.3) on one
 * port are both unknown.
 */
export function parseSeasons(data: unknown): Partial<Record<RealmKey, RealmObservation>> | RealmReason {
  const connect = typeof data === 'object' && data !== null && !Array.isArray(data) ? (data as { connect?: unknown }).connect : undefined;
  if (typeof connect !== 'object' || connect === null || Array.isArray(connect)) return { kind: 'bad-schema' };
  const record = connect as Record<string, unknown>;
  const outerS6Off = (data as { s6?: unknown }).s6 === false;
  const seasonSix = !outerS6Off && validPort(record.s6) ? record.s6 : null;
  const presentKeys: RealmKey[] = 'classic' in record ? REALM_KEYS.slice() : REQUIRED_REALM_KEYS.slice();
  const result: Partial<Record<RealmKey, RealmObservation>> = {};
  for (const key of presentKeys) {
    const value = record[key];
    if (value === null || value === false) result[key] = { kind: 'disabled' };
    else if (validPort(value)) result[key] = { kind: 'active', port: value };
    else if (!(key in record)) result[key] = { kind: 'unknown', reason: { kind: 'bad-schema' } };
    else result[key] = { kind: 'unknown', reason: { kind: 'bad-port' } };
  }
  const asked = { ...result };
  for (const key of presentKeys) {
    const mine = asked[key];
    if (!mine || mine.kind !== 'active') continue;
    const clashes = mine.port === seasonSix || presentKeys.some((other) => {
      const theirs = asked[other];
      return other !== key && theirs?.kind === 'active' && theirs.port === mine.port;
    });
    if (clashes) result[key] = { kind: 'unknown', reason: { kind: 'duplicate-port' } };
  }
  return result;
}

interface Outcome {
  at: number;
  ok: boolean;
  realms?: Partial<Record<RealmKey, RealmObservation>>;
  seasonSix?: RealmObservation;
  movingData?: number | null;
  reason?: RealmReason;
}

interface Good {
  at: number;
  observation: RealmObservation & { kind: 'active' | 'disabled' };
}

/** The route of a realm the page may dial: the connect server's host, the realm's port. */
export interface RealmRoute {
  host: string;
  port: number;
}

/**
 * The route for an observation: a valid port that is not the one the page already uses for Season 6.3 (and not
 * another realm's, which `parseSeasons` has checked). Null for anything else.
 */
export function routeOf(observation: RealmObservation | undefined, seasonSix: { host: string; port: number }): RealmRoute | null {
  if (!observation || observation.kind !== 'active' || !validPort(observation.port) || observation.port === seasonSix.port) return null;
  return { host: seasonSix.host, port: observation.port };
}

/** The connect baseline used for secondary realm discovery: port 0 when Season 6.3 is disabled so Arena/S9/Classic stay valid. */
export function effectiveSeasonSixConnect(
  s6View: { state: RealmState; port?: number },
  configured: RealmRoute,
): RealmRoute {
  if (s6View.state === 'disabled') return { host: configured.host, port: 0 };
  if (s6View.state === 'active' && s6View.port) return { host: configured.host, port: s6View.port };
  return configured;
}

/** Whether a realm other than Season 6.3 is open: a visitor gets in there when Season 6.3 doesn't answer. */
export function hasOpenRealm(discovery: Pick<RealmDiscovery, 'view'>): boolean {
  return REALM_KEYS.some((key) => discovery.view(key).state === 'active');
}

/** The explicit secondary realm to consult when returning home from the Arena (Classic is always its own realm; S9 when S6.3 is off). */
export function homeReturnRealm(column: string, s6Disabled: boolean): RealmKey | undefined {
  if (column === 'classic') return 'classic';
  if (s6Disabled && column === 's9') return 's9';
  return undefined;
}

/** The fallback realm key to query via fresh discovery when a travel destination is not found in Season 6.3's base server list. */
export function travelFallbackRealm(column: string, explicitRealm?: RealmKey): RealmKey | null {
  if (explicitRealm) return explicitRealm;
  if (column === 's9' || column === 'classic') return column;
  return null;
}

export class RealmDiscovery {
  private readonly fetchFn: (url: string, init: RequestInit) => Promise<Response>;
  private readonly clock: DiscoveryClock;
  private readonly isOnline: () => boolean;
  private readonly events: EventTarget | null;
  private readonly random: () => number;
  private outcome: Outcome | null = null;
  private readonly good: Partial<Record<RealmKey, Good>> = {};
  private seasonSixGood: Good | null = null;
  private inFlight: Promise<void> | null = null;
  private readonly listeners = new Set<() => void>();
  private watchers = 0;
  private cancelTimer: (() => void) | null = null;
  private detachEvents: (() => void) | null = null;
  /** How many fetches went out (tests and diagnostics). */
  fetches = 0;

  constructor(options: DiscoveryOptions = {}) {
    this.fetchFn = options.fetchFn ?? ((url, init) => fetch(url, init));
    this.clock = options.clock ?? systemClock;
    this.isOnline = options.isOnline ?? (() => typeof navigator === 'undefined' || navigator.onLine !== false);
    this.events = options.events === undefined ? (typeof window === 'undefined' ? null : window) : options.events;
    this.random = options.random ?? Math.random;
  }

  /** What the UI shows of a realm now. */
  view(key: RealmKey): RealmView {
    const now = this.clock.now();
    const outcome = this.outcome;
    const good = this.good[key];
    const reasonOf = (): RealmReason | undefined => outcome && !outcome.ok ? outcome.reason : undefined;
    if (outcome?.ok) {
      const observation = outcome.realms![key] ?? { kind: 'disabled' as const };
      if (this.inFlight && observation.kind === 'unknown') return { state: 'loading', stale: false };
      if (observation.kind === 'unknown') return { state: 'unknown', stale: false, reason: observation.reason };
      return observation.kind === 'active' ? { state: 'active', port: observation.port, stale: false } : { state: 'disabled', stale: false };
    }
    // No answer yet, or the last refresh failed: an older good answer may still be shown for a minute.
    if (good && now - good.at <= STALE_DISPLAY_MS) {
      const reason = reasonOf();
      const stale = outcome !== null;
      return good.observation.kind === 'active'
        ? { state: 'active', port: good.observation.port, stale, reason }
        : { state: 'disabled', stale, reason };
    }
    if (!outcome || this.inFlight) return { state: 'loading', stale: false };
    return { state: 'unknown', stale: false, reason: reasonOf() };
  }

  /** What the UI/routing knows of Season 6.3 right now. */
  seasonSixView(): RealmView {
    const now = this.clock.now();
    const outcome = this.outcome;
    const good = this.seasonSixGood;
    const reasonOf = (): RealmReason | undefined => outcome && !outcome.ok ? outcome.reason : undefined;
    if (outcome?.ok && outcome.seasonSix) {
      const obs = outcome.seasonSix;
      if (this.inFlight && obs.kind === 'unknown') return { state: 'loading', stale: false };
      if (obs.kind === 'unknown') return { state: 'unknown', stale: false, reason: obs.reason };
      return obs.kind === 'active' ? { state: 'active', port: obs.port, stale: false } : { state: 'disabled', stale: false };
    }
    if (good && now - good.at <= STALE_DISPLAY_MS) {
      const reason = reasonOf();
      const stale = outcome !== null;
      return good.observation.kind === 'active'
        ? { state: 'active', port: good.observation.port, stale, reason }
        : { state: 'disabled', stale, reason };
    }
    if (!outcome || this.inFlight) return { state: 'loading', stale: false };
    return { state: 'unknown', stale: false, reason: reasonOf() };
  }

  /** The percent of the host's data move of the last answer, or null when the games aren't closed for one. */
  movingData(): number | null {
    return this.outcome?.movingData ?? null;
  }

  /**
   * Resolves when the games aren't closed for a data move (any more): at once in every normal start. A web server which
   * can't be reached for a moment (HNMO restarts) doesn't end the wait.
   */
  async whenDataMoved(onProgress: (percent: number) => void): Promise<void> {
    let percent = this.movingData();
    if (percent === null) return;
    while (percent !== null) {
      onProgress(percent);
      await new Promise<void>((resolve) => { this.clock.after(MOVING_DATA_POLL_MS, resolve); });
      await this.refresh({ force: true });
      if (this.outcome?.ok) percent = this.movingData();
    }
  }

  /** True once a refresh has ended (well or not). */
  get settled(): boolean {
    return this.outcome !== null && !this.inFlight;
  }

  subscribe(listener: () => void): () => void {
    this.listeners.add(listener);
    return () => { this.listeners.delete(listener); };
  }

  /**
   * Asks again. At most one request series runs at a time; a good answer younger than 5 s is reused unless `force`
   * (the Retry button). Never rejects: the result is in `view()`.
   */
  refresh(options: { force?: boolean } = {}): Promise<void> {
    if (this.inFlight) return this.inFlight;
    const outcome = this.outcome;
    if (!options.force && outcome?.ok && this.clock.now() - outcome.at < FRESH_TTL_MS) return Promise.resolve();
    const run = this.run().finally(() => {
      this.inFlight = null;
      this.notify();
    });
    this.inFlight = run;
    this.notify();
    return run;
  }

  /**
   * The answer that a dial or a travel to another realm needs: a refresh (reusing an answer younger than 5 s), and then
   * only an answer of this very series counts. A stale view is never enough.
   */
  async requireFresh(): Promise<FreshResult> {
    await this.refresh();
    const outcome = this.outcome;
    if (outcome?.ok && this.clock.now() - outcome.at <= FRESH_TTL_MS) return { fresh: true, realms: outcome.realms!, seasonSix: outcome.seasonSix };
    return { fresh: false, reason: outcome && !outcome.ok && outcome.reason ? outcome.reason : { kind: 'network' } };
  }

  /**
   * A UI is open: refresh now, again every 10-15 s, and on 'online' and 'focus'. Returns the stop (idempotent); the
   * timer and listeners go with the last one.
   */
  watch(): () => void {
    this.watchers++;
    if (this.watchers === 1) {
      const onEvent = (): void => { void this.refresh(); };
      if (this.events) {
        this.events.addEventListener('online', onEvent);
        this.events.addEventListener('focus', onEvent);
        const target = this.events;
        this.detachEvents = () => { target.removeEventListener('online', onEvent); target.removeEventListener('focus', onEvent); };
      }
      this.scheduleTick();
    }
    void this.refresh();
    let stopped = false;
    return () => {
      if (stopped) return;
      stopped = true;
      this.watchers--;
      if (this.watchers === 0) {
        this.cancelTimer?.();
        this.cancelTimer = null;
        this.detachEvents?.();
        this.detachEvents = null;
      }
    };
  }

  private scheduleTick(): void {
    this.cancelTimer = this.clock.after(WATCH_MIN_MS + this.random() * WATCH_SPREAD_MS, () => {
      this.cancelTimer = null;
      if (this.watchers === 0) return;
      void this.refresh({ force: true });
      this.scheduleTick();
    });
  }

  private notify(): void {
    for (const listener of [...this.listeners]) {
      try { listener(); } catch (error) { console.error(error); }
    }
  }

  private async run(): Promise<void> {
    let reason: RealmReason = { kind: 'network' };
    for (let attempt = 1; attempt <= MAX_TRIES; attempt++) {
      const result = await this.tryOnce();
      if (!('kind' in result)) {
        this.record(result.realms, result.seasonSix, result.movingData);
        return;
      }
      reason = result;
      if (!isRetryable(reason) || attempt === MAX_TRIES) break;
      await new Promise<void>((resolve) => { this.clock.after(BACKOFF_MS[Math.min(attempt - 1, BACKOFF_MS.length - 1)] ?? 750, resolve); });
    }
    this.outcome = { at: this.clock.now(), ok: false, reason };
  }

  private record(realms: Partial<Record<RealmKey, RealmObservation>>, seasonSix: RealmObservation, movingData: number | null): void {
    const at = this.clock.now();
    this.outcome = { at, ok: true, realms, seasonSix, movingData };
    if (seasonSix.kind === 'unknown') this.seasonSixGood = null;
    else this.seasonSixGood = { at, observation: seasonSix };
    for (const key of REALM_KEYS) {
      const observation = realms[key];
      if (!observation || observation.kind === 'unknown') delete this.good[key]; // a definite bad answer replaces what was known
      else this.good[key] = { at, observation };
    }
  }

  /** One try: the parsed realms, or why it failed. */
  private async tryOnce(): Promise<{ realms: Partial<Record<RealmKey, RealmObservation>>; seasonSix: RealmObservation; movingData: number | null } | RealmReason> {
    if (!this.isOnline()) return { kind: 'offline' };
    const controller = new AbortController();
    let timedOut = false;
    let cancel = (): void => undefined;
    const timeout = new Promise<RealmReason>((resolve) => {
      cancel = this.clock.after(TRY_TIMEOUT_MS, () => { timedOut = true; controller.abort(); resolve({ kind: 'timeout' }); });
    });
    const work = (async (): Promise<{ realms: Partial<Record<RealmKey, RealmObservation>>; seasonSix: RealmObservation; movingData: number | null } | RealmReason> => {
      this.fetches++;
      let response: Response;
      try {
        response = await this.fetchFn(SEASONS_URL, { cache: 'no-store', signal: controller.signal });
      } catch {
        return timedOut ? { kind: 'timeout' } : { kind: 'network' };
      }
      if (!response.ok) return { kind: 'http', status: response.status };
      let body: unknown;
      try {
        body = await response.json();
      } catch {
        return timedOut ? { kind: 'timeout' } : { kind: 'bad-json' };
      }
      const parsed = parseSeasons(body);
      if ('kind' in parsed) return parsed;
      return { realms: parsed, seasonSix: parseSeasonSix(body), movingData: parseMovingData(body) };
    })();
    try {
      return await Promise.race([work, timeout]);
    } finally {
      cancel();
    }
  }
}

let shared: RealmDiscovery | null = null;

/** The page's one discovery (the server choice and the Arena window share it). */
export function realmDiscovery(): RealmDiscovery {
  shared ??= new RealmDiscovery();
  return shared;
}

/** Maximum time the initial start screen waits for `/data/seasons.json` before rendering immediately. */
export const INITIAL_DISCOVERY_BUDGET_MS = 800;

/**
 * Awaits the initial realm discovery up to `budgetMs` without cancelling the
 * single-flight refresh or letting a network/JSON failure stall or abort startup.
 */
export async function refreshInitialDiscovery(
  discovery: Pick<RealmDiscovery, 'refresh'>,
  budgetMs = INITIAL_DISCOVERY_BUDGET_MS,
  delay?: (ms: number) => Promise<void>,
): Promise<void> {
  const refresh = Promise.resolve()
    .then(() => discovery.refresh())
    .catch(() => {
      // Discovery retains its own error/unknown state for Retry; startup must proceed.
    });
  if (budgetMs <= 0) {
    return;
  }

  let handle: ReturnType<typeof setTimeout> | undefined;
  const budget = delay
    ? delay(budgetMs).catch(() => {})
    : new Promise<void>((resolve) => {
        handle = setTimeout(resolve, Math.max(0, budgetMs));
      });
  try {
    await Promise.race([refresh, budget]);
  } finally {
    if (handle !== undefined) clearTimeout(handle);
  }
}

/** English and Vietnamese texts of a realm's state, for the start screen's columns and the Arena window. */
export function realmTexts(vi: boolean): { checking: string; closed: string; retry: string; stale: string; reason: (reason: RealmReason | undefined) => string } {
  const reason = (r: RealmReason | undefined): string => {
    const kind = r?.kind ?? 'network';
    switch (kind) {
      case 'timeout': return vi ? 'Không kịp nhận phản hồi. Hãy thử lại.' : 'Timed out waiting for a reply. Please try again.';
      case 'offline': return vi ? 'Có vẻ bạn đang ngoại tuyến.' : 'You seem to be offline.';
      case 'network': return vi ? 'Không kết nối được. Hãy kiểm tra mạng và thử lại.' : 'Could not connect. Please check your network and try again.';
      case 'http':
        return r?.status === 404
          ? (vi ? 'Chưa có thông tin các season khác.' : 'Other seasons are not listed right now.')
          : (vi ? 'Không tải được thông tin các season khác.' : 'Could not load the other seasons right now.');
      case 'bad-json': return vi ? 'Câu trả lời không đọc được.' : 'The answer could not be read.';
      case 'bad-schema': return vi ? 'Câu trả lời không đúng dạng mong đợi.' : 'The answer was not in the expected form.';
      case 'bad-port': return vi ? 'Thông tin cổng kết nối không hợp lệ.' : 'Invalid connection port information.';
      case 'duplicate-port': return vi ? 'Thông tin cổng kết nối bị trùng.' : 'Duplicate connection port information.';
      case 'servers': return vi ? 'Không tải được danh sách.' : 'Could not load the list.';
    }
  };
  return vi
    ? { checking: 'Đang kiểm tra…', closed: 'Hiện chưa mở.', retry: 'Thử lại', stale: '(thông tin cũ, đang cập nhật)', reason }
    : { checking: 'Checking…', closed: 'Not open right now.', retry: 'Retry', stale: '(last known, updating)', reason };
}
