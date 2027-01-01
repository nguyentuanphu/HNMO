import assert from 'node:assert/strict';
import test from 'node:test';
import {
  decodeEventInventoryPacket,
  encodeEventInventoryPacket,
} from '../src/ui/eventInventoryProtocol.ts';

test('encodeEventInventoryPacket encodes list/deposit/withdraw with C2 F5 80 header', () => {
  const listBuf = encodeEventInventoryPacket({ action: 'list' });
  assert.equal(listBuf[0], 0xc2);
  assert.equal(listBuf[3], 0xf5);
  assert.equal(listBuf[4], 0x80);
  assert.deepEqual(JSON.parse(new TextDecoder().decode(listBuf.subarray(5))), { action: 'list' });

  const depositBuf = encodeEventInventoryPacket({ action: 'deposit', mainBagSlot: 12, slot: 3 });
  assert.deepEqual(JSON.parse(new TextDecoder().decode(depositBuf.subarray(5))), {
    action: 'deposit',
    mainBagSlot: 12,
    slot: 3,
  });

  const withdrawBuf = encodeEventInventoryPacket({ action: 'withdraw', entryId: 'abc-123' });
  assert.deepEqual(JSON.parse(new TextDecoder().decode(withdrawBuf.subarray(5))), {
    action: 'withdraw',
    entryId: 'abc-123',
  });
});

test('decodeEventInventoryPacket parses valid C2 F5 81 payload and rejects malformed input', () => {
  const json = JSON.stringify({
    enabled: true,
    capacity: 32,
    status: 'List',
    messageEn: 'OK',
    messageVi: 'Xong',
    entries: [
      {
        entryId: '11111111-1111-1111-1111-111111111111',
        slot: 0,
        group: 14,
        number: 215,
        itemName: 'Card Piece',
        level: 0,
        durability: 1,
        source: 'mu_rummy',
      },
    ],
  });
  const payload = new TextEncoder().encode(json);
  const frame = new Uint8Array(5 + payload.length);
  frame[0] = 0xc2;
  frame[1] = (frame.length >> 8) & 0xff;
  frame[2] = frame.length & 0xff;
  frame[3] = 0xf5;
  frame[4] = 0x81;
  frame.set(payload, 5);

  const decoded = decodeEventInventoryPacket(frame);
  assert.ok(decoded);
  assert.equal(decoded.enabled, true);
  assert.equal(decoded.capacity, 32);
  assert.equal(decoded.entries.length, 1);
  assert.equal(decoded.entries[0].itemName, 'Card Piece');

  assert.equal(decodeEventInventoryPacket(new Uint8Array([0xc2, 0, 5, 0xf5, 0x7c])), null);
  assert.equal(decodeEventInventoryPacket(new Uint8Array([0xc2, 0, 8, 0xf5, 0x81, 0x7b, 0x20, 0x20])), null);
});
