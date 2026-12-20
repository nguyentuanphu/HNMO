// i313 B9 & B10: -demo ONLY resilience & Hub-down soak across enabled realms (S6.3, S9, Arena, Classic 0.97d).
// Fail-closed: requires HNMO_HOST_PID and HNMO_LOG_DIR; never targets production.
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
  FOUR_REALMS,
  runHttpEdgeBurst,
  runTcpChurnAndSlowlorisFlood,
} from './b9-b10-helpers.mjs';

interface SoakWin extends Window {
  __game: {
    online: { say(text: string): void };
  };
}

test('i313 B9/B10: -demo survives TCP churn, slowloris & HTTP edge floods with Hub down without dropping live play', async ({ page, request }) => {
  const hostPid = process.env.HNMO_HOST_PID;
  const logDir = process.env.HNMO_LOG_DIR;
  if (!hostPid || !logDir) {
    throw new Error('HNMO_HOST_PID and HNMO_LOG_DIR are required to run i313 B9/B10 on an isolated -demo host.');
  }

  const baseUrl = process.env.BASE_URL ?? 'http://127.0.0.1:8081';
  const adminBaseUrl = process.env.ADMIN_BASE_URL ?? baseUrl;
  const expectedRealms = (process.env.HNMO_REALMS ?? '')
    .split(',')
    .map((s) => s.trim().toLowerCase())
    .filter((s) => FOUR_REALMS.includes(s));

  const logWatermarks = captureLogWatermarks(logDir);
  const ramBefore = sampleHostProcessStats(hostPid);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  const summaryRes = await request.get(`${adminBaseUrl}/api/control/host-window/summary`);
  expect(summaryRes.ok()).toBeTruthy();
  const activeRealms = assertEnabledRealmsRunning(await summaryRes.json(), expectedRealms);

  // Enter live world cleanly (must succeed even when HNMO_DEVELOPER_HUB is blackholed for B10).
  const account = process.env.HNMO_B9_ACCOUNT ?? 'test7';
  await page.goto(baseUrl, { waitUntil: 'domcontentloaded' });
  await enterWorld(page, account);
  await moveAndLand(page, 'lorencia');

  // B9.1: TCP churn + slowloris flood on ConnectServer bridge/direct port and active GameServer ports.
  const bridgeOffset = Number(process.env.HNMO_BRIDGE_PORT_OFFSET ?? '10000');
  const connectPort = Number(process.env.HNMO_CONNECT_PORT ?? '44405');
  const connectTarget = bridgeOffset > 0 ? connectPort + bridgeOffset : connectPort;
  const csFlood = await runTcpChurnAndSlowlorisFlood({
    port: connectTarget,
    churnCount: 250,
    slowlorisCount: 24,
    bridgeProxyIp: bridgeOffset > 0 ? '203.0.113.77' : null,
    targetGamePort: connectPort,
  });
  expect(csFlood.churnAccepted + csFlood.churnRejectedOrReset).toBe(250);

  // B9.2: HTTP edge burst against Web/Admin routes — zero 5xx responses permitted.
  const httpBurst = await runHttpEdgeBurst({
    url: `${adminBaseUrl}/api/control/host-window/summary`,
    burstCount: 80,
    concurrency: 16,
  });
  expect(httpBurst.server5xx).toBe(0);

  // Healthy active Playwright player continues walking & chatting cleanly after/during flood.
  await page.evaluate(() => {
    (window as unknown as SoakWin).__game.online.say('b9-b10-still-alive');
  });
  await expect.poll(() => chatText(page), { timeout: 15_000 }).toContain('b9-b10-still-alive');

  const summaryAfterRes = await request.get(`${adminBaseUrl}/api/control/host-window/summary`);
  expect(summaryAfterRes.ok()).toBeTruthy();
  assertEnabledRealmsRunning(await summaryAfterRes.json(), activeRealms);

  const ramAfter = sampleHostProcessStats(hostPid);
  assertBoundedRamGrowth(ramBefore.ramMb, ramAfter.ramMb);
  assertNoNewServerErrorsInLogDir(logDir, logWatermarks);
  await expectNoPageErrors(errors);
});
