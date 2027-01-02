import type * as THREE from 'three';
import type { SmallStorage } from './autoErrors.js';
import { leavePageReload } from './ui/leaveGuard.js';

export const RELOAD_COOLDOWN_MS = 60_000;
export const RELOAD_STORAGE_KEY = 'hnmo.webgl.lastReloadAt';

export interface WebGLUnavailableContent {
  heading: string;
  lead: string;
  stepsTitle: string;
  steps: string[];
  moreTips: string[];
  reloadLabel: string;
  switchLangLabel: string;
}

/** Checks whether a 3D WebGL context can be created on the given canvas before Three.js initializes. */
export function canStartWebGL(canvas: HTMLCanvasElement): boolean {
  for (const kind of ['webgl2', 'webgl', 'experimental-webgl'] as const) {
    try {
      const ctx = canvas.getContext(kind) as (WebGLRenderingContext | WebGL2RenderingContext) | null;
      if (ctx && ctx.isContextLost?.() !== true) return true;
    } catch {
      // Blocked or throwing getContext counts as unavailable.
    }
  }
  return false;
}

let contextLostTimer: ReturnType<typeof setTimeout> | null = null;
let webglStartupFailed = false;
let probingWebGL = false;

function cancelContextLostReload(): void {
  if (contextLostTimer !== null) {
    clearTimeout(contextLostTimer);
    contextLostTimer = null;
  }
}

/** True while the full-screen WebGL unavailable screen is currently in the document. */
export function isWebGLUnavailableOpen(): boolean {
  return typeof document !== 'undefined' && typeof document.getElementById === 'function' && Boolean(document.getElementById('webgl-unavailable'));
}

/** True when a WebGL context-lost banner/reload must be suppressed (probe, failed startup, or unavailable screen open). */
export function isWebGLContextLostSuppressed(): boolean {
  return probingWebGL || webglStartupFailed || isWebGLUnavailableOpen();
}

/** Removes any WebGL context-lost banner and cancels its pending auto-reload timer. */
export function dismissWebGLContextLost(): void {
  cancelContextLostReload();
  if (typeof document !== 'undefined' && typeof document.getElementById === 'function') {
    document.getElementById('webgl-context-lost')?.remove();
  }
}

/** Resets module-level WebGL guard state (intended for isolated unit tests). */
export function resetWebGLGuardState(): void {
  cancelContextLostReload();
  webglStartupFailed = false;
  probingWebGL = false;
}

/**
 * Probes WebGL availability on a disposable offscreen canvas so the target canvas's context attributes
 * (alpha: false, stencil: true, antialias, etc.) remain exclusively owned by Three.js WebGLRenderer.
 */
function probeWebGLWithoutLockingTarget(target: HTMLCanvasElement): boolean {
  probingWebGL = true;
  try {
    if (typeof document !== 'undefined' && typeof document.createElement === 'function') {
      const probe = document.createElement('canvas');
      for (const kind of ['webgl2', 'webgl', 'experimental-webgl'] as const) {
        try {
          const ctx = probe.getContext(kind) as WebGLRenderingContext | WebGL2RenderingContext | null;
          if (ctx && ctx.isContextLost?.() !== true) {
            ctx.getExtension?.('WEBGL_lose_context')?.loseContext();
            return true;
          }
        } catch {
          // Blocked or throwing getContext counts as unavailable.
        }
      }
      return false;
    }
    return canStartWebGL(target);
  } finally {
    probingWebGL = false;
  }
}

/** Creates the WebGLRenderer only when WebGL is available, catching any creation error. */
export function createWebGLRenderer(
  canvas: HTMLCanvasElement,
  factory: () => THREE.WebGLRenderer,
): THREE.WebGLRenderer | null {
  if (!probeWebGLWithoutLockingTarget(canvas)) {
    webglStartupFailed = true;
    dismissWebGLContextLost();
    return null;
  }
  try {
    const renderer = factory();
    if (!renderer || (renderer as { getContext?: () => { isContextLost?: () => boolean } | null }).getContext?.()?.isContextLost?.() === true) {
      webglStartupFailed = true;
      dismissWebGLContextLost();
      return null;
    }
    webglStartupFailed = false;
    return renderer;
  } catch {
    webglStartupFailed = true;
    dismissWebGLContextLost();
    return null;
  }
}

