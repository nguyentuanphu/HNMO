// Unit tests of the optional realms' discovery (src/net/realmDiscovery.ts) and of the server list built on it
// (src/net/realmServers.ts), with a fake clock and a fake fetch: single flight, the 3 x 2.5 s tries with 250/750 ms waits,
// the 5 s freshness, the 60 s stale display, 404/503/offline/bad answers, port and duplicate checks, late answers, and
// that nothing is ever dialed from the loading, unknown or stale states.
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import fs from 'node:fs';
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const load = (file) => import(pathToFileURL(path.resolve(__dirname, '../public/js/net', file)).href);
const { INITIAL_DISCOVERY_BUDGET_MS, MOVING_DATA_POLL_MS, RealmDiscovery, effectiveSeasonSixConnect, hasOpenRealm, homeReturnRealm, movingDataText, parseMovingData, parseSeasons, parseSeasonSix, refreshInitialDiscovery, routeOf, travelFallbackRealm, validPort } = await load('realmDiscovery.js');
const { RealmServers, realmOfServer } = await load('realmServers.js');

const tick = () => new Promise((resolve) => setImmediate(resolve));

/** A virtual clock: timers fire in order as `advance` moves time. */
function makeClock() {
  let t = 0;
  let queue = [];
  return {
    now: () => t,
    after: (ms, fn) => {
      const entry = { at: t + ms, fn, off: false };
      queue.push(entry);
      return () => { entry.off = true; };
    },
    pending: () => queue.filter((e) => !e.off).length,
    async advance(ms) {
      const end = t + ms;
      for (;;) {
        await tick();
        queue = queue.filter((e) => !e.off);
        queue.sort((a, b) => a.at - b.at);
        const next = queue[0];
        if (!next || next.at > end) break;
        queue.shift();
        t = next.at;
        next.fn();
      }
      t = end;
      await tick();
    },
  };
}

const json = (body, status = 200) => new Response(JSON.stringify(body), { status });
const GOOD = { connect: { s6: 44406, s9: 44506, arena: 44606 } };
/** Never answers; rejects when its signal aborts (the fetch's own timeout). */
const hang = (_url, init) => new Promise((_resolve, reject) => { init.signal.addEventListener('abort', () => reject(new Error('aborted'))); });

function setup(answers, extra = {}) {
  const clock = makeClock();
  const calls = [];
  const queue = [...answers];
  const fetchFn = (url, init) => {
    calls.push(clock.now());
    const next = queue.length > 1 ? queue.shift() : queue[0];
    return typeof next === 'function' ? next(url, init) : Promise.resolve(next.clone());
  };
  const events = new EventTarget();
  const discovery = new RealmDiscovery({ fetchFn, clock, isOnline: () => true, events, random: () => 0, ...extra });
  return { clock, calls, discovery, events };
}

test('the realms are loading until the first answer, then active or disabled from it', async () => {
  const { clock, discovery } = setup([json({ connect: { s6: 44406, s9: 44506, arena: null } })]);
  assert.equal(discovery.view('s9').state, 'loading');
  const run = discovery.refresh();
  assert.equal(discovery.view('arena').state, 'loading');
  await run;
  await clock.advance(0);
  assert.deepEqual(discovery.view('s9'), { state: 'active', port: 44506, stale: false });
  assert.deepEqual(discovery.view('arena'), { state: 'disabled', stale: false });
});

test('single flight: callers share one request series', async () => {
  const { clock, discovery, calls } = setup([json(GOOD)]);
  await Promise.all([discovery.refresh(), discovery.refresh(), discovery.requireFresh()]);
  assert.equal(calls.length, 1);
  await clock.advance(0);
});

test('a good answer is fresh for 5 s; Retry (force) ignores that', async () => {
  const { clock, discovery, calls } = setup([json(GOOD)]);
  await discovery.refresh();
  await clock.advance(4900);
  await discovery.refresh();
  assert.equal(calls.length, 1, 'inside the TTL');
  await clock.advance(200);
  await discovery.refresh();
  assert.equal(calls.length, 2, 'after the TTL');
  await discovery.refresh({ force: true });
  assert.equal(calls.length, 3, 'forced');
});

