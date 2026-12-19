import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const {
  TestModeSpeedController,
  normalizeTestSpeedMultiplier,
  OFF_TEST_SPEED_MULTIPLIER,
} = await import(pathToFileURL(path.resolve(webRoot, 'public/js/game/testModeSpeed.js')).href);

test('TestModeSpeedController starts strictly off by default and enforces x2..x100 bounds', () => {
  const ctrl = new TestModeSpeedController(() => 'localhost');
  assert.equal(ctrl.isHostUiAllowed(), false);
  assert.equal(ctrl.effectiveMultiplier(), OFF_TEST_SPEED_MULTIPLIER);
  assert.equal(ctrl.effectiveFastClickToMove(), false);
  assert.equal(ctrl.scaleDelta(0.05), 0.05);

  assert.equal(normalizeTestSpeedMultiplier(1), 1);
  assert.equal(normalizeTestSpeedMultiplier(0), 1);
  assert.equal(normalizeTestSpeedMultiplier(-4), 1);
  assert.equal(normalizeTestSpeedMultiplier(1.6), 2);
  assert.equal(normalizeTestSpeedMultiplier(2), 2);
  assert.equal(normalizeTestSpeedMultiplier(50), 50);
  assert.equal(normalizeTestSpeedMultiplier(100), 100);
  assert.equal(normalizeTestSpeedMultiplier(999), 100);
});

test('TestModeSpeedController allows host test accounts in Test mode and scales dt cleanly', async () => {
  const ctrl = new TestModeSpeedController(() => '127.0.0.1');
  let requestedUrl = '';
  const state = await ctrl.refresh('qatest1', 'classic', async (url) => {
    requestedUrl = String(url);
    return new Response(JSON.stringify({
      available: true,
      eligible: true,
      speedMultiplier: 25,
      fastClickToMove: true,
      blockReason: null,
    }), { status: 200, headers: { 'Content-Type': 'application/json' } });
  });

  assert.equal(requestedUrl, '/portal/test-speed?login=qatest1&season=classic');
  assert.equal(state.available, true);
  assert.equal(state.eligible, true);
  assert.equal(ctrl.isHostUiAllowed(), true);
  assert.equal(ctrl.effectiveMultiplier(), 25);
  assert.equal(ctrl.effectiveFastClickToMove(), true);
  assert.ok(Math.abs(ctrl.scaleDelta(0.02) - 0.5) < 1e-9);

  const reset = await ctrl.update({ speedMultiplier: 1, fastClickToMove: false }, async (_url, init) => {
    const parsed = JSON.parse(String(init?.body ?? '{}'));
    assert.equal(parsed.speedMultiplier, 1);
    assert.equal(parsed.fastClickToMove, false);
    assert.equal(parsed.loginName, 'qatest1');
    return new Response(JSON.stringify({
      available: true,
      eligible: true,
      speedMultiplier: 1,
      fastClickToMove: false,
    }), { status: 200, headers: { 'Content-Type': 'application/json' } });
  });
  assert.equal(reset.speedMultiplier, 1);
  assert.equal(ctrl.effectiveFastClickToMove(), false);
});

test('TestModeSpeedController refuses real accounts, public hosts, and disabled test mode', async () => {
  // Public hostname: never makes network call or enables controls even if payload is injected.
  let called = false;
  const publicCtrl = new TestModeSpeedController(() => 'play.example.com');
  await publicCtrl.refresh('qatest1', 's6', async () => {
    called = true;
    return new Response('{}', { status: 200 });
  });
  assert.equal(called, false);
  publicCtrl.applyServerState({ available: true, eligible: true, speedMultiplier: 100, fastClickToMove: true });
  assert.equal(publicCtrl.isHostUiAllowed(), false);
  assert.equal(publicCtrl.effectiveMultiplier(), 1);
  assert.equal(publicCtrl.effectiveFastClickToMove(), false);

  // Real player account on host: eligible=false keeps multiplier at 1 and fast click off.
  const hostCtrl = new TestModeSpeedController(() => 'localhost');
  await hostCtrl.refresh('alice', 's9', async () => new Response(JSON.stringify({
    available: true,
    eligible: false,
    speedMultiplier: 1,
    fastClickToMove: false,
    blockReason: 'real_account',
  }), { status: 200 }));
  assert.equal(hostCtrl.isHostUiAllowed(), false);
  assert.equal(hostCtrl.effectiveMultiplier(), 1);
  assert.equal(hostCtrl.effectiveFastClickToMove(), false);

  // Direct tampered server response marking speedMultiplier=100 while eligible=false still fails closed.
  hostCtrl.applyServerState({ available: true, eligible: false, speedMultiplier: 100, fastClickToMove: true });
  assert.equal(hostCtrl.effectiveMultiplier(), 1);
  assert.equal(hostCtrl.effectiveFastClickToMove(), false);
});

test('Web client fast click-to-move & Settings UI wiring stays strictly host-gated', () => {
  const mainSrc = fs.readFileSync(path.join(webRoot, 'src/main.ts'), 'utf8');
  assert.match(mainSrc, /testSpeed\.effectiveFastClickToMove\(\)/);
  assert.match(mainSrc, /testSpeed\.scaleDelta\(/);
  assert.match(mainSrc, /testSpeed\.resetSession\(\)/);

  const onlineSrc = fs.readFileSync(path.join(webRoot, 'src/game/online.ts'), 'utf8');
  assert.match(onlineSrc, /fastWalkTo\(cell:\s*Cell\)/);
  assert.match(onlineSrc, /isWalkableCell\(this\.world\.flags,\s*cell\.x,\s*cell\.y\)/);

  const settingsSrc = fs.readFileSync(path.join(webRoot, 'src/ui/settingsWindow.ts'), 'utf8');
  assert.match(settingsSrc, /hnmo_test_speed/);
  assert.match(settingsSrc, /hnmo_fast_click_move/);
  assert.match(settingsSrc, /showTestSpeed/);
});
