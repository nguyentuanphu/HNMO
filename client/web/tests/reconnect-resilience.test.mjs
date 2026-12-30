import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ManagedSocketSession,
  computeBackoffDelayMs,
  getOfflineBannerText,
} from '../src/net/reconnectResilience.ts';

function createFakeSocket() {
  const listeners = new Map();
  let totalAdded = 0;
  let totalRemoved = 0;
  return {
    get totalAdded() { return totalAdded; },
    get totalRemoved() { return totalRemoved; },
    get activeCount() {
      let count = 0;
      for (const list of listeners.values()) count += list.length;
      return count;
    },
    addEventListener(type, handler) {
      const list = listeners.get(type) ?? [];
      list.push(handler);
      listeners.set(type, list);
      totalAdded += 1;
    },
    removeEventListener(type, handler) {
      const list = listeners.get(type) ?? [];
      listeners.set(type, list.filter((fn) => fn !== handler));
      totalRemoved += 1;
    },
    emit(type, ...args) {
      for (const fn of listeners.get(type) ?? []) fn(...args);
    },
    close() {},
  };
}

test('computeBackoffDelayMs enforces exponential growth, cap, and bounded jitter', () => {
  assert.equal(computeBackoffDelayMs(0, { baseMs: 500, maxMs: 15_000, rng: () => 0.5 }), 500);
  assert.equal(computeBackoffDelayMs(1, { baseMs: 500, maxMs: 15_000, rng: () => 0.5 }), 1_000);
  assert.equal(computeBackoffDelayMs(2, { baseMs: 500, maxMs: 15_000, rng: () => 0.5 }), 2_000);
  assert.equal(computeBackoffDelayMs(10, { baseMs: 500, maxMs: 15_000, rng: () => 0.5 }), 15_000);

  const minJitter = computeBackoffDelayMs(2, { baseMs: 500, maxMs: 15_000, jitterFraction: 0.2, rng: () => 0 });
  const maxJitter = computeBackoffDelayMs(2, { baseMs: 500, maxMs: 15_000, jitterFraction: 0.2, rng: () => 1 });
  assert.equal(minJitter, 1_600);
  assert.equal(maxJitter, 2_400);
});

test('ManagedSocketSession avoids duplicate listeners across repeated reconnects and transitions banner states', () => {
  const session = new ManagedSocketSession(3);
  const sockets = [];
  let messages = 0;

  for (let i = 0; i < 4; i++) {
    const sock = createFakeSocket();
    sockets.push(sock);
    session.attach(sock, {
      onMessage: () => { messages += 1; },
      onError: () => {},
    });
    assert.equal(sock.activeCount, 4);
    if (i > 0) {
      assert.equal(sockets[i - 1].activeCount, 0, 'previous socket listeners must be detached');
    }
    sock.emit('open');
    assert.equal(session.getState(), 'connected');
    assert.equal(session.getAttempt(), 0);
    sock.emit('message');
  }

  assert.equal(messages, 4);
  const last = sockets[sockets.length - 1];
  last.emit('close');
  assert.equal(session.getState(), 'reconnecting');
  assert.ok(session.nextRetryDelayMs({ rng: () => 0.5 }) !== null);

  last.emit('close');
  last.emit('close');
  assert.equal(session.getState(), 'offline');
  assert.equal(session.nextRetryDelayMs(), null);

  session.detach();
  assert.equal(last.activeCount, 0);

  assert.match(getOfflineBannerText('reconnecting', 'en'), /Reconnecting/);
  assert.match(getOfflineBannerText('reconnecting', 'vi'), /Đang kết nối lại/);
  assert.match(getOfflineBannerText('offline', 'en'), /Offline/);
  assert.match(getOfflineBannerText('offline', 'vi'), /Ngoại tuyến/);
  assert.match(getOfflineBannerText('connected', 'vi'), /khôi phục/);
});
