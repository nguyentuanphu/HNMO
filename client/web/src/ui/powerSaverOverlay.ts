// Thin controller and pure helpers for the Row 84 AutoPlay Power Saver overlay.
// Wraps buildAutoPlayPowerSaverOverlay() from mobileHudAndPowerSaver.ts so:
// - Available in all realms including Classic 0.97d (changes rendering only, not gameplay)
// - Only renderer.render() is gated to 15 FPS; network and Auto Play keep full cadence
// - Hero death wakes the screen immediately; full bag shows an unmistakable warning banner
// - Double-tap (<= 400 ms) resumes normal view
// - Tracks exact frames drawn vs skipped and effective draw FPS

import {
  buildAutoPlayPowerSaverOverlay,
  POWER_SAVER_TARGET_FPS,
  type MobileHudLocale,
} from './mobileHudAndPowerSaver.js';

export const DOUBLE_TAP_WINDOW_MS = 400;

export type PowerSaverExitReason = 'manual' | 'doubleTap' | 'dead' | 'autoPlayStopped' | 'dispose';

export interface PowerSaverSnapshot {
  realmKey: string;
  locale: MobileHudLocale;
  autoPlayActive: boolean;
  heroDead: boolean;
  level: number;
  expPercent: number;
  zen: number;
  jewels: number;
  freeBagCells: number;
  dimOpacity?: number;
}

export interface PowerSaverMetrics {
  active: boolean;
  drawn: number;
  skipped: number;
  elapsedMs: number;
  savedPercent: number;
  effectiveDrawFps: number;
}

const JEWEL_NAME_PATTERN =
  /\b(jewel of (bless|soul|chaos|life|creation|guardian|harmony)|gemstone|(lower|higher) refining stone)\b|ngọc (ước nguyện|tâm linh|hỗn nguyên|sinh mệnh|sáng tạo|hộ mệnh|tạo hóa)/i;

export function isPowerSaverAllowed(_realmKey: string): boolean {
  return true;
}

export function shouldRenderPowerSaverFrame(
  nowMs: number,
  lastRenderMs: number,
  active: boolean,
  targetFps = POWER_SAVER_TARGET_FPS,
): boolean {
  if (!active) return true;
  if (!Number.isFinite(lastRenderMs) || lastRenderMs < 0) return true;
  const safeFps = Number.isFinite(targetFps) && targetFps > 0 ? targetFps : POWER_SAVER_TARGET_FPS;
  const minIntervalMs = 1000 / safeFps;
  return nowMs - lastRenderMs >= minIntervalMs - 0.5;
}

export class DoubleTapTracker {
  private lastTapMs = -Infinity;

  registerTap(nowMs: number, windowMs = DOUBLE_TAP_WINDOW_MS): boolean {
    const gap = nowMs - this.lastTapMs;
    if (gap > 0 && gap <= windowMs) {
      this.lastTapMs = -Infinity;
      return true;
    }
    this.lastTapMs = nowMs;
    return false;
  }

  reset(): void {
    this.lastTapMs = -Infinity;
  }
}

export function countJewels(items: Iterable<{ name?: string | null; group?: number; number?: number }>): number {
  let count = 0;
  for (const item of items) {
    if (!item) continue;
    if (item.group === 12 && item.number === 15) {
      count++;
      continue;
    }
    if (item.group === 14 && (
      item.number === 13 || item.number === 14 || item.number === 16
      || item.number === 22 || item.number === 31 || item.number === 41
      || item.number === 42 || item.number === 43 || item.number === 44
    )) {
      count++;
      continue;
    }
    if (typeof item.name === 'string' && JEWEL_NAME_PATTERN.test(item.name)) {
      count++;
    }
  }
  return count;
}

export function computeLootDelta(current: number, baseline: number): number {
  if (!Number.isFinite(current) || !Number.isFinite(baseline)) return 0;
  return Math.max(0, Math.trunc(current - baseline));
}

