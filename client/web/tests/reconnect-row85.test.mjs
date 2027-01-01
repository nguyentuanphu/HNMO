import test from 'node:test';
import assert from 'node:assert/strict';
import {
  OFFLINE_PROBE_AFTER_MS,
  Reconnector,
  retryDelayWithJitter,
} from '../public/js/net/reconnect.js';
import {
  formatReconnectCountdown,
  reconnectTitleText,
  reconnectWaitingOfflineText,
} from '../public/js/ui/reconnectDialog.js';

const PLAN = {
  account: 'test1',
  relay: 'ws://localhost',
  connect: { host: '127.0.0.1', port: 44406 },
  column: 's6',
  serverId: 0,
  character: 'Hero',
  attempt: 0,
  lostAt: 0,
};

test('row 85: retryDelayWithJitter keeps attempt 0 at 0 and stays within ±25% capped at 20s', () => {
  assert.equal(retryDelayWithJitter(0, () => 0), 0);
  assert.equal(retryDelayWithJitter(0, () => 1), 0);
  assert.equal(retryDelayWithJitter(4, () => 0), 12); // 16 * 0.75
  assert.equal(retryDelayWithJitter(4, () => 0.5), 16); // 16 * 1.0
  assert.equal(retryDelayWithJitter(4, () => 1), 20); // 16 * 1.25 capped at 20
});

test('row 85: offline wait tries once anyway after OFFLINE_PROBE_AFTER_MS (30s)', async () => {
  let clock = 0;
  let probes = 0;
  const waitingStates = [];
  const rec = new Reconnector({
    show: () => {},
    probe: async () => { probes++; },
    ticket: async () => ({ ticket: 't1', loginName: 'test1' }),
    resume: () => {},
    cancelled: () => {},
    now: () => clock,
    rand: () => 0.5,
    isOffline: () => true, // simulates lying navigator.onLine
    onWaitingOffline: (w) => waitingStates.push(w),
    sleep: async (ms) => { clock += ms; },
  });
  await rec.run(PLAN);
  assert.equal(probes, 1, 'should probe once anyway after 30s offline');
  assert.ok(clock >= OFFLINE_PROBE_AFTER_MS, `expected clock >= ${OFFLINE_PROBE_AFTER_MS}, got ${clock}`);
  assert.deepEqual(waitingStates, [true, false]);
});

test('row 85: reconnectDialog EN/VI labels include attempt progress and offline message', () => {
  assert.equal(reconnectTitleText('en'), 'Connection lost');
  assert.equal(reconnectTitleText('vi'), 'Mất kết nối');
  assert.equal(reconnectWaitingOfflineText('en'), 'Waiting for network...');
  assert.equal(reconnectWaitingOfflineText('vi'), 'Đang chờ kết nối mạng...');
  assert.equal(formatReconnectCountdown(5, 'en', 2, 20), 'Retrying in 5 seconds... (3/20)');
  assert.equal(formatReconnectCountdown(5, 'vi', 2, 20), 'Thử lại sau 5 giây... (3/20)');
  assert.equal(formatReconnectCountdown(0, 'vi', 0, 20), 'Lần thử 1/20');
});
