// i242: BotFeaturePlugIn + live human multi-client soak harness.
// Fail-closed: requires isolated demo mode, HNMO_HOST_PID, and HNMO_LOG_DIR (matches Q3 pattern).
import fs from 'node:fs';
import path from 'node:path';
import { expect } from '@playwright/test';
import { expectNoPageErrors, walkIntoView } from '../e2e/helpers.js';
import {
  bagSnapshot,
  configureBotsForTest,
  enterSeasonAccount,
  moveAndSettle,
  restoreBagExtras,
  walkOutLorenciaEastGate,
  walkTowardCell,
  type BagSnapshotItem,
  type LiveCell,
  type LiveGameWindow,
} from '../e2e/liveHelpers.js';
import { openAdmin, requireIsolatedDemo, test, withAdminPage } from '../e2e/server-config-fixture.js';
import { assertNoServerErrorsInLog, sampleHostProcessStats } from './q2-q3-helpers.mjs';

interface SoakAutoPlayWindow extends LiveGameWindow {
  __game: LiveGameWindow['__game'] & {
    autoPlay?: {
      active: boolean;
      setConfig(config: {
        huntingRange: number;
        longRangeCounterAttack: boolean;
        returnToOriginalPosition: boolean;
        maxSecondsAway: number;
        skills: [number, number, number];
        skillConditions: [number, number, number];
        skillIntervals: [number, number, number];
        useCombo: boolean;
        buffs: [number, number, number];
        buffDuration: boolean;
        buffDurationParty: boolean;
        buffCastInterval: number;
        autoHeal: boolean;
        healThreshold: number;
        supportParty: boolean;
        autoHealParty: boolean;
        healPartyThreshold: number;
        useHealPotion: boolean;
        potionThreshold: number;
        useDrainLife: boolean;
        useDarkRaven: boolean;
        darkRavenMode: number;
        repairItem: boolean;
        obtainingRange: number;
        pickAllItems: boolean;
        pickSelectItems: boolean;
        pickJewel: boolean;
        pickZen: boolean;
        pickAncient: boolean;
        pickExcellent: boolean;
        pickExtraItems: boolean;
        extraItems: string[];
        useSelfDefense: boolean;
        autoAcceptFriend: boolean;
        autoAcceptGuild: boolean;
        fallbackBasicAttack: boolean;
      }): void;
      requestStart?(): void;
    };
  };
}

const DEFAULT_SOAK_MS = 30 * 60_000;
const BOT_SOAK_DURATION_MS = Math.max(10_000, Number(process.env.BOT_SOAK_DURATION_MS ?? String(DEFAULT_SOAK_MS)));
const SAMPLE_INTERVAL_MS = Math.max(5_000, Number(process.env.BOT_SOAK_SAMPLE_INTERVAL_MS ?? '30000'));
const BOT_ACCOUNTS = Math.max(1, Number(process.env.BOT_SOAK_ACCOUNTS ?? '4'));
const MAX_RAM_GROWTH_MB = Math.max(64, Number(process.env.BOT_SOAK_MAX_RAM_GROWTH_MB ?? '512'));

function assertNoFatalOrErrorLines(logSlice: string): void {
  assertNoServerErrorsInLog(logSlice);
  const fatals = logSlice.split(/\r?\n/).filter((line) => line.includes('[Fatal]'));
  if (fatals.length > 0) {
    throw new Error(`Found ${fatals.length} server [Fatal] line(s), first: ${fatals[0]}`);
  }
}

