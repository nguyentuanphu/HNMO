import assert from 'node:assert/strict';
import http from 'node:http';
import net from 'node:net';
import test from 'node:test';
import {
  assertBoundedRamGrowth,
  assertEnabledRealmsRunning,
  assertLoopbackHttpUrl,
  FOUR_REALMS,
  loopbackHubOrOff,
  parseExpectedRealms,
  probeConnectServerHello,
  runHttpEdgeBurst,
  runTcpChurnAndSlowlorisFlood,
} from './release/b9-b10-helpers.mjs';

test('i313 B9 helpers exercise real loopback TCP churn, PROXY flush, slowloris & hello probe cleanly', async () => {
  const accepted = [];
  const receivedChunks = [];
  let sendHello = false;
  const server = net.createServer((sock) => {
    accepted.push(sock);
    sock.on('data', (chunk) => {
      receivedChunks.push(chunk.toString('ascii'));
      if (sendHello) {
        sock.write(Buffer.from([0xC1, 0x04, 0x00, 0x01]));
      }
    });
    sock.on('error', () => {});
  });
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const { port } = server.address();

  try {
    const result = await runTcpChurnAndSlowlorisFlood({
      port,
      churnCount: 30,
      slowlorisCount: 4,
      slowlorisHoldMs: 50,
      churnProxyIp: '203.0.113.10',
      slowlorisProxyIp: '203.0.113.11',
      targetGamePort: 44405,
    });
    assert.equal(result.churnAccepted, 30);
    assert.equal(result.slowOpened, 4);
    const joined = receivedChunks.join('');
    assert.match(joined, /PROXY TCP4 203\.0\.113\.10 127\.0\.0\.1 32000 44405\r\n/);
    assert.match(joined, /PROXY TCP4 203\.0\.113\.11 /);

    sendHello = true;
    const hello = await probeConnectServerHello({
      port,
      bridgeProxyIp: '198.51.100.30',
      targetGamePort: 44405,
    });
    assert.deepEqual([...hello], [0xC1, 0x04, 0x00, 0x01]);
  } finally {
    for (const sock of accepted) sock.destroy();
    await new Promise((resolve) => server.close(resolve));
  }
});

test('i313 B9 HTTP edge burst classifies 200, 429, and otherStatus with zero 5xx', async () => {
  let hits = 0;
  const server = http.createServer((_req, res) => {
    hits++;
    const status = hits <= 5 ? 200 : hits <= 14 ? 429 : 404;
    res.writeHead(status, { 'Content-Type': 'application/json' });
    res.end('{}');
  });
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  const { port } = server.address();

  try {
    const counts = await runHttpEdgeBurst({
      url: `http://127.0.0.1:${port}/api/health`,
      burstCount: 15,
      concurrency: 1,
    });
    assert.equal(counts.ok2xx, 5);
    assert.equal(counts.limited429, 9);
    assert.equal(counts.otherStatus, 1);
    assert.equal(counts.server5xx, 0);
    assert.equal(counts.transportErr, 0);
  } finally {
    server.closeAllConnections?.();
    await new Promise((resolve) => server.close(resolve));
  }
});

test('i313 B10 realm summary, HNMO_REALMS parser & RAM growth helpers validate real realmStatuses schema', () => {
  assert.equal(Object.isFrozen(FOUR_REALMS), true);
  assert.deepEqual(parseExpectedRealms(undefined), []);
  assert.deepEqual(parseExpectedRealms(' s6, Arena '), ['s6', 'arena']);
  assert.throws(() => parseExpectedRealms('s6,typo'), /typo/);

  const summary = {
    realmStatuses: FOUR_REALMS.map((season) => ({ season, enabled: true, running: true })),
  };
  assert.deepEqual(assertEnabledRealmsRunning(summary, FOUR_REALMS), [...FOUR_REALMS]);
  assert.throws(
    () =>
      assertEnabledRealmsRunning(
        { realmStatuses: [{ season: 's6', enabled: true, running: false }] },
        ['s6'],
      ),
    /s6/,
  );
  assert.throws(() => assertEnabledRealmsRunning(summary, ['unknown']), /unknown/);

  assertBoundedRamGrowth(500, 560);
  assert.throws(() => assertBoundedRamGrowth(500, 750), /exceeding limit/);

  assert.equal(assertLoopbackHttpUrl('http://127.0.0.1:8081', 'BASE_URL'), 'http://127.0.0.1:8081/');
  assert.equal(assertLoopbackHttpUrl('http://localhost:8081', 'BASE_URL'), 'http://localhost:8081/');
  assert.equal(assertLoopbackHttpUrl('http://[::1]:8081', 'BASE_URL'), 'http://[::1]:8081/');
  assert.throws(() => assertLoopbackHttpUrl('https://prod.example.com', 'BASE_URL'), /non-loopback/);
  assert.throws(() => assertLoopbackHttpUrl('ftp://127.0.0.1:21', 'BASE_URL'), /Unsupported/);

  assert.equal(loopbackHubOrOff('http://127.0.0.1:9'), 'http://127.0.0.1:9/');
  for (const inherited of [undefined, '', 'off', 'https://hub.example.invalid', 'https://127.0.0.1.example.invalid']) {
    assert.equal(loopbackHubOrOff(inherited), 'off');
  }
});

test('i313 B9 helpers reject out-of-range TCP ports above 65535', async () => {
  await assert.rejects(() => runTcpChurnAndSlowlorisFlood({ port: 65536 }), /Invalid target TCP port/);
  await assert.rejects(() => probeConnectServerHello({ port: 70000 }), /Invalid target TCP port/);
});
