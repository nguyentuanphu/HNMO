// Host-only Test-mode speed (x2..x100) and fast click-to-move controller (i230).
// Strictly off by default, restricted to local test hosts (-demo), and never enabled for real player accounts.
import { isTestHost } from '../devLogin.js';

export const OFF_TEST_SPEED_MULTIPLIER = 1;
export const MIN_TEST_SPEED_MULTIPLIER = 2;
export const MAX_TEST_SPEED_MULTIPLIER = 100;
export const TEST_SPEED_PRESETS = [1, 2, 5, 10, 25, 50, 100] as const;

export interface TestModeSpeedState {
  available: boolean;
  eligible: boolean;
  /** The speed that applies now. */
  speedMultiplier: number;
  /** The speed the host chose: it waits (speedMultiplier 1) while another player is on the map. */
  chosenMultiplier: number;
  fastClickToMove: boolean;
  blockReason: string | null;
}

export interface TestModeSpeedPayload {
  available?: boolean;
  eligible?: boolean;
  speedMultiplier?: number;
  chosenMultiplier?: number;
  fastClickToMove?: boolean;
  blockReason?: string | null;
}

/** How often the game asks for the speed while Test mode is on: the server sets it back when another player comes. */
export const TEST_SPEED_POLL_MS = 2000;

/** Answers that don't change while this account plays. */
const FINAL_BLOCK_REASONS: readonly string[] = ['test_mode_off', 'real_account', 'host_only'];

export function normalizeTestSpeedMultiplier(value: number): number {
  if (!Number.isFinite(value) || value <= OFF_TEST_SPEED_MULTIPLIER) return OFF_TEST_SPEED_MULTIPLIER;
  return Math.min(MAX_TEST_SPEED_MULTIPLIER, Math.max(MIN_TEST_SPEED_MULTIPLIER, Math.round(value)));
}

const OFF_STATE: TestModeSpeedState = {
  available: false,
  eligible: false,
  speedMultiplier: OFF_TEST_SPEED_MULTIPLIER,
  chosenMultiplier: OFF_TEST_SPEED_MULTIPLIER,
  fastClickToMove: false,
  blockReason: null,
};

export class TestModeSpeedController {
  private state: TestModeSpeedState = { ...OFF_STATE };
  private activeLogin = '';
  private activeSeason = '';
  /** Counts the sessions, so that an answer for the last one changes nothing. */
  private session = 0;
  /** Counts the changes made here, so that a poll sent before one doesn't set the old speed back. */
  private changes = 0;
  private pollTimer: ReturnType<typeof setTimeout> | undefined;
  private readonly listeners = new Set<(state: TestModeSpeedState) => void>();

  constructor(private readonly getHostname: () => string = () => (typeof location !== 'undefined' ? location.hostname : '')) {}

  get snapshot(): TestModeSpeedState {
    return { ...this.state };
  }

  onChange(listener: (state: TestModeSpeedState) => void): () => void {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  }

  isHostUiAllowed(): boolean {
    return isTestHost(this.getHostname()) && this.state.available && this.state.eligible;
  }

  effectiveMultiplier(): number {
    if (!this.isHostUiAllowed()) return OFF_TEST_SPEED_MULTIPLIER;
    return normalizeTestSpeedMultiplier(this.state.speedMultiplier);
  }

  effectiveFastClickToMove(): boolean {
    return this.isHostUiAllowed() && this.state.fastClickToMove;
  }

  scaleDelta(dt: number): number {
    if (!Number.isFinite(dt) || dt <= 0) return 0;
    return dt * this.effectiveMultiplier();
  }

  /** The state for the settings window: the chosen speed, and whether it waits for another player to leave the map. */
  get uiState(): { visible: boolean; speedMultiplier: number; waiting: boolean; fastClickToMove: boolean } {
    const visible = this.isHostUiAllowed();
    const chosen = visible ? this.state.chosenMultiplier : OFF_TEST_SPEED_MULTIPLIER;
    return { visible, speedMultiplier: chosen, waiting: chosen > this.effectiveMultiplier(), fastClickToMove: this.effectiveFastClickToMove() };
  }

