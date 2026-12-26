// Normalizes mouse wheel and macOS trackpad scroll/pinch deltas into a bounded camera zoom multiplier.

export interface WheelZoomInput {
  deltaY: number;
  deltaMode: number;
  ctrlKey?: boolean;
  pageHeight?: number;
}

const LINE_HEIGHT_PX = 16;
const DEFAULT_PAGE_HEIGHT_PX = 720;
const PIXEL_SENSITIVITY = 0.0012;
const PINCH_SENSITIVITY = 0.006;
const MAX_NORMALIZED_DELTA = 180;
const MIN_FACTOR = 0.85;
const MAX_FACTOR = 1.15;

/**
 * Returns the camera distance multiplier for a wheel event (`1` for horizontal-only or non-finite deltas).
 * Handles pixel (`deltaMode === 0`), line (`1`), page (`2`), and trackpad pinch (`ctrlKey === true`).
 */
export function wheelZoomFactor(event: WheelZoomInput): number {
  if (!Number.isFinite(event.deltaY) || event.deltaY === 0) return 1;
  const pageHeight = Number.isFinite(event.pageHeight) && (event.pageHeight ?? 0) > 0
    ? (event.pageHeight as number)
    : DEFAULT_PAGE_HEIGHT_PX;
  const scale = event.deltaMode === 1 ? LINE_HEIGHT_PX : event.deltaMode === 2 ? pageHeight : 1;
  const normalized = Math.max(-MAX_NORMALIZED_DELTA, Math.min(MAX_NORMALIZED_DELTA, event.deltaY * scale));
  const sensitivity = event.ctrlKey === true ? PINCH_SENSITIVITY : PIXEL_SENSITIVITY;
  const factor = Math.exp(normalized * sensitivity);
  return Math.max(MIN_FACTOR, Math.min(MAX_FACTOR, factor));
}
