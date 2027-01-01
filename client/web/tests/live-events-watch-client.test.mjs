import test from 'node:test';
import assert from 'node:assert/strict';
import http from 'node:http';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import {
  buildLiveMapDots,
  fetchLiveEventStream,
  formatLiveEventName,
  formatLiveEventState,
  LIVE_EVENT_REFRESH_MS,
  LIVE_EVENT_STREAM_ROUTE,
} from '../public/js/ui/liveEventsWatchClient.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

test('formatLiveEventName and formatLiveEventState localize AE enum names cleanly', () => {
  assert.equal(formatLiveEventName('BloodCastle', 1, false), 'Blood Castle 1');
  assert.equal(formatLiveEventName('BloodCastle', 1, true), 'Huyết Lâu 1');
  assert.equal(formatLiveEventName('DevilSquare', 4, false), 'Devil Square 4');
  assert.equal(formatLiveEventName('DevilSquare', 4, true), 'Quảng Trường Quỷ 4');

  assert.equal(formatLiveEventState('Playing', false), 'In progress');
  assert.equal(formatLiveEventState('Playing', true), 'Đang diễn ra');
  assert.equal(formatLiveEventState('Waiting', false), 'Waiting to start');
  assert.equal(formatLiveEventState('Waiting', true), 'Đang chờ bắt đầu');
  assert.equal(formatLiveEventState('Open', false), 'Open');
  assert.equal(formatLiveEventState('Open', true), 'Đang mở cổng');
  assert.equal(formatLiveEventState('Closed', false), 'Ended');
  assert.equal(formatLiveEventState('Closed', true), 'Đã kết thúc');
});

test('fetchLiveEventStream fails closed on 401/403/429/503/network error and disabled body', async () => {
  const cases = [
    { status: 401, expectedError: 'unauthorized' },
    { status: 403, expectedError: 'disabled' },
    { status: 429, expectedError: 'viewer_limit_reached' },
    { status: 503, expectedError: 'unavailable' },
  ];
  for (const { status, expectedError } of cases) {
    const out = await fetchLiveEventStream(async () => new Response(JSON.stringify({ error: expectedError }), { status }));
    assert.equal(out.enabled, false);
    assert.equal(out.error, expectedError);
    assert.deepEqual(out.events, []);
  }

  const netErr = await fetchLiveEventStream(async () => { throw new Error('offline'); });
  assert.equal(netErr.enabled, false);
  assert.equal(netErr.error, 'unavailable');

  const disabledBody = await fetchLiveEventStream(async () => new Response(JSON.stringify({ enabled: false }), { status: 200 }));
  assert.equal(disabledBody.enabled, false);
  assert.equal(disabledBody.error, 'disabled');
});