  /** Asks for the speed now and every two seconds, until the session ends or the server says it can't ever apply. */
  watch(login: string, season?: string | null, fetchFn: typeof fetch = fetch, pollMs = TEST_SPEED_POLL_MS): void {
    this.resetSession();
    const session = this.session;
    const ask = async (): Promise<void> => {
      const state = await this.refresh(login, season, fetchFn);
      if (session !== this.session || !this.activeLogin || !isTestHost(this.getHostname())) return;
      if (state.blockReason && FINAL_BLOCK_REASONS.includes(state.blockReason)) return;
      this.pollTimer = setTimeout(() => { void ask(); }, pollMs);
    };
    void ask();
  }

  resetSession(): void {
    this.session++;
    clearTimeout(this.pollTimer);
    this.activeLogin = '';
    this.activeSeason = '';
    this.setState({ ...OFF_STATE });
  }

  applyServerState(payload: TestModeSpeedPayload | null | undefined): TestModeSpeedState {
    if (!isTestHost(this.getHostname()) || !payload?.available || !payload?.eligible) {
      return this.setState({
        available: Boolean(isTestHost(this.getHostname()) && payload?.available),
        eligible: false,
        speedMultiplier: OFF_TEST_SPEED_MULTIPLIER,
        chosenMultiplier: OFF_TEST_SPEED_MULTIPLIER,
        fastClickToMove: false,
        blockReason: payload?.blockReason ?? null,
      });
    }

    const speedMultiplier = normalizeTestSpeedMultiplier(payload.speedMultiplier ?? OFF_TEST_SPEED_MULTIPLIER);
    return this.setState({
      available: true,
      eligible: true,
      speedMultiplier,
      chosenMultiplier: normalizeTestSpeedMultiplier(payload.chosenMultiplier ?? speedMultiplier),
      fastClickToMove: Boolean(payload.fastClickToMove),
      blockReason: payload.blockReason ?? null,
    });
  }

  async refresh(
    login: string,
    season?: string | null,
    fetchFn: typeof fetch = fetch,
  ): Promise<TestModeSpeedState> {
    this.activeLogin = login.trim();
    this.activeSeason = season?.trim() ?? '';
    if (!isTestHost(this.getHostname()) || !this.activeLogin) {
      return this.setState({ ...OFF_STATE });
    }

    const session = this.session;
    const changes = this.changes;
    try {
      const params = new URLSearchParams({ login: this.activeLogin });
      if (this.activeSeason) params.set('season', this.activeSeason);
      const res = await fetchFn(`/portal/test-speed?${params.toString()}`, { cache: 'no-store' });
      const data = res.ok || res.status === 403 ? (await res.json()) as TestModeSpeedPayload : null;
      if (session !== this.session || changes !== this.changes) return this.snapshot; // an old answer
      return this.applyServerState(data);
    } catch {
      return session === this.session ? this.setState({ ...OFF_STATE }) : this.snapshot;
    }
  }

  async update(
    next: { speedMultiplier: number; fastClickToMove: boolean },
    fetchFn: typeof fetch = fetch,
  ): Promise<TestModeSpeedState> {
    if (!isTestHost(this.getHostname()) || !this.activeLogin) {
      return this.setState({ ...OFF_STATE });
    }

    const session = this.session;
    this.changes++;
    const normalized = normalizeTestSpeedMultiplier(next.speedMultiplier);
    try {
      const query = this.activeSeason ? `?season=${encodeURIComponent(this.activeSeason)}` : '';
      const res = await fetchFn(`/portal/test-speed${query}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-HNMO-Session': '1' },
        body: JSON.stringify({
          speedMultiplier: normalized,
          fastClickToMove: Boolean(next.fastClickToMove),
          loginName: this.activeLogin,
        }),
      });
      if (!res.ok && res.status !== 403) return this.snapshot;
      const data = (await res.json()) as TestModeSpeedPayload;
      if (session !== this.session) return this.snapshot;
      this.changes++;
      return this.applyServerState(data);
    } catch {
      return this.snapshot;
    }
  }

  private setState(next: TestModeSpeedState): TestModeSpeedState {
    const changed = JSON.stringify(next) !== JSON.stringify(this.state);
    this.state = next;
    if (!changed) return this.snapshot; // most polls
    for (const listener of this.listeners) listener(this.snapshot);
    return this.snapshot;
  }
}
