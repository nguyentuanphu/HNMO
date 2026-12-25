// The stream of the live view (i311): read only, in order, and with one end.
import test from 'node:test';
import assert from 'node:assert/strict';
import { SpectatorLink, UNAVAILABLE, parseStreamMessage } from '../public/js/live/spectatorLink.js';

class FakeSocket {
  binaryType = 'blob'; onmessage = null; onclose = null; sent = 0; closedByPage = 0;
  send() { this.sent++; }
  close() { this.closedByPage++; }
  text(value) { this.onmessage?.({ data: JSON.stringify(value) }); }
  packet(...bytes) { this.onmessage?.({ data: new Uint8Array(bytes).buffer }); }
  drop(reason = '') { this.onclose?.({ reason }); }
}
const settle = () => new Promise((resolve) => setTimeout(resolve, 0));
const map = (mapId, objectId = 7) => ({ type: 'map', mapId, x: 1, y: 2, objectId });

function open(events = {}) {
  const socket = new FakeSocket(), log = [];
  const link = new SpectatorLink(socket, {
    onHello: () => { log.push('hello'); }, onMap: (m) => { log.push(`map ${m.mapId}`); }, onCharacter: (m) => { log.push(`character ${m.objectId}`); },
    onEnd: (reason) => { log.push(`end ${reason}`); }, ...events,
  });
  link.onPacket((bytes) => { log.push([...bytes].map((b) => b.toString(16)).join(' ')); });
  return { socket, link, log };
}

test('nothing is ever sent, whatever the game modules ask', async () => {
  const { socket, link } = open();
  link.send('ClientToServer', 'Ping', {});
  link.sendBytes(new Uint8Array([0xc1, 3, 0x0e]));
  socket.text({ type: 'hello', realm: 's6', character: 'a' });
  socket.text(map(0));
  socket.packet(0xc1, 4, 0x14, 0);
  await settle();
  link.close();
  assert.equal(socket.sent, 0);
});

test('packets wait for the map before them, and skills get the header the game reads', async () => {
  let loaded;
  const { socket, log } = open({ onMap: () => new Promise((resolve) => { loaded = resolve; }) });
  socket.text({ type: 'hello', realm: 's6', character: 'a' });
  socket.text(map(0));
  socket.packet(0xc1, 4, 0x19, 1);
  socket.packet(0xc1, 4, 0x18, 1);
  socket.text({ type: 'character', objectId: 9, x: 1, y: 1 });
  await settle();
  assert.deepEqual(log, ['hello']);
  loaded();
  await settle();
  assert.deepEqual(log, ['hello', 'c3 4 19 1', 'c1 4 18 1', 'character 9']);
});

test('only the newest map is loaded, without the packets of the maps before it', async () => {
  let hello;
  const { socket, log } = open({ onHello: () => new Promise((resolve) => { hello = resolve; }) });
  socket.text({ type: 'hello', realm: 's6', character: 'a' });
  socket.text(map(0));
  socket.packet(0xc1, 4, 0x14, 1);
  socket.text(map(3));
  socket.packet(0xc1, 4, 0x14, 2);
  await settle();
  hello();
  await settle();
  assert.deepEqual(log, ['map 3', 'c1 4 14 2']);
});

test('the end is told once, with its reason', async () => {
  const ended = open();
  ended.socket.text({ type: 'hello', realm: 's6', character: 'a' });
  ended.socket.text({ type: 'end', reason: 'time_over' });
  ended.socket.drop('end');
  await settle();
  assert.deepEqual(ended.log, ['hello', 'end time_over']);

  const refused = open();
  refused.socket.drop();
  assert.deepEqual(refused.log, [`end ${UNAVAILABLE}`]);

  const lost = open();
  lost.socket.text({ type: 'hello', realm: 's6', character: 'a' });
  await settle();
  lost.socket.drop('session_expired');
  assert.deepEqual(lost.log, ['hello', 'end session_expired']);
});

test('after close() nothing is told any more', async () => {
  const { socket, link, log } = open();
  socket.text({ type: 'hello', realm: 's6', character: 'a' });
  link.close();
  socket.drop();
  await settle();
  assert.ok(!log.some((entry) => entry.startsWith('end')));
  assert.equal(socket.closedByPage, 1);
});

test('a map that cannot be loaded ends the view', async (t) => {
  t.mock.method(console, 'error', () => undefined);
  const { socket, log } = open({ onMap: () => Promise.reject(new Error('no file')) });
  socket.text(map(0));
  await settle();
  assert.deepEqual(log, ['end error']);
});

test('unknown messages are left out', () => {
  assert.equal(parseStreamMessage('{'), null);
  assert.equal(parseStreamMessage('{"type":"other"}'), null);
  assert.equal(parseStreamMessage('{"type":"map","mapId":"0"}'), null);
});
