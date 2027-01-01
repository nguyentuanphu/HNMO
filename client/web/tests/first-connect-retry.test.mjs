import assert from 'node:assert/strict';
import test from 'node:test';
import { ConnectionError, connectWithRetry, FIRST_CONNECT_RETRY_DELAYS_MS } from '../public/js/net/connection.js';
import {
  LOGIN_INVALID_PASSWORD,
  LOGIN_SERVER_FULL,
  LoginRefusedError,
} from '../public/js/net/session.js';

class ClosedSeasonError extends Error {}

test('connectWithRetry uses 1s and 3s delays and succeeds when try 2 or 3 works', async () => {
  assert.deepEqual(FIRST_CONNECT_RETRY_DELAYS_MS, [1000, 3000]);

  for (const succeedOnTry of [2, 3]) {
    let calls = 0;
    const waited = [];
    const statuses = [];
    const result = await connectWithRetry(async () => {
      calls++;
      if (calls < succeedOnTry) throw new ConnectionError('timeout');
      return `ok-${calls}`;
    }, {
      sleep: async (ms) => { waited.push(ms); },
      onRetry: (n) => { statuses.push(n); },
    });
    assert.equal(result, `ok-${succeedOnTry}`);
    assert.equal(calls, succeedOnTry);
    assert.deepEqual(waited, FIRST_CONNECT_RETRY_DELAYS_MS.slice(0, succeedOnTry - 1));
    assert.equal(statuses.length, succeedOnTry - 1);
  }
});

test('connectWithRetry throws ConnectionError after 3 failed tries (1 initial + 2 retries)', async () => {
  let calls = 0;
  const waited = [];
  await assert.rejects(
    () => connectWithRetry(async () => {
      calls++;
      throw new ConnectionError(`fail-${calls}`);
    }, {
      sleep: async (ms) => { waited.push(ms); },
    }),
    ConnectionError,
  );
  assert.equal(calls, 3);
  assert.deepEqual(waited, [1000, 3000]);
});

test('connectWithRetry never retries wrong password, full server, ban, or closed season', async () => {
  const immediateErrors = [
    ['wrong password', new LoginRefusedError(LOGIN_INVALID_PASSWORD, 'Wrong password.')],
    ['full server', new LoginRefusedError(LOGIN_SERVER_FULL, 'The server is full.')],
    ['ban', new LoginRefusedError(0, 'Account banned.', { hasNotice: true })],
    ['closed season', new ClosedSeasonError('This season is closed.')],
  ];

  for (const [label, err] of immediateErrors) {
    let calls = 0;
    const waited = [];
    await assert.rejects(
      () => connectWithRetry(async () => {
        calls++;
        throw err;
      }, {
        sleep: async (ms) => { waited.push(ms); },
      }),
      (caught) => caught === err,
      `${label}: must rethrow immediately`,
    );
    assert.equal(calls, 1, `${label}: must not retry`);
    assert.deepEqual(waited, [], `${label}: must not wait`);
  }
});
