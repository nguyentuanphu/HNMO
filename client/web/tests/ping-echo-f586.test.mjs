import assert from 'node:assert/strict';
import test from 'node:test';
import {
  buildPingEchoPacket,
  NetworkQualityTracker,
  parsePingEchoPacket,
  PING_ECHO_GROUP,
  PING_ECHO_PACKET_LENGTH,
  PING_ECHO_SUBCODE,
} from '../public/js/ui/networkQualityIndicator.js';

test('F5 86 ping echo builds 13 bytes, parses echoed reply, tracks loss, and resets cleanly', () => {
  const pkt = buildPingEchoPacket(10000);
  assert.equal(pkt.length, PING_ECHO_PACKET_LENGTH);
  assert.equal(pkt[0], 0xC2);
  assert.equal(pkt[3], PING_ECHO_GROUP);
  assert.equal(pkt[4], PING_ECHO_SUBCODE);

  // Echo exact 13 bytes back after 37 ms.
  const echoed = new Uint8Array(pkt);
  const rtt = parsePingEchoPacket(echoed, 10037);
  assert.equal(rtt, 37);

  // Reject malformed or stale/future replies.
  assert.equal(parsePingEchoPacket(echoed.slice(0, 8), 10037), null);
  assert.equal(parsePingEchoPacket(echoed, 9999), null);
  assert.equal(parsePingEchoPacket(echoed, 80000), null);

  const tracker = new NetworkQualityTracker(20);
  tracker.recordPing(rtt);
  let snap = tracker.getSnapshot();
  assert.equal(snap.connected, true);
  assert.equal(snap.medianRttMs, 37);
  assert.equal(snap.tier, 'good');

  tracker.recordLoss();
  snap = tracker.getSnapshot();
  assert.equal(snap.packetLossPercent, 50);

  tracker.reset();
  snap = tracker.getSnapshot();
  assert.equal(snap.connected, false);
  assert.equal(snap.sampleCount, 0);
});
