import assert from 'node:assert/strict';
import test from 'node:test';
import {
  parseMuPacketFrame,
  splitPacketStream,
} from '../src/net/packetFrameGuard.ts';

function mulberry32(seed) {
  let state = seed >>> 0;
  return () => {
    state = (state + 0x6d2b79f5) >>> 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

test('parseMuPacketFrame accepts valid C1/C2/C3/C4 and F5 extended packets', () => {
  const c1 = parseMuPacketFrame(new Uint8Array([0xc1, 0x05, 0x00, 0xaa, 0xbb]), { requireExactLength: true });
  assert.equal(c1.ok, true);
  assert.equal(c1.frame.code, 0x00);
  assert.deepEqual([...c1.frame.payload], [0xaa, 0xbb]);

  const c2 = parseMuPacketFrame(new Uint8Array([0xc2, 0x00, 0x06, 0x1e, 0x01, 0x02]), { requireExactLength: true });
  assert.equal(c2.ok, true);
  assert.equal(c2.frame.declaredLength, 6);
  assert.deepEqual([...c2.frame.payload], [0x01, 0x02]);

  const f5 = parseMuPacketFrame(new Uint8Array([0xc1, 0x05, 0xf5, 0x59, 0x0f]), { requireExactLength: true });
  assert.equal(f5.ok, true);
  assert.equal(f5.frame.code, 0xf5);
  assert.equal(f5.frame.subCode, 0x59);
  assert.deepEqual([...f5.frame.payload], [0x0f]);
});

test('parseMuPacketFrame rejects empty, unknown header, truncated, zero-length, and F5 missing subcode', () => {
  assert.deepEqual(parseMuPacketFrame(new Uint8Array(0)), { ok: false, reason: 'empty' });
  assert.deepEqual(parseMuPacketFrame(new Uint8Array([0xff, 0x03, 0x00])), { ok: false, reason: 'unknown-header' });
  assert.deepEqual(parseMuPacketFrame(new Uint8Array([0xc1, 0x03])), { ok: false, reason: 'truncated-header' });
  assert.deepEqual(parseMuPacketFrame(new Uint8Array([0xc2, 0x00, 0x04])), { ok: false, reason: 'truncated-header' });
  assert.deepEqual(parseMuPacketFrame(new Uint8Array([0xc1, 0x00, 0x00])), { ok: false, reason: 'invalid-length' });
  assert.deepEqual(parseMuPacketFrame(new Uint8Array([0xc1, 0x08, 0x00, 0x01])), { ok: false, reason: 'truncated-payload' });
  assert.deepEqual(
    parseMuPacketFrame(new Uint8Array([0xc1, 0x03, 0x00, 0x99]), { requireExactLength: true }),
    { ok: false, reason: 'length-mismatch' },
  );
  assert.deepEqual(parseMuPacketFrame(new Uint8Array([0xc1, 0x03, 0xf5])), { ok: false, reason: 'truncated-subcode' });
});

test('splitPacketStream handles concatenated frames, garbage bytes, zero-length loops, and partial tail', () => {
  const stream = new Uint8Array([
    0x99,                   // garbage (dropped)
    0xc1, 0x00,             // zero-length invalid header (dropped)
    0xc1, 0x04, 0x0e, 0x77, // valid C1
    0xc1, 0x03, 0xf5,       // invalid F5 missing subcode (dropped)
    0xc2, 0x00, 0x05, 0x02, 0x55, // valid C2
    0xc1, 0x06, 0x01,       // partial tail (preserved in remainder)
  ]);

  const result = splitPacketStream(stream);
  assert.equal(result.frames.length, 2);
  assert.equal(result.frames[0].code, 0x0e);
  assert.equal(result.frames[1].code, 0x02);
  assert.deepEqual([...result.remainder], [0xc1, 0x06, 0x01]);
  assert.ok(result.droppedBytes > 0);
});

test('deterministic 1000-iteration fuzz never throws or stalls', () => {
  const rng = mulberry32(0x110c129);
  for (let i = 0; i < 1000; i++) {
    const len = Math.floor(rng() * 32);
    const buf = new Uint8Array(len);
    for (let j = 0; j < len; j++) {
      buf[j] = Math.floor(rng() * 256);
    }
    const parsed = parseMuPacketFrame(buf, { requireExactLength: (i & 1) === 0 });
    assert.equal(typeof parsed.ok, 'boolean');
    const split = splitPacketStream(buf);
    assert.ok(split.remainder.byteLength <= buf.byteLength);
  }
});
