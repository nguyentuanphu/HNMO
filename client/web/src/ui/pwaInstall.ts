// PWA install prompt, iOS Add-to-Home-Screen hint, and service worker update banner.
// Safe on non-secure origins (e.g. HTTP over LAN/Tailscale) where navigator.serviceWorker is absent.

import { currentLanguage } from '../i18n.js';

export interface BeforeInstallPromptEvent extends Event {
  prompt(): Promise<void>;
  userChoice?: Promise<{ outcome: 'accepted' | 'dismissed' }>;
}

let deferredPrompt: BeforeInstallPromptEvent | null = null;
let initialized = false;
const promptListeners = new Set<() => void>();

export function isServiceWorkerSupported(): boolean {
  return typeof navigator !== 'undefined' && 'serviceWorker' in navigator && Boolean(navigator.serviceWorker);
}

export function isStandalonePwa(): boolean {
  if (typeof window === 'undefined') return false;
  const matchStandalone = window.matchMedia?.('(display-mode: fullscreen), (display-mode: standalone)').matches ?? false;
  const iosStandalone = (navigator as Navigator & { standalone?: boolean }).standalone === true;
  return matchStandalone || iosStandalone;
}

export function isIosSafari(): boolean {
  if (typeof navigator === 'undefined') return false;
  const ua = navigator.userAgent || '';
  const isIos = /iPad|iPhone|iPod/.test(ua) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  return isIos && /Safari/i.test(ua) && !/CriOS|FxiOS|EdgiOS/i.test(ua);
}

export function canPromptInstall(): boolean {
  return deferredPrompt !== null;
}

export async function triggerInstallPrompt(): Promise<boolean> {
  if (!deferredPrompt) return false;
  const prompt = deferredPrompt;
  deferredPrompt = null;
  notifyPromptListeners();
  try {
    await prompt.prompt();
    return true;
  } catch {
    return false;
  }
}

export function onInstallPromptChange(listener: () => void): () => void {
  promptListeners.add(listener);
  return () => { promptListeners.delete(listener); };
}

function notifyPromptListeners(): void {
  for (const listener of promptListeners) {
    try { listener(); } catch { /* ignore listener errors */ }
  }
}

/** Show a non-intrusive reload prompt when a new service worker replaces an existing one. */
export function showSwUpdateBanner(): void {
  if (typeof document === 'undefined') return;
  if (document.getElementById('hnmoSwUpdateBanner')) return;
  const vi = currentLanguage() === 'vi';
  const banner = document.createElement('div');
  banner.id = 'hnmoSwUpdateBanner';
  banner.setAttribute('role', 'status');
  banner.style.cssText = [
    'position:fixed',
    'left:50%',
    'bottom:14px',
    'transform:translateX(-50%)',
    'z-index:9999',
    'display:flex',
    'align-items:center',
    'gap:10px',
    'padding:8px 14px',
    'border-radius:8px',
    'background:rgba(18,16,13,0.94)',
    'border:1px solid rgba(212,175,55,0.55)',
    'color:#f4e9d2',
    'font:13px/1.35 system-ui,sans-serif',
    'box-shadow:0 6px 20px rgba(0,0,0,0.45)',
  ].join(';');

  const text = document.createElement('span');
  text.textContent = vi
    ? 'Có bản cập nhật mới — chạm để tải lại'
    : 'New version available — tap to reload';

  const reloadBtn = document.createElement('button');
  reloadBtn.type = 'button';
  reloadBtn.textContent = vi ? 'Tải lại' : 'Reload';
  reloadBtn.style.cssText = [
    'padding:4px 10px',
    'border-radius:5px',
    'border:1px solid #d4af37',
    'background:#d4af37',
    'color:#14120e',
    'font-weight:600',
    'cursor:pointer',
  ].join(';');
  reloadBtn.addEventListener('click', () => {
    window.location.reload();
  });

  const closeBtn = document.createElement('button');
  closeBtn.type = 'button';
  closeBtn.textContent = 'x';
  closeBtn.setAttribute('aria-label', vi ? 'Đóng' : 'Close');
  closeBtn.style.cssText = [
    'padding:2px 6px',
    'border:none',
    'background:transparent',
    'color:#c8bca6',
    'cursor:pointer',
    'font-size:14px',
  ].join(';');
  closeBtn.addEventListener('click', () => banner.remove());

  banner.append(text, reloadBtn, closeBtn);
  document.body.append(banner);
}

/** Install global PWA listeners (beforeinstallprompt + serviceWorker controllerchange). */
export function initPwaSupport(): void {
  if (initialized || typeof window === 'undefined') return;
  initialized = true;

  window.addEventListener('beforeinstallprompt', (event) => {
    event.preventDefault();
    deferredPrompt = event as BeforeInstallPromptEvent;
    notifyPromptListeners();
  });

  window.addEventListener('appinstalled', () => {
    deferredPrompt = null;
    notifyPromptListeners();
  });

  if (!isServiceWorkerSupported()) return;

  const hadController = Boolean(navigator.serviceWorker.controller);
  navigator.serviceWorker.addEventListener('controllerchange', () => {
    if (hadController) {
      showSwUpdateBanner();
    }
  });
}

export function iosInstallInstructions(vi: boolean): string {
  return vi
    ? 'Trên Safari: chạm nút Chia sẻ (Share), rồi chọn "Thêm vào MH chính".'
    : 'In Safari: tap Share, then "Add to Home Screen".';
}
