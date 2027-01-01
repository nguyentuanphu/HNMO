// Fail-closed DOM view & API client for the lease-gated Dev/QA Bot Studio panel (Row 134).
// Matches server/src/Web/Api/DevQaBotStudioEndpoints.cs DTOs verbatim:
//   GET  /api/admin/devqa/status
//   GET  /api/admin/devqa/lease
//   POST /api/admin/devqa/stop-all
// Strictly renders nothing and binds no hotkeys unless the verified lease gate allows it.

import {
  createDevQaPanelController,
  type DevQaPacing,
  type DevQaPanelGateInput,
  type DevQaPanelState,
} from './devQaPanel.js';
import type { DevQaLocale, DevQaScenarioId } from './devQaScenarios.js';

export const DEV_QA_STATUS_PATH = '/api/admin/devqa/status';
export const DEV_QA_LEASE_PATH = '/api/admin/devqa/lease';
export const DEV_QA_STOP_ALL_PATH = '/api/admin/devqa/stop-all';

/** Matches DevQaStatusResponseDto in DevQaBotStudioEndpoints.cs. */
export interface DevQaStatusResponse {
  featureAllowed: boolean;
  leaseValid: boolean;
  errorCode?: string | null;
  activeVisibleBots: number;
  activeSwarmBots: number;
}

/** Matches DevQaStopAllResponseDto in DevQaBotStudioEndpoints.cs. */
export interface DevQaStopAllResponse {
  stoppedCount: number;
}

const FAIL_CLOSED_STATUS: DevQaStatusResponse = {
  featureAllowed: false,
  leaseValid: false,
  errorCode: 'unavailable',
  activeVisibleBots: 0,
  activeSwarmBots: 0,
};

function resolveEndpoint(path: string, baseUrl?: string): string {
  if (!baseUrl) return path;
  return `${baseUrl.replace(/\/+$/, '')}${path}`;
}

export async function fetchDevQaStatus(
  options: { baseUrl?: string; fetchImpl?: typeof fetch; signal?: AbortSignal } = {},
): Promise<DevQaStatusResponse> {
  const f = options.fetchImpl ?? globalThis.fetch;
  if (!f) return { ...FAIL_CLOSED_STATUS };
  try {
    const res = await f(resolveEndpoint(DEV_QA_STATUS_PATH, options.baseUrl), {
      method: 'GET',
      cache: 'no-store',
      credentials: 'same-origin',
      signal: options.signal,
    });
    if (!res.ok) return { ...FAIL_CLOSED_STATUS, errorCode: `http-${res.status}` };
    const body = (await res.json()) as Partial<DevQaStatusResponse>;
    return {
      featureAllowed: body.featureAllowed === true,
      leaseValid: body.leaseValid === true,
      errorCode: typeof body.errorCode === 'string' ? body.errorCode : null,
      activeVisibleBots: typeof body.activeVisibleBots === 'number' && Number.isFinite(body.activeVisibleBots) ? Math.max(0, Math.trunc(body.activeVisibleBots)) : 0,
      activeSwarmBots: typeof body.activeSwarmBots === 'number' && Number.isFinite(body.activeSwarmBots) ? Math.max(0, Math.trunc(body.activeSwarmBots)) : 0,
    };
  } catch {
    return { ...FAIL_CLOSED_STATUS };
  }
}

export async function fetchDevQaLeaseEnvelope(
  options: { baseUrl?: string; fetchImpl?: typeof fetch; signal?: AbortSignal } = {},
): Promise<string | null> {
  const f = options.fetchImpl ?? globalThis.fetch;
  if (!f) return null;
  try {
    const res = await f(resolveEndpoint(DEV_QA_LEASE_PATH, options.baseUrl), {
      method: 'GET',
      cache: 'no-store',
      credentials: 'same-origin',
      signal: options.signal,
    });
    if (!res.ok) return null;
    const text = await res.text();
    return text.trim().length > 0 ? text : null;
  } catch {
    return null;
  }
}

