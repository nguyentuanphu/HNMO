// Viewport-clamping geometry helper for item tooltips, skill popovers, and context menus
// across mobile (390x844), laptop (1280x720), and 4K (3840x2160) (zero deps, strict TS).

export interface ViewportClampInput {
  anchorX: number;
  anchorY: number;
  width: number;
  height: number;
  viewportWidth: number;
  viewportHeight: number;
  margin?: number;
  offsetX?: number;
  offsetY?: number;
}

export interface ViewportClampResult {
  left: number;
  top: number;
  maxWidth: number;
  maxHeight: number;
  flippedX: boolean;
  flippedY: boolean;
}

export function clampOverlayPosition(input: ViewportClampInput): ViewportClampResult {
  const margin = Math.max(0, input.margin ?? 8);
  const offsetX = input.offsetX ?? 12;
  const offsetY = input.offsetY ?? 12;

  const vpW = Math.max(0, input.viewportWidth);
  const vpH = Math.max(0, input.viewportHeight);
  const maxWidth = Math.max(0, vpW - margin * 2);
  const maxHeight = Math.max(0, vpH - margin * 2);
  const width = Math.min(Math.max(0, input.width), maxWidth);
  const height = Math.min(Math.max(0, input.height), maxHeight);

  let left = input.anchorX + offsetX;
  let flippedX = false;
  if (left + width + margin > vpW) {
    left = input.anchorX - offsetX - width;
    flippedX = true;
  }

  let top = input.anchorY + offsetY;
  let flippedY = false;
  if (top + height + margin > vpH) {
    top = input.anchorY - offsetY - height;
    flippedY = true;
  }

  const maxLeft = Math.max(margin, vpW - width - margin);
  const maxTop = Math.max(margin, vpH - height - margin);
  left = Math.min(maxLeft, Math.max(margin, left));
  top = Math.min(maxTop, Math.max(margin, top));

  return {
    left: Math.round(left),
    top: Math.round(top),
    maxWidth: Math.round(maxWidth),
    maxHeight: Math.round(maxHeight),
    flippedX,
    flippedY,
  };
}
