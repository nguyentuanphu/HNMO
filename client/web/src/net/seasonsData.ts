// Loads /data/seasons.json (the web server's list of the programs next to Season 6.3: Season 9 and the Arena) with a
// patient retry, so one slow answer doesn't leave the Arena button dead for the whole session.

/** What seasons.json holds: the connect ports of the other programs, by key (`s9`, `arena`). */
export interface SeasonsData {
  connect: Record<string, unknown>;
}

export interface SeasonsLoadOptions {
  /** The fetch to use (tests pass a fake). */
  fetchFn?: (url: string, init: RequestInit) => Promise<Response>;
  /** How many tries in all (default 4). */
  attempts?: number;
  /** The time limit of one try in ms (default 6000). */
  timeoutMs?: number;
  /** The waits between tries in ms (default 500, 1500, 3000; the last repeats). */
  backoffMs?: readonly number[];
  /** Waits (tests pass a fake). */
  sleep?: (ms: number) => Promise<void>;
}

/** Thrown when seasons.json couldn't be read after every try (the server is slow or not reachable). */
export class SeasonsUnavailableError extends Error {
  constructor(message: string, readonly attempts: number) {
    super(message);
    this.name = 'SeasonsUnavailableError';
  }
}

const URL_PATH = '/data/seasons.json';
const NO_SEASONS: SeasonsData = { connect: {} };

function parse(data: unknown): SeasonsData {
  const connect = typeof data === 'object' && data !== null && 'connect' in data ? (data as { connect: unknown }).connect : null;
  return { connect: typeof connect === 'object' && connect !== null ? { ...(connect as Record<string, unknown>) } : {} };
}

/**
 * Reads seasons.json, trying again (a longer time limit, growing waits) when the answer is slow, fails or is a server
 * error. A 404 or another client error is final: an older web server has no such file (Season 6.3 only).
 * @throws SeasonsUnavailableError when every try failed.
 */
export async function loadSeasons(options: SeasonsLoadOptions = {}): Promise<SeasonsData> {
  const fetchFn = options.fetchFn ?? ((url, init) => fetch(url, init));
  const attempts = Math.max(1, options.attempts ?? 4);
  const timeoutMs = options.timeoutMs ?? 6000;
  const backoff = options.backoffMs ?? [500, 1500, 3000];
  const sleep = options.sleep ?? ((ms: number) => new Promise<void>((resolve) => { setTimeout(resolve, ms); }));
  let last = 'no answer';
  for (let attempt = 1; attempt <= attempts; attempt++) {
    try {
      const response = await fetchFn(URL_PATH, { cache: 'no-store', signal: AbortSignal.timeout(timeoutMs) });
      if (response.ok) return parse(await response.json());
      if (response.status < 500) return NO_SEASONS;
      last = `HTTP ${response.status}`;
    } catch (error) {
      last = error instanceof Error ? error.message : String(error);
    }
    if (attempt < attempts) await sleep(backoff[Math.min(attempt - 1, backoff.length - 1)] ?? 1000);
  }
  throw new SeasonsUnavailableError(`seasons.json: ${last}`, attempts);
}

/**
 * Shares one load between callers and keeps a good answer; a failed load is forgotten, so the next call (the
 * window's Retry) tries afresh.
 */
export class SeasonsLoader {
  private cached: SeasonsData | null = null;
  private inFlight: Promise<SeasonsData> | null = null;

  constructor(private readonly defaults: SeasonsLoadOptions = {}) {}

  get(override: SeasonsLoadOptions = {}): Promise<SeasonsData> {
    if (this.cached) return Promise.resolve(this.cached);
    if (this.inFlight) return this.inFlight;
    const run = loadSeasons({ ...this.defaults, ...override }).then((data) => {
      this.cached = data;
      return data;
    }).finally(() => { this.inFlight = null; });
    this.inFlight = run;
    return run;
  }
}