export async function postDevQaStopAll(
  options: { baseUrl?: string; fetchImpl?: typeof fetch; signal?: AbortSignal } = {},
): Promise<DevQaStopAllResponse | null> {
  const f = options.fetchImpl ?? globalThis.fetch;
  if (!f) return null;
  try {
    const res = await f(resolveEndpoint(DEV_QA_STOP_ALL_PATH, options.baseUrl), {
      method: 'POST',
      cache: 'no-store',
      credentials: 'same-origin',
      signal: options.signal,
    });
    if (!res.ok) return null;
    const body = (await res.json()) as Partial<DevQaStopAllResponse>;
    return {
      stoppedCount: typeof body.stoppedCount === 'number' && Number.isFinite(body.stoppedCount) ? Math.max(0, Math.trunc(body.stoppedCount)) : 0,
    };
  } catch {
    return null;
  }
}

export interface DevQaPanelMountOptions {
  host: HTMLElement;
  gateInput: DevQaPanelGateInput;
  locale?: DevQaLocale;
  /** Defaults to false so windowKeys.ts F9 ('topRaces') is not shadowed unless explicitly requested by a dev host. */
  bindF9Hotkey?: boolean;
  onStopAll?: () => void | Promise<unknown>;
  onStateChange?: (state: DevQaPanelState) => void;
}

export interface DevQaPanelMountHandle {
  getState: () => DevQaPanelState;
  toggle: () => boolean;
  revoke: () => void;
  dispose: () => void;
}

function isEditableTarget(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) return false;
  const tag = target.tagName;
  return tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || target.isContentEditable;
}

