import test from 'node:test';
import assert from 'node:assert/strict';
import { BuffTracker } from '../public/js/game/buffs.js';
import { debuffTint } from '../public/js/render/effects/buffLooks.js';

function fakeConnection() {
  const listeners = new Set();
  return {
    onPacket(fn) {
      listeners.add(fn);
      return () => listeners.delete(fn);
    },
    dispatch(bytes) {
      for (const fn of listeners) fn(bytes);
    },
  };
}

test('MagicEffectStatus packets drive BuffTracker and debuffTint across Poison, Freeze, and Weakness', () => {
  const conn = fakeConnection();
  const tracker = new BuffTracker(conn, () => 0x0100);
  const id = 0x0502;
  const hi = (id >> 8) & 0xff;
  const lo = id & 0xff;

  const tints = [];
  tracker.onChange((changedId) => {
    if (changedId !== id) return;
    const active = tracker.of(id);
    tints.push(debuffTint((b) => active.includes(b), false));
  });

  // Poison (55) ON -> green tint
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x01, hi, lo, 55]));
  assert.deepEqual(tracker.of(id), [55]);
  assert.deepEqual(tints.at(-1), [0.3, 1, 0.5]);

  // Freeze (56) ON alongside Poison (55) -> blended Poison+Freeze tint; Poison OFF -> pure Freeze [0.3, 0.5, 1]
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x01, hi, lo, 56]));
  assert.deepEqual(tracker.of(id), [55, 56]);
  assert.deepEqual(tints.at(-1), [0.3, 1, 0.8]);

  // Poison OFF -> pure Freeze [0.3, 0.5, 1]
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x00, hi, lo, 55]));
  assert.deepEqual(tracker.of(id), [56]);
  assert.deepEqual(tints.at(-1), [0.3, 0.5, 1]);

  // Freeze OFF, Weakness (76) ON -> no body tint (Weakness uses lights/particles)
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x00, hi, lo, 56]));
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x01, hi, lo, 76]));
  assert.deepEqual(tracker.of(id), [76]);
  assert.equal(tints.at(-1), null);

  // Weakness OFF -> clean
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x00, hi, lo, 76]));
  assert.deepEqual(tracker.of(id), []);

  // Player (hero) Poison (55) + Freeze (56) tint parity check
  assert.deepEqual(debuffTint((b) => b === 55, true), [0.3, 1, 0.5]);
  assert.deepEqual(debuffTint((b) => b === 56, true), [0.3, 0.5, 1]);
  assert.deepEqual(debuffTint((b) => b === 76, true), null);

  // Protocol-layer edge and negative cases
  const beforeMalformed = tints.length;
  conn.dispatch(new Uint8Array([0xc1, 0x06, 0x07, 0x01, hi, lo])); // short C1 07 ignored
  conn.dispatch(new Uint8Array([0xc2, 0x00, 0x07, 0x01, hi, lo, 55])); // wrong header ignored
  assert.equal(tints.length, beforeMalformed);
  assert.deepEqual(tracker.of(id), []);

  // Duplicate ON / OFF packets remain idempotent and high-bit player flag (0x8000) masks to same id
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x01, hi | 0x80, lo, 55]));
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x01, hi, lo, 55]));
  assert.deepEqual(tracker.of(id), [55]);
  assert.deepEqual(tracker.of(0x0100), []); // entity isolation: hero untouched
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x00, hi, lo, 55]));
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x00, hi, lo, 55]));
  assert.deepEqual(tracker.of(id), []);

  // Unknown effect byte produces no body tint (negative control)
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x01, hi, lo, 250]));
  assert.equal(debuffTint((b) => tracker.of(id).includes(b), false), null);
  conn.dispatch(new Uint8Array([0xc1, 0x07, 0x07, 0x00, hi, lo, 250]));
  assert.deepEqual(tracker.of(id), []);

  // C1 2D EffectItemConsumption applies only to selfId (0x0100)
  conn.dispatch(new Uint8Array([0xc1, 0x11, 0x2d, 0, 0, 0, 0, 0, 0x00, 0, 0, 0, 30, 0, 0, 0, 56]));
  assert.deepEqual(tracker.of(0x0100), [56]);
  assert.deepEqual(tracker.of(id), []);
  conn.dispatch(new Uint8Array([0xc1, 0x11, 0x2d, 0, 0, 0, 0, 0, 0x01, 0, 0, 0, 0, 0, 0, 0, 56]));
  assert.deepEqual(tracker.of(0x0100), []);
});