test('TimetableWindow shows Watch live button when enabled or 429, auto-refreshes every 5s, stops on hide/close, and draws map dots', () => {
  const src = readFileSync(path.join(__dirname, '../src/ui/timetableWindow.ts'), 'utf8');
  assert.match(src, /this\.liveStream\?\.enabled \|\| this\.liveStream\?\.error === 'viewer_limit_reached'/);
  assert.match(src, /id = 'hnmo_timetable_watch_live'/);
  assert.match(src, /id = 'hnmo_timetable_watch_limit'/);
  assert.match(src, /LIVE_EVENT_REFRESH_MS/);
  assert.match(src, /visibilitychange/);
  assert.match(src, /stopLiveRefresh\(\)/);
  assert.match(src, /createLiveMapCanvas\(/);
  assert.match(src, /loadMiniMapData\(ev\.mapNumber\)/);
  assert.match(src, /liveMapImages\.has\(cacheKey\)/);
  assert.match(src, /refreshLiveStream\(true\)/);
  assert.match(src, /probeOnly \? \{ probe: true \} : undefined/);
  assert.doesNotMatch(src, /_mini\.png/);
  assert.match(src, /formatLiveEventName\(ev\.eventType, ev\.gameLevel, vi\)/);
  assert.match(src, /formatLiveEventState\(ev\.state, vi\)/);
  assert.equal(LIVE_EVENT_REFRESH_MS, 5000);
});

test('buildLiveMapDots aligns with miniMap.ts axes (x=cell.y, y=cell.x), separates monsters/players/dead, highlights self', () => {
  const dots = buildLiveMapDots({
    participants: [
      { name: 'HeroOne', x: 128, y: 64, alive: true },
      { name: 'DeadGuy', x: 64, y: 192, alive: false },
    ],
    monsters: [{ number: 84, x: 32, y: 16 }],
  }, 160, 'heroone');

  assert.equal(dots.length, 3);
  const monster = dots.find((d) => d.kind === 'monster');
  const self = dots.find((d) => d.kind === 'self');
  const dead = dots.find((d) => d.kind === 'player');
  assert.ok(monster && self && dead);
  assert.equal(self.label, 'HeroOne');
  assert.equal(self.alive, true);
  assert.equal(dead.label, 'DeadGuy');
  assert.equal(dead.alive, false);
  assert.equal(monster.label, '#84');
  // Matches ui/miniMap.ts: heroX = y / 256 * size, heroY = x / 256 * size
  assert.equal(self.x, 40);
  assert.equal(self.y, 80);
  assert.equal(dead.x, 120);
  assert.equal(dead.y, 40);
  assert.equal(monster.x, 10);
  assert.equal(monster.y, 20);
});

test('fetchLiveEventStream works against a stand-in HTTP server matching AE LiveEventStreamResponse (off, on, full, one running event)', async () => {
  let mode = 'off';
  const server = http.createServer((req, res) => {
    res.setHeader('content-type', 'application/json');
    if (req.url?.startsWith(LIVE_EVENT_STREAM_ROUTE)) {
      if (mode === 'off') {
        res.statusCode = 403;
        res.end(JSON.stringify({ error: 'disabled' }));
        return;
      }
      if (mode === 'full') {
        res.statusCode = 429;
        res.end(JSON.stringify({ error: 'viewer_limit_reached', maxViewers: 2 }));
        return;
      }
      if (mode === 'on-empty') {
        res.statusCode = 200;
        res.end(JSON.stringify({ enabled: true, activeViewers: 1, maxViewers: 10, events: [] }));
        return;
      }
      if (mode === 'on-running') {
        res.statusCode = 200;
        res.end(JSON.stringify({
          enabled: true,
          activeViewers: 2,
          maxViewers: 10,
          events: [{
            eventType: 'BloodCastle',
            gameLevel: 1,
            state: 'Playing',
            mapNumber: 11,
            mapName: 'Blood Castle 1',
            participants: [
              { name: 'HeroOne', x: 12, y: 14, alive: true },
              { name: 'HeroTwo', x: 15, y: 18, alive: false },
            ],
            monsters: [
              { number: 84, x: 14, y: 20 },
            ],
            remainingSeconds: 420,
          }],
        }));
        return;
      }
    }
    res.statusCode = 404;
    res.end(JSON.stringify({ error: 'not_found' }));
  });

  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const address = server.address();
  const baseUrl = `http://127.0.0.1:${address.port}`;
  const routedFetch = (input, init) => fetch(String(input).startsWith('/') ? `${baseUrl}${input}` : input, init);

  try {
    mode = 'off';
    const probeRes = await fetchLiveEventStream(routedFetch, { probe: true });
    assert.equal(probeRes.enabled, false);
    assert.equal(probeRes.error, 'disabled');
    const offRes = await fetchLiveEventStream(routedFetch);
    assert.equal(offRes.enabled, false);
    assert.equal(offRes.error, 'disabled');
    assert.deepEqual(offRes.events, []);

    mode = 'on-empty';
    const emptyRes = await fetchLiveEventStream(routedFetch);
    assert.equal(emptyRes.enabled, true);
    assert.equal(emptyRes.activeViewers, 1);
    assert.equal(emptyRes.maxViewers, 10);
    assert.equal(emptyRes.error, null);
    assert.deepEqual(emptyRes.events, []);

    mode = 'full';
    const fullRes = await fetchLiveEventStream(routedFetch);
    assert.equal(fullRes.enabled, false);
    assert.equal(fullRes.error, 'viewer_limit_reached');
    assert.deepEqual(fullRes.events, []);

    mode = 'on-running';
    const runningRes = await fetchLiveEventStream(routedFetch, { type: 'BloodCastle', level: 1 });
    assert.equal(runningRes.enabled, true);
    assert.equal(runningRes.activeViewers, 2);
    assert.equal(runningRes.maxViewers, 10);
    assert.equal(runningRes.error, null);
    assert.equal(runningRes.events.length, 1);
    const ev = runningRes.events[0];
    assert.equal(ev.eventType, 'BloodCastle');
    assert.equal(ev.gameLevel, 1);
    assert.equal(ev.state, 'Playing');
    assert.equal(ev.mapNumber, 11);
    assert.equal(ev.mapName, 'Blood Castle 1');
    assert.equal(ev.participants.length, 2);
    assert.equal(ev.participants[0].name, 'HeroOne');
    assert.equal(ev.participants[0].alive, true);
    assert.equal(ev.participants[1].alive, false);
    assert.equal(ev.monsters.length, 1);
    assert.equal(ev.monsters[0].number, 84);
    assert.equal(ev.remainingSeconds, 420);
  } finally {
    await new Promise((resolve) => server.close(resolve));
  }
});