test('503 is tried again at 0, 250 and 1000 ms, and the third try can win', async () => {
  const { clock, discovery, calls } = setup([json({}, 503), json({}, 503), json(GOOD)]);
  const run = discovery.refresh();
  await clock.advance(2000);
  await run;
  assert.deepEqual(calls, [0, 250, 1000]);
  assert.equal(discovery.view('arena').state, 'active');
});

test('three timeouts end after about 8.5 s as unknown (timeout), not closed', async () => {
  const { clock, discovery, calls } = setup([hang]);
  const run = discovery.refresh();
  await clock.advance(8499);
  assert.equal(discovery.view('s9').state, 'loading');
  await clock.advance(2);
  await run;
  assert.deepEqual(calls, [0, 2750, 6000]);
  assert.deepEqual(discovery.view('s9'), { state: 'unknown', stale: false, reason: { kind: 'timeout' } });
  assert.deepEqual(discovery.view('arena').reason, { kind: 'timeout' });
});

test('a slow answer of 1.8 s is still in time (first try)', async () => {
  const { clock, discovery, calls } = setup([() => new Promise((resolve) => { clock.after(1800, () => resolve(json(GOOD))); })]);
  const run = discovery.refresh();
  await clock.advance(1800);
  await run;
  assert.equal(calls.length, 1);
  assert.equal(discovery.view('arena').state, 'active');
});

test('408 and network errors are tried again; 404, 400, bad JSON and a wrong schema end the attempt', async () => {
  const net = setup([() => Promise.reject(new TypeError('failed')), json({}, 408), json(GOOD)]);
  const run = net.discovery.refresh();
  await net.clock.advance(2000);
  await run;
  assert.equal(net.calls.length, 3);
  assert.equal(net.discovery.view('s9').state, 'active');
  const cases = [
    [json({}, 404), { kind: 'http', status: 404 }],
    [json({}, 400), { kind: 'http', status: 400 }],
    [new Response('not json', { status: 200 }), { kind: 'bad-json' }],
    [json({ s6: true }), { kind: 'bad-schema' }],
    [json([1, 2]), { kind: 'bad-schema' }],
    [json({ connect: 5 }), { kind: 'bad-schema' }],
  ];
  for (const [answer, reason] of cases) {
    const one = setup([answer]);
    await one.discovery.refresh();
    assert.equal(one.calls.length, 1, `no retry for ${JSON.stringify(reason)}`);
    assert.deepEqual(one.discovery.view('s9'), { state: 'unknown', stale: false, reason });
    assert.deepEqual(one.discovery.view('arena').reason, reason);
  }
});

test('offline is unknown without a request; Retry after coming online works', async () => {
  let online = false;
  const { discovery, calls, clock } = setup([json(GOOD)], { isOnline: () => online });
  await discovery.refresh();
  assert.equal(calls.length, 0);
  assert.deepEqual(discovery.view('arena').reason, { kind: 'offline' });
  online = true;
  await discovery.refresh({ force: true });
  assert.equal(discovery.view('arena').state, 'active');
  await clock.advance(0);
});

test('a missing key, a bad port and duplicate ports are unknown, null and false are closed', () => {
  const parsed = parseSeasons({ connect: { s6: 44406, s9: null, arena: false } });
  assert.deepEqual(parsed, { s9: { kind: 'disabled' }, arena: { kind: 'disabled' } });
  assert.deepEqual(parseSeasons({ connect: { s6: 44406, s9: 44506 } }).arena, { kind: 'unknown', reason: { kind: 'bad-schema' } });
  for (const bad of [0, -1, 65536, 1.5, '44506', NaN, true, {}]) {
    assert.deepEqual(parseSeasons({ connect: { s6: 44406, s9: bad, arena: 44606 } }).s9, { kind: 'unknown', reason: { kind: 'bad-port' } }, String(bad));
  }
  const twice = parseSeasons({ connect: { s6: 44406, s9: 44506, arena: 44506 } });
  assert.deepEqual([twice.s9.reason.kind, twice.arena.reason.kind], ['duplicate-port', 'duplicate-port']);
  assert.equal(parseSeasons({ connect: { s6: 44406, s9: 44406, arena: 44606 } }).s9.reason.kind, 'duplicate-port', 'the same as Season 6.3');
  assert.ok(validPort(1) && validPort(65535) && !validPort(0) && !validPort(65536));
});

