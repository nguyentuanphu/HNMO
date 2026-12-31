// Frame-pacing, clamped delta-time (<= 100 ms), and background-tab visibility throttling
// while keeping network heartbeat ticks alive (zero dependencies, strict TypeScript).

export const MAX_FRAME_DT_MS = 100;
export const DEFAULT_FOREGROUND_FPS = 60;
export const DEFAULT_BACKGROUND_FPS = 5;
export const DEFAULT_HEARTBEAT_INTERVAL_MS = 5_000;

export interface FramePacingOptions {
  foregroundFps?: number;
  backgroundFps?: number;
  maxDtMs?: number;
  heartbeatIntervalMs?: number;
}

export interface FrameStepResult {
  shouldRender: boolean;
  shouldHeartbeat: boolean;
  dtMs: number;
  isHidden: boolean;
}

export interface VisibilityDocumentLike {
  readonly hidden: boolean;
  addEventListener(type: string, listener: () => void): void;
  removeEventListener(type: string, listener: () => void): void;
}

export function clampFrameDtMs(rawDtMs: number, maxDtMs = MAX_FRAME_DT_MS): number {
  if (!Number.isFinite(rawDtMs) || rawDtMs <= 0) return 0;
  return Math.min(maxDtMs, rawDtMs);
}

export class FramePacingController {
  private readonly foregroundIntervalMs: number;
  private readonly backgroundIntervalMs: number;
  private readonly maxDtMs: number;
  private readonly heartbeatIntervalMs: number;
  private hidden = false;
  private lastRenderMs: number | null = null;
  private lastHeartbeatMs: number | null = null;

  constructor(options: FramePacingOptions = {}) {
    const fgFps = Math.max(1, options.foregroundFps ?? DEFAULT_FOREGROUND_FPS);
    const bgFps = Math.max(1, options.backgroundFps ?? DEFAULT_BACKGROUND_FPS);
    this.foregroundIntervalMs = 1_000 / fgFps;
    this.backgroundIntervalMs = 1_000 / bgFps;
    this.maxDtMs = options.maxDtMs ?? MAX_FRAME_DT_MS;
    this.heartbeatIntervalMs = Math.max(250, options.heartbeatIntervalMs ?? DEFAULT_HEARTBEAT_INTERVAL_MS);
  }

  get isHidden(): boolean {
    return this.hidden;
  }

  setHidden(hidden: boolean): void {
    const wasHidden = this.hidden;
    this.hidden = hidden;
    // Reset frame clock when returning from background to prevent a giant interpolation jump.
    if (wasHidden && !hidden) {
      this.lastRenderMs = null;
    }
  }

  step(nowMs: number): FrameStepResult {
    const minIntervalMs = this.hidden ? this.backgroundIntervalMs : this.foregroundIntervalMs;

    let shouldHeartbeat = false;
    if (this.lastHeartbeatMs === null || nowMs - this.lastHeartbeatMs >= this.heartbeatIntervalMs) {
      shouldHeartbeat = true;
      this.lastHeartbeatMs = nowMs;
    }

    if (this.lastRenderMs === null) {
      this.lastRenderMs = nowMs;
      return { shouldRender: true, shouldHeartbeat, dtMs: 0, isHidden: this.hidden };
    }

    const elapsed = nowMs - this.lastRenderMs;
    if (elapsed < minIntervalMs) {
      return { shouldRender: false, shouldHeartbeat, dtMs: 0, isHidden: this.hidden };
    }

    this.lastRenderMs = nowMs;
    return {
      shouldRender: true,
      shouldHeartbeat,
      dtMs: clampFrameDtMs(elapsed, this.maxDtMs),
      isHidden: this.hidden,
    };
  }

  bindVisibility(doc: VisibilityDocumentLike): () => void {
    this.setHidden(Boolean(doc.hidden));
    const onChange = (): void => {
      this.setHidden(Boolean(doc.hidden));
    };
    doc.addEventListener('visibilitychange', onChange);
    return () => {
      doc.removeEventListener('visibilitychange', onChange);
    };
  }
}
