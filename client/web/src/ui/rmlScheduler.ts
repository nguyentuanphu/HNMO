/**
 * Schedules RML document preparation (`prepareDocument`) with priority for urgent/interactive opens,
 * sequential background prewarming, identity-safe cache eviction on failure, and `waitForUrgent` gating
 * for background 3D prewarms.
 */
export interface DocumentScheduler<T> {
  prepare(name: string, urgent?: boolean): Promise<T>;
  setDeferred(defer: boolean): void;
  hasActiveUrgent(): boolean;
  waitForUrgent(): Promise<void>;
  clearCache(): void;
  pendingUrgentCount(): number;
  queuedCount(): number;
}

interface QueuedJob<T> {
  promise: Promise<T>;
  start: (urgent: boolean) => void;
}

interface InFlightJob<T> {
  promise: Promise<T>;
  isUrgent: boolean;
}

export interface SchedulerOptions {
  /** Delay (ms) between consecutive background prewarm jobs (default 50). */
  drainGapMs?: number;
  /** Initial delay (ms) before starting background drain after deferral ends (default 100). */
  drainStartDelayMs?: number;
  /** Optional schedule function (defaults to `setTimeout`). */
  schedule?: (fn: () => void, ms: number) => void;
  /** False for a result that is used once but not kept: the next `prepare` compiles again (default: keep all). */
  keep?: (value: unknown) => boolean;
}

export function createDocumentScheduler<T>(
  compile: (name: string) => Promise<T>,
  options: SchedulerOptions = {},
): DocumentScheduler<T> {
  const drainGapMs = options.drainGapMs ?? 50;
  const drainStartDelayMs = options.drainStartDelayMs ?? 100;
  const keep = options.keep ?? (() => true);
  const schedule = options.schedule ?? ((fn, ms) => { setTimeout(fn, ms); });

  const cache = new Map<string, Promise<T>>();
  const queue = new Map<string, QueuedJob<T>>();
  const inFlight = new Map<string, InFlightJob<T>>();
  const urgentWaiters: Array<() => void> = [];

  let deferred = false;
  let draining = false;
  let drainScheduled = false;
  let activeUrgent = 0;

  const flushWaiters = () => {
    if (activeUrgent === 0) {
      for (const resolve of urgentWaiters.splice(0)) resolve();
    }
  };

  const scheduleDrain = (delayMs: number) => {
    if (draining || drainScheduled || deferred || activeUrgent > 0 || queue.size === 0) return;
    drainScheduled = true;
    schedule(() => {
      drainScheduled = false;
      void drain();
    }, delayMs);
  };

  const drain = async () => {
    if (draining || deferred || activeUrgent > 0 || queue.size === 0) return;
    draining = true;
    try {
      while (!deferred && activeUrgent === 0 && queue.size > 0) {
        const next = queue.entries().next();
        if (next.done) break;
        const [name, job] = next.value;
        queue.delete(name);
        job.start(false);
        await job.promise.catch(() => undefined);
        if (!deferred && activeUrgent === 0 && queue.size > 0) {
          await new Promise<void>((resolve) => schedule(resolve, drainGapMs));
        }
      }
    } finally {
      draining = false;
      if (!deferred && activeUrgent === 0 && queue.size > 0) {
        scheduleDrain(drainGapMs);
      }
    }
  };

  const runCompile = (name: string, isUrgent: boolean): Promise<T> => {
    if (isUrgent) activeUrgent++;
    let raw: Promise<T>;
    try {
      raw = compile(name);
    } catch (error) {
      raw = Promise.reject(error);
    }
    const job: InFlightJob<T> = { promise: undefined as unknown as Promise<T>, isUrgent };
    const settled = raw.then(
      (value) => {
        if (!keep(value) && cache.get(name) === settled) cache.delete(name);
        if (inFlight.get(name) === job) inFlight.delete(name);
        if (job.isUrgent) {
          activeUrgent--;
          flushWaiters();
          scheduleDrain(drainGapMs);
        }
        return value;
      },
      (error) => {
        if (cache.get(name) === settled) cache.delete(name);
        if (inFlight.get(name) === job) inFlight.delete(name);
        if (job.isUrgent) {
          activeUrgent--;
          flushWaiters();
          scheduleDrain(drainGapMs);
        }
        throw error;
      },
    );
    job.promise = settled;
    cache.set(name, settled);
    inFlight.set(name, job);
    return settled;
  };

  const promoteInFlightToUrgent = (name: string) => {
    const running = inFlight.get(name);
    if (!running || running.isUrgent) return;
    running.isUrgent = true;
    activeUrgent++;
  };

  return {
    prepare(name: string, urgent = false): Promise<T> {
      // 1. Queued job promoted (either urgent, or deferral ended with no urgent work blocking).
      if (queue.has(name) && (urgent || (!deferred && activeUrgent === 0))) {
        const job = queue.get(name)!;
        queue.delete(name);
        job.start(urgent);
        return job.promise;
      }

      // 2. Already running as background job, now requested urgently: share promise & count as urgent.
      if (urgent && inFlight.has(name)) {
        promoteInFlightToUrgent(name);
        return inFlight.get(name)!.promise;
      }

      // 3. Cached (resolved or in-flight).
      if (cache.has(name)) return cache.get(name)!;

      // 4. Not yet started: queue if non-urgent and either startup-deferred or urgent work is active.
      if (!urgent && (deferred || activeUrgent > 0)) {
        let resolve!: (value: T) => void;
        let reject!: (reason?: unknown) => void;
        const promise = new Promise<T>((res, rej) => { resolve = res; reject = rej; });
        cache.set(name, promise);
        queue.set(name, {
          promise,
          start: (asUrgent: boolean) => {
            const p = runCompile(name, asUrgent);
            // Keep `cache` pointing to `promise` while `p` runs, and evict `promise` on failure by identity.
            cache.set(name, promise);
            p.then((value) => {
              if (!keep(value) && cache.get(name) === promise) cache.delete(name);
              resolve(value);
            }, (err) => {
              if (cache.get(name) === promise) cache.delete(name);
              reject(err);
            });
          },
        });
        return promise;
      }

      return runCompile(name, urgent);
    },

    setDeferred(defer: boolean): void {
      deferred = defer;
      if (!defer) scheduleDrain(drainStartDelayMs);
    },

    hasActiveUrgent(): boolean {
      return activeUrgent > 0;
    },

    waitForUrgent(): Promise<void> {
      if (activeUrgent === 0) return Promise.resolve();
      return new Promise((resolve) => urgentWaiters.push(resolve));
    },

    clearCache(): void {
      cache.clear();
      queue.clear();
      inFlight.clear();
      activeUrgent = 0;
      flushWaiters();
    },

    pendingUrgentCount(): number {
      return activeUrgent;
    },

    queuedCount(): number {
      return queue.size;
    },
  };
}
