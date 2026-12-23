import test from 'node:test';
import assert from 'node:assert/strict';
import { retryQuickFailures } from '../public/js/ui/pictureRetry.js';

function clock() {
  let time = 0;
  const waited = [];
  return { waited, pass: (ms) => { time += ms; }, now: () => time, sleep: async (ms) => { waited.push(ms); time += ms; } };
}

test('a picture that fails once is asked for again', async () => {
  const c = clock();
  let asked = 0;
  const value = await retryQuickFailures(async () => { if (++asked === 1) throw new Error('dropped'); return 'picture'; }, c);
  assert.equal(value, 'picture');
  assert.deepEqual(c.waited, [250]);
});

test('a missing file is an answer, not a failure', async () => {
  let asked = 0;
  assert.equal(await retryQuickFailures(async () => { asked++; return null; }, clock()), null);
  assert.equal(asked, 1);
});

test('three quick failures in a row are reported', async () => {
  const c = clock();
  let asked = 0;
  await assert.rejects(retryQuickFailures(async () => { asked++; throw new Error('busy'); }, c), /busy/);
  assert.equal(asked, 3);
});

test('a request that ran into its time limit is not repeated', async () => {
  const c = clock();
  let asked = 0;
  await assert.rejects(retryQuickFailures(async () => { asked++; c.pass(30_000); throw new Error('timed out'); }, c), /timed out/);
  assert.equal(asked, 1);
});