export function bagFullAlertText(locale: MobileHudLocale): string {
  return locale === 'vi'
    ? 'CẢNH BÁO: Túi đồ đã đầy — hãy chạm hai lần để dọn túi.'
    : 'ALERT: Bag is full — double-tap to resume and clear space.';
}

export function formatPowerSaverMetrics(
  metrics: Pick<PowerSaverMetrics, 'drawn' | 'skipped' | 'elapsedMs' | 'savedPercent' | 'effectiveDrawFps'>,
  locale: MobileHudLocale,
): string {
  const fps = metrics.effectiveDrawFps.toFixed(1);
  const pct = Math.round(metrics.savedPercent);
  return locale === 'vi'
    ? `Vẽ: ${fps} FPS · Bỏ qua ${metrics.skipped}/${metrics.drawn + metrics.skipped} khung (${pct}%)`
    : `Draw: ${fps} FPS · Skipped ${metrics.skipped}/${metrics.drawn + metrics.skipped} frames (${pct}%)`;
}

export class PowerSaverOverlay {
  private readonly root: HTMLDivElement;
  private readonly card: HTMLDivElement;
  private readonly titleEl: HTMLDivElement;
  private readonly statsEl: HTMLDivElement;
  private readonly alertEl: HTMLDivElement;
  private readonly metricsEl: HTMLDivElement;
  private readonly hintEl: HTMLDivElement;
  private readonly taps = new DoubleTapTracker();
  private readonly onExit?: (reason: PowerSaverExitReason) => void;

  private active = false;
  private lastRenderMs = -Infinity;
  private startedAtMs = 0;
  private drawn = 0;
  private skipped = 0;
  private zenBaseline = 0;
  private jewelsBaseline = 0;
  private lastLocale: MobileHudLocale = 'en';

  constructor(options: { parent?: HTMLElement; onExit?: (reason: PowerSaverExitReason) => void } = {}) {
    this.onExit = options.onExit;
    this.root = document.createElement('div');
    this.root.id = 'powerSaverOverlay';
    this.root.hidden = true;
    this.root.setAttribute('role', 'dialog');
    this.root.setAttribute('aria-modal', 'true');
    this.root.style.cssText =
      'position:fixed;inset:0;z-index:9500;display:none;align-items:center;justify-content:center;' +
      'padding:24px;box-sizing:border-box;background:rgba(0,0,0,0.82);color:#e6eef8;' +
      'font-family:system-ui,-apple-system,sans-serif;text-align:center;touch-action:manipulation;user-select:none;';

    this.card = document.createElement('div');
    this.card.style.cssText = 'max-width:420px;width:100%;display:flex;flex-direction:column;gap:10px;';

    this.titleEl = document.createElement('div');
    this.titleEl.style.cssText = 'font-size:18px;font-weight:700;letter-spacing:0.02em;color:#f5d07a;';

    this.statsEl = document.createElement('div');
    this.statsEl.style.cssText = 'font-size:14px;line-height:1.6;color:#d6e2f0;';

    this.alertEl = document.createElement('div');
    this.alertEl.hidden = true;
    this.alertEl.style.cssText =
      'margin-top:4px;padding:8px 12px;border-radius:6px;background:rgba(185,28,28,0.88);' +
      'color:#fff;font-size:13px;font-weight:600;';

    this.metricsEl = document.createElement('div');
    this.metricsEl.style.cssText = 'font-size:12px;color:#93a9c4;margin-top:4px;';

    this.hintEl = document.createElement('div');
    this.hintEl.style.cssText = 'font-size:13px;color:#cbd5e1;margin-top:8px;';

    this.card.append(this.titleEl, this.statsEl, this.alertEl, this.metricsEl, this.hintEl);
    this.root.appendChild(this.card);
    this.root.addEventListener('pointerup', () => {
      if (!this.active) return;
      if (this.taps.registerTap(performance.now())) {
        this.exit('doubleTap');
      }
    });

    (options.parent ?? document.body).appendChild(this.root);
  }

  get isActive(): boolean {
    return this.active;
  }