test('a route needs a valid port other than Season 6.3\'s', () => {
  const six = { host: 'h', port: 44406 };
  assert.deepEqual(routeOf({ kind: 'active', port: 44506 }, six), { host: 'h', port: 44506 });
  assert.equal(routeOf({ kind: 'active', port: 44406 }, six), null);
  assert.equal(routeOf({ kind: 'active', port: 70000 }, six), null);
  assert.equal(routeOf({ kind: 'disabled' }, six), null);
  assert.equal(routeOf(undefined, six), null);
});

test('the last good answer is shown stale for 60 s after a failed refresh, never used to dial', async () => {
  const { clock, discovery } = setup([json(GOOD), json({}, 404)]);
  await discovery.refresh();
  await clock.advance(10_000);
  await discovery.refresh();
  assert.deepEqual(discovery.view('arena'), { state: 'active', port: 44606, stale: true, reason: { kind: 'http', status: 404 } });
  const dial = await discovery.requireFresh();
  assert.equal(dial.fresh, false, 'a stale view is not enough to dial or travel');
  await clock.advance(49_000);
  assert.equal(discovery.view('arena').state, 'active', 'still shown at 59 s');
  await clock.advance(2000);
  assert.deepEqual(discovery.view('arena'), { state: 'unknown', stale: false, reason: { kind: 'http', status: 404 } });
});

test('requireFresh gives only an answer of the last 5 s, and unknown states give nothing to dial', async () => {
  const { discovery } = setup([json({ connect: { s6: 44406, s9: 0, arena: null } })]);
  const dial = await discovery.requireFresh();
  assert.equal(dial.fresh, true);
  assert.equal(routeOf(dial.realms.s9, { host: 'h', port: 44406 }), null, 'a bad port is not a route');
  assert.equal(routeOf(dial.realms.arena, { host: 'h', port: 44406 }), null, 'closed is not a route');
  const down = setup([json({}, 503)]);
  const pending = down.discovery.requireFresh();
  await down.clock.advance(2000);
  const none = await pending;
  assert.equal(none.fresh, false);
  assert.deepEqual(none.reason, { kind: 'http', status: 503 });
});

test('Retry after a failure shows "loading" while it runs and then the answer', async () => {
  const { clock, discovery } = setup([json({}, 404), json(GOOD)]);
  await discovery.refresh();
  assert.equal(discovery.view('s9').state, 'unknown');
  const retry = discovery.refresh({ force: true });
  assert.equal(discovery.view('s9').state, 'loading');
  await retry;
  assert.equal(discovery.view('s9').state, 'active');
  await clock.advance(0);
});

test('watching: refresh on open, every 10-15 s, on online and focus; everything stops with the last watcher', async () => {
  const { clock, discovery, calls, events } = setup([json(GOOD)]);
  const stop = discovery.watch();
  await clock.advance(0);
  assert.equal(calls.length, 1, 'refresh on open');
  await clock.advance(10_000);
  assert.equal(calls.length, 2, 'every 10 s (random 0)');
  events.dispatchEvent(new Event('focus'));
  await clock.advance(0);
  assert.equal(calls.length, 2, 'focus inside the TTL reuses the answer');
  await clock.advance(5000);
  events.dispatchEvent(new Event('online'));
  await clock.advance(0);
  assert.equal(calls.length, 3, 'online after the TTL asks');
  stop();
  stop();
  assert.equal(clock.pending(), 0, 'no timer is left');
  const before = calls.length;
  events.dispatchEvent(new Event('online'));
  await clock.advance(60_000);
  assert.equal(calls.length, before, 'nothing after the UI closed');
});

test('a late answer after the listener was removed calls nobody', async () => {
  const { clock, discovery } = setup([() => new Promise((resolve) => { clock.after(1000, () => resolve(json(GOOD))); })]);
  let heard = 0;
  const off = discovery.subscribe(() => { heard++; });
  const run = discovery.refresh();
  const afterStart = heard;
  off();
  await clock.advance(1000);
  await run;
  assert.equal(heard, afterStart);
  assert.equal(discovery.view('arena').state, 'active', 'the state still updates for the next UI');
});

