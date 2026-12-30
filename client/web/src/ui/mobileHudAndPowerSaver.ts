// Mobile Touch HUD (Virtual Joystick, 4..8 slot thumb skill wheel >= 44px tap
// targets, landscape orientation hint/lock helper) and AutoPlay Power Saver
// (15 fps dimmed overlay showing Level, EXP%, Zen looted, Jewels looted;
// strictly locked OFF on Classic 0.97d). EN + VI, zero deps, strict TS.

export type MobileHudLocale = 'en' | 'vi';

export const MIN_TAP_TARGET_PX = 44;
export const MIN_SKILL_SLOTS = 4;
export const MAX_SKILL_SLOTS = 8;
export const POWER_SAVER_TARGET_FPS = 15;
export const NORMAL_TARGET_FPS = 60;

// ---------- 1. Mobile Touch HUD ----------

export interface JoystickVectorInput {
  deltaX: number;
  deltaY: number;
  maxRadiusPx: number;
  deadzoneRatio?: number;
}

export interface JoystickVectorResult {
  x: number; // -1..1
  y: number; // -1..1
  magnitude: number; // 0..1
  active: boolean;
}

export function normalizeVirtualJoystick(input: JoystickVectorInput): JoystickVectorResult {
  const radius = Number.isFinite(input.maxRadiusPx) && input.maxRadiusPx > 0 ? input.maxRadiusPx : 1;
  const deadzone = Number.isFinite(input.deadzoneRatio)
    ? Math.min(0.5, Math.max(0, input.deadzoneRatio as number))
    : 0.12;
  const dx = Number.isFinite(input.deltaX) ? input.deltaX : 0;
  const dy = Number.isFinite(input.deltaY) ? input.deltaY : 0;

  const dist = Math.hypot(dx, dy);
  const rawMag = Math.min(1, dist / radius);
  if (rawMag <= deadzone || dist === 0) {
    return { x: 0, y: 0, magnitude: 0, active: false };
  }

  const scale = rawMag / dist;
  return {
    x: Number((dx * scale).toFixed(4)),
    y: Number((dy * scale).toFixed(4)),
    magnitude: Number(rawMag.toFixed(4)),
    active: true,
  };
}

export interface SkillWheelSlot {
  slotIndex: number;
  offsetX: number;
  offsetY: number;
  tapSizePx: number;
}

export interface SkillWheelLayout {
  slotCount: number;
  tapSizePx: number;
  slots: SkillWheelSlot[];
}

export function buildThumbSkillWheel(
  requestedSlots: number,
  requestedTapSizePx = 48,
  arcRadiusPx = 92,
): SkillWheelLayout {
  const slotCount = Math.min(
    MAX_SKILL_SLOTS,
    Math.max(MIN_SKILL_SLOTS, Number.isFinite(requestedSlots) ? Math.trunc(requestedSlots) : MIN_SKILL_SLOTS),
  );
  const tapSizePx = Math.max(
    MIN_TAP_TARGET_PX,
    Number.isFinite(requestedTapSizePx) ? Math.trunc(requestedTapSizePx) : MIN_TAP_TARGET_PX,
  );
  const radius = Math.max(tapSizePx * 1.5, Number.isFinite(arcRadiusPx) ? arcRadiusPx : 92);

  // Quarter-to-half arc around bottom-right thumb anchor (180 deg -> 90 deg).
  const startAngle = Math.PI;
  const endAngle = Math.PI * 0.5;
  const slots: SkillWheelSlot[] = [];
  for (let i = 0; i < slotCount; i++) {
    const t = slotCount === 1 ? 0 : i / (slotCount - 1);
    const angle = startAngle + (endAngle - startAngle) * t;
    slots.push({
      slotIndex: i,
      offsetX: Math.round(Math.cos(angle) * radius),
      offsetY: Math.round(-Math.sin(angle) * radius),
      tapSizePx,
    });
  }

  return { slotCount, tapSizePx, slots };
}

export interface LandscapeHintModel {
  isLandscape: boolean;
  showRotateHint: boolean;
  message: string;
}

