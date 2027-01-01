// Unit tests of the stage polish (C step 3): the loading meter (src/loadProgress.ts), the reconnect tries
// (src/net/reconnect.ts), the scene windows' rem on a narrow screen (src/ui/rml.ts sceneRemPx) and the stage's field of
// view on a phone held upright (src/scenes/characterStage.ts stageVerticalFov), the developers' login switch on test
// hosts only (src/devLogin.ts).
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const load = async (file) => {
  try { return await import(pathToFileURL(path.resolve(__dirname, '../public/js', file)).href); } catch { return null; }
};
const progress = await load('loadProgress.js');
const reconnect = await load('net/reconnect.js');
const rml = await load('ui/rml.js');
const stage = await load('scenes/characterStage.js');
const devLogin = await load('devLogin.js');

test('the developers\' login form shows only on test hosts, never on the real site', { skip: !devLogin && 'devLogin.js not loadable' }, () => {
  const { isTestHost, devLoginOn } = devLogin;
  for (const host of ['localhost', '127.0.0.1', '[::1]', '::1', 'game.localhost', 'hnmo.test', 'LOCALHOST']) assert.equal(isTestHost(host), true, host);
  for (const host of ['play.example.com', 'devlogin.example.com', 'localhost.example.com', 'test.example.com', 'example.test.com', '127.0.0.2', '']) {
    assert.equal(isTestHost(host), false, host);
  }
  // On the real site the switch is ignored, and nothing is remembered for the tab.
  const kept = new Map();
  globalThis.sessionStorage = { getItem: (k) => kept.get(k) ?? null, setItem: (k, v) => kept.set(k, v) };
  globalThis.localStorage = { getItem: () => '1' };
  try {
    assert.equal(devLoginOn({ hostname: 'play.example.com', search: '?devlogin=1' }), false);
    assert.equal(kept.size, 0, 'not remembered on the real site');
    assert.equal(devLoginOn({ hostname: '127.0.0.1', search: '?devlogin=1' }), true);
    assert.equal(kept.get('hnmo.devLogin'), '1');
  } finally {
    delete globalThis.sessionStorage;
    delete globalThis.localStorage;
  }
});

test('the meter goes by stage shares, follows the files of a stage and never goes back', { skip: !progress && 'loadProgress.js not loadable' }, async () => {
  const { LoadMeter, trackLoad } = progress;
  const seen = [];
  const meter = new LoadMeter((reading) => seen.push(reading.fraction));
  meter.stage(0.5);
  const files = [0, 1, 2, 3].map(() => { let done; const p = new Promise((r) => { done = r; }); trackLoad(p); return done; });
  files[0](); files[1]();
  await new Promise((r) => setTimeout(r, 0));
  assert.ok(Math.abs(meter.fraction - 0.25) < 1e-9, `half the files of a half stage: ${meter.fraction}`);
  // More files asked for: the share of done ones falls, the bar doesn't.
  trackLoad(new Promise(() => {}));
  assert.ok(meter.fraction >= 0.25);
  meter.progress(0.9);
  assert.ok(Math.abs(meter.fraction - 0.45) < 1e-9, 'the stage says 90 %');
  meter.progress(1);
  assert.ok(meter.fraction < 0.5, 'a stage never fills before it ends');
  meter.stage(0.5);
  assert.ok(meter.fraction >= 0.475);
  meter.finish();
  assert.equal(meter.fraction, 1);
  for (let i = 1; i < seen.length; i++) assert.ok(seen[i] >= seen[i - 1], 'forward only');
  files[2](); files[3]();
});

