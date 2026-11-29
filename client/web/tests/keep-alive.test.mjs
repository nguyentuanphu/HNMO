// The game server's keep-alive probe (PingRequest, C1 03 71) is answered by the connection itself in every stage, not
// only once the world is in: a slow device choosing a character or loading a map sends nothing else, and the server
// closes a connection that stays silent (the idle timeout).
import test from 'node:test';
import assert from 'node:assert/strict';

globalThis.WebSocket ??= class { static OPEN = 1; };
const { Connection } = await import('../public/js/net/connection.js');
const { write } = await import('../public/js/net/packets.js');

function connectionWithSocket() {
  const connection = new Connection('ws://relay', { host: '127.0.0.1', port: 55901, encrypted: true });
  const sent = [];
  connection.socket = { readyState: WebSocket.OPEN, send: (bytes) => sent.push(Array.from(bytes)) };
  return { connection, sent };
}

test('a PingRequest is answered with a PingResponse before any handler is registered', () => {
  const { connection, sent } = connectionWithSocket();
  connection.dispatch(write('ServerToClient', 'PingRequest'));
  assert.deepEqual(sent, [Array.from(write('ClientToServer', 'PingResponse'))]);
});

test('other packets are not answered, and a closed connection sends nothing', () => {
  const { connection, sent } = connectionWithSocket();
  connection.dispatch(Uint8Array.of(0xc1, 0x04, 0x00, 0x01));
  connection.closed = true;
  connection.dispatch(write('ServerToClient', 'PingRequest'));
  assert.deepEqual(sent, []);
});
