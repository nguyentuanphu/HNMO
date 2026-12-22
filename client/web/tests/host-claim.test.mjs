import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const webRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const { claimHost } = await import(pathToFileURL(path.resolve(webRoot, 'public/js/hostClaim.js')).href);
const secret = 'b'.repeat(64);

async function open(hash, hostname = 'localhost', answer = { ok: true }) {
  const addresses = [];
  const requests = [];
  const claimed = await claimHost(
    { hash, hostname, pathname: '/', search: '?season=s9' },
    (address) => addresses.push(address),
    async (url, options) => { requests.push({ url, options }); if (!answer) throw new Error('offline'); return answer; },
  );
  return { claimed, addresses, requests };
}

test('the host\'s link gives this browser the host\'s cookie and leaves no secret in the address', async () => {
  const { claimed, addresses, requests } = await open(`#host=${secret}`);
  assert.equal(claimed, true);
  assert.deepEqual(addresses, ['/?season=s9']);
  assert.equal(requests.length, 1);
  assert.equal(requests[0].url, '/api/control/claim');
  assert.equal(requests[0].options.method, 'POST');
  assert.equal(requests[0].options.headers['X-HNMO-Host-Token'], secret);
});

test('another address of the game is left alone', async () => {
  for (const hash of ['', '#ticket=1&account=test1']) {
    assert.deepEqual(await open(hash), { claimed: false, addresses: [], requests: [] });
  }
});

test('no secret is sent from a public address or when it is none, and it still leaves the address', async () => {
  for (const [hash, hostname] of [[`#host=${secret}`, 'play.example.com'], ['#host=<script>', 'localhost']]) {
    const { claimed, addresses, requests } = await open(hash, hostname);
    assert.equal(claimed, false);
    assert.deepEqual(addresses, ['/?season=s9']);
    assert.equal(requests.length, 0);
  }
});

test('the game starts all the same when the launcher refuses or doesn\'t answer', async () => {
  assert.equal((await open(`#host=${secret}`, 'localhost', { ok: false })).claimed, false);
  assert.equal((await open(`#host=${secret}`, 'localhost', null)).claimed, false);
});
