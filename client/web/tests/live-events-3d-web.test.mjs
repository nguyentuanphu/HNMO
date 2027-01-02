import test from 'node:test';
import assert from 'node:assert/strict';

import {
  buildEventSpectateUrl,
  eventRoomIdOf,
  parseStreamMessage,
  SpectatorLink,
} from '../public/js/live/spectatorLink.js';

function fakeSocket() {
  const sent = [];
  return {
    binaryType: '',
    onmessage: null,
    onclose: null,
    closed: false,
    sent,
    send(data) { sent.push(data); },
    close() { this.closed = true; },
    emit(data) { this.onmessage?.({ data }); },
  };
}

test('buildEventSpectateUrl builds same-origin ws/wss URLs with encoded params', () => {
  assert.equal(
    buildEventSpectateUrl('s6', 'bc-4-0', 'https://host.example/account.html'),
    'wss://host.example/portal/live-events/spectate?realm=s6&roomId=bc-4-0',
  );
  assert.equal(
    buildEventSpectateUrl('classic', 'ds-2-0', 'http://localhost:8080/'),
    'ws://localhost:8080/portal/live-events/spectate?realm=classic&roomId=ds-2-0',
  );
});

test('eventRoomIdOf maps event types to AE room ID prefixes', () => {
  assert.equal(eventRoomIdOf('BloodCastle', 4), 'bc-4-0');
  assert.equal(eventRoomIdOf('DevilSquare', 2), 'ds-2-0');
  assert.equal(eventRoomIdOf('ChaosCastle', 1), 'cc-1-0');
  assert.equal(eventRoomIdOf('IllusionTemple', 3), 'it-3-0');
  assert.equal(eventRoomIdOf('CastleSiege', 0), 'cs-0-0');
  assert.equal(eventRoomIdOf('Arena5v5', 0), 'arena-0-0');
});

test('parseStreamMessage accepts AE event hello, meta, pong, and end messages', () => {
  const hello = parseStreamMessage(JSON.stringify({
    type: 'hello',
    realm: 's6',
    roomId: 'bc-4-0',
    eventKind: 'BloodCastle',
    eventLevel: 4,
    mapId: 14,
    mapName: 'Blood Castle',
    mapNameVi: 'Huyết Lâu',
    isPvp: false,
    delaySeconds: 0,
    healthHidden: false,
    viewerCount: 3,
  }));
  assert.equal(hello?.type, 'hello');
  assert.equal(hello?.roomId, 'bc-4-0');
  assert.equal(hello?.mapNameVi, 'Huyết Lâu');
  assert.equal(hello?.viewerCount, 3);

  const meta = parseStreamMessage('{"type":"meta","viewerCount":5}');
  assert.equal(meta?.type, 'meta');
  assert.equal(meta?.viewerCount, 5);

  const pong = parseStreamMessage('{"type":"pong"}');
  assert.equal(pong?.type, 'pong');

  const end = parseStreamMessage('{"type":"end","reason":"cap_reached"}');
  assert.equal(end?.type, 'end');
  assert.equal(end?.reason, 'cap_reached');
});

test('SpectatorLink stays strictly read-only and only allows explicit ping', async () => {
  const socket = fakeSocket();
  const seen = [];
  const link = new SpectatorLink(socket, {
    onHello: (m) => { seen.push(`hello:${m.roomId}`); },
    onMap: () => { seen.push('map'); },
    onCharacter: () => { seen.push('char'); },
    onMeta: (m) => { seen.push(`meta:${m.viewerCount}`); },
    onEnd: (reason) => { seen.push(`end:${reason}`); },
  });

  // Gameplay writes must always be no-ops.
  link.send();
  link.sendBytes();
  assert.equal(socket.sent.length, 0);

  // Only explicit ping emits {"type":"ping"}.
  link.sendPing();
  assert.deepEqual(socket.sent, ['{"type":"ping"}']);

  socket.emit(JSON.stringify({ type: 'hello', realm: 's6', roomId: 'bc-4-0', mapId: 14, viewerCount: 1 }));
  socket.emit(JSON.stringify({ type: 'pong' }));
  socket.emit(JSON.stringify({ type: 'meta', viewerCount: 2 }));
  socket.emit(JSON.stringify({ type: 'end', reason: 'room_ended' }));

  await new Promise((r) => setTimeout(r, 20));
  assert.deepEqual(seen, ['hello:bc-4-0', 'meta:2', 'end:room_ended']);
  assert.equal(socket.closed, true);
});
