import test from 'node:test';
import assert from 'node:assert/strict';
import net from 'node:net';
import {
  assertNoServerErrorsInLog,
  assertPartyExpGain,
  assertPortClosed,
  assertQ2BothRealmsReady,
  sampleHostProcessStats,
} from './release/q2-q3-helpers.mjs';

test('Q2 negative controls: fails when S9 stays off or orphan listener remains open', async () => {
  assert.throws(() => assertQ2BothRealmsReady('ready', 'off'), /expected both S6\.3 and S9/i);
  assert.doesNotThrow(() => assertQ2BothRealmsReady('ready', 'ready'));

  // Positive control: closed port passes.
  await assertPortClosed('127.0.0.1', 59997);

  // Negative control: listening orphan socket fails.
  const server = net.createServer();
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const { port } = server.address();
  try {
    await assert.rejects(() => assertPortClosed('127.0.0.1', port), /Orphan listener/);
  } finally {
    await new Promise((resolve) => server.close(resolve));
  }
});

test('Q3 negative controls: missing host PID fails closed, zero EXP gain fails, and [Error] log line fails', () => {
  assert.throws(() => sampleHostProcessStats(undefined), /HNMO_HOST_PID is required/);
  assert.throws(() => sampleHostProcessStats(''), /HNMO_HOST_PID is required/);
  assert.throws(() => sampleHostProcessStats('0'), /HNMO_HOST_PID is required/);

  assert.throws(() => assertPartyExpGain(100, 100), /EXP gain > 0/);
  assert.doesNotThrow(() => assertPartyExpGain(100, 125));

  assert.throws(() => assertNoServerErrorsInLog('2026-12-14 [Information] ok\n2026-12-14 [Error] boom'), /server \[Error\]/);
  assert.doesNotThrow(() => assertNoServerErrorsInLog('2026-12-14 [Information] ok'));
});