export function mountDevQaPanel(options: DevQaPanelMountOptions): DevQaPanelMountHandle {
  const locale: DevQaLocale = options.locale === 'vi' ? 'vi' : 'en';
  const isVi = locale === 'vi';
  const controller = createDevQaPanelController(options.gateInput, locale);

  // Strictly fail-closed: render nothing and attach no listeners when gated off.
  if (!controller.getGate().allowed) {
    return {
      getState: () => controller.getState(),
      toggle: () => false,
      revoke: () => controller.revokeNow(),
      dispose: () => undefined,
    };
  }

  const root = document.createElement('div');
  root.id = 'hnmo-devqa-root';
  root.setAttribute('role', 'region');
  root.setAttribute('aria-label', isVi ? 'Bảng điều khiển Bot QA' : 'Dev QA Bot Studio');
  Object.assign(root.style, {
    position: 'fixed',
    right: '12px',
    bottom: '12px',
    zIndex: '9999',
    fontFamily: 'system-ui, sans-serif',
    fontSize: '12px',
    color: '#f2f4f8',
  });

  const toggleBtn = document.createElement('button');
  toggleBtn.type = 'button';
  toggleBtn.id = 'hnmo-devqa-toggle';
  toggleBtn.textContent = controller.getState().labels.button;
  Object.assign(toggleBtn.style, {
    background: '#1f2937',
    color: '#f9fafb',
    border: '1px solid #4b5563',
    borderRadius: '6px',
    padding: '6px 10px',
    cursor: 'pointer',
  });

  const panel = document.createElement('div');
  panel.id = 'hnmo-devqa-panel';
  panel.hidden = true;
  Object.assign(panel.style, {
    marginTop: '6px',
    width: '280px',
    background: 'rgba(17, 24, 39, 0.96)',
    border: '1px solid #4b5563',
    borderRadius: '8px',
    padding: '10px',
    boxShadow: '0 8px 24px rgba(0,0,0,0.45)',
  });

  const scenarioLabel = document.createElement('label');
  scenarioLabel.textContent = isVi ? 'Kịch bản: ' : 'Scenario: ';
  scenarioLabel.htmlFor = 'hnmo-devqa-scenario';

  const scenarioSelect = document.createElement('select');
  scenarioSelect.id = 'hnmo-devqa-scenario';
  Object.assign(scenarioSelect.style, {
    width: '100%',
    marginTop: '4px',
    marginBottom: '8px',
    background: '#111827',
    color: '#f9fafb',
    border: '1px solid #4b5563',
    borderRadius: '4px',
    padding: '4px',
  });
  for (const s of controller.getState().scenarios) {
    const opt = document.createElement('option');
    opt.value = s.id;
    opt.textContent = isVi ? s.titleVi : s.titleEn;
    scenarioSelect.append(opt);
  }

  const pacingRow = document.createElement('div');
  Object.assign(pacingRow.style, { display: 'flex', gap: '4px', alignItems: 'center', marginBottom: '8px' });
  const pacingTitle = document.createElement('span');
  pacingTitle.textContent = `${controller.getState().labels.pacing}:`;
  pacingRow.append(pacingTitle);
  const pacingButtons = new Map<DevQaPacing, HTMLButtonElement>();
  for (const pacing of [1, 2, 4] as const) {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.textContent = `${pacing}x`;
    btn.dataset.pacing = String(pacing);
    Object.assign(btn.style, {
      background: '#1f2937',
      color: '#f9fafb',
      border: '1px solid #4b5563',
      borderRadius: '4px',
      padding: '2px 8px',
      cursor: 'pointer',
    });
    btn.addEventListener('click', () => {
      controller.setPacing(pacing);
      render();
    });
    pacingButtons.set(pacing, btn);
    pacingRow.append(btn);
  }

  const controls = document.createElement('div');
  Object.assign(controls.style, { display: 'flex', gap: '4px', marginBottom: '8px' });
  const makeActionBtn = (id: string, text: string, onClick: () => void): HTMLButtonElement => {
    const btn = document.createElement('button');
    btn.type = 'button';
    btn.id = id;
    btn.textContent = text;
    Object.assign(btn.style, {
      flex: '1',
      background: '#374151',
      color: '#f9fafb',
      border: '1px solid #6b7280',
      borderRadius: '4px',
      padding: '4px 6px',
      cursor: 'pointer',
    });
    btn.addEventListener('click', onClick);
    return btn;
  };

  const labels = controller.getState().labels;
  const playBtn = makeActionBtn('hnmo-devqa-play', labels.play, () => { controller.play(1, 0); render(); });
  const pauseBtn = makeActionBtn('hnmo-devqa-pause', labels.pause, () => { controller.pause(); render(); });
  const stepBtn = makeActionBtn('hnmo-devqa-step', labels.step, () => { controller.step(); render(); });
  const stopBtn = makeActionBtn('hnmo-devqa-stop', labels.stop, () => {
    controller.stop();
    render();
    void options.onStopAll?.();
  });
  controls.append(playBtn, pauseBtn, stepBtn, stopBtn);

  const statusLine = document.createElement('div');
  statusLine.id = 'hnmo-devqa-status';
  statusLine.setAttribute('role', 'status');
  statusLine.style.color = '#d1d5db';

  panel.append(scenarioLabel, scenarioSelect, pacingRow, controls, statusLine);
  root.append(toggleBtn, panel);
  options.host.append(root);

  const render = (): void => {
    const st = controller.getState();
    if (!st.buttonRendered) {
      teardown();
      return;
    }
    panel.hidden = !st.visible;
    scenarioSelect.value = st.selectedScenarioId;
    for (const [pacing, btn] of pacingButtons) {
      btn.style.borderColor = st.pacing === pacing ? '#60a5fa' : '#4b5563';
      btn.style.background = st.pacing === pacing ? '#1e3a8a' : '#1f2937';
    }
    statusLine.textContent = isVi
      ? `Trạng thái: ${st.runState} · Bot: ${st.activeVisibleBots}/${st.maxVisibleBots} · Swarm: ${st.activeSwarmBots}/${st.maxSwarmBots} · Bước: ${st.stepCount}`
      : `State: ${st.runState} · Visible: ${st.activeVisibleBots}/${st.maxVisibleBots} · Swarm: ${st.activeSwarmBots}/${st.maxSwarmBots} · Steps: ${st.stepCount}`;
    options.onStateChange?.(st);
  };

  scenarioSelect.addEventListener('change', () => {
    controller.selectScenario(scenarioSelect.value as DevQaScenarioId);
    render();
  });
  toggleBtn.addEventListener('click', () => {
    controller.handleF9Hotkey();
    render();
  });

  const onKeyDown = (event: KeyboardEvent): void => {
    if (event.key !== 'F9' || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
    if (isEditableTarget(event.target)) return;
    event.preventDefault();
    controller.handleF9Hotkey();
    render();
  };
  if (options.bindF9Hotkey === true) {
    window.addEventListener('keydown', onKeyDown);
  }

  let disposed = false;
  const teardown = (): void => {
    if (disposed) return;
    disposed = true;
    if (options.bindF9Hotkey === true) {
      window.removeEventListener('keydown', onKeyDown);
    }
    root.remove();
  };

  render();

  return {
    getState: () => controller.getState(),
    toggle: () => {
      if (disposed) return false;
      const open = controller.handleF9Hotkey();
      render();
      return open;
    },
    revoke: () => {
      controller.revokeNow();
      teardown();
      options.onStateChange?.(controller.getState());
    },
    dispose: () => {
      teardown();
    },
  };
}
