// i313 B9 & B10: -demo ONLY resilience soak across enabled realms (S6.3, S9, Arena, Classic 0.97d).
// Fail-closed: requires HNMO_HOST_PID, HNMO_LOG_DIR, and HNMO_HOST_TOKEN; never targets production (loopback-only).
// Scope: Exercises B9 TCP churn/slowloris/HTTP edge resilience against a live -demo host. For B10 coverage, the caller
// must launch the isolated -demo host with HNMO_DEVELOPER_HUB blackholed (if HNMO_DEVELOPER_HUB is also exported to
// this runner, it is guarded to loopback-only; otherwise B10 policy/login resilience is covered by I313B9B10ResilienceTests).
import { test, expect } from '@playwright/test';
import { chatText, enterWorld, expectNoPageErrors, moveAndLand } from '../e2e/helpers.js';
import {
  assertNoNewServerErrorsInLogDir,
  captureLogWatermarks,
  sampleHostProcessStats,
} from './q2-q3-helpers.mjs';
import {
  assertBoundedRamGrowth,
  assertEnabledRealmsRunning,
  assertLoopbackHttpUrl,
  parseExpectedRealms,
  probeConnectServerHello,
  runHttpEdgeBurst,
  runTcpChurnAndSlowlorisFlood,
} from './b9-b10-helpers.mjs';

interface SoakWin extends Window {
  __game: {
    online: { say(text: string): void };
  };
}

