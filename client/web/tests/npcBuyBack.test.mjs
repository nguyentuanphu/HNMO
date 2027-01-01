import assert from 'node:assert/strict';
import test from 'node:test';
import {
  decodeNpcBuyBackPacket,
  encodeNpcBuyBackPacket,
} from '../src/ui/npcBuyBackProtocol.ts';

test('encodes F5 7B request and decodes C2 F5 7C buy-back state', () => {
  const reqBytes = encodeNpcBuyBackPacket({ action: 'buyback', entryId: '11111111-2222-3333-4444-555555555555' });
  assert.equal(reqBytes[0], 0xc2);
  assert.equal((reqBytes[1] << 8) | reqBytes[2], reqBytes.length);
  assert.equal(reqBytes[3], 0xf5);
  assert.equal(reqBytes[4], 0x7b);
  const reqJson = JSON.parse(new TextDecoder().decode(reqBytes.subarray(5)));
  assert.equal(reqJson.action, 'buyback');
  assert.equal(reqJson.entryId, '11111111-2222-3333-4444-555555555555');

  const payload = new TextEncoder().encode(JSON.stringify({
    enabled: true,
    status: 'Restored',
    messageEn: 'Item bought back.',
    messageVi: 'Đã mua lại vật phẩm.',
    entries: [
      {
        entryId: 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
        npcNumber: 251,
        itemGroup: 0,
        itemNumber: 5,
        itemName: 'Blade',
        level: 9,
        hasSkill: true,
        isExcellent: true,
        isAncient: false,
        buyBackZenCost: 45000,
        expiresInSeconds: 590,
      },
    ],
  }));
  const resBytes = new Uint8Array(5 + payload.length);
  resBytes[0] = 0xc2;
  resBytes[1] = (resBytes.length >> 8) & 0xff;
  resBytes[2] = resBytes.length & 0xff;
  resBytes[3] = 0xf5;
  resBytes[4] = 0x7c;
  resBytes.set(payload, 5);

  const decoded = decodeNpcBuyBackPacket(resBytes);
  assert.ok(decoded);
  assert.equal(decoded.enabled, true);
  assert.equal(decoded.status, 'Restored');
  assert.equal(decoded.entries.length, 1);
  assert.equal(decoded.entries[0].itemName, 'Blade');
  assert.equal(decoded.entries[0].buyBackZenCost, 45000);

  assert.equal(decodeNpcBuyBackPacket(new Uint8Array([0xc1, 4, 0xf5, 0x7c])), null);
});
