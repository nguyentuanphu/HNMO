import assert from 'node:assert/strict';
import test from 'node:test';
import { read, write } from '../public/js/net/packets.js';

test('a text which is too long for its field is cut between two letters', () => {
  const name = 'Cửa hàng đồ rồng đỏ rẻ ạ!';
  assert.ok(name.length <= 25 && new TextEncoder().encode(name).length > 36);
  const sent = read('ClientToServer', 'PlayerShopOpen', write('ClientToServer', 'PlayerShopOpen', { StoreName: name })).StoreName;
  assert.ok(name.startsWith(sent), sent);
  assert.ok(sent.length > 15);
});
