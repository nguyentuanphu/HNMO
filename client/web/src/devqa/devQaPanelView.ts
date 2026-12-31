// Live DOM host and F9 hotkey wiring for the lease-gated Dev/QA Bot panel (EN/VI).
// Strictly fail-closed: renders zero DOM nodes and leaves F9 inert unless
// masterSwitchEnabled === true and a verified HNMO-DEV-QA-LEASE-V1 lease is supplied.
// Uses createElement/textContent exclusively (zero innerHTML).

import {
  createDevQaPanelController,
  type DevQaPacing,
  type DevQaPanelGateInput,
  type DevQaPanelState,
} from './devQaPanel.js';
import type { DevQaLocale, DevQaScenarioId } from './devQaScenarios.js';

export interface DevQaPanelMountOptions {
  root?: HTMLElement;
  gateInput: DevQaPanelGateInput;
  locale: () => DevQaLocale;
  isTyping?: (event: KeyboardEvent) => boolean;
  onAction?: (action: 'play' | 'pause' | 'step' | 'stop' | 'revoke', state: DevQaPanelState) => void;
}

export interface DevQaPanelHandle {
  isAllowed: boolean;
  getState: () => DevQaPanelState;
  toggle: () => boolean;
  refresh: () => void;
  revoke: () => void;
  dispose: () => void;
}

const DEFAULT_GATE: DevQaPanelGateInput = {
  masterSwitchEnabled: false,
  lease: null,
  nowMs: 0,
};

/** Reads the fail-closed Dev/QA lease gate input supplied by the host/launcher runtime. */
export function resolveDevQaGateInput(source?: unknown): DevQaPanelGateInput {
  if (!source || typeof source !== 'object') {
    return { ...DEFAULT_GATE, nowMs: Date.now() };
  }
  const candidate = source as Partial<DevQaPanelGateInput>;
  return {
    masterSwitchEnabled: candidate.masterSwitchEnabled === true,
    lease: candidate.lease ?? null,
    nowMs: typeof candidate.nowMs === 'number' && Number.isFinite(candidate.nowMs) ? candidate.nowMs : Date.now(),
    clockHighWaterMs: candidate.clockHighWaterMs,
  };
}

function el<K extends keyof HTMLElementTagNameMap>(
  tag: K,
  className?: string,
  text?: string,
): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function buildLabels(locale: DevQaLocale) {
  const vi = locale === 'vi';
  return {
    toggle: vi ? 'Bot QA (F9)' : 'Dev Bot (F9)',
    title: vi ? 'Bảng điều khiển Bot QA' : 'Dev / QA Bot Studio',
    close: vi ? 'Đóng' : 'Close',
    scenario: vi ? 'Kịch bản' : 'Scenario',
    pacing: vi ? 'Tốc độ' : 'Pacing',
    play: vi ? 'Chạy' : 'Play',
    pause: vi ? 'Tạm dừng' : 'Pause',
    step: vi ? 'Từng bước' : 'Step',
    stop: vi ? 'Dừng' : 'Stop',
    status: vi ? 'Trạng thái' : 'State',
    bots: vi ? 'Bot hoạt động' : 'Active bots',
    steps: vi ? 'Bước' : 'Steps',
  };
}

