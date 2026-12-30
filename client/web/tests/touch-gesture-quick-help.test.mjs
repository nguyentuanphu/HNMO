import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  MIN_MOBILE_TAP_TARGET_PX,
  SKILL_SLOT_LONG_PRESS_MS,
  POWER_SAVER_OVERLAY_FPS,
  TOUCH_GESTURE_ENTRIES,
  buildTouchQuickHelpOverlay,
  isLongPressTriggered,
  resolvePowerSaverThrottleSummary,
  selectAutoThrottleFps,
} from '../mobile/touchGestureQuickHelp.ts';

test('quick-help overlay includes EN/VI entries for joystick, long-press, and >=44px targets', () => {
  const overlay = buildTouchQuickHelpOverlay({
    realmKey: 's6',
    visible: true,
    powerSaverEnabled: true,
  });
  assert.equal(overlay.visible, true);
  assert.equal(overlay.zeroGithubLinksInUi, true);
  assert.ok(overlay.title.en.length > 0 && overlay.title.vi.length > 0);
  assert.ok(overlay.orientationHint.en.length > 0 && overlay.orientationHint.vi.length > 0);

  const ids = overlay.gestures.map((g) => g.id);
  assert.ok(ids.includes('virtual-joystick'));
  assert.ok(ids.includes('skill-slot-long-press'));
  assert.ok(ids.includes('power-saver-unlock'));

  for (const g of overlay.gestures) {
    assert.ok(g.minTapTargetPx >= MIN_MOBILE_TAP_TARGET_PX);
    assert.ok(g.title.en.length > 0 && g.title.vi.length > 0);
    assert.ok(g.summary.en.length > 0 && g.summary.vi.length > 0);
  }

  const longPress = TOUCH_GESTURE_ENTRIES.find((g) => g.id === 'skill-slot-long-press');
  assert.equal(longPress.longPressMs, SKILL_SLOT_LONG_PRESS_MS);
});

test('skill-slot long-press threshold triggers cleanly at 450 ms', () => {
  assert.equal(isLongPressTriggered(0), false);
  assert.equal(isLongPressTriggered(449), false);
  assert.equal(isLongPressTriggered(450), true);
  assert.equal(isLongPressTriggered(900), true);
  assert.equal(isLongPressTriggered(Number.NaN), false);
});

test('Power Saver auto-throttle locks OFF on Classic 0.97d and clamps thresholds safely', () => {
  const classic = resolvePowerSaverThrottleSummary({
    realmKey: 'classic',
    requestedEnabled: true,
    activeFpsCap: 999,
    batterySaverFpsCap: 5,
    thermalThrottleStepDownMs: 10,
  });
  assert.equal(classic.classicLockedOff, true);
  assert.equal(classic.enabled, false);
  assert.equal(classic.activeFpsCap, 60);
  assert.equal(classic.batterySaverFpsCap, 15);
  assert.equal(classic.powerSaverOverlayFps, 60);
  assert.equal(classic.thermalThrottleStepDownMs, 500);
  assert.match(classic.label.en, /Classic 0\.97d/);
  assert.match(classic.label.vi, /Classic 0\.97d/);

  const s9 = resolvePowerSaverThrottleSummary({
    realmKey: 's9',
    requestedEnabled: true,
  });
  assert.equal(s9.classicLockedOff, false);
  assert.equal(s9.enabled, true);
  assert.equal(s9.powerSaverOverlayFps, POWER_SAVER_OVERLAY_FPS);
  assert.equal(s9.requireUnlockBeforeWorldInput, true);
});

test('selectAutoThrottleFps handles background, power saver, thermal warning, and Classic', () => {
  assert.equal(
    selectAutoThrottleFps({ realmKey: 's6', isBackground: true, powerSaverActive: true, thermalWarning: true }),
    0,
  );
  assert.equal(
    selectAutoThrottleFps({ realmKey: 's6', isBackground: false, powerSaverActive: true, thermalWarning: false }),
    15,
  );
  assert.equal(
    selectAutoThrottleFps({ realmKey: 'classic', isBackground: false, powerSaverActive: true, thermalWarning: false }),
    60,
  );
  assert.equal(
    selectAutoThrottleFps({ realmKey: 'classic', isBackground: false, powerSaverActive: true, thermalWarning: true }),
    30,
  );
  assert.equal(
    selectAutoThrottleFps({ realmKey: 's9', isBackground: false, powerSaverActive: false, thermalWarning: false }),
    60,
  );
});

test('source contains zero GitHub links or network calls', () => {
  const src = readFileSync(new URL('../mobile/touchGestureQuickHelp.ts', import.meta.url), 'utf8');
  assert.doesNotMatch(src, /github\.com/i);
  assert.doesNotMatch(src, /\bfetch\s*\(|\bWebSocket\b/);
});