/** Localized player guidance when WebGL cannot start (English and Vietnamese). */
export function webglUnavailableText(language: string): WebGLUnavailableContent {
  if (language === 'vi') {
    return {
      heading: 'Trình duyệt hoặc thiết bị của bạn không thể chạy game 3D',
      lead: 'Game 3D cần WebGL và tăng tốc phần cứng để hiển thị.',
      stepsTitle: 'Cách bật tăng tốc phần cứng:',
      steps: [
        'Chrome: Cài đặt (Settings) → Hệ thống (System) → bật "Sử dụng tăng tốc phần cứng khi có sẵn" (Use graphics acceleration when available), rồi khởi động lại Chrome.',
        'Edge: Cài đặt (Settings) → Hệ thống và hiệu suất (System and performance) → bật "Sử dụng tăng tốc phần cứng khi có sẵn" (Use hardware acceleration when available), rồi khởi động lại Edge.',
        'Safari: Kiểm tra Cài đặt Safari / thiết bị để bật WebGL (tắt giới hạn WebGL nếu có), rồi tải lại trang.',
      ],
      moreTips: [
        'Cập nhật trình duyệt lên phiên bản mới nhất.',
        'Thử thiết bị khác hoặc trình duyệt khác.',
      ],
      reloadLabel: 'Tải lại',
      switchLangLabel: 'English',
    };
  }
  return {
    heading: "Your browser or device can't run the 3D game",
    lead: 'The 3D game needs WebGL and hardware acceleration to draw the world.',
    stepsTitle: 'How to turn on hardware acceleration:',
    steps: [
      'Chrome: Settings → System → turn on "Use graphics acceleration when available" (or "Use hardware acceleration when available"), then restart Chrome.',
      'Edge: Settings → System and performance → turn on "Use hardware acceleration when available", then restart Edge.',
      'Safari: Check Safari / device settings to allow WebGL (disable any WebGL restriction), then reload the page.',
    ],
    moreTips: [
      'Update the browser to the latest version.',
      'Try another device or browser.',
    ],
    reloadLabel: 'Reload',
    switchLangLabel: 'Tiếng Việt',
  };
}

function sessionStorageOrNull(): SmallStorage | null {
  try { return window.sessionStorage; } catch { return null; }
}

/** Returns true if an automatic reload has not occurred within the last minute. */
export function canAutoReload(storage: SmallStorage | null, now = Date.now()): boolean {
  if (!storage) return true;
  try {
    const raw = storage.getItem(RELOAD_STORAGE_KEY);
    if (!raw) return true;
    const last = Number(raw);
    return !Number.isFinite(last) || last > now || now - last >= RELOAD_COOLDOWN_MS;
  } catch {
    return true;
  }
}

function recordAutoReload(storage: SmallStorage | null, now = Date.now()): void {
  if (!storage) return;
  try { storage.setItem(RELOAD_STORAGE_KEY, String(now)); } catch { /* Storage is optional. */ }
}

