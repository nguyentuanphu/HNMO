// Unit tests of what happens when the connection to the server is lost: the silent link (src/net/linkWatch.ts,
// src/net/connection.ts), which refusals are tried again (src/net/connectionLoss.ts) and the end of the automatic
// tries (src/net/reconnect.ts).
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const web = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const load = (file) => import(pathToFileURL(path.join(web, 'public/js', file)).href);

test('the kept plan remembers whether auto play was on', async () => {
  const { loadResumePlan, saveResumePlan } = await load('net/reconnect.js');
  const kept = new Map();
  globalThis.sessionStorage = { getItem: (key) => kept.get(key) ?? null, setItem: (key, value) => kept.set(key, value), removeItem: (key) => kept.delete(key) };
  try {
    const plan = { account: 'a', relay: 'ws://x/relay', connect: { host: 'h', port: 1 }, column: 's6', serverId: 0, character: 'c', attempt: 0, lostAt: Date.now() };
    saveResumePlan({ ...plan, autoPlay: true });
    assert.equal(loadResumePlan('a').autoPlay, true);
    saveResumePlan(plan);
    assert.equal(loadResumePlan('a').autoPlay, false);
  } finally {
    delete globalThis.sessionStorage;
  }
});

test('a link that has beaten and falls silent is lost; one that never beat is not judged', async () => {
  const { LinkWatch, SILENCE_LIMIT_MS } = await load('net/linkWatch.js');
  let now = 0;
  const watch = new LinkWatch(() => now);
  for (let i = 0; i < 100; i++) { now += 2000; assert.equal(watch.tick(), false, 'a relay without beats is never judged'); }
  watch.beat();
  for (let i = 0; i < 100; i++) { now += 2000; if (i % 2) watch.frame(); assert.equal(watch.tick(), false); }
  watch.frame();
  let silent = 0;
  while (!watch.tick()) { now += 2000; silent += 2000; assert.ok(silent < 60_000, 'found out within a minute'); }
  assert.ok(silent >= SILENCE_LIMIT_MS);
});

test('a computer that slept gets time for the packets waiting for it before the link counts as lost', async () => {
  const { LinkWatch } = await load('net/linkWatch.js');
  let now = 0;
  const watch = new LinkWatch(() => now);
  watch.beat();
  now += 2000; watch.tick();
  now += 3 * 3600_000; // asleep
  assert.equal(watch.tick(), false, 'not at once');
  watch.beat(); // the link is still there
  now += 2000;
  assert.equal(watch.tick(), false);
});

/** A WebSocket the test drives. */
class FakeSocket {
  static OPEN = 1;
  static last = null;
  readyState = 1;
  closes = 0;
  constructor(url) { this.url = url; FakeSocket.last = this; }
  send() {}
  close() { this.closes++; }
}

test('a silent game connection closes itself as unexpected, once, and its waiters are told', async (t) => {
  t.mock.timers.enable({ apis: ['setInterval', 'setTimeout', 'Date'] });
  globalThis.WebSocket = FakeSocket;
  try {
    const { Connection, ConnectionError } = await load('net/connection.js');
    const connection = new Connection('ws://127.0.0.1/relay', { host: '127.0.0.1', port: 1, encrypted: true });
    const opening = connection.open();
    const socket = FakeSocket.last;
    assert.match(socket.url, /[?&]beat=1/);
    socket.onopen();
    await opening;
    let closed = 0;
    connection.onClose = () => { closed++; };
    const waiting = connection.waitFor(0x99, undefined, 10 * 60_000).then(() => null, (error) => error);
    socket.onmessage({ data: 'beat' });
    assert.equal(connection.backlog.length, 0, 'a beat is no packet');
    for (let i = 0; i < 30; i++) t.mock.timers.tick(2000);
    assert.equal(closed, 1);
    assert.equal(connection.closed, true);
    assert.equal(connection.closedByGame, false);
    assert.equal(socket.closes, 1);
    socket.onclose?.();
    assert.equal(closed, 1, 'the late close event is nothing new');
    assert.ok((await waiting) instanceof ConnectionError);
  } finally {
    delete globalThis.WebSocket;
  }
});

