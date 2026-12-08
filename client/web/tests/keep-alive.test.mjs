import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const web = path.resolve(__dirname, '..');

const { Connection } = await import(pathToFileURL(path.join(web, 'public/js/net/connection.js')).href);
const { OnlineWorld } = await import(pathToFileURL(path.join(web, 'public/js/game/online.js')).href);

const PING_REQUEST = new Uint8Array([0xc1, 0x03, 0x71]);

test('Connection answers server PingRequest (C1 0x71) in server list, login, character, and world stages', () => {
  for (const [stage, encrypted] of [
    ['server-list', false],
    ['login', true],
    ['character-select', true],
    ['world', true],
  ]) {
    const sent = [];
    const connection = new Connection('ws://127.0.0.1:8081/relay', { host: '127.0.0.1', port: 44405, encrypted });
    connection.socket = {
      readyState: 1,
      send(data) {
        sent.push(new Uint8Array(data));
      },
      close() {},
    };

    const worldOnline = stage === 'world'
      ? new OnlineWorld({ connection, root: {}, world: {}, hero: {}, playerId: 1 })
      : null;
    try {
      connection.dispatch(PING_REQUEST);
      assert.equal(sent.length, 1, `${stage}: expected exactly 1 PingResponse (no duplicate from OnlinePlayers)`);
      assert.deepEqual(Array.from(sent[0]), [0xc1, 0x03, 0x71], `${stage}: expected C1 03 71 PingResponse`);
    } finally {
      worldOnline?.dispose();
    }
  }
});

test('Connection ignores PingRequest when closed or socket is not open', () => {
  const sent = [];
  const connection = new Connection('ws://127.0.0.1:8081/relay', { host: '127.0.0.1', port: 44405, encrypted: true });
  connection.socket = {
    readyState: 3, // CLOSED
    send(data) {
      sent.push(new Uint8Array(data));
    },
    close() {},
  };
  connection.dispatch(PING_REQUEST);
  assert.equal(sent.length, 0);

  connection.socket.readyState = 1;
  connection.close();
  connection.dispatch(PING_REQUEST);
  assert.equal(sent.length, 0);
});
