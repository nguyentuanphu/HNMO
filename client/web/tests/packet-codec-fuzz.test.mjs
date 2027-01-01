import assert from 'node:assert/strict';
import test from 'node:test';
import { isValidPacketHeader, packetCode, packetLength } from '../public/js/net/packets.js';

test('packetLength and packetCode accept valid C1/C2/C3/C4 and F5 extended packets', () => {
  assert.equal(isValidPacketHeader(0xc1), true);
  assert.equal(isValidPacketHeader(0xc4), true);
  assert.equal(isValidPacketHeader(0xff), false);

  const c1 = new Uint8Array([0xc1, 0x05, 0x00, 0xaa, 0xbb]);
  assert.equal(packetLength(c1), 5);
  assert.deepEqual(packetCode(c1), { code: 0x00, subCode: 0xaa });

  const c2 = new Uint8Array([0xc2, 0x00, 0x06, 0x1e, 0x01, 0x02]);
  assert.equal(packetLength(c2), 6);
  assert.deepEqual(packetCode(c2), { code: 0x1e, subCode: 0x01 });

  const f5 = new Uint8Array([0xc1, 0x05, 0xf5, 0x59, 0x0f]);
  assert.equal(packetLength(f5), 5);
  assert.deepEqual(packetCode(f5), { code: 0xf5, subCode: 0x59 });
});

test('packetLength rejects empty, unknown header, truncated, zero-length, and F5 missing subcode', () => {
  assert.equal(packetLength(new Uint8Array(0)), 0);
  assert.equal(packetLength(new Uint8Array([0xff, 0x03, 0x00])), 0);
  assert.equal(packetLength(new Uint8Array([0xc1, 0x03])), 0);
  assert.equal(packetLength(new Uint8Array([0xc2, 0x00, 0x04])), 0);
  assert.equal(packetLength(new Uint8Array([0xc1, 0x00, 0x00])), 0);
  assert.equal(packetLength(new Uint8Array([0xc1, 0x08, 0x00, 0x01])), 0);
  assert.equal(packetLength(new Uint8Array([0xc1, 0x03, 0xf5])), 0);
  assert.deepEqual(packetCode(new Uint8Array(0)), { code: 0, subCode: 0 });
});
