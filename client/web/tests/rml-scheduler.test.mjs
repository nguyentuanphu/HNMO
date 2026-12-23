import test from 'node:test';
import assert from 'node:assert/strict';
import { createDocumentScheduler } from '../public/js/ui/rmlScheduler.js';

function deferred() {
  let resolve, reject;
  const promise = new Promise((res, rej) => { resolve = res; reject = rej; });
  return { promise, resolve, reject };
}

const flushMicrotasks = async () => {
  for (let i = 0; i < 6; i++) await Promise.resolve();
};

test('queued -> urgent promotes once and updates activeUrgent & waiters', async () => {
  const compiles = [];
  const gates = new Map();
  const scheduler = createDocumentScheduler((name) => {
    compiles.push(name);
    const d = deferred();
    gates.set(name, d);
    return d.promise;
  }, { drainGapMs: 0, drainStartDelayMs: 0 });

  scheduler.setDeferred(true);
  const bgPromise = scheduler.prepare('a', false);
  assert.deepEqual(compiles, []);
  assert.equal(scheduler.queuedCount(), 1);
  assert.equal(scheduler.hasActiveUrgent(), false);

  const urgentPromise = scheduler.prepare('a', true);
  assert.equal(urgentPromise, bgPromise);
  assert.deepEqual(compiles, ['a']);
  assert.equal(scheduler.queuedCount(), 0);
  assert.equal(scheduler.hasActiveUrgent(), true);
  assert.equal(scheduler.pendingUrgentCount(), 1);

  let waiterResolved = false;
  const waiter = scheduler.waitForUrgent().then(() => { waiterResolved = true; });
  await flushMicrotasks();
  assert.equal(waiterResolved, false);

  gates.get('a').resolve('doc-a');
  assert.equal(await urgentPromise, 'doc-a');
  await waiter;
  assert.equal(waiterResolved, true);
  assert.equal(scheduler.hasActiveUrgent(), false);
  assert.equal(scheduler.pendingUrgentCount(), 0);
});

test('running background -> urgent same key shares promise and counts in activeUrgentCount', async () => {
  const compiles = [];
  const gates = new Map();
  const scheduler = createDocumentScheduler((name) => {
    compiles.push(name);
    const d = deferred();
    gates.set(name, d);
    return d.promise;
  }, { drainGapMs: 0, drainStartDelayMs: 0 });

  const bg = scheduler.prepare('a', false);
  assert.deepEqual(compiles, ['a']);
  assert.equal(scheduler.hasActiveUrgent(), false);

  const u1 = scheduler.prepare('a', true);
  const u2 = scheduler.prepare('a', true);
  assert.equal(u1, bg);
  assert.equal(u2, bg);
  assert.deepEqual(compiles, ['a']);
  assert.equal(scheduler.hasActiveUrgent(), true);
  assert.equal(scheduler.pendingUrgentCount(), 1);

  let waiterResolved = false;
  const waiter = scheduler.waitForUrgent().then(() => { waiterResolved = true; });
  await flushMicrotasks();
  assert.equal(waiterResolved, false);

  gates.get('a').resolve('doc-a');
  assert.equal(await u1, 'doc-a');
  await waiter;
  assert.equal(waiterResolved, true);
  assert.equal(scheduler.hasActiveUrgent(), false);
  assert.equal(scheduler.pendingUrgentCount(), 0);
});

test('urgent different key runs while background held; queued work waits for urgent to settle', async () => {
  const events = [];
  const gates = new Map();
  const scheduler = createDocumentScheduler((name) => {
    events.push(`start:${name}`);
    const d = deferred();
    gates.set(name, d);
    return d.promise.then((v) => { events.push(`settle:${name}`); return v; });
  }, { drainGapMs: 0, drainStartDelayMs: 0 });

  // Hold one background job, queue another, then start urgent 'u'.
  const bg1 = scheduler.prepare('bg1', false);
  scheduler.setDeferred(true);
  const bg2 = scheduler.prepare('bg2', false);
  scheduler.setDeferred(false);
  const u = scheduler.prepare('u', true);

  assert.deepEqual(events, ['start:bg1', 'start:u']);
  assert.equal(scheduler.hasActiveUrgent(), true);

  // bg1 settles while 'u' is still active -> 'bg2' must NOT start yet.
  gates.get('bg1').resolve('bg1-doc');
  await bg1;
  await new Promise((r) => setTimeout(r, 20));
  assert.deepEqual(events, ['start:bg1', 'start:u', 'settle:bg1']);

  // 'u' settles -> 'bg2' now drains.
  gates.get('u').resolve('u-doc');
  assert.equal(await u, 'u-doc');
  await new Promise((r) => setTimeout(r, 20));
  assert.equal(events.includes('start:bg2'), true);
  gates.get('bg2').resolve('bg2-doc');
  assert.equal(await bg2, 'bg2-doc');
});

