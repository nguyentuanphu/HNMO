// Lease-gated F9 / 🤖 Dev Bot floating control panel model for Web Client.
// Strictly invisible and inert (never loads or exposes controls) unless a valid,
// non-expired, non-revoked HNMO-DEV-QA-LEASE-V1 lease is verified and master
// switch dev-qa:bot-studio is true. Zero deps, strict TS.

import {
  DEV_QA_SCENARIOS,
  type DevQaLocale,
  type DevQaReportPayload,
  type DevQaScenarioId,
  type DevQaScenarioSpec,
} from './devQaScenarios.js';

export const DEV_QA_LEASE_DOMAIN = 'HNMO-DEV-QA-LEASE-V1';
export const DEV_QA_SWITCH = 'dev-qa:bot-studio';
export const CLOCK_SKEW_TOLERANCE_MS = 5 * 60 * 1000; // 5 minutes

export type DevQaPacing = 1 | 2 | 4;
export type DevQaRunState = 'idle' | 'running' | 'paused' | 'stopped';

export interface VerifiedDevQaLease {
  leaseId: string;
  domain: string;
  featureSwitch: string;
  issuedAtUtc: string;
  expiresAtUtc: string;
  revoked: boolean;
  maxVisibleBots: number;
  maxSwarmBots: number;
  allowIsolatedTestSpeedMultiplier: boolean;
  isIsolatedTestMode?: boolean;
  signatureVerified: boolean;
}

export interface DevQaPanelGateInput {
  masterSwitchEnabled: boolean;
  lease: VerifiedDevQaLease | null | undefined;
  nowMs: number;
  clockHighWaterMs?: number;
}

export type DevQaGateResult =
  | { allowed: true; maxVisibleBots: number; maxSwarmBots: number; testSpeedAllowed: boolean }
  | { allowed: false; reason: string };

export function evaluateDevQaLeaseGate(input: DevQaPanelGateInput): DevQaGateResult {
  if (!input.masterSwitchEnabled) {
    return { allowed: false, reason: 'master-switch-off' };
  }
  const lease = input.lease;
  if (!lease || lease.signatureVerified !== true) {
    return { allowed: false, reason: 'missing-or-unverified-lease' };
  }
  if (lease.domain !== DEV_QA_LEASE_DOMAIN || lease.featureSwitch !== DEV_QA_SWITCH) {
    return { allowed: false, reason: 'invalid-lease-domain' };
  }
  if (lease.revoked === true) {
    return { allowed: false, reason: 'lease-revoked' };
  }

  const issuedMs = Date.parse(lease.issuedAtUtc);
  const expiresMs = Date.parse(lease.expiresAtUtc);
  if (!Number.isFinite(issuedMs) || !Number.isFinite(expiresMs) || expiresMs <= issuedMs) {
    return { allowed: false, reason: 'invalid-lease-timestamps' };
  }
  if (issuedMs > input.nowMs + CLOCK_SKEW_TOLERANCE_MS) {
    return { allowed: false, reason: 'issued-in-future' };
  }
  if (input.nowMs >= expiresMs) {
    return { allowed: false, reason: 'lease-expired' };
  }
  if (
    input.clockHighWaterMs !== undefined
    && Number.isFinite(input.clockHighWaterMs)
    && input.nowMs < input.clockHighWaterMs - CLOCK_SKEW_TOLERANCE_MS
  ) {
    return { allowed: false, reason: 'clock-rollback-detected' };
  }

  const maxVisibleBots = Math.min(5, Math.max(1, Math.trunc(lease.maxVisibleBots)));
  const maxSwarmBots = Math.min(50, Math.max(10, Math.trunc(lease.maxSwarmBots)));
  // Hard-locked OFF on production hosts even if lease flag is true.
  const testSpeedAllowed = lease.allowIsolatedTestSpeedMultiplier === true && lease.isIsolatedTestMode === true;

  return { allowed: true, maxVisibleBots, maxSwarmBots, testSpeedAllowed };
}

export interface DevQaPanelState {
  visible: boolean;
  buttonRendered: boolean;
  hotkeyActive: boolean;
  runState: DevQaRunState;
  selectedScenarioId: DevQaScenarioId;
  pacing: DevQaPacing;
  mapFilter: number | 'all';
  classFilter: number | 'all';
  activeVisibleBots: number;
  activeSwarmBots: number;
  maxVisibleBots: number;
  maxSwarmBots: number;
  testServerSpeedMultiplier: number;
  stepCount: number;
  scenarios: readonly DevQaScenarioSpec[];
  labels: {
    button: string;
    play: string;
    pause: string;
    step: string;
    stop: string;
    pacing: string;
    mapFilter: string;
    classFilter: string;
  };
}