export function evaluateLandscapeOrientation(
  viewportWidth: number,
  viewportHeight: number,
  locale: MobileHudLocale = 'en',
): LandscapeHintModel {
  const w = Number.isFinite(viewportWidth) ? viewportWidth : 0;
  const h = Number.isFinite(viewportHeight) ? viewportHeight : 0;
  const isLandscape = w >= h;
  return {
    isLandscape,
    showRotateHint: !isLandscape,
    message:
      locale === 'vi'
        ? 'Hãy xoay ngang màn hình để trải nghiệm điều khiển tốt nhất.'
        : 'Rotate your device to landscape for the best touch controls.',
  };
}

// ---------- 2. AutoPlay Power Saver (15 fps dimmed overlay) ----------

export interface PowerSaverInput {
  realmKey: string;
  enabled: boolean;
  level: number;
  expPercent: number;
  zenLooted: number;
  jewelsLooted: number;
  dimOpacity?: number;
}

export interface PowerSaverOverlayModel {
  enabled: boolean;
  classicLockedOff: boolean;
  targetFps: number;
  dimOpacity: number;
  title: string;
  levelText: string;
  expText: string;
  zenText: string;
  jewelsText: string;
  exitHint: string;
  lockReason?: string;
}

function fmtInt(n: number): string {
  const safe = Number.isFinite(n) ? Math.max(0, Math.trunc(n)) : 0;
  return safe.toString().replace(/\B(?=(\d{3})+(?!\d))/g, ',');
}

export function buildAutoPlayPowerSaverOverlay(
  input: PowerSaverInput,
  locale: MobileHudLocale = 'en',
): PowerSaverOverlayModel {
  const isVi = locale === 'vi';
  const realmKey = input.realmKey.trim().toLowerCase();
  const isClassic = realmKey === 'classic';

  const level = Number.isFinite(input.level) ? Math.max(1, Math.trunc(input.level)) : 1;
  const expPct = Number.isFinite(input.expPercent)
    ? Math.min(100, Math.max(0, Number(input.expPercent.toFixed(1))))
    : 0;
  const zen = fmtInt(input.zenLooted);
  const jewels = fmtInt(input.jewelsLooted);

  if (isClassic) {
    return {
      enabled: false,
      classicLockedOff: true,
      targetFps: NORMAL_TARGET_FPS,
      dimOpacity: 0,
      title: isVi ? 'Tiết kiệm pin AutoPlay' : 'AutoPlay Power Saver',
      levelText: `Lv.${level}`,
      expText: `EXP: ${expPct}%`,
      zenText: `Zen: ${zen}`,
      jewelsText: isVi ? `Ngọc: ${jewels}` : `Jewels: ${jewels}`,
      exitHint: '',
      lockReason: isVi
        ? 'Tiết kiệm pin AutoPlay bị khóa TẮT trên máy chủ Classic 0.97d.'
        : 'AutoPlay Power Saver is locked OFF on Classic 0.97d realms.',
    };
  }

  const enabled = input.enabled === true;
  const dimOpacity = enabled
    ? Math.min(0.92, Math.max(0.65, Number.isFinite(input.dimOpacity) ? (input.dimOpacity as number) : 0.82))
    : 0;

  return {
    enabled,
    classicLockedOff: false,
    targetFps: enabled ? POWER_SAVER_TARGET_FPS : NORMAL_TARGET_FPS,
    dimOpacity,
    title: isVi ? 'Chế độ tiết kiệm pin (15 FPS)' : 'Power Saver Active (15 FPS)',
    levelText: isVi ? `Cấp độ: ${level}` : `Level: ${level}`,
    expText: `EXP: ${expPct}%`,
    zenText: isVi ? `Zen nhặt: ${zen}` : `Zen looted: ${zen}`,
    jewelsText: isVi ? `Ngọc nhặt: ${jewels}` : `Jewels looted: ${jewels}`,
    exitHint: isVi ? 'Chạm hai lần để quay lại màn hình thường.' : 'Double-tap to resume normal view.',
  };
}
