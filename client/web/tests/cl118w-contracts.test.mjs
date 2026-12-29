import assert from 'node:assert/strict';
import test from 'node:test';
import {
  CAMERA_LABELS,
  CAMERA_LOCK_STORAGE_KEY,
  CameraLockController,
  DEFAULT_ISOMETRIC_CAMERA,
} from '../src/ui/cameraLockControl.ts';
import {
  DEFAULT_LIVE_EVENTS_VIEWER_POLICY,
  LIVE_EVENTS_AUTH_LABELS,
  evaluateViewerAccess,
} from '../src/ui/liveEventsAuthGate.ts';
import {
  DEFAULT_ENDGAME_FLAGS,
  getEndgameTabLabel,
  getVisibleEndgameTabs,
  resolveEndgameFlags,
} from '../src/ui/endgameAndArmoryGate.ts';

function memoryStorage() {
  const store = new Map();
  return {
    getItem: (k) => (store.has(k) ? store.get(k) : null),
    setItem: (k, v) => { store.set(k, v); },
  };
}

test('CameraLockController blocks drag/wheel when locked, persists preference, and resets Home', () => {
  const storage = memoryStorage();
  const ctrl = new CameraLockController(storage);
  assert.deepEqual(ctrl.getState(), DEFAULT_ISOMETRIC_CAMERA);

  assert.equal(ctrl.onDragYaw(45), true);
  assert.equal(ctrl.onWheel(0.5, 15), true);
  assert.equal(ctrl.getState().yawDeg, 60);
  assert.equal(ctrl.getState().zoom, 1.5);

  ctrl.setLocked(true);
  assert.equal(storage.getItem(CAMERA_LOCK_STORAGE_KEY), 'true');
  assert.equal(ctrl.onDragYaw(90), false);
  assert.equal(ctrl.onWheel(-0.5, 30), false);
  assert.equal(ctrl.getState().yawDeg, 60);
  assert.equal(ctrl.getState().zoom, 1.5);

  // Reset Home restores default isometric angle while preserving lock preference.
  assert.deepEqual(ctrl.resetHome(), { ...DEFAULT_ISOMETRIC_CAMERA, locked: true });

  // Simulate reload: lock preference persists.
  const reloaded = new CameraLockController(storage);
  assert.equal(reloaded.getState().locked, true);
  assert.equal(reloaded.onDragYaw(10), false);
  assert.equal(CAMERA_LABELS.en.lockCamera, 'Lock camera');
  assert.equal(CAMERA_LABELS.vi.resetHome, 'Đặt lại góc nhìn');
});

test('LiveEvents RequireAuthenticatedViewer defaults true and gates unauthenticated viewers', () => {
  assert.equal(DEFAULT_LIVE_EVENTS_VIEWER_POLICY.requireAuthenticatedViewer, true);
  assert.deepEqual(evaluateViewerAccess(undefined, false), { allowed: false, reason: 'auth-required' });
  assert.deepEqual(evaluateViewerAccess(undefined, true), { allowed: true, reason: null });
  assert.deepEqual(evaluateViewerAccess({ requireAuthenticatedViewer: true }, false), {
    allowed: false,
    reason: 'auth-required',
  });
  assert.deepEqual(evaluateViewerAccess({ requireAuthenticatedViewer: false }, false), {
    allowed: true,
    reason: null,
  });
  assert.ok(LIVE_EVENTS_AUTH_LABELS.en.gateTitle.length > 0);
  assert.ok(LIVE_EVENTS_AUTH_LABELS.vi.gateTitle.length > 0);
});

test('Endgame and Armory stay hidden by default, locked OFF on Classic, and render EN/VI on S6/S9', () => {
  assert.deepEqual(DEFAULT_ENDGAME_FLAGS, {
    runes: false,
    talents: false,
    crowns: false,
    rebirth: false,
    armory: false,
  });
  assert.deepEqual(getVisibleEndgameTabs('s6'), []);
  assert.deepEqual(getVisibleEndgameTabs('s9'), []);

  // Even when every flag is forced true, Classic 0.97d locks all Endgame & Armory tabs OFF.
  const allOn = { runes: true, talents: true, crowns: true, rebirth: true, armory: true };
  assert.deepEqual(resolveEndgameFlags('classic', allOn), DEFAULT_ENDGAME_FLAGS);
  assert.deepEqual(getVisibleEndgameTabs('classic', allOn), []);

  // S6.3 & S9 render enabled tabs cleanly in EN and VI.
  const s6Tabs = getVisibleEndgameTabs('s6', { runes: true, armory: true });
  assert.deepEqual(s6Tabs.map((t) => t.id), ['runes', 'armory']);
  assert.deepEqual(s6Tabs.map((t) => getEndgameTabLabel(t, 'en')), ['Runes', 'Armory']);
  assert.deepEqual(s6Tabs.map((t) => getEndgameTabLabel(t, 'vi')), ['Cổ ngữ', 'Kho trang bị']);

  const s9Tabs = getVisibleEndgameTabs('s9', allOn);
  assert.equal(s9Tabs.length, 5);
  assert.deepEqual(s9Tabs.map((t) => getEndgameTabLabel(t, 'vi')), [
    'Cổ ngữ',
    'Thiên phú',
    'Vương miện',
    'Trùng sinh',
    'Kho trang bị',
  ]);
});