test('i242: BotFeaturePlugIn bots + human clients soak with bounded RSS, zero public leaks, and zero server errors', async ({ browser, serverConfig }) => {
  test.setTimeout(BOT_SOAK_DURATION_MS + 10 * 60_000);
  requireIsolatedDemo();

  const hostPid = process.env.HNMO_HOST_PID;
  const initialStats = sampleHostProcessStats(hostPid);
  const logDir = process.env.HNMO_LOG_DIR;
  if (!logDir || !fs.existsSync(logDir)) {
    throw new Error('HNMO_LOG_DIR pointing to the disposable host log directory is required.');
  }

  const logWatermark = new Map<string, number>();
  for (const name of fs.readdirSync(logDir).filter((f) => f.endsWith('.log'))) {
    logWatermark.set(name, fs.statSync(path.join(logDir, name)).size);
  }

  await configureBotsForTest(browser, serverConfig, {
    accounts: BOT_ACCOUNTS,
    charsPerAccount: 2,
    includeBotsInLoadIndicators: false,
  });

  const ctxA = await browser.newContext();
  const ctxB = await browser.newContext();
  const pageA = await ctxA.newPage();
  const pageB = await ctxB.newPage();
  const errors: string[] = [];
  pageA.on('pageerror', (e) => errors.push(`humanA: ${e.message}`));
  pageB.on('pageerror', (e) => errors.push(`humanB: ${e.message}`));

  let bagA0: BagSnapshotItem[] = [];
  let bagB0: BagSnapshotItem[] = [];

  try {
    // 1. Wait for BotFeaturePlugIn to spawn live bot accounts on the server before checking public endpoints.
    await expect.poll(async () => {
      return await withAdminPage(browser, async (admin) => {
        await openAdmin(admin, '/bots', '#bots-monitor');
        const rows = await admin.locator('#bots-monitor tbody tr td:nth-child(2)').allTextContents();
        return rows.map((s) => s.trim()).filter(Boolean).length;
      });
    }, { timeout: 120_000, intervals: [2_000, 5_000] }).toBeGreaterThan(0);

    // 2. Connect 2 real human players alongside the active bot population.
    await enterSeasonAccount(pageA, 'test2', 0);
    await enterSeasonAccount(pageB, 'test3', 0);
    bagA0 = await bagSnapshot(pageA);
    bagB0 = await bagSnapshot(pageB);

    await moveAndSettle(pageA, 'lorencia');
    await moveAndSettle(pageB, 'lorencia');

    const humanBeforeA = await pageA.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return { exp: g.stats?.experience ?? 0, level: g.stats?.level ?? 0, name: g.online.hero.name };
    });

    // Walk human players to Lorencia East Gate hunting ground, position near a live monster, and start AutoPlay.
    await walkOutLorenciaEastGate(pageA);
    await walkOutLorenciaEastGate(pageB);

    const huntWaypoints: readonly LiveCell[] = [
      { x: 192, y: 129 },
      { x: 202, y: 138 },
      { x: 196, y: 155 },
      { x: 208, y: 118 },
      { x: 189, y: 105 },
    ];
    let targetMonsterCell: LiveCell | null = null;
    for (const wp of huntWaypoints) {
      await walkTowardCell(pageA, wp, 4, 30_000);
      targetMonsterCell = await pageA.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        const hero = g.online.hero.cell;
        const monsters = [...g.online.characters.values()]
          .filter((c) => !c.dead && c.kind === 'monster')
          .sort((a, b) => Math.hypot(a.cell.x - hero.x, a.cell.y - hero.y) - Math.hypot(b.cell.x - hero.x, b.cell.y - hero.y));
        return monsters[0] ? { x: monsters[0].cell.x, y: monsters[0].cell.y } : null;
      });
      if (targetMonsterCell) break;
    }
    if (targetMonsterCell) {
      await walkTowardCell(pageA, targetMonsterCell, 4, 30_000);
    }
    await walkIntoView(pageA, pageB);

    for (const p of [pageA, pageB]) {
      await p.evaluate(() => {
        const g = (window as unknown as SoakAutoPlayWindow).__game;
        g.autoPlay?.setConfig({
          huntingRange: 12,
          longRangeCounterAttack: true,
          returnToOriginalPosition: true,
          maxSecondsAway: 10,
          skills: [0, 0, 0],
          skillConditions: [0, 0, 0],
          skillIntervals: [0, 0, 0],
          useCombo: false,
          buffs: [0, 0, 0],
          buffDuration: false,
          buffDurationParty: false,
          buffCastInterval: 0,
          autoHeal: false,
          healThreshold: 0,
          supportParty: false,
          autoHealParty: false,
          healPartyThreshold: 0,
          useHealPotion: true,
          potionThreshold: 50,
          useDrainLife: false,
          useDarkRaven: false,
          darkRavenMode: 0,
          repairItem: false,
          obtainingRange: 3,
          pickAllItems: true,
          pickSelectItems: false,
          pickJewel: true,
          pickZen: true,
          pickAncient: true,
          pickExcellent: true,
          pickExtraItems: false,
          extraItems: [],
          useSelfDefense: true,
          autoAcceptFriend: false,
          autoAcceptGuild: false,
          fallbackBasicAttack: true,
        });
        g.autoPlay?.requestStart?.();
      });
    }

    await expect.poll(() => pageA.evaluate(() => Boolean((window as unknown as SoakAutoPlayWindow).__game.autoPlay?.active)), { timeout: 45_000 })
      .toBe(true);
    await expect.poll(() => pageB.evaluate(() => Boolean((window as unknown as SoakAutoPlayWindow).__game.autoPlay?.active)), { timeout: 45_000 })
      .toBe(true);

    // 3. Collect spawned bot character names once more from AdminPanel to verify 0 leaks in public endpoints.
    const trackedBotNames = await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, '/bots', '#bots-monitor');
      const rows = await admin.locator('#bots-monitor tbody tr td:nth-child(2)').allTextContents();
      return rows.map((s) => s.trim().toLowerCase()).filter(Boolean);
    });
    expect(trackedBotNames.length).toBeGreaterThan(0);

    // 4. Soak loop sampling host RAM growth, public API bot privacy, and readiness.
    let peakRamMb = initialStats.ramMb;
    const deadline = Date.now() + BOT_SOAK_DURATION_MS;
    while (Date.now() < deadline) {
      const ready = await pageA.request.get('/api/readiness');
      expect(ready.ok(), '/api/readiness must stay healthy during bot soak').toBe(true);

      // Verify IncludeBotsInLoadIndicators=false and always-on bot privacy leak zero bots.
      const siteDataRes = await pageA.request.get('/website/data');
      expect(siteDataRes.ok()).toBe(true);
      const siteData = (await siteDataRes.json()) as { servers?: { players?: number }[] };
      const reportedPlayers = (siteData.servers ?? []).reduce((sum, s) => sum + (s.players ?? 0), 0);
      expect(reportedPlayers, 'public server load indicator must exclude bots when IncludeBotsInLoadIndicators=false').toBeLessThanOrEqual(4);

      const detailsRes = await pageA.request.get('/website/details');
      if (detailsRes.ok()) {
        const detailsJson = JSON.stringify(await detailsRes.json()).toLowerCase();
        for (const botName of trackedBotNames) {
          expect(detailsJson.includes(`"${botName}"`), `bot "${botName}" leaked into /website/details rankings`).toBe(false);
        }
      }

      const trackerRes = await pageA.request.get('/website/tracker');
      if (trackerRes.ok()) {
        const trackerJson = JSON.stringify(await trackerRes.json()).toLowerCase();
        for (const botName of trackedBotNames) {
          expect(trackerJson.includes(`"${botName}"`), `bot "${botName}" leaked into /website/tracker feed`).toBe(false);
        }
      }

      const sample = sampleHostProcessStats(hostPid);
      peakRamMb = Math.max(peakRamMb, sample.ramMb);
      expect(
        sample.ramMb - initialStats.ramMb,
        `Host RSS growth exceeded ${MAX_RAM_GROWTH_MB} MB (${initialStats.ramMb} -> ${sample.ramMb})`,
      ).toBeLessThanOrEqual(MAX_RAM_GROWTH_MB);

      await pageA.waitForTimeout(Math.min(SAMPLE_INTERVAL_MS, Math.max(1_000, deadline - Date.now())));
    }

    // 5. Verify human hunt yielded real EXP / level progression alongside active bots.
    const humanAfterA = await pageA.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return { exp: g.stats?.experience ?? 0, level: g.stats?.level ?? 0 };
    });
    expect(
      humanAfterA.exp > humanBeforeA.exp || humanAfterA.level > humanBeforeA.level,
      'human hunter must earn real EXP while BotFeaturePlugIn bots run concurrently',
    ).toBe(true);

    // 6. Verify 0 [Error] / [Fatal] log entries during the entire soak window.
    for (const fileName of fs.readdirSync(logDir).filter((f) => f.endsWith('.log'))) {
      const prevSize = logWatermark.get(fileName) ?? 0;
      const content = fs.readFileSync(path.join(logDir, fileName), 'utf8');
      const slice = prevSize > 0 && prevSize < content.length ? content.slice(prevSize) : content;
      assertNoFatalOrErrorLines(slice);
    }

    console.log(`I242_BOT_SOAK_OK bots=${trackedBotNames.length} initialRamMb=${initialStats.ramMb} peakRamMb=${peakRamMb}`);
    await expectNoPageErrors(errors);
  } finally {
    await moveAndSettle(pageA, 'lorencia').catch(() => undefined);
    await moveAndSettle(pageB, 'lorencia').catch(() => undefined);
    if (bagA0.length) await restoreBagExtras(pageA, bagA0).catch(() => undefined);
    if (bagB0.length) await restoreBagExtras(pageB, bagB0).catch(() => undefined);
    await ctxA.close();
    await ctxB.close();
  }
});
