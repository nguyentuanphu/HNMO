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
  speedMultiplier: number;
  fastClickToMove: boolean;
  blockReason: string | null;
}

export interface TestModeSpeedPayload {
  available?: boolean;
  eligible?: boolean;
  speedMultiplier?: number;
  fastClickToMove?: boolean;
  blockReason?: string | null;
}

export function normalizeTestSpeedMultiplier(value: number): number {
  if (!Number.isFinite(value) || value <= OFF_TEST_SPEED_MULTIPLIER) return OFF_TEST_SPEED_MULTIPLIER;
  return Math.min(MAX_TEST_SPEED_MULTIPLIER, Math.max(MIN_TEST_SPEED_MULTIPLIER, Math.round(value)));
}

const OFF_STATE: TestModeSpeedState = {
  available: false,
  eligible: false,
  speedMultiplier: OFF_TEST_SPEED_MULTIPLIER,
  fastClickToMove: false,
  blockReason: null,
};

export class TestModeSpeedController {
  private state: TestModeSpeedState = { ...OFF_STATE };
  private activeLogin = '';
  private activeSeason = '';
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

  resetSession(): void {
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
        fastClickToMove: false,
        blockReason: payload?.blockReason ?? null,
      });
    }

    return this.setState({
      available: true,
      eligible: true,
      speedMultiplier: normalizeTestSpeedMultiplier(payload.speedMultiplier ?? OFF_TEST_SPEED_MULTIPLIER),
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

    try {
      const params = new URLSearchParams({ login: this.activeLogin });
      if (this.activeSeason) params.set('season', this.activeSeason);
      const res = await fetchFn(`/portal/test-speed?${params.toString()}`, { cache: 'no-store' });
      if (!res.ok) return this.setState({ ...OFF_STATE });
      const data = (await res.json()) as TestModeSpeedPayload;
      return this.applyServerState(data);
    } catch {
      return this.setState({ ...OFF_STATE });
    }
  }

  async update(
    next: { speedMultiplier: number; fastClickToMove: boolean },
    fetchFn: typeof fetch = fetch,
  ): Promise<TestModeSpeedState> {
    if (!isTestHost(this.getHostname()) || !this.activeLogin) {
      return this.setState({ ...OFF_STATE });
    }

    const normalized = normalizeTestSpeedMultiplier(next.speedMultiplier);
    try {
      const query = this.activeSeason ? `?season=${encodeURIComponent(this.activeSeason)}` : '';
      const res = await fetchFn(`/portal/test-speed${query}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          speedMultiplier: normalized,
          fastClickToMove: Boolean(next.fastClickToMove),
          loginName: this.activeLogin,
        }),
      });
      if (!res.ok) {
        if (res.status === 403) return this.setState({ ...this.state, eligible: false, speedMultiplier: 1, fastClickToMove: false });
        return this.snapshot;
      }
      const data = (await res.json()) as TestModeSpeedPayload;
      return this.applyServerState(data);
    } catch {
      return this.snapshot;
    }
  }

  private setState(next: TestModeSpeedState): TestModeSpeedState {
    this.state = next;
    for (const listener of this.listeners) listener(this.snapshot);
    return this.snapshot;
  }
}