// ---- the server list ----

const SIX = { host: 'h', port: 44406 };
const server = (id, extra = {}) => ({ id, load: 0, connect: SIX, season: 's6', ...extra });

function listSetup(answers, { base = [server(0)], loadRealm } = {}) {
  const env = setup(answers);
  const loaded = [];
  const source = new RealmServers({
    discovery: env.discovery,
    seasonSix: SIX,
    base,
    loadRealm: loadRealm ?? ((key, route) => { loaded.push([key, route.port]); return Promise.resolve([server(7, { connect: route, season: key === 's9' ? 's9' : 's6', column: key === 'arena' ? 'arena' : undefined })]); }),
  });
  return { ...env, source, loaded };
}

test('with one Season 6.3 server the choice is made only when every optional realm is known to be closed', async () => {
  const closed = listSetup([json({ connect: { s6: 44406, s9: null, arena: null } })]);
  await closed.clock.advance(0);
  assert.equal(closed.source.decided, true);
  assert.equal((await closed.source.choice).id, 0);
  closed.source.dispose();
  for (const answer of [json({}, 404), json(GOOD), hang]) {
    const open = listSetup([answer]);
    await open.clock.advance(9000);
    assert.equal(open.source.decided, false, 'a realm still unknown or open leaves the choice to the player');
    assert.equal(open.source.servers().some((s) => s.id === 0), true, 'Season 6.3 stays selectable');
    open.source.dispose();
  }
});

test('while a realm is loading the single server is not chosen', async () => {
  const { clock, source } = listSetup([hang]);
  await clock.advance(2000);
  assert.equal(source.realm('s9').state, 'loading');
  assert.equal(source.decided, false);
  source.dispose();
});

test('an active realm adds its servers in place; a failed list is unknown with Retry reloading it', async () => {
  let fail = true;
  const { clock, source, loaded } = listSetup([json(GOOD)], {
    loadRealm: (key, route) => (fail ? Promise.reject(new Error('down')) : Promise.resolve([server(3, { connect: route, season: 's9' })])),
  });
  await clock.advance(0);
  assert.deepEqual(source.realm('s9'), { state: 'unknown', stale: false, reason: { kind: 'servers' } });
  assert.equal(source.servers().length, 1);
  fail = false;
  source.retry();
  await clock.advance(0);
  await clock.advance(0);
  assert.equal(source.realm('s9').state, 'active');
  assert.equal(source.servers().length, 3, 'Season 6.3 plus the Season 9 and the Arena lists');
  assert.equal(loaded.length, 0);
  source.dispose();
});

test('picking another realm\'s server confirms with fresh metadata first, once; a vanished realm refuses', async () => {
  const answers = [json(GOOD)];
  const env = listSetup(answers);
  await env.clock.advance(0);
  const arena = env.source.servers().find((s) => s.column === 'arena');
  assert.ok(arena);
  assert.equal(realmOfServer(arena, 44406), 'arena');
  env.source.pick(arena);
  env.source.pick(arena); // a double click
  assert.equal(env.source.decided, true);
  assert.equal(await env.source.choice, arena);
  assert.equal(env.calls.length, 1, 'the answer was fresh already: one request, one confirmation');
  env.source.dispose();

  // The Arena stopped before the click and the answer is older than 5 s: the pick asks again and is refused.
  const stopped = listSetup([json(GOOD), json({ connect: { s6: 44406, s9: 44506, arena: null } })]);
  await stopped.clock.advance(0);
  const target = stopped.source.servers().find((s) => s.column === 'arena');
  await stopped.clock.advance(6000);
  stopped.source.pick(target);
  await stopped.clock.advance(0);
  assert.equal(stopped.source.decided, false, 'refused, the player can choose again');
  assert.equal(stopped.source.servers().some((s) => s.column === 'arena'), false);
  stopped.source.dispose();
});

