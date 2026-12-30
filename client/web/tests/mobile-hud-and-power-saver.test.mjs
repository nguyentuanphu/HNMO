import assert from 'node:assert/strict';
import test from 'node:test';
import {
  MIN_TAP_TARGET_PX,
  NORMAL_TARGET_FPS,
  POWER_SAVER_TARGET_FPS,
  buildAutoPlayPowerSaverOverlay,
  buildThumbSkillWheel,
  evaluateLandscapeOrientation,
  normalizeVirtualJoystick,
} from '../public/js/ui/mobileHudAndPowerSaver.js';

test('normalizes virtual joystick vector with deadzone and clamps magnitude to 1', () => {
  const inside = normalizeVirtualJoystick({ deltaX: 2, deltaY: 2, maxRadiusPx: 50, deadzoneRatio: 0.12 });
  assert.equal(inside.active, false);
  assert.equal(inside.magnitude, 0);

  const clamped = normalizeVirtualJoystick({ deltaX: 120, deltaY: 0, maxRadiusPx: 50 });
  assert.equal(clamped.active, true);
  assert.equal(clamped.magnitude, 1);
  assert.equal(clamped.x, 1);
  assert.equal(clamped.y, 0);
});

test('builds 4..8 slot thumb skill wheel with >= 44px tap targets and landscape rotate hint', () => {
  const tooFew = buildThumbSkillWheel(2, 30);
  assert.equal(tooFew.slotCount, 4);
  assert.equal(tooFew.tapSizePx, MIN_TAP_TARGET_PX);
  assert.ok(tooFew.slots.every((s) => s.tapSizePx >= 44));

  const tooMany = buildThumbSkillWheel(12, 56);
  assert.equal(tooMany.slotCount, 8);
  assert.equal(tooMany.tapSizePx, 56);

  const portrait = evaluateLandscapeOrientation(390, 844, 'vi');
  assert.equal(portrait.isLandscape, false);
  assert.equal(portrait.showRotateHint, true);
  assert.ok(portrait.message.includes('xoay ngang'));

  const landscape = evaluateLandscapeOrientation(844, 390, 'en');
  assert.equal(landscape.isLandscape, true);
  assert.equal(landscape.showRotateHint, false);
});

test('AutoPlay Power Saver uses 15 fps dimmed overlay with stats and stays locked OFF on Classic 0.97d', () => {
  const classic = buildAutoPlayPowerSaverOverlay(
    {
      realmKey: 'classic',
      enabled: true,
      level: 320,
      expPercent: 55.4,
      zenLooted: 125000,
      jewelsLooted: 4,
    },
    'vi',
  );
  assert.equal(classic.classicLockedOff, true);
  assert.equal(classic.enabled, false);
  assert.equal(classic.targetFps, NORMAL_TARGET_FPS);
  assert.ok(classic.lockReason?.includes('Classic 0.97d'));

  const s9 = buildAutoPlayPowerSaverOverlay(
    {
      realmKey: 's9',
      enabled: true,
      level: 400,
      expPercent: 72.3,
      zenLooted: 2500000,
      jewelsLooted: 18,
    },
    'en',
  );
  assert.equal(s9.enabled, true);
  assert.equal(s9.targetFps, POWER_SAVER_TARGET_FPS);
  assert.ok(s9.dimOpacity >= 0.65 && s9.dimOpacity <= 0.92);
  assert.equal(s9.levelText, 'Level: 400');
  assert.equal(s9.expText, 'EXP: 72.3%');
  assert.equal(s9.zenText, 'Zen looted: 2,500,000');
  assert.equal(s9.jewelsText, 'Jewels looted: 18');

  const s9Vi = buildAutoPlayPowerSaverOverlay(
    {
      realmKey: 's9',
      enabled: true,
      level: 400,
      expPercent: 72.3,
      zenLooted: 2500000,
      jewelsLooted: 18,
    },
    'vi',
  );
  assert.equal(s9Vi.zenText, 'Zen nhặt: 2,500,000');
  assert.equal(s9Vi.jewelsText, 'Ngọc nhặt: 18');
});