test('the reconnect tries wait longer each time (up to 16 s), resume with a ticket, and go on until Cancel', { skip: !reconnect && 'reconnect.js not loadable' }, async () => {
  const { Reconnector, RETRY_DELAYS_S, retryDelay } = reconnect;
  assert.deepEqual(RETRY_DELAYS_S, [0, 2, 4, 8, 16]);
  assert.equal(retryDelay(4), 16);
  assert.equal(retryDelay(40), 16, 'capped at 16 seconds');
  const plan = { account: 'test2', relay: 'ws://x/relay', connect: { host: '127.0.0.1', port: 44406 }, column: 's6', serverId: 0, character: 'Hero', attempt: 0, lostAt: 0 };
  const waits = [];
  let probes = 0;
  let resumed = null;
  let cancelled = false;
  let clock = 0; // the fake sleep and now() share one clock
  const run = (driver) => new Reconnector({ show: () => {}, now: () => clock, rand: () => 0.5, sleep: async (ms) => { waits.push(ms); clock += ms; }, cancelled: () => { cancelled = true; }, resume: (p, t) => { resumed = { p, t }; }, ...driver });
  // The server comes back at the third try.
  await run({ probe: async () => { if (++probes < 3) throw new Error('down'); }, ticket: async () => ({ ticket: 't', loginName: 'test2' }) }).run(plan);
  assert.equal(probes, 3);
  assert.equal(waits.length, 2 + 4, 'two seconds, then four, one by one');
  assert.equal(resumed?.p.attempt, 2);
  assert.equal(resumed?.t.ticket, 't');
  assert.equal(cancelled, false);
  // Never back: the tries go on past the fifth, 16 seconds apart, until Cancel.
  probes = 0; resumed = null; waits.length = 0; clock = 0;
  const forever = run({ probe: async () => { probes++; if (probes === 8) forever.cancel(); throw new Error('down'); }, ticket: async () => ({ ticket: 't', loginName: 'test2' }) });
  await forever.run(plan);
  assert.equal(probes, 8);
  assert.equal(cancelled, true);
  assert.equal(resumed, null);
  assert.equal(waits.length, 2 + 4 + 8 + 16 + 16 + 16 + 16, 'the waits stay at 16 seconds');
  // No website session yet: the next try asks again.
  cancelled = false; let asked = 0; resumed = null;
  await run({ probe: async () => {}, ticket: async () => (++asked < 3 ? 'signed-out' : { ticket: 'v', loginName: 'test2' }) }).run(plan);
  assert.equal(asked, 3);
  assert.equal(resumed?.t.ticket, 'v');
  // A failed reload goes on at the next try.
  probes = 0; resumed = null;
  await run({ probe: async () => { probes++; }, ticket: async () => ({ ticket: 'u', loginName: 'test2' }) }).run({ ...plan, attempt: 3 });
  assert.equal(resumed?.p.attempt, 3);
});

/** A reconnector on a fake clock; `driver` overrides the parts a case cares about. */
function fakeRun(driver = {}) {
  const { Reconnector } = reconnect;
  const log = { shown: [], probes: 0, tickets: 0, resumed: 0, cancelled: 0, saved: false, clock: 0 };
  const run = new Reconnector({
    show: (step, n) => log.shown.push(`${step}:${n}`),
    now: () => log.clock,
    rand: () => 0.5,
    sleep: async (ms) => { log.clock += ms; },
    probe: async () => { log.probes++; },
    ticket: async () => { log.tickets++; return { ticket: 't', loginName: 'test2' }; },
    resume: () => { log.resumed++; },
    cancelled: () => { log.cancelled++; },
    ...driver,
  });
  return { run, log };
}
const planOf = (attempt = 0) => ({ account: 'test2', relay: 'ws://x/relay', connect: { host: '127.0.0.1', port: 44406 }, column: 's6', serverId: 0, character: 'Hero', attempt, lostAt: 0 });
const gate = () => { let release; const promise = new Promise((resolve) => { release = resolve; }); return { promise, release }; };
const withStorage = async (body) => {
  const kept = new Map();
  globalThis.sessionStorage = { getItem: (k) => kept.get(k) ?? null, setItem: (k, v) => kept.set(k, v), removeItem: (k) => kept.delete(k) };
  try { await body(kept); } finally { delete globalThis.sessionStorage; }
};