test('a pick whose realm answers with a changed port, or cannot be asked, is refused', async () => {
  const moved = listSetup([json(GOOD), json({ connect: { s6: 44406, s9: 44506, arena: 44999 } })]);
  await moved.clock.advance(0);
  const target = moved.source.servers().find((s) => s.column === 'arena');
  await moved.clock.advance(6000);
  moved.source.pick(target);
  await moved.clock.advance(0);
  assert.equal(moved.source.decided, false);
  moved.source.dispose();
  const offline = listSetup([json(GOOD), json({}, 404)]);
  await offline.clock.advance(0);
  const t2 = offline.source.servers().find((s) => s.column === 's9' || s.season === 's9');
  await offline.clock.advance(6000);
  offline.source.pick(t2);
  await offline.clock.advance(0);
  assert.equal(offline.source.decided, false, 'unknown never dials');
  offline.source.dispose();
});

test('after dispose a late list or answer does nothing and Season 6.3 picks still resolve once', async () => {
  let release = () => undefined;
  const { clock, source } = listSetup([json(GOOD)], { loadRealm: () => new Promise((resolve) => { release = () => resolve([server(9, { season: 's9' })]); }) });
  await clock.advance(0);
  let heard = 0;
  source.subscribe(() => { heard++; });
  source.dispose();
  release();
  await clock.advance(0);
  assert.equal(heard, 0);
  source.pick(server(0));
  assert.equal(source.decided, false, 'a closed chooser takes no pick');
});

test('Season 6.3 servers pick at once without any check', async () => {
  const { clock, source, calls } = listSetup([json(GOOD)]);
  await clock.advance(0);
  const before = calls.length;
  source.pick(source.servers()[0]);
  assert.equal((await source.choice).id, 0);
  assert.equal(calls.length, before);
  source.dispose();
});

test('parseSeasonSix and RealmDiscovery hide S6 when s6 is false and discover classic cleanly', async () => {
  assert.deepEqual(parseSeasonSix({ s6: false, connect: { s6: null, s9: 44506, arena: null, classic: 44706 } }), { kind: 'disabled' });
  assert.deepEqual(parseSeasonSix({ connect: { s6: 44406, s9: 44506, arena: null } }), { kind: 'active', port: 44406 });
  assert.deepEqual(
    parseSeasons({ s6: false, connect: { s6: null, s9: 44506, arena: null, classic: 44706 } }),
    {
      s9: { kind: 'active', port: 44506 },
      arena: { kind: 'disabled' },
      classic: { kind: 'active', port: 44706 },
    },
  );

  const { clock, discovery } = setup([json({ s6: false, connect: { s6: null, s9: null, arena: null, classic: 44706 } })]);
  await discovery.refresh();
  await clock.advance(0);
  assert.deepEqual(discovery.seasonSixView(), { state: 'disabled', stale: false });
  assert.deepEqual(discovery.view('classic'), { state: 'active', port: 44706, stale: false });
  assert.deepEqual(discovery.view('s9'), { state: 'disabled', stale: false });
});

test('S9-only mode: s6 disabled disables 44406, resolves S9 route without collision, and auto-picks single S9 server', async () => {
  const s9Payload = { s6: false, s9: true, connect: { s6: null, s9: 44506, arena: null } };
  assert.deepEqual(parseSeasonSix(s9Payload), { kind: 'disabled' });
  const parsed = parseSeasons(s9Payload);
  assert.deepEqual(parsed, { s9: { kind: 'active', port: 44506 }, arena: { kind: 'disabled' } });

  const env = setup([json(s9Payload)]);
  await env.discovery.refresh();
  assert.deepEqual(env.discovery.seasonSixView(), { state: 'disabled', stale: false });

  const disabledS6Route = { host: 'h', port: 0 };
  const route = routeOf({ kind: 'active', port: 44506 }, disabledS6Route);
  assert.deepEqual(route, { host: 'h', port: 44506 });

  const source = new RealmServers({
    discovery: env.discovery,
    seasonSix: disabledS6Route,
    base: [],
    loadRealm: (_key, r) => Promise.resolve([server(7, { connect: r, season: 's9' })]),
  });
  await env.clock.advance(0);
  await env.clock.advance(0);
  assert.deepEqual(source.seasonSix(), { state: 'disabled', stale: false, reason: undefined });
  assert.equal(source.decided, true);
  assert.equal((await source.choice).season, 's9');
  assert.equal((await source.choice).connect.port, 44506);
  source.dispose();
});

