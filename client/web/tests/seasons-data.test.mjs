// Unit tests of the seasons.json loader (src/net/seasonsData.ts): a slow first answer is retried and the data arrives;
// a server that never answers ends in SeasonsUnavailableError (the Arena window then shows Retry).
// Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { loadSeasons, SeasonsLoader, SeasonsUnavailableError } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/net/seasonsData.js')).href);

const json = (body, status = 200) => new Response(JSON.stringify(body), { status });
const noSleep = () => Promise.resolve();
/** A fetch that never answers until its signal aborts, like a slow server. */
const hang = (_url, init) => new Promise((_resolve, reject) => {
  const keepAlive = setInterval(() => {}, 1000); // AbortSignal.timeout's own timer doesn't keep the process alive
  init.signal.addEventListener('abort', () => { clearInterval(keepAlive); reject(new Error('timeout')); });
});

test('a slow first answer is retried and the data arrives', async () => {
  let calls = 0;
  const waits = [];
  const fetchFn = (url, init) => (++calls === 1 ? hang(url, init) : Promise.resolve(json({ connect: { arena: 44456 } })));
  const data = await loadSeasons({ fetchFn, timeoutMs: 20, sleep: (ms) => { waits.push(ms); return Promise.resolve(); } });
  assert.equal(calls, 2);
  assert.equal(data.connect.arena, 44456);
  assert.deepEqual(waits, [500], 'one backoff between the tries');
});

test('server errors are retried with growing waits; a missing file (404) is final', async () => {
  let calls = 0;
  const waits = [];
  const fetchFn = () => Promise.resolve(++calls < 4 ? json({}, 503) : json({ connect: { s9: 1 } }));
  const data = await loadSeasons({ fetchFn, sleep: (ms) => { waits.push(ms); return Promise.resolve(); } });
  assert.equal(data.connect.s9, 1);
  assert.deepEqual(waits, [500, 1500, 3000]);
  let notFound = 0;
  const empty = await loadSeasons({ fetchFn: () => { notFound++; return Promise.resolve(json({}, 404)); }, sleep: noSleep });
  assert.deepEqual(empty.connect, {});
  assert.equal(notFound, 1, 'an older web server has no file: no retries');
});

test('a server that never answers fails after every try', async () => {
  let calls = 0;
  const fetchFn = (url, init) => { calls++; return hang(url, init); };
  await assert.rejects(loadSeasons({ fetchFn, attempts: 3, timeoutMs: 10, sleep: noSleep }), (error) => {
    assert.ok(error instanceof SeasonsUnavailableError);
    assert.equal(error.attempts, 3);
    return true;
  });
  assert.equal(calls, 3);
});

test('the loader shares one load, forgets a failure (Retry) and keeps a good answer', async () => {
  let calls = 0;
  let healthy = false;
  const fetchFn = (url, init) => { calls++; return healthy ? Promise.resolve(json({ connect: { arena: 7 } })) : hang(url, init); };
  const loader = new SeasonsLoader({ fetchFn, attempts: 2, timeoutMs: 10, sleep: noSleep });
  const [a, b] = await Promise.allSettled([loader.get(), loader.get()]);
  assert.equal(a.status, 'rejected');
  assert.equal(b.status, 'rejected');
  assert.equal(calls, 2, 'both callers shared one load of two tries');
  healthy = true;
  assert.equal((await loader.get()).connect.arena, 7, 'Retry loads afresh');
  assert.equal((await loader.get()).connect.arena, 7);
  assert.equal(calls, 3, 'the good answer is kept');
});
