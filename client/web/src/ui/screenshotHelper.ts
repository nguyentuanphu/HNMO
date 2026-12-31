// Deterministic screenshot filename sanitizer & safe WebGL/canvas export helper
// with EN/VI toast feedback (zero dependencies, strict TypeScript).

export interface CanvasLike {
  readonly width: number;
  readonly height: number;
  toDataURL(type?: string): string;
}

export interface ScreenshotFilenameInput {
  realmName: string | null | undefined;
  characterName: string | null | undefined;
  now?: Date;
}

export type ScreenshotFailureReason = 'empty-canvas' | 'tainted-canvas' | 'export-failed';

export interface ScreenshotResult {
  ok: boolean;
  filename: string;
  dataUrl: string | null;
  reason: ScreenshotFailureReason | null;
  toastEn: string;
  toastVi: string;
}

export const SCREENSHOT_TOASTS = {
  en: {
    saved: 'Screenshot saved.',
    empty: 'Screen is not ready yet; please try again.',
    tainted: 'Could not export screenshot due to browser security rules.',
    failed: 'Could not capture screenshot.',
  },
  vi: {
    saved: 'Đã lưu ảnh chụp màn hình.',
    empty: 'Màn hình chưa sẵn sàng; vui lòng thử lại.',
    tainted: 'Không thể xuất ảnh do giới hạn bảo mật trình duyệt.',
    failed: 'Không thể chụp ảnh màn hình.',
  },
} as const;

export function sanitizeFilenamePart(raw: string | null | undefined, fallback = 'hnmo'): string {
  if (typeof raw !== 'string') return fallback;
  const cleaned = raw
    .replace(/[\u0000-\u001F\u007F]/g, '')
    .replace(/\.\.+/g, '')
    .replace(/[\\/:*?"<>|]+/g, '')
    .replace(/\s+/g, '-')
    .replace(/[^A-Za-z0-9_-]/g, '')
    .replace(/^-+|-+$/g, '')
    .slice(0, 32);
  return cleaned.length > 0 ? cleaned : fallback;
}

function pad2(n: number): string {
  return String(n).padStart(2, '0');
}

export function buildScreenshotFilename({
  realmName,
  characterName,
  now = new Date(),
}: ScreenshotFilenameInput): string {
  const realm = sanitizeFilenamePart(realmName, 'realm');
  const hero = sanitizeFilenamePart(characterName, 'hero');
  const stamp =
    `${now.getUTCFullYear()}${pad2(now.getUTCMonth() + 1)}${pad2(now.getUTCDate())}`
    + `-${pad2(now.getUTCHours())}${pad2(now.getUTCMinutes())}${pad2(now.getUTCSeconds())}`;
  return `HNMO_${realm}_${hero}_${stamp}.png`;
}

export function captureCanvasScreenshot(
  canvas: CanvasLike | null | undefined,
  input: ScreenshotFilenameInput,
): ScreenshotResult {
  const filename = buildScreenshotFilename(input);
  if (!canvas || canvas.width <= 0 || canvas.height <= 0) {
    return {
      ok: false,
      filename,
      dataUrl: null,
      reason: 'empty-canvas',
      toastEn: SCREENSHOT_TOASTS.en.empty,
      toastVi: SCREENSHOT_TOASTS.vi.empty,
    };
  }

  try {
    const dataUrl = canvas.toDataURL('image/png');
    if (!dataUrl || !dataUrl.startsWith('data:image/png;base64,') || dataUrl === 'data:image/png;base64,') {
      return {
        ok: false,
        filename,
        dataUrl: null,
        reason: 'empty-canvas',
        toastEn: SCREENSHOT_TOASTS.en.empty,
        toastVi: SCREENSHOT_TOASTS.vi.empty,
      };
    }
    return {
      ok: true,
      filename,
      dataUrl,
      reason: null,
      toastEn: SCREENSHOT_TOASTS.en.saved,
      toastVi: SCREENSHOT_TOASTS.vi.saved,
    };
  } catch (err) {
    const isSecurity = err instanceof Error && err.name === 'SecurityError';
    return {
      ok: false,
      filename,
      dataUrl: null,
      reason: isSecurity ? 'tainted-canvas' : 'export-failed',
      toastEn: isSecurity ? SCREENSHOT_TOASTS.en.tainted : SCREENSHOT_TOASTS.en.failed,
      toastVi: isSecurity ? SCREENSHOT_TOASTS.vi.tainted : SCREENSHOT_TOASTS.vi.failed,
    };
  }
}