test('i313 B9/B10: -demo survives TCP churn, slowloris & HTTP edge floods without dropping live play', async ({ page, request }) => {
  const hostPid = process.env.HNMO_HOST_PID;
  const logDir = process.env.HNMO_LOG_DIR;
  const hostToken = process.env.HNMO_HOST_TOKEN;
  if (!hostPid || !logDir || !hostToken) {
    throw new Error('HNMO_HOST_PID, HNMO_LOG_DIR, and HNMO_HOST_TOKEN are required to run i313 B9/B10 on an isolated -demo host.');
  }

  const baseUrl = assertLoopbackHttpUrl(process.env.BASE_URL ?? 'http://127.0.0.1:8081', 'BASE_URL').replace(/\/$/, '');
  const adminBaseUrl = assertLoopbackHttpUrl(process.env.ADMIN_BASE_URL ?? baseUrl, 'ADMIN_BASE_URL').replace(/\/$/, '');
  if (process.env.HNMO_DEVELOPER_HUB && process.env.HNMO_DEVELOPER_HUB !== 'off') {
    assertLoopbackHttpUrl(process.env.HNMO_DEVELOPER_HUB, 'HNMO_DEVELOPER_HUB');
  }
  const expectedRealms = parseExpectedRealms(process.env.HNMO_REALMS);

  const bridgeOffsetRaw = process.env.HNMO_BRIDGE_PORT_OFFSET ?? '10000';
  const connectPortRaw = process.env.HNMO_CONNECT_PORT ?? '44405';
  const bridgeOffset = Number(bridgeOffsetRaw);
  const connectPort = Number(connectPortRaw);
  if (!Number.isFinite(bridgeOffset) || !Number.isInteger(bridgeOffset) || bridgeOffset < 0 || bridgeOffset > 65535) {
    throw new Error(`Invalid HNMO_BRIDGE_PORT_OFFSET: ${bridgeOffsetRaw}`);
  }
  if (!Number.isFinite(connectPort) || !Number.isInteger(connectPort) || connectPort <= 0 || connectPort > 65535) {
    throw new Error(`Invalid HNMO_CONNECT_PORT: ${connectPortRaw}`);
  }
  const connectTarget = bridgeOffset > 0 ? connectPort + bridgeOffset : connectPort;
  if (connectTarget <= 0 || connectTarget > 65535) {
    throw new Error(`Invalid ConnectServer target port (${connectPort} + ${bridgeOffset} = ${connectTarget}): must be in 1..65535.`);
  }

  const hostAuthHeaders = { 'X-HNMO-Host-Token': hostToken };
  const logWatermarks = captureLogWatermarks(logDir);
  const ramBefore = sampleHostProcessStats(hostPid);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  // Verify unauthenticated access to host-window summary fails closed with 403.
  const unauthRes = await request.get(`${adminBaseUrl}/api/control/host-window/summary`);
  expect(unauthRes.status()).toBe(403);

  const summaryRes = await request.get(`${adminBaseUrl}/api/control/host-window/summary`, {
    headers: hostAuthHeaders,
  });
  expect(summaryRes.ok()).toBeTruthy();
  const activeRealms = assertEnabledRealmsRunning(await summaryRes.json(), expectedRealms);

  // Enter live world on the target -demo server (caller sets HNMO_DEVELOPER_HUB to blackhole for B10).
  const account = process.env.HNMO_B9_ACCOUNT ?? 'test7';
  await page.goto(baseUrl, { waitUntil: 'domcontentloaded' });
  await enterWorld(page, account);
  await moveAndLand(page, 'lorencia');

  // B9.1: TCP churn + slowloris flood on the ConnectServer bridge/direct port.
  // Use distinct attacker IPs so churn bucket exhaustion does not drop slowloris sockets before they test half-open holding,
  // and hold past the 5 s ProxyHeader.RequiredDeadline to exercise slowloris eviction.
  const csFlood = await runTcpChurnAndSlowlorisFlood({
    port: connectTarget,
    churnCount: 250,
    slowlorisCount: 24,
    slowlorisHoldMs: 5500,
    churnProxyIp: bridgeOffset > 0 ? '203.0.113.77' : null,
    slowlorisProxyIp: bridgeOffset > 0 ? '203.0.113.78' : null,
    targetGamePort: connectPort,
  });
  expect(csFlood.churnAccepted).toBeGreaterThan(0);
  expect(csFlood.slowOpened).toBeGreaterThan(0);

  // Clean unaffected client IP must still receive the 4-byte ConnectServer hello after the flood.
  const hello = await probeConnectServerHello({
    port: connectTarget,
    bridgeProxyIp: bridgeOffset > 0 ? '198.51.100.30' : null,
    targetGamePort: connectPort,
  });
  expect([...hello]).toEqual([0xC1, 0x04, 0x00, 0x01]);

  // B9.2: HTTP edge burst against /game-name.json (rate-limited with "website-read" in client/web/bridge/Program.cs;
  // ControlEndpoints.cs /api/control/host-window/summary has no rate-limiter policy). On loopback, BridgeRateLimiter
  // applies LoopbackLimitPerMinute=3000 so an 80-request burst exercises the rate-limiter middleware without tripping 429.
  const httpBurst = await runHttpEdgeBurst({
    url: `${baseUrl}/game-name.json`,
    burstCount: 80,
    concurrency: 16,
  });
  expect(httpBurst.ok2xx).toBeGreaterThan(0);
  expect(httpBurst.auth401or403).toBe(0);
  expect(httpBurst.otherStatus).toBe(0);
  expect(httpBurst.server5xx).toBe(0);
  expect(httpBurst.transportErr).toBe(0);
  expect(httpBurst.ok2xx + httpBurst.auth401or403 + httpBurst.limited429 + httpBurst.otherStatus).toBe(80);

  // Healthy active Playwright player continues chatting cleanly after the flood.
  await page.evaluate(() => {
    (window as unknown as SoakWin).__game.online.say('b9-b10-still-alive');
  });
  await expect.poll(() => chatText(page), { timeout: 15_000 }).toContain('b9-b10-still-alive');

  const summaryAfterRes = await request.get(`${adminBaseUrl}/api/control/host-window/summary`, {
    headers: hostAuthHeaders,
  });
  expect(summaryAfterRes.ok()).toBeTruthy();
  assertEnabledRealmsRunning(await summaryAfterRes.json(), activeRealms);

  const ramAfter = sampleHostProcessStats(hostPid);
  assertBoundedRamGrowth(ramBefore.ramMb, ramAfter.ramMb);
  assertNoNewServerErrorsInLogDir(logDir, logWatermarks);
  await expectNoPageErrors(errors);
});
