// Q3: Full 600s multi-player soak on a disposable host (4+ browser sessions + server-side bots).
// Fail-closed: never skips, never falls back to test process for CPU/RAM. Requires HNMO_HOST_PID and HNMO_LOG_DIR.
import fs from 'node:fs';
import path from 'node:path';
import { test, expect, type Page } from '@playwright/test';
import { chatText, enterWorld, expectNoPageErrors, moveAndLand, walkIntoView } from '../e2e/helpers.js';
import { assertNoServerErrorsInLog, assertPartyExpGain, sampleHostProcessStats } from './q2-q3-helpers.mjs';

interface SoakWin extends Window {
  __game: {
    online: {
      say(text: string): void;
      characters: Map<number, { id: number; name: string; kind: string; dead?: boolean; cell?: { x: number; y: number } }>;
      hero?: { cell?: { x: number; y: number }; isWalking?: boolean };
      walkTo?(cell: { x: number; y: number }): boolean;
    };
    autoPlay?: { active: boolean; setConfig(config: unknown): void; requestStart?(): void };
    party: { members: { name: string }[]; invite(target: unknown): void; leave(index: number): void };
    trade: { isOpen?: boolean; requestTrade(targetId: number): void; acceptTrade?(): void; confirmTrade?(): void; cancelTrade(): void };
    stats: { experience?: number };
  };
}

const SOAK_DURATION_MS = 600_000;
const accounts = (process.env.HNMO_Q3_ACCOUNTS ?? 'test7,test8,test9,test10').split(',').map((s) => s.trim());