test('Cancel during the countdown stops at once: one cancelled(), no probe', { skip: !reconnect && 'reconnect.js not loadable' }, async () => {
  const hold = gate();
  const { run, log } = fakeRun({ sleep: async () => { run.cancel(); await hold.promise; } });
  const done = run.run(planOf(2));
  hold.release();
  await done;
  assert.equal(log.cancelled, 1);
  assert.equal(log.probes + log.tickets + log.resumed, 0);
  assert.equal(run.active, false);
  run.cancel();
  assert.equal(log.cancelled, 1, 'a second Cancel is nothing');
});

test('Cancel while the probe is in flight: the late 200 resumes nothing and saves nothing, even when the driver ignores the signal', { skip: !reconnect && 'reconnect.js not loadable' }, async () => {
  await withStorage(async (kept) => {
    const hold = gate();
    let seen;
    const { run, log } = fakeRun({ probe: async (_p, signal) => { seen = signal; log.probes++; await hold.promise; } });
    const done = run.run(planOf(0));
    await new Promise((r) => setImmediate(r));
    assert.equal(log.probes, 1);
    run.cancel();
    assert.equal(seen.aborted, true, 'the driver is told');
    hold.release(); // the 200 comes late, the fake ignores the signal
    await done;
    assert.equal(log.cancelled, 1);
    assert.equal(log.tickets, 0);
    assert.equal(log.resumed, 0);
    assert.equal(kept.size, 0, 'no plan saved');
  });
});

test('Cancel while the ticket is in flight: a late ticket, signed-out or rejection does nothing (no resume, no save, no new run)', { skip: !reconnect && 'reconnect.js not loadable' }, async () => {
  for (const late of [async () => ({ ticket: 'late', loginName: 'test2' }), async () => 'signed-out', async () => { throw new Error('boom'); }]) {
    await withStorage(async (kept) => {
      const hold = gate();
      const { run, log } = fakeRun({ ticket: async () => { log.tickets++; await hold.promise; return late(); } });
      const done = run.run(planOf(0));
      await new Promise((r) => setImmediate(r));
      assert.equal(log.tickets, 1);
      run.cancel();
      hold.release();
      await done;
      assert.equal(log.cancelled, 1);
      assert.equal(log.tickets, 1, 'no second try after the cancel');
      assert.equal(log.probes, 1);
      assert.equal(log.resumed, 0);
      assert.equal(kept.size, 0);
      assert.deepEqual(log.shown.filter((x) => x.startsWith('probing:') && x !== 'probing:0'), []);
    });
  }
});

test('the server is back but the website sign-in is gone: the third answer in a row asks the player and ends the tries', { skip: !reconnect && 'reconnect.js not loadable' }, async () => {
  let asked = 0;
  const ended = fakeRun({ ticket: async () => { ended.log.tickets++; if (ended.log.tickets > 8) ended.run.stop(); return 'signed-out'; }, signedOut: () => { asked++; } });
  await ended.run.run(planOf(0));
  assert.deepEqual([ended.log.tickets, asked, ended.log.resumed, ended.log.cancelled], [3, 1, 0, 0]);
  assert.equal(ended.run.active, false);
  // The server going away in between starts the count again: it may still be starting.
  asked = 0;
  const answers = ['signed-out', 'signed-out', null, 'signed-out', 'signed-out', { ticket: 't', loginName: 'test2' }];
  const back = fakeRun({ ticket: async () => { const a = answers.shift(); if (!a) throw new Error('down'); return a; }, signedOut: () => { asked++; } });
  await back.run.run(planOf(0));
  assert.deepEqual([back.log.resumed, asked], [1, 0]);
});

