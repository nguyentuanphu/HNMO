import assert from 'node:assert/strict';
import test from 'node:test';
import {
  DEFAULT_CAMERA_STATE,
  RealmSwitcherController,
  isSpectatableOnRealm,
  normalizeRealmId,
  resolveRealmFeatureFlags,
} from '../src/ui/realmSwitcherAndSpectator.ts';

function createMemoryStorage() {
  const data = new Map();
  return {
    getItem(key) { return data.has(key) ? data.get(key) : null; },
    setItem(key, value) { data.set(key, value); },
  };
}

test('Classic 0.97d feature flags hide AutoPlay, Endgame, and S9 UI even with forced overrides', () => {
  assert.equal(normalizeRealmId('0.97d'), 'classic');
  assert.equal(normalizeRealmId('CLASSIC-097D'), 'classic');
  assert.equal(normalizeRealmId('season9'), 's9');

  const classic = resolveRealmFeatureFlags('classic', {
    liveEventsEnabled: false,
    forceAutoPlay: true,
    forceEndgame: true,
  });
  assert.deepEqual(classic, {
    autoPlay: false,
    endgame: false,
    seasonNineUi: false,
    liveEventsSpectator: false,
    connectPortOffset: 300,
  });

  const s9 = resolveRealmFeatureFlags('s9', { liveEventsEnabled: true });
  assert.equal(s9.autoPlay, true);
  assert.equal(s9.endgame, true);
  assert.equal(s9.seasonNineUi, true);
  assert.equal(s9.liveEventsSpectator, true);
  assert.equal(s9.connectPortOffset, 0);

  const s6 = resolveRealmFeatureFlags('s6', { liveEventsEnabled: true });
  assert.equal(s6.seasonNineUi, false);
  assert.equal(s6.autoPlay, true);
});

test('LiveEvents spectator gating enforces Classic BC 1-6 and DS 1-4 limits', () => {
  assert.equal(isSpectatableOnRealm('classic', 'blood-castle', 1), true);
  assert.equal(isSpectatableOnRealm('classic', 'blood-castle', 6), true);
  assert.equal(isSpectatableOnRealm('classic', 'blood-castle', 7), false);
  assert.equal(isSpectatableOnRealm('classic', 'devil-square', 4), true);
  assert.equal(isSpectatableOnRealm('classic', 'devil-square', 5), false);
  assert.equal(isSpectatableOnRealm('classic', 'chaos-castle', 1), false);
  assert.equal(isSpectatableOnRealm('classic', 'arena-5v5', 1), false);
  assert.equal(isSpectatableOnRealm('s9', 'imperial-guardian', 1), true);
});

test('Camera lock and Home reset persist across reloads and per realm', () => {
  const storage = createMemoryStorage();
  const c1 = new RealmSwitcherController('s6', { storage });
  assert.equal(c1.moveCamera({ yaw: 90, zoom: 1.5, panX: 12 }), true);
  c1.setCameraLocked(true);
  assert.equal(c1.moveCamera({ yaw: 180 }), false);
  assert.equal(c1.getState().camera.yaw, 90);

  // Home reset clears orbit/zoom/pan while preserving the locked preference.
  c1.pressHomeReset();
  assert.deepEqual(c1.getState().camera, { ...DEFAULT_CAMERA_STATE, locked: true });

  // Recreate controller to simulate browser reload.
  const reloaded = new RealmSwitcherController('s6', { storage });
  assert.equal(reloaded.getState().camera.locked, true);
  assert.equal(reloaded.getState().camera.yaw, 0);
  assert.equal(reloaded.moveCamera({ yaw: 30 }), false);
});

test('Realm switching clears windows, entities, spectator overlay, and rejects stale snapshots', () => {
  const storage = createMemoryStorage();
  const controller = new RealmSwitcherController('s9', { liveEventsEnabled: true, storage });
  const gen1 = controller.getState().generation;
  controller.openWindow('mu-helper');
  controller.openWindow('season-plan');
  assert.equal(controller.applyEntitySnapshot(gen1, [101, 102, 103]), true);
  assert.equal(controller.enterSpectator('arena-5v5', 1, true), true);

  const afterSwitch = controller.switchRealm('classic', { liveEventsEnabled: true });
  assert.equal(afterSwitch.activeRealm, 'classic');
  assert.equal(afterSwitch.flags.autoPlay, false);
  assert.equal(afterSwitch.flags.endgame, false);
  assert.equal(afterSwitch.flags.seasonNineUi, false);
  assert.equal(afterSwitch.flags.connectPortOffset, 300);
  assert.deepEqual(afterSwitch.openWindows, []);
  assert.deepEqual(afterSwitch.cachedEntityIds, []);
  assert.equal(afterSwitch.spectator.active, false);
  assert.equal(afterSwitch.generation, gen1 + 1);

  // Late snapshot from previous realm must be dropped.
  assert.equal(controller.applyEntitySnapshot(gen1, [999]), false);
  assert.deepEqual(controller.getState().cachedEntityIds, []);

  // Classic rejects post-0.97d spectator rooms but accepts BC 1-6.
  assert.equal(controller.enterSpectator('arena-5v5', 1), false);
  assert.equal(controller.enterSpectator('blood-castle', 6), true);
  assert.equal(controller.getState().spectator.active, true);
});