test('main.ts does not block the start screen on an unbounded discovery.refresh() wait', () => {
  const mainPath = path.resolve(__dirname, '../src/main.ts');
  const mainSrc = fs.readFileSync(mainPath, 'utf8');
  assert.doesNotMatch(
    mainSrc,
    /await\s+discovery\.refresh\(\)\s*;/,
    'main.ts must bound initial discovery wait so a hung /data/seasons.json never stalls the start screen for 8.5 s',
  );
  assert.match(mainSrc, /refreshInitialDiscovery\(discovery\)/);
});

test('refreshInitialDiscovery bounds hung discovery at <=800ms, returns immediately when S6 is disabled, and never rejects', async () => {
  const clock = makeClock();
  const delay = (ms) => new Promise((resolve) => clock.after(ms, resolve));

  // 1. Hung /data/seasons.json settles cleanly at INITIAL_DISCOVERY_BUDGET_MS (800ms) while letting background refresh run.
  const hangEnv = setup([hang]);
  let settled = false;
  const boundedWait = refreshInitialDiscovery(hangEnv.discovery, INITIAL_DISCOVERY_BUDGET_MS, delay)
    .then(() => { settled = true; });
  await clock.advance(INITIAL_DISCOVERY_BUDGET_MS - 1);
  assert.equal(settled, false);
  await clock.advance(1);
  assert.equal(settled, true);
  assert.equal(hangEnv.calls.length, 1);

  // 2. Fast response (e.g. S6 disabled / S9-only) completes immediately without consuming the timeout budget.
  const fastEnv = setup([json({ s6: false, s9: true, connect: { s6: null, s9: 44506, arena: null } })]);
  let fastDone = false;
  const fastWait = refreshInitialDiscovery(fastEnv.discovery, INITIAL_DISCOVERY_BUDGET_MS, delay)
    .then(() => { fastDone = true; });
  await tick();
  assert.equal(fastDone, true);
  assert.deepEqual(fastEnv.discovery.seasonSixView(), { state: 'disabled', stale: false });
  await fastWait;

  // 3. Rejection inside discovery.refresh() is caught silently so startup still renders the start screen.
  await assert.doesNotReject(() => refreshInitialDiscovery({ refresh: () => Promise.reject(new Error('network boom')) }, 50, delay));
});

test('Classic-only mode: s6 & s9 disabled resolves Classic route 44706 and auto-picks single Classic server', async () => {
  const classicOnly = { s6: false, s9: false, classic: true, connect: { s6: null, s9: null, arena: null, classic: 44706 } };
  assert.deepEqual(parseSeasonSix(classicOnly), { kind: 'disabled' });
  const parsed = parseSeasons(classicOnly);
  assert.deepEqual(parsed.classic, { kind: 'active', port: 44706 });

  const env = setup([json(classicOnly)]);
  await env.discovery.refresh();
  assert.deepEqual(env.discovery.seasonSixView(), { state: 'disabled', stale: false });

  const source = new RealmServers({
    discovery: env.discovery,
    seasonSix: { host: 'h', port: 0 },
    base: [],
    loadRealm: (key, r) => Promise.resolve(key === 'classic' ? [server(10, { connect: r, season: 'classic' })] : []),
  });
  await env.clock.advance(0);
  await env.clock.advance(0);
  assert.equal(source.decided, true);
  assert.equal((await source.choice).season, 'classic');
  assert.equal((await source.choice).connect.port, 44706);
  source.dispose();
});

