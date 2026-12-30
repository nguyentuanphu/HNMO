import assert from 'node:assert/strict';
import test from 'node:test';
import {
  DEFAULT_ACTION_COOLDOWNS_MS,
  InputThrottleGuard,
} from '../src/ui/inputThrottleGuard.ts';

test('InputThrottleGuard blocks accidental double-clicks and returns EN/VI cooldown messages', () => {
  const guard = new InputThrottleGuard();

  const first = guard.tryAcquire('TradeConfirm', 1_000);
  assert.deepEqual(first, { allowed: true, retryAfterMs: 0, messageEn: null, messageVi: null });

  const dup = guard.tryAcquire('TradeConfirm', 1_300);
  assert.equal(dup.allowed, false);
  assert.equal(dup.retryAfterMs, DEFAULT_ACTION_COOLDOWNS_MS.TradeConfirm - 300);
  assert.match(dup.messageEn, /Trade confirmation is on cooldown \(1\.2s\)\./);
  assert.match(dup.messageVi, /Xác nhận giao dịch đang chờ \(1\.2s\)\./);

  // Independent action bucket is unaffected.
  assert.equal(guard.tryAcquire('ChatSend', 1_300).allowed, true);
  assert.equal(guard.tryAcquire('ChatSend', 1_500).allowed, false);
  assert.equal(guard.tryAcquire('ChatSend', 2_100).allowed, true);

  // TradeConfirm unlocks once full cooldown expires.
  assert.equal(guard.tryAcquire('TradeConfirm', 2_500).allowed, true);
});

test('InputThrottleGuard supports custom cooldowns and reset()', () => {
  const guard = new InputThrottleGuard({ ChaosMix: 3_000 });
  assert.equal(guard.tryAcquire('ChaosMix', 0).allowed, true);
  assert.equal(guard.remainingMs('ChaosMix', 1_000), 2_000);

  guard.reset('ChaosMix');
  assert.equal(guard.remainingMs('ChaosMix', 1_000), 0);
  assert.equal(guard.tryAcquire('ChaosMix', 1_000).allowed, true);

  guard.reset();
  assert.equal(guard.remainingMs('ChaosMix', 1_000), 0);
});