test('refusals that pass by themselves are tried again, the others are not', async () => {
  const { refusalOf } = await load('net/connectionLoss.js');
  const { LoginRefusedError } = await load('net/session.js');
  const of = (code, notice = false) => refusalOf(new LoginRefusedError(code, 'text', notice));
  assert.deepEqual(of(4), { again: true, note: 'The server is full.' });
  assert.deepEqual(of(3), { again: true, note: 'This account is still signed in.' });
  assert.equal(of(0).again, true, 'a spent ticket: the next try takes a new one');
  assert.equal(of(7).again, true);
  for (const code of [2, 5, 6, 8, 9, 10]) assert.deepEqual(of(code), { again: false, note: 'text' }, `code ${code}`);
  assert.deepEqual(of(7, true), { again: false, note: 'text' }, 'the server said why: trying again changes nothing');
  assert.deepEqual(refusalOf(new Error('x')), { again: true, note: '' });
});

test('the automatic tries end after a while and the player is asked; "try now" ends a wait', async () => {
  const { Reconnector, MAX_TRIES, RETRY_DELAYS_S } = await load('net/reconnect.js');
  const plan = (attempt) => ({ account: 'test2', relay: 'ws://x/relay', connect: { host: '127.0.0.1', port: 44406 }, column: 's9', serverId: 0, character: 'Hero', attempt, lostAt: 0 });
  let clock = 0, probes = 0, cancelled = 0;
  const gaveUp = [];
  const driver = {
    show: () => {}, now: () => clock, sleep: async (ms) => { clock += ms; },
    probe: async () => { probes++; throw new Error('down'); },
    ticket: async () => 'signed-out', resume: () => {}, cancelled: () => { cancelled++; },
  };
  const run = new Reconnector({ ...driver, probe: async () => { if (++probes > 200) run.stop(); throw new Error('down'); }, gaveUp: (p) => { gaveUp.push(p); } });
  await run.run(plan(0));
  assert.deepEqual([probes, gaveUp.length, cancelled, run.active], [MAX_TRIES, 1, 0, false]);
  assert.equal(gaveUp[0].column, 's9', 'the way back is to the same realm');
  assert.ok(clock > 3 * 60_000 && clock < 10 * 60_000, `long enough for a restart: ${clock} ms`);
  // A plan that failed after its reloads counts on from there.
  probes = 0;
  await new Reconnector({ ...driver, gaveUp: () => {} }).run(plan(MAX_TRIES - 1));
  assert.equal(probes, 1);
  // Online again (or the tab is looked at): the next try comes now, not at the end of its 16 seconds.
  clock = 0; probes = 0;
  const hurried = new Reconnector({ ...driver, sleep: async (ms) => { clock += ms; hurried.tryNow(); }, probe: async () => { probes++; } , ticket: async () => ({ ticket: 't', loginName: 'test2' }) });
  await hurried.run(plan(4));
  assert.equal(probes, 1);
  assert.ok(clock <= 1000 && RETRY_DELAYS_S[4] === 16);
});

test('looking at the page again brings the next try forward without using one up', async () => {
  const { Reconnector, MAX_TRIES } = await load('net/reconnect.js');
  const plan = { account: 'test2', relay: 'ws://x/relay', connect: { host: '127.0.0.1', port: 44406 }, column: 's6', serverId: 0, character: 'Hero', attempt: 0, lostAt: 0 };
  let clock = 0, probes = 0, looks = 0;
  const run = new Reconnector({
    show: () => {}, now: () => clock, cancelled: () => {}, resume: () => {}, gaveUp: () => {}, ticket: async () => 'signed-out',
    sleep: async (ms) => { clock += ms; if (looks < 5) { looks++; run.tryNow(); } },
    probe: async () => { if (++probes > 200) run.stop(); throw new Error('down'); },
  });
  await run.run(plan);
  assert.equal(probes, MAX_TRIES + 5, 'the five tries by hand come on top');
});

test('a server that lets the player in and drops them at once is not asked without end', async () => {
  const { attemptAfterLoss, SETTLED_MS } = await load('net/reconnect.js');
  assert.equal(attemptAfterLoss(null, null, 1000), 0, 'the first loss');
  assert.equal(attemptAfterLoss({ attempt: 3 }, null, 1000), 4, 'lost on the way back');
  assert.equal(attemptAfterLoss(null, { attempt: 3, at: 1000 }, 1000 + SETTLED_MS - 1), 4, 'lost right after coming back');
  assert.equal(attemptAfterLoss(null, { attempt: 3, at: 1000 }, 1000 + SETTLED_MS), 0, 'played on for a while: a new loss');
});

test('every text of a lost connection has its Vietnamese', async () => {
  const { LOSS_TEXTS } = await load('net/connectionLoss.js');
  const { texts } = JSON.parse(readFileSync(path.join(web, 'public/data/lang/vi.json'), 'utf8'));
  for (const text of Object.values(LOSS_TEXTS)) assert.ok(texts[text], text);
});