test('a player waits while the host moves its data, also when the web server is away for a moment', async () => {
  assert.equal(parseMovingData(GOOD), null);
  assert.equal(parseMovingData({ ...GOOD, movingData: null }), null);
  assert.equal(parseMovingData({ ...GOOD, movingData: 'x' }), null);
  assert.equal(parseMovingData({ ...GOOD, movingData: 41.6 }), 42);
  assert.match(movingDataText(42, false), /42%/);
  assert.match(movingDataText(42, true), /42%/);

  const clock = makeClock();
  const answers = [json({ ...GOOD, movingData: 0 }), json({ ...GOOD, movingData: 50 }), json({}, 404), json({ ...GOOD, movingData: 99 }), json({ ...GOOD, movingData: null })];
  const discovery = new RealmDiscovery({ fetchFn: () => Promise.resolve(answers.shift()), clock, isOnline: () => true, events: null });
  await discovery.refresh();
  const seen = [];
  let done = false;
  const waiting = discovery.whenDataMoved((percent) => { seen.push(percent); }).then(() => { done = true; });
  for (let i = 0; i < 3; i++) await clock.advance(MOVING_DATA_POLL_MS);
  assert.equal(done, false);
  await clock.advance(MOVING_DATA_POLL_MS);
  await waiting;
  assert.deepEqual(seen, [0, 50, 50, 99]);
  assert.equal(discovery.seasonSixView().state, 'active');
});

test('i324: S9 + Arena and Classic + Arena keep non-null port-0 baseline so Arena confirm passes; S6.3 + Classic + Arena returns home to Classic', () => {
  const configured = { host: 'game.example', port: 44406 };
  const arenaObs = { kind: 'active', port: 44606 };

  // S9 + Arena (S6.3 disabled): non-null { host, port: 0 } baseline lets routeOf validate Arena and return home to S9.
  const disabledBaseline = effectiveSeasonSixConnect({ state: 'disabled' }, configured);
  assert.deepEqual(disabledBaseline, { host: 'game.example', port: 0 });
  assert.deepEqual(routeOf(arenaObs, disabledBaseline), { host: 'game.example', port: 44606 });
  assert.equal(homeReturnRealm('s9', true), 's9');

  // Classic + Arena (S6.3 disabled): non-null { host, port: 0 } baseline validates Arena and returns home to Classic.
  assert.deepEqual(routeOf(arenaObs, disabledBaseline), { host: 'game.example', port: 44606 });
  assert.equal(homeReturnRealm('classic', true), 'classic');

  // S6.3 + Classic + Arena (S6.3 active): return-home from Classic explicitly targets realm 'classic', and fallback also handles Classic.
  const activeBaseline = effectiveSeasonSixConnect({ state: 'active', port: 44406 }, configured);
  assert.deepEqual(activeBaseline, { host: 'game.example', port: 44406 });
  assert.equal(homeReturnRealm('classic', false), 'classic');
  assert.equal(travelFallbackRealm('classic', undefined), 'classic');
  assert.deepEqual(routeOf({ kind: 'active', port: 44706 }, activeBaseline), { host: 'game.example', port: 44706 });
  assert.equal(homeReturnRealm('s6', false), undefined);
  assert.equal(travelFallbackRealm('s6', undefined), null);
  assert.equal(travelFallbackRealm('s9', undefined), 's9');

  // Guard main.ts wiring so seasonSixConnect is never nulled when S6.3 is disabled and return-home uses the helpers.
  const mainSrc = fs.readFileSync(path.resolve(__dirname, '../src/main.ts'), 'utf8');
  assert.match(mainSrc, /const effectiveConnect = effectiveSeasonSixConnect\(s6View, connectServer\);/);
  assert.match(mainSrc, /seasonSixConnect = effectiveConnect;/);
  assert.doesNotMatch(mainSrc, /seasonSixConnect = s6Disabled \? null/);
  assert.match(mainSrc, /realm: homeReturnRealm\(home!\.column, s6Disabled\)/);
  assert.match(mainSrc, /const realm = travelFallbackRealm\(want\.column, want\.realm\);/);
});

test('Season 6.3 does not answer: the list goes on with another open season, and only then', () => {
  const discovery = (open) => ({ view: (key) => ({ state: key === open ? 'active' : 'disabled', stale: false }) });
  for (const key of ['s9', 'arena', 'classic']) assert.equal(hasOpenRealm(discovery(key)), true, key);
  assert.equal(hasOpenRealm(discovery('none')), false);
  const mainSrc = fs.readFileSync(path.resolve(__dirname, '../src/main.ts'), 'utf8');
  assert.match(mainSrc, /const mayGoOn = !resume && !go && preferredSeason !== 's6';[\s\S]*if \(!mayGoOn \|\| !hasOpenRealm\(discovery\)\) throw error;/, 'a reconnect and a journey keep their error');
});
