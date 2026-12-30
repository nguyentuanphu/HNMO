/**
 * Mobile Touch-Gesture Quick-Help Overlay Model (EN + VI).
 *
 * Covers virtual joystick gestures, skill-slot long-press behavior, and
 * AutoPlay Power Saver auto-throttle thresholds aligned with
 * `mobile-hud-and-power-saver.schema.json` (Classic 0.97d locked OFF).
 *
 * Zero dependencies; strictly read-only UI metadata.
 */

export type TouchHelpLocale = 'en' | 'vi';

export type TouchGestureId =
  | 'virtual-joystick'
  | 'skill-slot-tap'
  | 'skill-slot-long-press'
  | 'camera-pinch-zoom'
  | 'power-saver-unlock';

export interface TouchGestureGuideEntry {
  id: TouchGestureId;
  minTapTargetPx: number;
  longPressMs?: number;
  title: { en: string; vi: string };
  summary: { en: string; vi: string };
}

export interface PowerSaverThrottleSummary {
  classicLockedOff: boolean;
  enabled: boolean;
  activeFpsCap: number;
  batterySaverFpsCap: number;
  powerSaverOverlayFps: number;
  thermalThrottleStepDownMs: number;
  unlockMethod: 'slide-to-unlock' | 'double-tap' | 'hold-2s';
  requireUnlockBeforeWorldInput: true;
  label: { en: string; vi: string };
}

export interface TouchQuickHelpOverlayState {
  visible: boolean;
  title: { en: string; vi: string };
  orientationHint: { en: string; vi: string };
  dismissHint: { en: string; vi: string };
  gestures: readonly TouchGestureGuideEntry[];
  powerSaver: PowerSaverThrottleSummary;
  zeroGithubLinksInUi: true;
}

export const QUICK_HELP_DISMISSED_KEY = 'hnmo.mobile.quickhelp.dismissed.v1';
export const MIN_MOBILE_TAP_TARGET_PX = 44;
export const SKILL_SLOT_LONG_PRESS_MS = 450;
export const POWER_SAVER_OVERLAY_FPS = 15;
export const ACTIVE_RENDER_FPS_CAP = 60;
export const BATTERY_SAVER_FPS_CAP = 30;
export const THERMAL_THROTTLE_STEP_DOWN_MS = 3000;

export const TOUCH_GESTURE_ENTRIES: readonly TouchGestureGuideEntry[] = Object.freeze([
  {
    id: 'virtual-joystick',
    minTapTargetPx: MIN_MOBILE_TAP_TARGET_PX,
    title: {
      en: 'Virtual Joystick (Left Thumb)',
      vi: 'Cần Điều Khiển Ảo (Ngón Cái Trái)',
    },
    summary: {
      en: 'Drag in any direction to move. Release to stop immediately; deadzone prevents accidental drift.',
      vi: 'Kéo theo mọi hướng để di chuyển. Thả tay để dừng ngay; vùng chết giúp tránh lệch hướng ngoài ý muốn.',
    },
  },
  {
    id: 'skill-slot-tap',
    minTapTargetPx: MIN_MOBILE_TAP_TARGET_PX,
    title: {
      en: 'Skill Wheel Tap (Right Thumb)',
      vi: 'Chạm Ô Kỹ Năng (Ngón Cái Phải)',
    },
    summary: {
      en: 'Tap any 44px+ skill button to cast toward your current target or facing direction.',
      vi: 'Chạm vào nút kỹ năng (>= 44px) để tung chiêu theo mục tiêu hoặc hướng nhân vật đang nhìn.',
    },
  },
  {
    id: 'skill-slot-long-press',
    minTapTargetPx: MIN_MOBILE_TAP_TARGET_PX,
    longPressMs: SKILL_SLOT_LONG_PRESS_MS,
    title: {
      en: 'Skill Slot Long-Press (450 ms)',
      vi: 'Nhấn Giữ Ô Kỹ Năng (450 ms)',
    },
    summary: {
      en: 'Hold a skill slot for 450 ms to preview tooltip details, assign another skill, or toggle auto-cast.',
      vi: 'Nhấn giữ ô kỹ năng 450 ms để xem mô tả, đổi kỹ năng gán nhanh hoặc bật/tắt tự động thi triển.',
    },
  },
  {
    id: 'camera-pinch-zoom',
    minTapTargetPx: MIN_MOBILE_TAP_TARGET_PX,
    title: {
      en: 'Two-Finger Pinch / Zoom',
      vi: 'Chụm / Mở Hai Ngón Tay',
    },
    summary: {
      en: 'Pinch or spread on open ground to zoom the camera without blocking movement or skills.',
      vi: 'Chụm hoặc mở hai ngón tay trên khoảng trống để phóng to/thu nhỏ góc nhìn.',
    },
  },
  {
    id: 'power-saver-unlock',
    minTapTargetPx: MIN_MOBILE_TAP_TARGET_PX,
    title: {
      en: 'Power Saver Wake Unlock',
      vi: 'Mở Khóa Tiết Kiệm Pin',
    },
    summary: {
      en: 'Slide to unlock before world taps take effect so pocket touches never drop items or move you.',
      vi: 'Trượt để mở khóa trước khi chạm vào bản đồ, tránh vô tình di chuyển hoặc vứt vật phẩm.',
    },
  },
]);