test('non-urgent during active urgent queues until urgent settles', async () => {
  const events = [];
  const gates = new Map();
  const scheduler = createDocumentScheduler((name) => {
    events.push(`start:${name}`);
    const d = deferred();
    gates.set(name, d);
    return d.promise;
  }, { drainGapMs: 0, drainStartDelayMs: 0 });

  const u = scheduler.prepare('u', true);
  const bg = scheduler.prepare('bg', false);
  assert.deepEqual(events, ['start:u']);
  assert.equal(scheduler.queuedCount(), 1);

  gates.get('u').resolve('u-doc');
  await u;
  await new Promise((r) => setTimeout(r, 20));
  assert.deepEqual(events, ['start:u', 'start:bg']);
  gates.get('bg').resolve('bg-doc');
  assert.equal(await bg, 'bg-doc');
});

test('failure evicts failed key by identity, allows retry, and continues background queue without hanging waiters', async () => {
  let attempts = 0;
  const events = [];
  const scheduler = createDocumentScheduler(async (name) => {
    events.push(`start:${name}`);
    if (name === 'flaky') {
      attempts++;
      if (attempts === 1) throw new Error('HTTP 503');
    }
    return `ok:${name}:${attempts}`;
  }, { drainGapMs: 0, drainStartDelayMs: 0 });

  scheduler.setDeferred(true);
  const q1 = scheduler.prepare('flaky', false);
  const q2 = scheduler.prepare('next', false);

  // Promote flaky urgently -> fails on attempt 1.
  await assert.rejects(() => scheduler.prepare('flaky', true), /HTTP 503/);
  await assert.rejects(() => q1, /HTTP 503/);
  assert.equal(scheduler.hasActiveUrgent(), false);
  assert.equal(scheduler.pendingUrgentCount(), 0);
  await scheduler.waitForUrgent(); // must not hang

  // Release deferral -> 'next' still drains, and retrying 'flaky' succeeds.
  scheduler.setDeferred(false);
  assert.equal(await q2, 'ok:next:1');
  const retry = await scheduler.prepare('flaky', true);
  assert.equal(retry, 'ok:flaky:2');
  assert.equal(attempts, 2);
});

test('urgent rejection while background job is queued drains the queued background job cleanly', async () => {
  const gates = new Map();
  const events = [];
  const scheduler = createDocumentScheduler((name) => {
    events.push(`start:${name}`);
    const d = deferred();
    gates.set(name, d);
    return d.promise;
  }, { drainGapMs: 0, drainStartDelayMs: 0 });

  // Outside deferral: start an urgent job, then queue a background job while urgent is active.
  const urgent = scheduler.prepare('urgent-fail', true);
  const queuedBg = scheduler.prepare('queued-bg', false);
  assert.deepEqual(events, ['start:urgent-fail']);
  assert.equal(scheduler.queuedCount(), 1);
  assert.equal(scheduler.hasActiveUrgent(), true);

  // Urgent job rejects -> activeUrgent resets and queued background job drains & completes cleanly.
  gates.get('urgent-fail').reject(new Error('HTTP 502'));
  await assert.rejects(() => urgent, /HTTP 502/);
  assert.equal(scheduler.hasActiveUrgent(), false);
  assert.equal(scheduler.pendingUrgentCount(), 0);
  await scheduler.waitForUrgent();

  await new Promise((r) => setTimeout(r, 20));
  assert.deepEqual(events, ['start:urgent-fail', 'start:queued-bg']);
  gates.get('queued-bg').resolve('bg-ok');
  assert.equal(await queuedBg, 'bg-ok');
  assert.equal(scheduler.queuedCount(), 0);
});

test('a result that is not worth keeping is used once and compiled again on the next open', async () => {
  let round = 0;
  const scheduler = createDocumentScheduler(async () => ({ complete: ++round > 1, round }), {
    drainGapMs: 0, drainStartDelayMs: 0, keep: (value) => value.complete,
  });
  assert.equal((await scheduler.prepare('a', true)).round, 1);
  assert.equal((await scheduler.prepare('a', true)).round, 2);
  assert.equal((await scheduler.prepare('a', true)).round, 2, 'a complete result stays');
});

test('a queued background result that is not worth keeping is not kept either', async () => {
  let round = 0;
  const scheduler = createDocumentScheduler(async () => ({ complete: ++round > 1, round }), {
    drainGapMs: 0, drainStartDelayMs: 0, keep: (value) => value.complete,
  });
  scheduler.setDeferred(true);
  const queued = scheduler.prepare('a', false);
  scheduler.setDeferred(false);
  assert.equal((await queued).round, 1);
  assert.equal((await scheduler.prepare('a', true)).round, 2);
});
