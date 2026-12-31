import assert from 'node:assert/strict';
import test from 'node:test';
import {
  NetworkQualityTracker,
  classifyRttTier,
} from '../src/ui/networkQualityIndicator.ts';

test('classifyRttTier enforces good (<80ms), fair (80..180ms), and poor (>180ms or disconnected)', () => {
  assert.equal(classifyRttTier(25, true), 'good');
  assert.equal(classifyRttTier(79, true), 'good');
  assert.equal(classifyRttTier(80, true), 'fair');
  assert.equal(classifyRttTier(180, true), 'fair');
  assert.equal(classifyRttTier(181, true), 'poor');
  assert.equal(classifyRttTier(30, false), 'poor');
  assert.equal(classifyRttTier(null, true), 'poor');
});

test('NetworkQualityTracker computes median, P95, packet loss, and bounded rolling window', () => {
  const tracker = new NetworkQualityTracker(5);

  const initial = tracker.getSnapshot();
  assert.equal(initial.connected, false);
  assert.equal(initial.tier, 'poor');
  assert.equal(initial.tooltipEn, 'Disconnected');
  assert.equal(initial.tooltipVi, 'Mất kết nối');

  for (const ms of [10, 20, 30, 40, 200]) {
    tracker.recordPing(ms);
  }
  const s1 = tracker.getSnapshot();
  assert.equal(s1.sampleCount, 5);
  assert.equal(s1.medianRttMs, 30);
  assert.equal(s1.p95RttMs, 200);
  assert.equal(s1.packetLossPercent, 0);
  assert.equal(s1.tier, 'good');
  assert.match(s1.tooltipEn, /Good · Ping 30ms \(P95 200ms, loss 0%\)/);
  assert.match(s1.tooltipVi, /Tốt · Ping 30ms \(P95 200ms, mất gói 0%\)/);

  // Push one loss sample -> evicts 10ms, packet loss = 1/5 = 20%.
  tracker.recordLoss();
  const s2 = tracker.getSnapshot();
  assert.equal(s2.sampleCount, 5);
  assert.equal(s2.packetLossPercent, 20);
  assert.equal(s2.medianRttMs, 30);

  tracker.setConnected(false);
  assert.equal(tracker.getSnapshot().tier, 'poor');

  tracker.reset();
  assert.equal(tracker.getSnapshot().sampleCount, 0);
});
