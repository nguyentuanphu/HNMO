// Reconnect after a lost connection (HNMO, PARITY.md section 1): when the connection to the game server drops while in
// the world (not a logout, a server's logout answer or a page being left), the game's reconnect box shows over the
// world, and the game tries again unless the player presses Cancel, with growing waits (capped at
// 16 seconds): it looks whether the server is back (the connect server knows it and the game server greets), takes a
// one-time login ticket of the website session, and reloads the page into the same server and the same character with
// it (the way the Arena travels). A try that fails after the reload goes on with the next one. A server that is back but
// doesn't know the website session any more (HNMO was restarted) ends the tries: the player signs in again. After
// MAX_TRIES (some minutes, enough for a restart of the server) the player is asked: try again or choose a server. Cancel goes back to the
// server choice. The plan (server, character, which try) is kept in this tab's session storage; no password, no ticket.

export interface ResumePlan {
  account: string;
  relay: string;
  /** The connect server that lists the game server (its season's). */
  connect: { host: string; port: number };
  /** The start screen's column of the server and its id there. */
  column: string;
  serverId: number;
  character: string;
  /** The try the plan is at (0-based; its wait is retryDelay(attempt)). */
  attempt: number;
  /** When the connection was lost (ms since 1970). */
  lostAt: number;
  /** Auto play was on: it starts again back in the world (a phone locked for a minute loses its connection). */
  autoPlay?: boolean;
}

/** The waits before the first tries, in seconds: at once, then growing; every later try waits the last one. */
export const RETRY_DELAYS_S = [0, 2, 4, 8, 16];

/** The wait before a try, in seconds (capped at 16). */
export function retryDelay(attempt: number): number {
  return RETRY_DELAYS_S[Math.min(Math.max(attempt, 0), RETRY_DELAYS_S.length - 1)];
}

/**
 * The wait before a try with ±25% jitter (keeping attempt 0 at 0s and capping at 20s)
 * so dropped clients don't stampede a restarted server at the exact same second.
 */
export function retryDelayWithJitter(attempt: number, rand: () => number = Math.random): number {
  const base = retryDelay(attempt);
  if (base <= 0) return 0;
  const sample = rand();
  const r = Math.min(1, Math.max(0, Number.isFinite(sample) ? sample : 0.5));
  const jittered = base * (0.75 + 0.5 * r);
  return Math.min(20, Math.round(jittered * 100) / 100);
}

/** Even if navigator.onLine says offline, try once anyway after this long (it can lie). */
export const OFFLINE_PROBE_AFTER_MS = 30_000;

/** So many "signed out" answers in a row end the tries: no later try can get in without the player signing in. */
const SIGNED_OUT_ANSWERS = 3;

/** The automatic tries of one run (with their waits about four and a half minutes). */
export const MAX_TRIES = 20;

/** Played on for this long after coming back, the next loss is a new one. */
export const SETTLED_MS = 30_000;

/**
 * The try a lost connection starts with: the first, or the next one when it was lost on the way back or right after it (a
 * server that lets the player in and drops them again isn't asked at once and without end).
 */
export function attemptAfterLoss(onTheWay: { attempt: number } | null, back: { attempt: number; at: number } | null, now: number): number {
  if (onTheWay) return onTheWay.attempt + 1;
  return back && now - back.at < SETTLED_MS ? back.attempt + 1 : 0;
}

const STORAGE_KEY = 'hnmo.reconnect';
/** A plan not saved again for this long is forgotten (a tab closed on the box, then opened much later). */
const PLAN_LIFETIME_MS = 10 * 60_000;

export function saveResumePlan(plan: ResumePlan, now = Date.now()): void {
  try { sessionStorage.setItem(STORAGE_KEY, JSON.stringify({ ...plan, savedAt: now })); } catch { /* private window: no resume after the reload */ }
}

export function clearResumePlan(): void {
  try { sessionStorage.removeItem(STORAGE_KEY); } catch { /* nothing kept */ }
}

/** The kept plan (of this account when given), or null. */
export function loadResumePlan(account?: string, now = Date.now()): ResumePlan | null {
  try {
    const raw = JSON.parse(sessionStorage.getItem(STORAGE_KEY) ?? 'null') as (Partial<ResumePlan> & { savedAt?: number }) | null;
    if (!raw || typeof raw.account !== 'string' || typeof raw.relay !== 'string' || typeof raw.column !== 'string'
      || typeof raw.serverId !== 'number' || typeof raw.character !== 'string' || typeof raw.attempt !== 'number'
      || typeof raw.lostAt !== 'number' || typeof raw.connect?.host !== 'string' || typeof raw.connect.port !== 'number') return null;
    if (now - (raw.savedAt ?? raw.lostAt) > PLAN_LIFETIME_MS) { clearResumePlan(); return null; }
    if (account !== undefined && raw.account.toLowerCase() !== account.toLowerCase()) return null;
    const { account: a, relay, connect, column, serverId, character, attempt, lostAt } = raw as ResumePlan;
    return { account: a, relay, connect, column, serverId, character, attempt, lostAt, autoPlay: raw.autoPlay === true };
  } catch {
    return null;
  }
}

