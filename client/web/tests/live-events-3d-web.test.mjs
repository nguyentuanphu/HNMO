import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

import {
  buildEventSpectateUrl,
  fetchLiveEventRooms,
  liveEventEndMessage,
  matchEventRoom,
  parseStreamMessage,
  SpectatorLink,
} from '../public/js/live/spectatorLink.js';

const here = path.dirname(fileURLToPath(import.meta.url));
const realRoomsSample = JSON.parse(
  fs.readFileSync(path.join(here, 'fixtures/live-events-rooms-sample.json'), 'utf8'),
);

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

test('matchEventRoom compares serverId when both room and event specify it', () => {
  const rooms = [
    { roomId: 's6-gs0-bloodcastle-4-0', eventKind: 'BloodCastle', eventLevel: 4, serverId: 0 },
    { roomId: 's6-gs1-bloodcastle-4-0', eventKind: 'BloodCastle', eventLevel: 4, serverId: 1 },
  ];
  assert.equal(matchEventRoom(rooms, { eventType: 'BloodCastle', gameLevel: 4, serverId: 1 })?.roomId, 's6-gs1-bloodcastle-4-0');
  assert.equal(matchEventRoom(rooms, { eventType: 'BloodCastle', gameLevel: 4, serverId: 0 })?.roomId, 's6-gs0-bloodcastle-4-0');
  assert.equal(matchEventRoom(rooms, { eventType: 'BloodCastle', gameLevel: 4, serverId: 2 }), undefined);
  assert.equal(matchEventRoom(rooms, { eventType: 'BloodCastle', gameLevel: 4 })?.roomId, 's6-gs0-bloodcastle-4-0');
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

  const delayedHello = parseStreamMessage(JSON.stringify({
    type: 'hello',
    realm: 's6',
    roomId: 's6-gs0-castlesiege-0-1',
    isPvp: true,
    delaySeconds: 30,
    waitingDelaySeconds: 30,
    healthHidden: true,
  }));
  assert.equal(delayedHello?.type, 'hello');
  assert.equal(delayedHello?.waitingDelaySeconds, 30);
  assert.equal(delayedHello?.delaySeconds, 30);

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

test('fetchLiveEventRooms reads /portal/live-events/rooms and handles disabled', async () => {
  const ok = await fetchLiveEventRooms('s6', async (url) => {
    assert.equal(url, '/portal/live-events/rooms?realm=s6');
    return {
      ok: true,
      status: 200,
      async json() {
        return {
          enabled: true,
          rooms: [{ roomId: 'bc-4-0', eventKind: 'BloodCastle', eventLevel: 4, viewerCount: 3 }],
        };
      },
    };
  });
  assert.equal(ok.enabled, true);
  assert.equal(ok.rooms.length, 1);
  assert.equal(ok.rooms[0].roomId, 'bc-4-0');

  const okArr = await fetchLiveEventRooms('s6', async (url) => {
    assert.equal(url, '/portal/live-events/rooms?realm=s6');
    return {
      ok: true,
      status: 200,
      async json() {
        return [{ roomId: 'bc-4-0', eventKind: 'BloodCastle', eventLevel: 4, viewerCount: 3 }];
      },
    };
  });
  assert.equal(okArr.enabled, true);
  assert.equal(okArr.rooms.length, 1);
  assert.equal(okArr.rooms[0].roomId, 'bc-4-0');

  const off = await fetchLiveEventRooms('s6', async () => ({ ok: false, status: 403 }));
  assert.equal(off.enabled, false);
  assert.equal(off.error, 'feature_disabled');
});

test('liveEventEndMessage localizes too_slow, disabled, disconnected, and cap_reached', () => {
  assert.match(liveEventEndMessage('too_slow', 'en'), /too slow/i);
  assert.match(liveEventEndMessage('too_slow', 'vi'), /chậm/i);
  assert.match(liveEventEndMessage('disabled', 'en'), /turned off/i);
  assert.match(liveEventEndMessage('disabled', 'vi'), /tắt/i);
  assert.match(liveEventEndMessage('disconnected', 'vi'), /ngắt kết nối/i);
  assert.match(liveEventEndMessage('cap_reached', 'en'), /limit reached/i);
});

test('TimetableWindow stops and disposes 3D viewer on close, toggle off, feature off, and room switch', async () => {
  const { TimetableWindow } = await import('../public/js/ui/timetableWindow.js');

  const makeEl = (tag = 'div') => {
    const node = {
      tagName: tag.toUpperCase(),
      id: '',
      className: '',
      textContent: '',
      style: {},
      children: [],
      listeners: new Map(),
      parentElement: null,
      append(...items) {
        for (const it of items) {
          if (it && typeof it === 'object') {
            it.parentElement = this;
            this.children.push(it);
          }
        }
      },
      insertBefore(item, ref) {
        item.parentElement = this;
        const idx = this.children.indexOf(ref);
        if (idx >= 0) this.children.splice(idx, 0, item);
        else this.children.push(item);
      },
      remove() {
        if (!this.parentElement) return;
        this.parentElement.children = this.parentElement.children.filter((c) => c !== this);
        this.parentElement = null;
      },
      replaceChildren() { this.children = []; },
      addEventListener(ev, fn) { this.listeners.set(ev, fn); },
      removeEventListener() {},
      setAttribute() {},
      getContext() { return null; },
    };
    return node;
  };

  globalThis.document = {
    visibilityState: 'visible',
    createElement: (tag) => makeEl(tag),
    addEventListener() {},
    removeEventListener() {},
    getElementById: () => null,
    body: makeEl('body'),
  };
  globalThis.window = {
    localStorage: { getItem: () => null, setItem() {} },
    setInterval: () => 1,
    clearInterval() {},
    addEventListener() {},
    removeEventListener() {},
  };

  const makeInstance = () => {
    const inst = Object.create(TimetableWindow.prototype);
    let closeCb = null;
    inst.panel = {
      isOpen: true,
      body: makeEl('div'),
      setTitle() {},
      open() { this.isOpen = true; },
      close() { this.isOpen = false; closeCb?.(); },
      onClose(cb) { closeCb = cb; },
    };
    inst.state = { v: 1, now: Date.now(), timeZone: 'Australia/Sydney', entries: [] };
    inst.filter = 'all';
    inst.skew = 0;
    inst.timer = null;
    inst.reminders = [];
    inst.liveStream = { enabled: true, activeViewers: 1, maxViewers: 10, events: [] };
    inst.viewingLiveEvents = true;
    inst.liveStreamToken = 0;
    inst.liveRefreshTimer = null;
    inst.listHost = null;
    inst.liveWatchHost = null;
    inst.liveWatchHandle = null;
    inst.liveWatchRoomId = null;
    inst.liveWatchError = null;
    inst.liveRooms = [];
    inst.liveRoomsFetched = true;
    inst.options = { send() {} };
    inst.onVisibilityChange = () => {};
    inst.stopLiveRefresh = () => {};
    inst.panel.onClose(() => {
      inst.liveStreamToken++;
      inst.viewingLiveEvents = false;
      inst.stopLive3D();
      inst.stopLiveRefresh();
    });
    return inst;
  };

  const attachViewer = (inst, roomId) => {
    let disposed = 0;
    inst.liveWatchRoomId = roomId;
    inst.liveWatchHost = makeEl('div');
    inst.panel.body.append(inst.liveWatchHost);
    inst.liveWatchHandle = { dispose: () => { disposed++; } };
    return () => disposed;
  };

  // 1. Closing the window disposes the 3D viewer exactly once.
  const cInst = makeInstance();
  const cCount = attachViewer(cInst, 's6-gs0-bloodcastle-4-0');
  cInst.close();
  assert.equal(cCount(), 1);
  assert.equal(cInst.liveWatchHandle, null);
  assert.equal(cInst.liveWatchRoomId, null);

  // 2. Toggling "Watch live" off stops the 3D viewer exactly once; turning it back on starts clean.
  const tInst = makeInstance();
  const tCount = attachViewer(tInst, 's6-gs0-bloodcastle-4-0');
  tInst.render();
  const watchBtn = tInst.listHost.children
    .flatMap((c) => c.children)
    .find((el) => el.id === 'hnmo_timetable_watch_live');
  assert.ok(watchBtn, 'expected Watch live button');
  watchBtn.listeners.get('click')();
  assert.equal(tCount(), 1);
  assert.equal(tInst.viewingLiveEvents, false);
  assert.equal(tInst.liveWatchHandle, null);
  assert.equal(tInst.liveWatchRoomId, null);

  // 3. When the host disables the feature during refreshLiveStream, the 3D viewer disposes exactly once.
  const fInst = makeInstance();
  const fCount = attachViewer(fInst, 's6-gs0-bloodcastle-4-0');
  const origFetch = globalThis.fetch;
  globalThis.fetch = async () => ({ ok: false, status: 403, async json() { return { error: 'disabled' }; } });
  try {
    await fInst.refreshLiveStream();
  } finally {
    globalThis.fetch = origFetch;
  }
  assert.equal(fCount(), 1);
  assert.equal(fInst.viewingLiveEvents, false);
  assert.equal(fInst.liveWatchHandle, null);
  assert.equal(fInst.liveWatchRoomId, null);

  // 4. Opening a second room disposes the first room's 3D viewer before mounting the second.
  const sInst = makeInstance();
  const firstCount = attachViewer(sInst, 's6-gs0-bloodcastle-4-0');
  sInst.ensureLive3DViewer('s6-gs1-bloodcastle-4-0', 'Blood Castle 4');
  assert.equal(firstCount(), 1);
  assert.equal(sInst.liveWatchRoomId, 's6-gs1-bloodcastle-4-0');
  sInst.stopLive3D();
});

test('fetchLiveEventRooms and matchEventRoom work with AE real saved rooms sample JSON', async () => {
  const res = await fetchLiveEventRooms('s6', async (url) => {
    assert.equal(url, '/portal/live-events/rooms?realm=s6');
    return {
      ok: true,
      status: 200,
      async json() {
        return realRoomsSample;
      },
    };
  });

  assert.equal(res.enabled, true);
  assert.equal(res.rooms.length, 1);
  assert.equal(res.rooms[0].roomId, 's6-gs1-bloodcastle-4-0');
  assert.equal(res.rooms[0].eventKind, 'BloodCastle');
  assert.equal(res.rooms[0].eventLevel, 4);
  assert.equal(res.rooms[0].serverId, 1);
  assert.equal(res.rooms[0].mapId, 14);
  assert.equal(res.rooms[0].mapName, 'Blood Castle');
  assert.equal(res.rooms[0].mapNameVi, 'Huyết Lâu');

  const matched = matchEventRoom(res.rooms, { eventType: 'BloodCastle', gameLevel: 4, serverId: 1 });
  assert.equal(matched?.roomId, 's6-gs1-bloodcastle-4-0');
  assert.equal(matchEventRoom(res.rooms, { eventType: 'BloodCastle', gameLevel: 4, serverId: 0 }), undefined);
});
