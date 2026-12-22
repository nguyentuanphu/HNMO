import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

// Runs the script of the page "Season … is starting" (server/src/Interfaces/RealmStartingPage.cs) with a made-up browser.
const source = readFileSync(new URL('../../../server/src/Interfaces/RealmStartingPage.cs', import.meta.url), 'utf8');
const header = /HeaderName = "([^"]+)"/.exec(source)[1];
const script = /<script>([\s\S]*?)<\/script>/.exec(source)[1]
  .replaceAll('{{HeaderName}}', header)
  .replaceAll('{{CheckSeconds * 1000}}', '5000');

/** Feeds the page one answer after the other and tells how many looks it took until it opened the panel. */
async function looksUntilOpened(answers) {
  const timers = [];
  let looks = 0;
  let reloads = 0;
  vm.runInNewContext(script, {
    document: { getElementById: () => null },
    location: { href: 'http://127.0.0.1:8095/setup#host=abc', reload: () => { reloads++; } },
    setTimeout: (run, delay) => { assert.equal(delay, 5000); timers.push(run); },
    fetch: async (_address, options) => {
      assert.equal(options.redirect, 'manual');
      const answer = answers[looks++];
      if (!answer) throw new TypeError('Failed to fetch');
      return { type: 'basic', ...answer, headers: new Headers(answer.headers) };
    },
  });
  while (timers.length > 0 && looks < answers.length) {
    timers.shift()();
    await new Promise((done) => setImmediate(done));
  }
  return reloads === 0 ? 'still waiting' : `${reloads} reload after ${looks}`;
}

const starting = { status: 503, headers: { [header]: '1' } };

test('the starting page waits while HNMO starts, also when nothing or only the gateway answers', async () => {
  assert.doesNotMatch(script, /\{\{/);
  assert.equal(await looksUntilOpened([starting, null, { status: 502 }, { status: 504 }, starting]), 'still waiting');
});

test('the starting page opens the panel once', async () => {
  assert.equal(await looksUntilOpened([starting, null, { status: 200 }, { status: 200 }]), '1 reload after 3');
  assert.equal(await looksUntilOpened([starting, { status: 0, type: 'opaqueredirect' }]), '1 reload after 2');
});

test('the starting page shows an error of the panel instead of waiting forever', async () => {
  assert.equal(await looksUntilOpened([starting, { status: 503 }]), '1 reload after 2');
  assert.equal(await looksUntilOpened([starting, { status: 500 }]), '1 reload after 2');
});
