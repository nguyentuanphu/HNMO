import test from 'node:test';
import assert from 'node:assert/strict';
import http from 'node:http';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { fetchLiveEventStream, LIVE_EVENT_STREAM_ROUTE } from '../public/js/ui/liveEventsWatchClient.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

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

test('fetchLiveEventStream parses enabled response and passes optional query params', async () => {
  let seenUrl = '';
  const out = await fetchLiveEventStream(async (url) => {
    seenUrl = String(url);
    return new Response(JSON.stringify({
      enabled: true,
      activeViewers: 3,
      maxViewers: 10,
      events: [{ type: 'BloodCastle', level: 1, mapName: 'Blood Castle 1', state: 'Running', participants: 4, remainingSeconds: 125 }],
    }), { status: 200 });
  }, { type: 'BloodCastle', level: 1 });

  assert.equal(seenUrl, `${LIVE_EVENT_STREAM_ROUTE}?type=BloodCastle&level=1`);
  assert.equal(out.enabled, true);
  assert.equal(out.activeViewers, 3);
  assert.equal(out.maxViewers, 10);
  assert.equal(out.error, null);
  assert.equal(out.events.length, 1);
  assert.equal(out.events[0].type, 'BloodCastle');
});

test('TimetableWindow only shows Watch live button when server says enabled', () => {
  const src = readFileSync(path.join(__dirname, '../src/ui/timetableWindow.ts'), 'utf8');
  assert.match(src, /if \(this\.liveStream\?\.enabled\)/);
  assert.match(src, /id = 'hnmo_timetable_watch_live'/);
  assert.match(src, /fetchLiveEventStream\(\)/);
});

test('fetchLiveEventStream works against a stand-in HTTP server matching AE endpoint (off, on, full, one running event)', async () => {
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
            type: 'BloodCastle',
            level: 1,
            mapName: 'Blood Castle 1',
            state: 'Running',
            participants: 4,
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
    assert.equal(runningRes.events[0].type, 'BloodCastle');
    assert.equal(runningRes.events[0].mapName, 'Blood Castle 1');
    assert.equal(runningRes.events[0].participants, 4);
  } finally {
    await new Promise((resolve) => server.close(resolve));
  }
});
