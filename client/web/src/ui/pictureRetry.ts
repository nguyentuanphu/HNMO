/**
 * Asks again for a picture which failed quickly (a dropped connection, a busy server). A slow failure, such as a request
 * that ran into its time limit, isn't repeated: the window that waits for the picture would open much too late.
 */
export interface PictureRetryOptions {
  /** Waits (ms) before the second, third... attempt. */
  waits?: readonly number[];
  /** No further attempt once this many ms have passed since the first one started. */
  withinMs?: number;
  now?: () => number;
  sleep?: (ms: number) => Promise<void>;
}

export async function retryQuickFailures<T>(load: () => Promise<T>, options: PictureRetryOptions = {}): Promise<T> {
  const waits = options.waits ?? [250, 1000];
  const withinMs = options.withinMs ?? 4000;
  const now = options.now ?? (() => performance.now());
  const sleep = options.sleep ?? ((ms) => new Promise<void>((resolve) => { setTimeout(resolve, ms); }));
  const start = now();
  for (let attempt = 0; ; attempt++) {
    try {
      return await load();
    } catch (error) {
      if (attempt >= waits.length || now() - start + waits[attempt] > withinMs) throw error;
      await sleep(waits[attempt]);
    }
  }
}
