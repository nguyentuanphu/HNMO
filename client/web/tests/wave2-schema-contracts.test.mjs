import assert from 'node:assert/strict';
import test from 'node:test';
import {
  GPU_P90_BUDGET_MS,
  SMART_LOOT_CATEGORIES_8,
  UI_NATIVE_SCALE_LOCKED,
  WALL_P90_BUDGET_MS,
  evaluateCrossHostVenueGate,
  evaluateHdVisualsContract,
  resolveAutoPlayHostPolicy,
} from '../public/js/ui/wave2SchemaContracts.js';

test('HD visuals contract enforces statBonus=0, UI 1.0x, 6.5/12.5ms auto-fallback, and respectUserLock', () => {
  assert.equal(GPU_P90_BUDGET_MS, 6.5);
  assert.equal(WALL_P90_BUDGET_MS, 12.5);
  assert.equal(UI_NATIVE_SCALE_LOCKED, 1.0);

  const fallback = evaluateHdVisualsContract(
    {
      profileId: 'HD',
      renderScale: 0.5, // clamped to >= 0.67 for Enhanced/HD
      gpuP90Ms: 8.0,
      wallP90Ms: 10.0,
      respectUserLock: false,
    },
    'en',
  );
  assert.equal(fallback.statBonus, 0);
  assert.equal(fallback.uiNativeScaleLocked, 1.0);
  assert.equal(fallback.effectiveProfileId, 'Enhanced');
  assert.equal(fallback.renderScale, 0.67);
  assert.equal(fallback.fallbackTriggered, true);

  const locked = evaluateHdVisualsContract(
    {
      profileId: 'HD',
      renderScale: 1.0,
      gpuP90Ms: 9.0,
      wallP90Ms: 15.0,
      respectUserLock: true,
      userLocked: true,
    },
    'vi',
  );
  assert.equal(locked.effectiveProfileId, 'HD');
  assert.equal(locked.fallbackTriggered, false);
});

test('AutoPlay host policy locks Classic 0.97d OFF and exposes 8-category Smart Loot Filter', () => {
  assert.equal(SMART_LOOT_CATEGORIES_8.length, 8);

  const classicByRealm = resolveAutoPlayHostPolicy(
    {
      realmKey: 'classic',
      tierMode: 'Ultimate',
      enabled: true,
      offAttackEnabled: true,
    },
    'vi',
  );
  assert.equal(classicByRealm.classicAutoPlayLockedOff, true);
  assert.equal(classicByRealm.enabled, false);
  assert.equal(classicByRealm.offAttackEnabled, false);
  assert.equal(classicByRealm.smartLootCategories.length, 0);
  assert.ok(classicByRealm.lockReason?.includes('Classic 0.97d'));

  const s9 = resolveAutoPlayHostPolicy({
    realmKey: 's9',
    tierMode: 'Ultimate',
    enabled: true,
    offAttackEnabled: true,
    enabledLootCategories: ['jewels', 'excellent', 'ancient'],
  });
  assert.equal(s9.enabled, true);
  assert.equal(s9.offAttackEnabled, true);
  assert.deepEqual(s9.smartLootCategories, ['jewels', 'excellent', 'ancient']);
});

test('Cross-Host Giao Luu Arena gate defaults OFF and fails closed unless Hub AND Host enable it', () => {
  assert.equal(evaluateCrossHostVenueGate(null).clientMenuVisible, false);
  assert.equal(evaluateCrossHostVenueGate(undefined).enabled, false);

  // Hub off overrides host opt-in.
  assert.equal(
    evaluateCrossHostVenueGate({
      hubMasterGateState: 'off',
      enabled: true,
      hostOptInEnabled: true,
    }).clientMenuVisible,
    false,
  );

  // Hub on but host not opted in -> hidden.
  assert.equal(
    evaluateCrossHostVenueGate({
      hubMasterGateState: 'on',
      enabled: true,
      hostOptInEnabled: false,
    }).clientMenuVisible,
    false,
  );

  // Both Hub (pilot/on) and Host opted in -> visible.
  const open = evaluateCrossHostVenueGate(
    {
      hubMasterGateState: 'pilot',
      enabled: true,
      hostOptInEnabled: true,
    },
    'vi',
  );
  assert.equal(open.clientMenuVisible, true);
  assert.equal(open.disclaimer, 'display-only-cross-host-exhibition');
  assert.equal(open.label, 'Đấu Trường Giao Lưu Liên Máy Chủ');
});
