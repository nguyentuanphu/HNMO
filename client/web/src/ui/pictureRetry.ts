/**
 * Asks again for a picture which failed quickly (a dropped connection, a busy server). A slow failure, such as a request
 * that ran into its time limit, isn't repeated: the window that waits for the picture would open much too late.
 */
export interface PictureRetryOptions {
  /** Waits (ms) before the second, third... attempt. */
  waits?: readonly number[];
  /** No further attempt once this many ms have passed since the first one started. */
  withinMs?: number;
  /** Called after each failed attempt, before the wait for the next one. */
  onFailure?: () => void;
  now?: () => number;
  sleep?: (ms: number) => Promise<void>;
}

export async function retryQuickFailures<T>(load: () => Promise<T>, options: PictureRetryOptions = {}): Promise<T> {
  const waits = options.waits ?? [250, 1000];
  const withinMs = options.withinMs ?? 4000;
  const now = options.now ?? (() => performance.now());
  const sleep = options.sleep ?? ((ms) => new Promise<void>((resolve) => {
    const timer = setTimeout(resolve, ms);
    (timer as { unref?: () => void }).unref?.();
  }));
  const start = now();
  for (let attempt = 0; ; attempt++) {
    try {
      return await load();
    } catch (error) {
      options.onFailure?.();
      if (attempt >= waits.length || now() - start + waits[attempt] > withinMs) throw error;
      await sleep(waits[attempt]);
    }
  }
}

/** One time limit for everything that waits for pictures which are asked for again, e.g. a whole document. */
export interface RetryLimit {
  /**
   * The picture, or null when it isn't there once the time is up (its load goes on for the next one who asks). The time
   * starts with the first failure, so a picture that is only slow is waited for. `failed` resolves when a request fails.
   */
  wait<T>(picture: Promise<T | null>, failed: Promise<void> | undefined): Promise<T | null>;
  /** True once a picture was given up. */
  gaveUp(): boolean;
}

export function createRetryLimit(limitMs = 1500, options: Pick<PictureRetryOptions, 'now' | 'sleep'> = {}): RetryLimit {
  const now = options.now ?? (() => performance.now());
  const sleep = options.sleep ?? ((ms) => new Promise<void>((resolve) => {
    const timer = setTimeout(resolve, ms);
    (timer as { unref?: () => void }).unref?.();
  }));
  const late = Symbol('late');
  let deadline: number | undefined;
  let gaveUp = false;
  return {
    async wait<T>(picture: Promise<T | null>, failed: Promise<void> | undefined): Promise<T | null> {
      if (!failed) return picture;
      const timeUp = failed.then(async () => {
        deadline ??= now() + limitMs;
        const left = deadline - now();
        if (left > 0) await sleep(left);
        return late;
      });
      const result = await Promise.race([picture, timeUp]);
      if (result !== late) return result as T | null;
      gaveUp = true;
      return null;
    },
    gaveUp: () => gaveUp,
  };
}

/** How long to leave a failed picture alone: a wait that doubles with each failure in a row. */
export interface FailureWaits {
  failed(url: string): void;
  /** The server answered (with the picture, or that there is none): forget the failures. */
  loaded(url: string): void;
  hasFailed(url: string): boolean;
  mustWait(url: string): boolean;
}

export function createFailureWaits(firstMs = 2000, longestMs = 60_000, now: () => number = () => performance.now()): FailureWaits {
  const failures = new Map<string, { waitMs: number; until: number }>();
  return {
    failed(url) {
      const last = failures.get(url);
      const waitMs = last ? Math.min(last.waitMs * 2, longestMs) : firstMs;
      failures.set(url, { waitMs, until: now() + waitMs });
    },
    loaded(url) { failures.delete(url); },
    hasFailed: (url) => failures.has(url),
    mustWait: (url) => now() < (failures.get(url)?.until ?? 0),
  };
}

/**
 * Prepares something again whose pictures were missing, after a wait that doubles each time, until it is complete or no
 * longer wanted (e.g. its window was closed). Every result is handed over, as it may have more pictures than the last.
 */
export async function completeLater<T extends { complete: boolean }>(
  prepare: () => Promise<T>,
  wanted: () => boolean,
  apply: (result: T) => void,
  options: { firstMs?: number; longestMs?: number; sleep?: (ms: number) => Promise<void> } = {},
): Promise<void> {
  const sleep = options.sleep ?? ((ms) => new Promise<void>((resolve) => {
    const timer = setTimeout(resolve, ms);
    (timer as { unref?: () => void }).unref?.();
  }));
  const longestMs = options.longestMs ?? 60_000;
  for (let waitMs = options.firstMs ?? 3000; ; waitMs = Math.min(waitMs * 2, longestMs)) {
    await sleep(waitMs);
    if (!wanted()) return;
    let result: T;
    try {
      result = await prepare();
    } catch {
      continue; // e.g. still no connection
    }
    if (!wanted()) return;
    apply(result);
    if (result.complete) return;
  }
}
