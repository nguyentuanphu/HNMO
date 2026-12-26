// The request of the mix window: the original packet, and the extended one only for numbers above 255.
import test from 'node:test';
import assert from 'node:assert/strict';

const { mixRequest } = await import(new URL('../public/js/game/mixRecipes.js', import.meta.url).href);
const { write } = await import(new URL('../public/js/net/packets.js', import.meta.url).href);
const bytes = (id, socket) => { const { name, fields } = mixRequest(id, socket); return [...write('ClientToServer', name, fields)]; };

test('numbers up to 255 use the original request', () => {
  assert.deepEqual(bytes(18), [0xc1, 5, 0x86, 18, 0]);
  assert.deepEqual(bytes(255), [0xc1, 5, 0x86, 255, 0]);
});

test('numbers above 255 are sent whole in the extended request', () => {
  assert.deepEqual(bytes(300), [0xc1, 7, 0x86, 0x2c, 0x01, 0, 1]);
});

test('the chosen socket is sent in both requests', () => {
  assert.deepEqual(bytes(43, 2), [0xc1, 5, 0x86, 43, 2]);
  assert.deepEqual(bytes(300, 2), [0xc1, 7, 0x86, 0x2c, 0x01, 2, 1]);
});
