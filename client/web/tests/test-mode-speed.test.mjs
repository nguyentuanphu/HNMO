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
    assert.equal(new Headers(init?.headers).get('X-HNMO-Session'), '1', 'the web program refuses a change without it');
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

const answer = (body, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
const on = (speedMultiplier, extra = {}) => ({ available: true, eligible: true, speedMultiplier, chosenMultiplier: 50, fastClickToMove: false, blockReason: null, ...extra });
const pause = (ms) => new Promise((resolve) => { setTimeout(resolve, ms); });

test('the game follows the server: normal speed while another player is on the map', async () => {
  const ctrl = new TestModeSpeedController(() => 'localhost');
  const answers = [on(50), on(1, { blockReason: 'other_player_on_map' })];
  let calls = 0;
  ctrl.watch('qatest1', 's6', async () => answer(answers[Math.min(calls++, answers.length - 1)]), 5);
  await pause(3);
  assert.equal(ctrl.effectiveMultiplier(), 50);
  await pause(40);
  assert.ok(calls >= 2);
  assert.equal(ctrl.effectiveMultiplier(), 1);
  assert.deepEqual(ctrl.uiState, { visible: true, speedMultiplier: 50, waiting: true, fastClickToMove: false });

  ctrl.resetSession();
  const after = calls;
  await pause(30);
  assert.equal(calls, after, 'no more questions after the session');
  assert.equal(ctrl.uiState.visible, false);
});

test('a normal server or a real account is asked once', async () => {
  for (const blockReason of ['test_mode_off', 'real_account', 'host_only']) {
    const ctrl = new TestModeSpeedController(() => 'localhost');
    let calls = 0;
    ctrl.watch('alice', 's9', async () => { calls++; return answer({ available: false, eligible: false, blockReason }, blockReason === 'host_only' ? 403 : 200); }, 2);
    await pause(30);
    assert.equal(calls, 1, blockReason);
    assert.equal(ctrl.effectiveMultiplier(), 1);
  }
});

test('an old answer changes nothing', async () => {
  const ctrl = new TestModeSpeedController(() => 'localhost');
  await ctrl.refresh('qatest1', 's6', async () => answer(on(1)));
  let release;
  const slow = ctrl.refresh('qatest1', 's6', () => new Promise((resolve) => { release = () => resolve(answer(on(1))); }));
  await ctrl.update({ speedMultiplier: 50, fastClickToMove: false }, async () => answer(on(50)));
  release();
  await slow;
  assert.equal(ctrl.effectiveMultiplier(), 50, 'a poll sent before the change');

  const late = ctrl.refresh('qatest1', 's6', () => new Promise((resolve) => { release = () => resolve(answer(on(100))); }));
  ctrl.resetSession();
  release();
  await late;
  assert.equal(ctrl.effectiveMultiplier(), 1, 'an answer after the session ended');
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
