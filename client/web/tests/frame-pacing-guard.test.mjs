import assert from 'node:assert/strict';
import test from 'node:test';
import {
  FramePacingController,
  MAX_FRAME_DT_MS,
  clampFrameDtMs,
} from '../src/core/framePacingGuard.ts';

test('clampFrameDtMs caps spikes at 100ms and rejects invalid values', () => {
  assert.equal(clampFrameDtMs(16.6), 16.6);
  assert.equal(clampFrameDtMs(5_000), MAX_FRAME_DT_MS);
  assert.equal(clampFrameDtMs(-20), 0);
  assert.equal(clampFrameDtMs(Number.NaN), 0);
  assert.equal(clampFrameDtMs(Number.POSITIVE_INFINITY), 0);
});

test('FramePacingController throttles background renders while keeping network heartbeat alive', () => {
  const ctrl = new FramePacingController({
    foregroundFps: 60,
    backgroundFps: 5,
    heartbeatIntervalMs: 1_000,
  });

  // Initial foreground frame renders and sends first heartbeat.
  const first = ctrl.step(0);
  assert.equal(first.shouldRender, true);
  assert.equal(first.shouldHeartbeat, true);
  assert.equal(first.dtMs, 0);

  // Foreground at +20ms renders cleanly.
  const fg = ctrl.step(20);
  assert.equal(fg.shouldRender, true);
  assert.equal(fg.dtMs, 20);

  // Switch to background tab (5 FPS = 200ms between renders).
  ctrl.setHidden(true);
  assert.equal(ctrl.step(50).shouldRender, false);
  assert.equal(ctrl.step(150).shouldRender, false);

  const bgRender = ctrl.step(250);
  assert.equal(bgRender.shouldRender, true);
  assert.equal(bgRender.dtMs, MAX_FRAME_DT_MS); // 230ms clamped to 100ms
  assert.equal(bgRender.isHidden, true);

  // Heartbeat still fires on schedule even when render is throttled.
  const hbOnly = ctrl.step(1_000);
  assert.equal(hbOnly.shouldHeartbeat, true);

  // Returning to foreground resets frame clock so dt does not explode.
  ctrl.setHidden(false);
  const resumed = ctrl.step(10_000);
  assert.equal(resumed.shouldRender, true);
  assert.equal(resumed.dtMs, 0);
  assert.equal(resumed.isHidden, false);
});

test('bindVisibility syncs document.hidden and unsubscribes cleanly', () => {
  const listeners = new Set();
  const doc = {
    hidden: false,
    addEventListener(type, fn) { if (type === 'visibilitychange') listeners.add(fn); },
    removeEventListener(type, fn) { if (type === 'visibilitychange') listeners.delete(fn); },
    toggle() {
      this.hidden = !this.hidden;
      for (const fn of listeners) fn();
    },
  };

  const ctrl = new FramePacingController();
  const unbind = ctrl.bindVisibility(doc);
  assert.equal(ctrl.isHidden, false);

  doc.toggle();
  assert.equal(ctrl.isHidden, true);

  unbind();
  assert.equal(listeners.size, 0);
});