export function resolvePowerSaverThrottleSummary(input: {
  realmKey: string;
  requestedEnabled?: boolean;
  unlockMethod?: 'slide-to-unlock' | 'double-tap' | 'hold-2s';
  activeFpsCap?: number;
  batterySaverFpsCap?: number;
  thermalThrottleStepDownMs?: number;
}): PowerSaverThrottleSummary {
  const isClassic = input.realmKey.trim().toLowerCase() === 'classic';
  const activeFpsCap = clampNumber(input.activeFpsCap ?? ACTIVE_RENDER_FPS_CAP, 20, 60);
  const batterySaverFpsCap = clampNumber(input.batterySaverFpsCap ?? BATTERY_SAVER_FPS_CAP, 15, 30);
  const thermalThrottleStepDownMs = clampNumber(
    input.thermalThrottleStepDownMs ?? THERMAL_THROTTLE_STEP_DOWN_MS,
    500,
    15000,
  );
  const enabled = isClassic ? false : Boolean(input.requestedEnabled ?? false);
  const unlockMethod = input.unlockMethod ?? 'slide-to-unlock';

  return {
    classicLockedOff: isClassic,
    enabled,
    activeFpsCap,
    batterySaverFpsCap,
    powerSaverOverlayFps: isClassic ? activeFpsCap : POWER_SAVER_OVERLAY_FPS,
    thermalThrottleStepDownMs,
    unlockMethod,
    requireUnlockBeforeWorldInput: true,
    label: isClassic
      ? {
          en: `Power Saver is locked OFF on Classic 0.97d (active cap: ${activeFpsCap} fps, thermal step-down: ${thermalThrottleStepDownMs} ms).`,
          vi: `Chế độ Tiết kiệm pin bị khóa TẮT trên Classic 0.97d (giới hạn: ${activeFpsCap} fps, giảm nhiệt sau: ${thermalThrottleStepDownMs} ms).`,
        }
      : {
          en: `Auto-throttle: ${activeFpsCap} fps active -> ${batterySaverFpsCap} fps battery saver -> ${POWER_SAVER_OVERLAY_FPS} fps dimmed overlay (thermal step-down: ${thermalThrottleStepDownMs} ms).`,
          vi: `Tự động giảm tải: ${activeFpsCap} fps khi chơi -> ${batterySaverFpsCap} fps tiết kiệm pin -> ${POWER_SAVER_OVERLAY_FPS} fps màn hình tối (giảm nhiệt sau: ${thermalThrottleStepDownMs} ms).`,
        },
  };
}

export function buildTouchQuickHelpOverlay(input: {
  realmKey: string;
  visible: boolean;
  powerSaverEnabled?: boolean;
  unlockMethod?: 'slide-to-unlock' | 'double-tap' | 'hold-2s';
  activeFpsCap?: number;
  batterySaverFpsCap?: number;
  thermalThrottleStepDownMs?: number;
}): TouchQuickHelpOverlayState {
  return {
    visible: Boolean(input.visible),
    title: {
      en: 'Touch Gestures & Power Saver',
      vi: 'Thao Tác Cảm Ứng & Tiết Kiệm Pin',
    },
    orientationHint: {
      en: 'Rotate your phone to landscape for the best combat and skill layout.',
      vi: 'Xoay ngang điện thoại để có bố cục chiến đấu và kỹ năng tốt nhất.',
    },
    dismissHint: {
      en: 'Tap anywhere on Close to dismiss. Re-open anytime from Settings.',
      vi: 'Chạm Đóng để ẩn. Có thể mở lại bất cứ lúc nào trong Cài đặt.',
    },
    gestures: TOUCH_GESTURE_ENTRIES,
    powerSaver: resolvePowerSaverThrottleSummary({
      realmKey: input.realmKey,
      requestedEnabled: input.powerSaverEnabled,
      unlockMethod: input.unlockMethod,
      activeFpsCap: input.activeFpsCap,
      batterySaverFpsCap: input.batterySaverFpsCap,
      thermalThrottleStepDownMs: input.thermalThrottleStepDownMs,
    }),
    zeroGithubLinksInUi: true,
  };
}

export function isLongPressTriggered(holdDurationMs: number): boolean {
  if (!Number.isFinite(holdDurationMs)) return false;
  return holdDurationMs >= SKILL_SLOT_LONG_PRESS_MS;
}

export function selectAutoThrottleFps(input: {
  realmKey: string;
  isBackground: boolean;
  powerSaverActive: boolean;
  thermalWarning: boolean;
  activeFpsCap?: number;
  batterySaverFpsCap?: number;
}): number {
  if (input.isBackground) return 0;
  const isClassic = input.realmKey.trim().toLowerCase() === 'classic';
  const activeFpsCap = clampNumber(input.activeFpsCap ?? ACTIVE_RENDER_FPS_CAP, 20, 60);
  const batterySaverFpsCap = clampNumber(input.batterySaverFpsCap ?? BATTERY_SAVER_FPS_CAP, 15, 30);

  if (!isClassic && input.powerSaverActive) return POWER_SAVER_OVERLAY_FPS;
  if (input.thermalWarning) return batterySaverFpsCap;
  return activeFpsCap;
}

function clampNumber(value: number, min: number, max: number): number {
  if (!Number.isFinite(value)) return min;
  return Math.max(min, Math.min(max, Math.floor(value)));
}