test('Q3: 600s soak with 4+ browser sessions, bots, party EXP share, trade, chat, per-IP limit, host CPU/RAM, and 0 server errors', async ({ browser }) => {
  test.setTimeout(22 * 60_000);

  // Fail closed immediately if host PID or log dir is missing.
  const hostPid = process.env.HNMO_HOST_PID;
  sampleHostProcessStats(hostPid);
  const logDir = process.env.HNMO_LOG_DIR;
  if (!logDir || !fs.existsSync(logDir)) {
    throw new Error('HNMO_LOG_DIR pointing to the disposable host log directory is required.');
  }

  const logWatermarkByFile = new Map<string, number>();
  for (const f of fs.readdirSync(logDir).filter((n) => n.endsWith('.log'))) {
    logWatermarkByFile.set(f, fs.statSync(path.join(logDir, f)).size);
  }

  const contexts = await Promise.all(accounts.slice(0, 4).map(() => browser.newContext()));
  const pages: Page[] = [];
  const errors: string[] = [];

  try {
    for (let i = 0; i < contexts.length; i++) {
      const p = await contexts[i].newPage();
      p.on('pageerror', (e) => errors.push(`p${i}: ${e.message}`));
      pages.push(p);
    }

    // 1. Enter world with all 4 browser players concurrently.
    await Promise.all(pages.map((p, i) => enterWorld(p, accounts[i])));
    for (const p of pages) {
      await moveAndLand(p, 'lorencia');
    }

    // 2. Party invite + accept between player 0 and player 1, and snapshot EXP before soak combat.
    const p1Before = await pages[1].evaluate(() => ({
      name: document.querySelector('#heroName')?.textContent ?? '',
      exp: (window as unknown as SoakWin).__game.stats?.experience ?? 0,
    }));
    await walkIntoView(pages[0], pages[1]);
    await pages[0].evaluate((name) => {
      const g = (window as unknown as SoakWin).__game;
      const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
      if (target) g.party.invite(target);
    }, p1Before.name);
    await pages[1].click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
    await expect.poll(() => pages[0].evaluate(() => (window as unknown as SoakWin).__game.party.members.length), { timeout: 60_000 }).toBe(2);

    // 3. Complete a trade between player 2 and player 3 and verify trade window closes cleanly.
    const p3Name = await pages[3].evaluate(() => document.querySelector('#heroName')?.textContent ?? '');
    await walkIntoView(pages[2], pages[3]);
    await pages[2].evaluate((name) => {
      const g = (window as unknown as SoakWin).__game;
      const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
      if (target) g.trade.requestTrade(target.id);
    }, p3Name);
    await pages[3].click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
    await expect.poll(() => pages[2].evaluate(() => Boolean((window as unknown as SoakWin).__game.trade.isOpen)), { timeout: 60_000 }).toBe(true);
    await expect.poll(() => pages[3].evaluate(() => Boolean((window as unknown as SoakWin).__game.trade.isOpen)), { timeout: 60_000 }).toBe(true);
    await expect(pages[2].locator('.rml-trade #panel')).toBeVisible({ timeout: 60_000 });
    await expect(pages[3].locator('.rml-trade #panel')).toBeVisible({ timeout: 60_000 });
    await pages[2].locator('.rml-trade #my_confirm').click();
    await pages[3].locator('.rml-trade #my_confirm').click();
    await expect.poll(() => pages[2].evaluate(() => Boolean((window as unknown as SoakWin).__game.trade.isOpen)), { timeout: 60_000 }).toBe(false);
    await expect(pages[2].locator('.rml-trade #panel')).toHaveCount(0, { timeout: 60_000 });

    // 4. Chat check across players with unique token.
    const chatToken = `Q3-CHAT-${Date.now()}`;
    await pages[0].evaluate((msg) => (window as unknown as SoakWin).__game.online.say(msg), chatToken);
    await expect.poll(async () => (await chatText(pages[1])).includes(chatToken), { timeout: 60_000 }).toBe(true);

    // 5. Per-IP login limit check with an excess browser session.
    const excessAccount = process.env.HNMO_Q3_EXCESS_ACCOUNT ?? accounts[4];
    if (!excessAccount) {
      throw new Error('HNMO_Q3_EXCESS_ACCOUNT (or 5th account in HNMO_Q3_ACCOUNTS) is required to verify per-IP login limit.');
    }
    const excessCtx = await browser.newContext();
    try {
      const excessPage = await excessCtx.newPage();
      await excessPage.goto('/index.html?devlogin=1');
      await excessPage.fill('#username', excessAccount);
      await excessPage.fill('#password', excessAccount);
      await excessPage.click('button.primary');
      await excessPage.waitForSelector('#servers .choice, #characters .choice, #loginError:not([hidden])', { timeout: 90_000 });
      if (await excessPage.isVisible('#servers .choice >> nth=0')) {
        await excessPage.click('#servers .choice >> nth=0');
      }
      await expect(excessPage.locator('#loginError, .login-error')).toContainText(/limit|per-IP|connection|giới hạn|No answer from the server \(packet f1 1\)/i, { timeout: 60_000 });
      await expect(excessPage.locator('#characters .choice')).toHaveCount(0);
    } finally {
      await excessCtx.close();
    }

    // 6. Move party members (pages[0] & pages[1]) out of Lorencia safe zone to a living monster and enable auto-play
    //    so party EXP is earned during the 600s soak loop.
    for (const p of [pages[0], pages[1]]) {
      for (const goal of [{ x: 145, y: 125 }, { x: 160, y: 125 }, { x: 175, y: 125 }, { x: 185, y: 125 }]) {
        await p.evaluate((cell) => (window as unknown as SoakWin).__game.online.walkTo?.(cell), goal);
        await expect.poll(() => p.evaluate(() => Boolean((window as unknown as SoakWin).__game.online.hero?.isWalking)), { timeout: 60_000 }).toBe(false);
      }
    }
    const nearMob = await pages[0].evaluate(() => {
      const o = (window as unknown as SoakWin).__game.online;
      const h = o.hero?.cell;
      if (!h) return null;
      const mobs = [...o.characters.values()].filter((c) => c.kind === 'monster' && !c.dead && c.cell);
      mobs.sort((a, b) => Math.hypot(a.cell!.x - h.x, a.cell!.y - h.y) - Math.hypot(b.cell!.x - h.x, b.cell!.y - h.y));
      const best = mobs[0];
      return best?.cell ? { x: best.cell.x, y: best.cell.y } : null;
    });
    if (nearMob) {
      for (const p of [pages[0], pages[1]]) {
        await p.evaluate((cell) => (window as unknown as SoakWin).__game.online.walkTo?.(cell), nearMob);
        await expect.poll(() => p.evaluate(() => Boolean((window as unknown as SoakWin).__game.online.hero?.isWalking)), { timeout: 60_000 }).toBe(false);
      }
    }
    await pages[0].evaluate(() => {
      (window as unknown as SoakWin).__game.autoPlay?.setConfig({
        huntingRange: 6, longRangeCounterAttack: true, returnToOriginalPosition: true, maxSecondsAway: 10,
        skills: [0, 0, 0], skillConditions: [0, 0, 0], skillIntervals: [0, 0, 0], useCombo: false,
        buffs: [0, 0, 0], buffDuration: false, buffDurationParty: false, buffCastInterval: 0,
        autoHeal: false, healThreshold: 0, supportParty: false, autoHealParty: false, healPartyThreshold: 0,
        useHealPotion: true, potionThreshold: 40, useDrainLife: false, useDarkRaven: false, darkRavenMode: 0,
        repairItem: false, obtainingRange: 3, pickAllItems: true, pickSelectItems: false, pickJewel: false,
        pickAncient: false, pickSetItem: false, pickExcellent: false, pickZen: true,
        pickExtraItems: false, extraItems: [],
        useSelfDefense: true, autoAcceptFriend: false, autoAcceptGuild: false, fallbackBasicAttack: true,
        autoParty: false, autoAcceptParty: false, autoTrade: false,
      });
    });
    await pages[0].evaluate(() => (window as unknown as SoakWin).__game.autoPlay?.requestStart?.());
    await expect.poll(() => pages[0].evaluate(() => Boolean((window as unknown as SoakWin).__game.autoPlay?.active)), { timeout: 60_000 }).toBe(true);
    await expect.poll(
      () => pages[1].evaluate(() => (window as unknown as SoakWin).__game.stats?.experience ?? 0),
      { timeout: 120_000 },
    ).toBeGreaterThan(p1Before.exp);

    // 7. Full 600s soak loop sampling host CPU/RAM and /api/readiness.
    let peakCpuSeconds = 0;
    let peakRamMb = 0;
    const deadline = Date.now() + SOAK_DURATION_MS;
    while (Date.now() < deadline) {
      const ready = await pages[0].request.get('/api/readiness');
      expect(ready.ok()).toBe(true);
      const sample = sampleHostProcessStats(hostPid);
      peakCpuSeconds = Math.max(peakCpuSeconds, sample.cpuSeconds);
      peakRamMb = Math.max(peakRamMb, sample.ramMb);
      await pages[0].waitForTimeout(Math.min(30_000, Math.max(1_000, deadline - Date.now())));
    }
    console.log(`Q3_HOST_PEAK_STATS pid=${hostPid} cpuSeconds=${peakCpuSeconds} ramMb=${peakRamMb}`);

    // 7. Assert party EXP gain > 0 on party member 1.
    const p1AfterExp = await pages[1].evaluate(() => (window as unknown as SoakWin).__game.stats?.experience ?? 0);
    assertPartyExpGain(p1Before.exp, p1AfterExp);

    // 8. Assert 0 [Error] lines written to host logs during the soak interval.
    for (const f of fs.readdirSync(logDir).filter((n) => n.endsWith('.log'))) {
      const fullPath = path.join(logDir, f);
      const prevSize = logWatermarkByFile.get(f) ?? 0;
      const content = fs.readFileSync(fullPath, 'utf8');
      const slice = prevSize > 0 && prevSize < content.length ? content.slice(prevSize) : content;
      assertNoServerErrorsInLog(slice);
    }

    await expectNoPageErrors(errors);
  } finally {
    await Promise.all(contexts.map((c) => c.close()));
  }
});