/** Shows the full-screen WebGL unavailable screen in the game's existing UI style. */
export function showWebGLUnavailable(initialLanguage: string): HTMLElement {
  // Keep at most one banner: the detailed hardware-acceleration guidance supersedes context-loss notices.
  dismissWebGLContextLost();
  const existing = document.getElementById('webgl-unavailable');
  if (existing) existing.remove();

  const loading = document.getElementById('loading');
  if (loading) loading.hidden = true;
  const login = document.getElementById('login');
  if (login) login.hidden = true;

  let lang = initialLanguage === 'vi' ? 'vi' : 'en';

  const backdrop = document.createElement('div');
  backdrop.id = 'webgl-unavailable';
  backdrop.setAttribute('role', 'alert');
  backdrop.style.cssText = 'position:fixed;inset:0;z-index:100;display:grid;place-items:center;padding:16px;background:radial-gradient(ellipse at center,#1a1f2e 0%,#07090f 70%);overflow-y:auto;';

  const panel = document.createElement('section');
  panel.className = 'panel';
  panel.style.cssText = 'width:min(520px,100%);display:grid;gap:12px;';

  const headerRow = document.createElement('div');
  headerRow.style.cssText = 'display:flex;justify-content:space-between;align-items:flex-start;gap:12px;';
  const title = document.createElement('h1');
  title.style.cssText = 'margin:0;font-size:18px;color:var(--gold);line-height:1.3;';
  const langBtn = document.createElement('button');
  langBtn.type = 'button';
  langBtn.style.cssText = 'flex:none;padding:4px 10px;font-size:12px;';
  headerRow.append(title, langBtn);

  const lead = document.createElement('p');
  lead.style.cssText = 'margin:0;color:var(--text);';

  const stepsTitle = document.createElement('p');
  stepsTitle.style.cssText = 'margin:0;color:var(--gold);font-size:13px;font-weight:600;';

  const stepsList = document.createElement('ul');
  stepsList.style.cssText = 'margin:0;padding-left:18px;display:grid;gap:6px;color:var(--text);font-size:13px;';

  const tipsList = document.createElement('ul');
  tipsList.style.cssText = 'margin:0;padding-left:18px;display:grid;gap:4px;color:var(--muted);font-size:13px;';

  const actions = document.createElement('div');
  actions.className = 'buttons';
  const reloadBtn = document.createElement('button');
  reloadBtn.type = 'button';
  reloadBtn.className = 'primary';
  reloadBtn.addEventListener('click', () => leavePageReload());
  actions.append(reloadBtn);

  const render = () => {
    const copy = webglUnavailableText(lang);
    title.textContent = copy.heading;
    lead.textContent = copy.lead;
    stepsTitle.textContent = copy.stepsTitle;
    stepsList.replaceChildren(...copy.steps.map((text) => {
      const li = document.createElement('li');
      li.textContent = text;
      return li;
    }));
    tipsList.replaceChildren(...copy.moreTips.map((text) => {
      const li = document.createElement('li');
      li.textContent = text;
      return li;
    }));
    reloadBtn.textContent = copy.reloadLabel;
    langBtn.textContent = copy.switchLangLabel;
  };

  langBtn.addEventListener('click', () => {
    lang = lang === 'vi' ? 'en' : 'vi';
    render();
  });

  render();
  panel.append(headerRow, lead, stepsTitle, stepsList, tipsList, actions);
  backdrop.append(panel);
  document.body.append(backdrop);
  return backdrop;
}

export interface ContextLostOptions {
  language?: () => string;
  storage?: SmallStorage | null;
  now?: () => number;
  reload?: () => void;
  delayMs?: number;
}

/** Shows a short notice on WebGL context loss and reloads at most once per minute. */
export function handleWebGLContextLost(options: ContextLostOptions = {}): { willAutoReload: boolean } {
  if (isWebGLContextLostSuppressed()) {
    dismissWebGLContextLost();
    return { willAutoReload: false };
  }
  const lang = options.language?.() === 'vi' ? 'vi' : 'en';
  const storage = options.storage !== undefined ? options.storage : sessionStorageOrNull();
  const nowFn = options.now ?? (() => Date.now());
  const reloadFn = options.reload ?? (() => leavePageReload());
  const delayMs = options.delayMs ?? 1200;

  const now = nowFn();
  const willAutoReload = canAutoReload(storage, now);
  cancelContextLostReload();
  if (willAutoReload) {
    recordAutoReload(storage, now);
    contextLostTimer = setTimeout(() => {
      contextLostTimer = null;
      reloadFn();
    }, delayMs);
  }

  let banner = document.getElementById('webgl-context-lost');
  if (!banner) {
    banner = document.createElement('div');
    banner.id = 'webgl-context-lost';
    banner.setAttribute('role', 'alert');
    banner.style.cssText = 'position:fixed;left:50%;top:18px;transform:translateX(-50%);z-index:110;display:flex;align-items:center;gap:12px;padding:10px 14px;background:var(--panel);border:1px solid var(--gold);border-radius:8px;color:var(--text);box-shadow:0 8px 24px rgba(0,0,0,.5);';
    document.body.append(banner);
  }

  const text = document.createElement('span');
  if (lang === 'vi') {
    text.textContent = willAutoReload
      ? 'Đồ họa đã dừng, đang tải lại…'
      : 'Đồ họa đã dừng. Vui lòng tải lại trang.';
  } else {
    text.textContent = willAutoReload
      ? 'Graphics stopped, reloading…'
      : 'Graphics stopped. Please reload the page.';
  }

  const reloadBtn = document.createElement('button');
  reloadBtn.type = 'button';
  reloadBtn.className = 'primary';
  reloadBtn.style.cssText = 'flex:none;padding:5px 12px;';
  reloadBtn.textContent = lang === 'vi' ? 'Tải lại' : 'Reload';
  reloadBtn.addEventListener('click', reloadFn);

  banner.replaceChildren(text, reloadBtn);
  return { willAutoReload };
}