export interface ReconnectDriver {
  /** The step the box shows, the seconds to the next try, and optional 0-based attempt index. */
  show(step: 'probing' | 'connecting', countdown: number, attempt?: number): void;
  /** Resolves when the game server is back (throws while it isn't). Cancel aborts the signal: stop work and answer nothing. */
  probe(plan: ResumePlan, signal: AbortSignal): Promise<void>;
  /** A login ticket for the plan's account, or 'signed-out' (no website session now: the next try asks again). */
  ticket(plan: ResumePlan, signal: AbortSignal): Promise<{ ticket: string; loginName: string } | 'signed-out'>;
  /** Goes back in with the ticket (the page reloads). */
  resume(plan: ResumePlan, ticket: { ticket: string; loginName: string }): void;
  /** The server is back, but the website session is gone: the tries end and the player has to sign in again. */
  signedOut?(): void;
  /** MAX_TRIES are spent: the tries end and the player decides (without it they go on until Cancel). */
  gaveUp?(plan: ResumePlan): void;
  /** Cancel was pressed: the tries stop (called once per run). */
  cancelled(): void;
  /** Waits (tests and the page: a timer). It may ignore the signal: the run checks it after every wait. */
  sleep?: (ms: number, signal: AbortSignal) => Promise<void>;
  /** The clock of the waits in ms (tests; the page uses performance.now, which doesn't jump with the wall clock). */
  now?: () => number;
  /** Optional random source [0, 1] for backoff jitter (tests). */
  rand?: () => number;
  /** Optional offline check (defaults to navigator.onLine === false). */
  isOffline?: () => boolean;
  /** Optional callback when deferring tries while offline. */
  onWaitingOffline?: (waiting: boolean) => void;
}

/** A wait that ends early (resolving) when the signal aborts. */
const wait = (ms: number, signal: AbortSignal) => new Promise<void>((resolve) => {
  if (signal.aborted) { resolve(); return; }
  const done = () => { clearTimeout(timer); signal.removeEventListener('abort', done); resolve(); };
  const timer = setTimeout(done, ms);
  signal.addEventListener('abort', done, { once: true });
});

/** Tries for a plan from its `attempt` until one goes back in or cancel() (the box's Cancel) stops them. */
export class Reconnector {
  private runController: AbortController | null = null;
  private hurried = false;
  private broughtForward = false;

  constructor(private readonly driver: ReconnectDriver) {}

  /** A run is going and was not cancelled or stopped. */
  get active(): boolean { return this.runController !== null && !this.runController.signal.aborted; }

  /** Stops the run without telling the driver (the page is being left). */
  stop(): void {
    this.runController?.abort();
  }

  /** Ends the wait before the next try (the network is back, the player looks at the page again). */
  tryNow(): void { this.hurried = true; }

  /** Cancel: aborts what is in flight (waits, probe, ticket) and tells the driver once. */
  cancel(): void {
    const controller = this.runController;
    if (!controller || controller.signal.aborted) return;
    controller.abort();
    this.driver.cancelled();
  }

  async run(plan: ResumePlan): Promise<void> {
    if (this.active) return;
    const controller = new AbortController();
    const { signal } = controller;
    this.runController = controller;
    const sleep = this.driver.sleep ?? wait;
    const now = this.driver.now ?? (() => performance.now());
    const rand = this.driver.rand ?? Math.random;
    const isOffline = this.driver.isOffline ?? (() => typeof navigator !== 'undefined' && navigator.onLine === false);
    let signedOut = 0;
    try {
      // A try the player brought forward (tryNow) doesn't count: looking at the page often mustn't spend them.
      for (let attempt = plan.attempt; ; attempt += this.broughtForward ? 0 : 1) {
        if (attempt >= MAX_TRIES && this.driver.gaveUp) {
          controller.abort();
          this.driver.gaveUp(plan);
          return;
        }
        this.hurried = false;
        this.broughtForward = false;
        // If the browser reports offline, wait up to OFFLINE_PROBE_AFTER_MS (30s) without burning attempts,
        // waking early on online/tryNow — then try once anyway in case navigator.onLine lied.
        if (isOffline()) {
          this.driver.onWaitingOffline?.(true);
          const offlineDeadline = now() + OFFLINE_PROBE_AFTER_MS;
          for (;;) {
            if (signal.aborted) return;
            if (!isOffline() || this.hurried) break;
            const remaining = offlineDeadline - now();
            if (remaining <= 0) break;
            this.driver.show('probing', Math.ceil(remaining / 1000), attempt);
            await sleep(Math.min(1000, remaining), signal);
          }
          this.driver.onWaitingOffline?.(false);
          if (signal.aborted) return;
          if (this.hurried) this.broughtForward = true;
        }
        // The wait before this try, counted to a deadline (a blocked event loop doesn't stretch it) for the box's countdown.
        const deadline = now() + retryDelayWithJitter(attempt, rand) * 1000;
        for (;;) {
          if (signal.aborted) return;
          const remaining = deadline - now();
          if (remaining <= 0) break;
          if (this.hurried) { this.broughtForward = true; break; }
          this.driver.show('probing', Math.ceil(remaining / 1000), attempt);
          await sleep(Math.min(1000, remaining), signal);
        }
        if (signal.aborted) return;
        this.driver.show('probing', 0, attempt);
        try { await this.driver.probe(plan, signal); } catch { if (signal.aborted) return; signedOut = 0; continue; }
        if (signal.aborted) return;
        this.driver.show('connecting', 0, attempt);
        let entry: { ticket: string; loginName: string } | 'signed-out';
        try { entry = await this.driver.ticket(plan, signal); } catch { if (signal.aborted) return; signedOut = 0; continue; }
        if (signal.aborted) return;
        if (entry === 'signed-out') {
          if (++signedOut < SIGNED_OUT_ANSWERS || !this.driver.signedOut) continue;
          controller.abort();
          this.driver.signedOut();
          return;
        }
        const next = { ...plan, attempt };
        saveResumePlan(next);
        this.driver.resume(next, entry);
        return;
      }
    } finally {
      if (this.runController === controller) this.runController = null;
    }
  }
}