export function createDevQaPanelController(
  gateInput: DevQaPanelGateInput,
  locale: DevQaLocale = 'en',
) {
  const isVi = locale === 'vi';
  let currentGate = evaluateDevQaLeaseGate(gateInput);

  const state: DevQaPanelState = {
    visible: false,
    buttonRendered: currentGate.allowed,
    hotkeyActive: currentGate.allowed,
    runState: 'idle',
    selectedScenarioId: 'new-player-flow',
    pacing: 1,
    mapFilter: 'all',
    classFilter: 'all',
    activeVisibleBots: 0,
    activeSwarmBots: 0,
    maxVisibleBots: currentGate.allowed ? currentGate.maxVisibleBots : 0,
    maxSwarmBots: currentGate.allowed ? currentGate.maxSwarmBots : 0,
    testServerSpeedMultiplier: 1,
    stepCount: 0,
    scenarios: DEV_QA_SCENARIOS,
    labels: {
      button: isVi ? '🤖 Bot QA' : '🤖 Dev Bot',
      play: isVi ? 'Chạy' : 'Play',
      pause: isVi ? 'Tạm dừng' : 'Pause',
      step: isVi ? 'Từng bước' : 'Step',
      stop: isVi ? 'Dừng' : 'Stop',
      pacing: isVi ? 'Tốc độ' : 'Pacing',
      mapFilter: isVi ? 'Bản đồ' : 'Map',
      classFilter: isVi ? 'Lớp nhân vật' : 'Class',
    },
  };

  function revokeNow(): void {
    currentGate = { allowed: false, reason: 'lease-revoked' };
    state.visible = false;
    state.buttonRendered = false;
    state.hotkeyActive = false;
    state.runState = 'stopped';
    state.activeVisibleBots = 0;
    state.activeSwarmBots = 0;
    state.maxVisibleBots = 0;
    state.maxSwarmBots = 0;
    state.testServerSpeedMultiplier = 1;
  }

  return {
    getState: (): DevQaPanelState => ({ ...state }),
    getGate: (): DevQaGateResult => currentGate,
    handleF9Hotkey: (): boolean => {
      if (!currentGate.allowed || !state.hotkeyActive) return false;
      state.visible = !state.visible;
      return state.visible;
    },
    selectScenario: (id: DevQaScenarioId): void => {
      if (!currentGate.allowed) return;
      if (DEV_QA_SCENARIOS.some((s) => s.id === id)) {
        state.selectedScenarioId = id;
      }
    },
    setPacing: (pacing: DevQaPacing): void => {
      if (!currentGate.allowed) return;
      state.pacing = pacing === 2 || pacing === 4 ? pacing : 1;
    },
    setTestServerSpeedMultiplier: (multiplier: number): boolean => {
      if (!currentGate.allowed || !currentGate.testSpeedAllowed) {
        state.testServerSpeedMultiplier = 1;
        return false;
      }
      if (!Number.isFinite(multiplier) || multiplier < 1 || multiplier > 4) return false;
      state.testServerSpeedMultiplier = multiplier;
      return true;
    },
    setFilters: (mapFilter: number | 'all', classFilter: number | 'all'): void => {
      if (!currentGate.allowed) return;
      state.mapFilter = mapFilter;
      state.classFilter = classFilter;
    },
    play: (visibleBots = 1, swarmBots = 0): boolean => {
      if (!currentGate.allowed) return false;
      state.runState = 'running';
      state.activeVisibleBots = Math.min(currentGate.maxVisibleBots, Math.max(0, Math.trunc(visibleBots)));
      state.activeSwarmBots = Math.min(currentGate.maxSwarmBots, Math.max(0, Math.trunc(swarmBots)));
      return true;
    },
    pause: (): void => {
      if (!currentGate.allowed || state.runState !== 'running') return;
      state.runState = 'paused';
    },
    step: (): boolean => {
      if (!currentGate.allowed) return false;
      state.runState = 'paused';
      state.stepCount += 1;
      return true;
    },
    stop: (): void => {
      state.runState = 'stopped';
      state.activeVisibleBots = 0;
      state.activeSwarmBots = 0;
    },
    revokeNow,
  };
}

export function buildReportUploadRequest(
  endpointUrl: string,
  report: DevQaReportPayload,
): { url: string; method: 'POST'; headers: Record<string, string>; body: string } | null {
  try {
    const parsed = new URL(endpointUrl);
    if (parsed.protocol !== 'https:') return null;
    return {
      url: parsed.toString(),
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(report),
    };
  } catch {
    return null;
  }
}