  enter(snapshot: PowerSaverSnapshot, nowMs = performance.now()): boolean {
    if (!isPowerSaverAllowed(snapshot.realmKey)) return false;
    if (!snapshot.autoPlayActive || snapshot.heroDead) return false;
    this.active = true;
    this.lastRenderMs = -Infinity;
    this.startedAtMs = nowMs;
    this.drawn = 0;
    this.skipped = 0;
    this.zenBaseline = snapshot.zen;
    this.jewelsBaseline = snapshot.jewels;
    this.taps.reset();
    this.root.hidden = false;
    this.root.style.display = 'flex';
    this.renderSnapshot(snapshot, nowMs);
    return true;
  }

  toggle(snapshot: PowerSaverSnapshot, nowMs = performance.now()): boolean {
    if (this.active) {
      this.exit('manual');
      return false;
    }
    return this.enter(snapshot, nowMs);
  }

  exit(reason: PowerSaverExitReason = 'manual'): void {
    if (!this.active) return;
    this.active = false;
    this.root.hidden = true;
    this.root.style.display = 'none';
    this.taps.reset();
    this.onExit?.(reason);
  }

  shouldRender(nowMs = performance.now()): boolean {
    if (!this.active) return true;
    if (shouldRenderPowerSaverFrame(nowMs, this.lastRenderMs, true, POWER_SAVER_TARGET_FPS)) {
      this.lastRenderMs = nowMs;
      this.drawn++;
      return true;
    }
    this.skipped++;
    return false;
  }

  update(snapshot: PowerSaverSnapshot, nowMs = performance.now()): void {
    if (!this.active) return;
    if (!isPowerSaverAllowed(snapshot.realmKey)) {
      this.exit('manual');
      return;
    }
    if (snapshot.heroDead) {
      this.exit('dead');
      return;
    }
    if (!snapshot.autoPlayActive) {
      this.exit('autoPlayStopped');
      return;
    }
    this.renderSnapshot(snapshot, nowMs);
  }

  getMetrics(nowMs = performance.now()): PowerSaverMetrics {
    const elapsedMs = this.active ? Math.max(1, nowMs - this.startedAtMs) : 0;
    const total = this.drawn + this.skipped;
    const savedPercent = total > 0 ? (this.skipped / total) * 100 : 0;
    const effectiveDrawFps = elapsedMs > 0 ? (this.drawn * 1000) / elapsedMs : 0;
    return {
      active: this.active,
      drawn: this.drawn,
      skipped: this.skipped,
      elapsedMs,
      savedPercent,
      effectiveDrawFps,
    };
  }

  dispose(): void {
    this.exit('dispose');
    this.root.remove();
  }

  private renderSnapshot(snapshot: PowerSaverSnapshot, nowMs: number): void {
    this.lastLocale = snapshot.locale;
    const model = buildAutoPlayPowerSaverOverlay(
      {
        realmKey: snapshot.realmKey,
        enabled: true,
        level: snapshot.level,
        expPercent: snapshot.expPercent,
        zenLooted: computeLootDelta(snapshot.zen, this.zenBaseline),
        jewelsLooted: computeLootDelta(snapshot.jewels, this.jewelsBaseline),
        dimOpacity: snapshot.dimOpacity,
      },
      snapshot.locale,
    );

    if (model.classicLockedOff || !model.enabled) {
      this.exit('manual');
      return;
    }

    this.root.style.background = `rgba(0,0,0,${model.dimOpacity})`;
    this.titleEl.textContent = model.title;
    this.statsEl.textContent = `${model.levelText}  ·  ${model.expText}\n${model.zenText}  ·  ${model.jewelsText}`;
    this.statsEl.style.whiteSpace = 'pre-line';

    const bagFull = snapshot.freeBagCells <= 0;
    this.alertEl.hidden = !bagFull;
    if (bagFull) {
      this.alertEl.textContent = bagFullAlertText(this.lastLocale);
    }

    this.metricsEl.textContent = formatPowerSaverMetrics(this.getMetrics(nowMs), this.lastLocale);
    this.hintEl.textContent = model.exitHint;
  }
}