export function mountDevQaPanel(options: DevQaPanelMountOptions): DevQaPanelHandle {
  const controller = createDevQaPanelController(options.gateInput, options.locale());
  const gate = controller.getGate();

  // Fail-closed: render zero DOM nodes and bind zero listeners when not authorized.
  if (!gate.allowed) {
    return {
      isAllowed: false,
      getState: () => controller.getState(),
      toggle: () => false,
      refresh: () => undefined,
      revoke: () => controller.revokeNow(),
      dispose: () => undefined,
    };
  }

  const host = options.root ?? document.body;
  const wrap = el('div', 'hnmo-devqa-root');
  wrap.id = 'hnmoDevQaPanel';
  wrap.style.cssText = 'position:fixed;right:12px;top:52px;z-index:9500;font-family:sans-serif;font-size:12px;color:#ece4d0;pointer-events:auto;';

  const toggleBtn = el('button', 'hnmo-devqa-toggle');
  toggleBtn.type = 'button';
  toggleBtn.style.cssText = 'padding:5px 10px;background:#1a1e28;color:#fde68a;border:1px solid #8a6d3b;cursor:pointer;font-weight:700;';

  const panel = el('section', 'hnmo-devqa-panel');
  panel.hidden = true;
  panel.style.cssText = 'margin-top:6px;width:270px;background:#11151d;border:1px solid #8a6d3b;padding:10px;display:flex;flex-direction:column;gap:8px;';

  const head = el('div');
  head.style.cssText = 'display:flex;justify-content:space-between;align-items:center;border-bottom:1px solid #353c50;padding-bottom:6px;';
  const titleEl = el('strong');
  titleEl.style.color = '#fde68a';
  const closeBtn = el('button');
  closeBtn.type = 'button';
  closeBtn.style.cssText = 'padding:2px 6px;background:#222836;color:#ece4d0;border:1px solid #4a5368;cursor:pointer;';
  head.append(titleEl, closeBtn);

  const scenarioLabel = el('label');
  scenarioLabel.style.cssText = 'display:flex;flex-direction:column;gap:3px;';
  const scenarioTitle = el('span');
  const scenarioSelect = el('select');
  scenarioSelect.style.cssText = 'background:#0c0f15;color:#ece4d0;border:1px solid #4a5368;padding:4px;';
  scenarioLabel.append(scenarioTitle, scenarioSelect);

  const pacingRow = el('div');
  pacingRow.style.cssText = 'display:flex;align-items:center;gap:6px;';
  const pacingTitle = el('span');
  const pacingBtns: { pacing: DevQaPacing; btn: HTMLButtonElement }[] = [];
  pacingRow.append(pacingTitle);
  for (const p of [1, 2, 4] as const) {
    const btn = el('button', undefined, `${p}x`);
    btn.type = 'button';
    btn.style.cssText = 'padding:3px 7px;background:#1c2230;color:#ece4d0;border:1px solid #4a5368;cursor:pointer;';
    btn.addEventListener('click', () => {
      controller.setPacing(p);
      render();
    });
    pacingBtns.push({ pacing: p, btn });
    pacingRow.append(btn);
  }

  const actions = el('div');
  actions.style.cssText = 'display:grid;grid-template-columns:1fr 1fr;gap:5px;';
  const playBtn = el('button');
  const pauseBtn = el('button');
  const stepBtn = el('button');
  const stopBtn = el('button');
  for (const b of [playBtn, pauseBtn, stepBtn, stopBtn]) {
    b.type = 'button';
    b.style.cssText = 'padding:5px 6px;background:#1c2230;color:#ece4d0;border:1px solid #6b5a3e;cursor:pointer;font-weight:600;';
  }
  actions.append(playBtn, pauseBtn, stepBtn, stopBtn);

  const statusBox = el('div');
  statusBox.style.cssText = 'background:#0c0f15;border:1px solid #2b3245;padding:6px;font-size:11px;line-height:1.45;';

  panel.append(head, scenarioLabel, pacingRow, actions, statusBox);
  wrap.append(toggleBtn, panel);
  host.append(wrap);

  function render(): void {
    const locale = options.locale();
    const L = buildLabels(locale);
    const st = controller.getState();

    wrap.hidden = !st.buttonRendered;
    panel.hidden = !st.visible || !st.buttonRendered;
    toggleBtn.textContent = L.toggle;
    titleEl.textContent = L.title;
    closeBtn.textContent = L.close;
    scenarioTitle.textContent = L.scenario;
    pacingTitle.textContent = L.pacing;
    playBtn.textContent = L.play;
    pauseBtn.textContent = L.pause;
    stepBtn.textContent = L.step;
    stopBtn.textContent = L.stop;

    if (scenarioSelect.options.length !== st.scenarios.length) {
      scenarioSelect.replaceChildren();
      for (const s of st.scenarios) {
        const opt = el('option', undefined, locale === 'vi' ? s.titleVi : s.titleEn);
        opt.value = s.id;
        scenarioSelect.append(opt);
      }
    } else {
      for (let i = 0; i < st.scenarios.length; i++) {
        const s = st.scenarios[i]!;
        scenarioSelect.options[i]!.textContent = locale === 'vi' ? s.titleVi : s.titleEn;
      }
    }
    scenarioSelect.value = st.selectedScenarioId;

    for (const item of pacingBtns) {
      item.btn.style.borderColor = st.pacing === item.pacing ? '#d4af37' : '#4a5368';
      item.btn.style.color = st.pacing === item.pacing ? '#fde68a' : '#ece4d0';
    }

    statusBox.replaceChildren();
    statusBox.append(
      el('div', undefined, `${L.status}: ${st.runState}`),
      el('div', undefined, `${L.bots}: ${st.activeVisibleBots}/${st.maxVisibleBots} (swarm ${st.activeSwarmBots}/${st.maxSwarmBots})`),
      el('div', undefined, `${L.steps}: ${st.stepCount}`),
    );
  }

  toggleBtn.addEventListener('click', () => {
    controller.handleF9Hotkey();
    render();
  });
  closeBtn.addEventListener('click', () => {
    if (controller.getState().visible) controller.handleF9Hotkey();
    render();
  });
  scenarioSelect.addEventListener('change', () => {
    controller.selectScenario(scenarioSelect.value as DevQaScenarioId);
    render();
  });
  playBtn.addEventListener('click', () => {
    controller.play(1, 0);
    render();
    options.onAction?.('play', controller.getState());
  });
  pauseBtn.addEventListener('click', () => {
    controller.pause();
    render();
    options.onAction?.('pause', controller.getState());
  });
  stepBtn.addEventListener('click', () => {
    controller.step();
    render();
    options.onAction?.('step', controller.getState());
  });
  stopBtn.addEventListener('click', () => {
    controller.stop();
    render();
    options.onAction?.('stop', controller.getState());
  });

  const onKeyDown = (event: KeyboardEvent): void => {
    if (event.key !== 'F9' || event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
    if (options.isTyping?.(event)) return;
    const toggled = controller.handleF9Hotkey();
    if (controller.getGate().allowed) {
      event.preventDefault();
      render();
      void toggled;
    }
  };
  window.addEventListener('keydown', onKeyDown);

  render();

  function dispose(): void {
    window.removeEventListener('keydown', onKeyDown);
    wrap.remove();
  }

  return {
    isAllowed: true,
    getState: () => controller.getState(),
    toggle: () => {
      const next = controller.handleF9Hotkey();
      render();
      return next;
    },
    refresh: () => render(),
    revoke: () => {
      controller.revokeNow();
      render();
      options.onAction?.('revoke', controller.getState());
      dispose();
    },
    dispose,
  };
}