test('stop() (the page is left) aborts without calling cancelled()', { skip: !reconnect && 'reconnect.js not loadable' }, async () => {
  const hold = gate();
  const { run, log } = fakeRun({ ticket: async () => { await hold.promise; return { ticket: 't', loginName: 'test2' }; } });
  const done = run.run(planOf(0));
  await new Promise((r) => setImmediate(r));
  run.stop();
  hold.release();
  await done;
  assert.equal(log.cancelled, 0);
  assert.equal(log.resumed, 0);
  assert.equal(run.active, false);
});

test('a stopped run does not block a new one, and the old one cannot touch it', { skip: !reconnect && 'reconnect.js not loadable' }, async () => {
  const hold = gate();
  let first = true;
  const { run, log } = fakeRun({ probe: async () => { if (first) { first = false; await hold.promise; } log.probes++; } });
  const old = run.run(planOf(0));
  await new Promise((r) => setImmediate(r));
  run.cancel();
  const fresh = run.run(planOf(0));
  await fresh;
  assert.equal(log.resumed, 1, 'the new run went in');
  hold.release();
  await old;
  assert.equal(log.resumed, 1, 'the old run, late, did nothing');
});

test('a clock that jumps many seconds ends the wait with exactly one probe, and the countdown counts the time left', { skip: !reconnect && 'reconnect.js not loadable' }, async () => {
  const { run, log } = fakeRun({ sleep: async () => { log.clock += 60_000; } });
  await run.run(planOf(4)); // 16 s wait, blocked loop: 60 s pass in one sleep
  assert.equal(log.probes, 1);
  assert.deepEqual(log.shown.slice(0, 2), ['probing:16', 'probing:0']);
  // Normal sleeping: the box counts 4, 3, 2, 1 for a 4 s wait.
  const normal = fakeRun();
  await normal.run.run(planOf(2));
  assert.deepEqual(normal.log.shown.slice(0, 5), ['probing:4', 'probing:3', 'probing:2', 'probing:1', 'probing:0']);
  // A sleep that comes back 300 ms late shortens the next one instead of drifting.
  const late = fakeRun({ sleep: async (ms) => { late.log.clock += ms + 300; } });
  await late.run.run(planOf(1));
  assert.equal(late.log.probes, 1);
});

test('a scene window grows on a phone held upright, as far as its width allows', { skip: !rml && 'rml.js not loadable' }, () => {
  const { sceneRemPx } = rml;
  assert.equal(sceneRemPx(1280, 720), 1.5, 'the 640x480 layout');
  assert.equal(sceneRemPx(1280, 720, 280), 1.5, 'a wide screen keeps it');
  assert.equal(sceneRemPx(320, 568), 0.5, 'without a width of its own');
  assert.ok(Math.abs(sceneRemPx(320, 568, 280) - 320 / 280) < 1e-9, 'the plates: as wide as the screen');
  assert.equal(sceneRemPx(390, 844, 256), 1.25, 'never more than 1.25');
  assert.ok(Math.abs(sceneRemPx(844, 390, 280) - 390 / 480) < 1e-9, 'a phone held sideways: the layout');
});

test('the stage keeps its 40° across on a screen narrower than 4:3', { skip: !stage && 'characterStage.js not loadable' }, () => {
  const { stageVerticalFov, verticalFov, STAGE_CAMERA } = stage;
  assert.equal(stageVerticalFov(16 / 9), verticalFov(STAGE_CAMERA.hFov));
  assert.ok(Math.abs(stageVerticalFov(4 / 3) - verticalFov(STAGE_CAMERA.hFov)) < 1e-9, 'the same at 4:3');
  const aspect = 320 / 568;
  const across = 2 * Math.atan(Math.tan((stageVerticalFov(aspect) * Math.PI) / 360) * aspect) * 180 / Math.PI;
  assert.ok(Math.abs(across - STAGE_CAMERA.hFov) < 1e-9, `40° across at 320 x 568: ${across}`);
});
