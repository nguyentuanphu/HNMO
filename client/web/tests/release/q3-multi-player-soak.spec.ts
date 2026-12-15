// Q3: Full 600s multi-player soak on a disposable host (4+ browser sessions + server-side bots).
// Fail-closed: never skips, never falls back to test process for CPU/RAM. Requires HNMO_HOST_PID and HNMO_LOG_DIR.
import fs from 'node:fs';
import path from 'node:path';
import { test, expect, type Page } from '@playwright/test';
import { chatText, enterWorld, expectNoPageErrors, moveAndLand, walkIntoView } from '../e2e/helpers.js';
import { assertNoServerErrorsInLog, assertPartyExpGain, sampleHostProcessStats } from './q2-q3-helpers.mjs';

interface SoakWin extends Window {
  __game: {
    online: { say(text: string): void; characters: Map<number, { id: number; name: string; kind: string }> };
    party: { members: { name: string }[]; invite(target: unknown): void; leave(index: number): void };
    trade: { requestTrade(targetId: number): void; acceptTrade?(): void; confirmTrade?(): void; cancelTrade(): void };
    stats: { experience?: number };
  };
}

const SOAK_DURATION_MS = 600_000;
const accounts = (process.env.HNMO_Q3_ACCOUNTS ?? 'test7,test8,test9,test10').split(',').map((s) => s.trim());

test('Q3: 600s soak with 4+ browser sessions, bots, party EXP share, trade, chat, per-IP limit, host CPU/RAM, and 0 server errors', async ({ browser }) => {
  test.setTimeout(15 * 60_000);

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
    await expect.poll(() => pages[0].evaluate(() => (window as unknown as SoakWin).__game.party.members.length), { timeout: 30_000 }).toBe(2);

    // 3. Complete a trade between player 2 and player 3 and verify trade window closes cleanly.
    const p3Name = await pages[3].evaluate(() => document.querySelector('#heroName')?.textContent ?? '');
    await walkIntoView(pages[2], pages[3]);
    await pages[2].evaluate((name) => {
      const g = (window as unknown as SoakWin).__game;
      const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
      if (target) g.trade.requestTrade(target.id);
    }, p3Name);
    await pages[3].click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
    await expect(pages[2].locator('.rml-trade_window, #tradeWindow')).toBeVisible({ timeout: 30_000 });
    await pages[2].locator('.rml-trade_window .trade-confirm, #tradeConfirmButton').first().click();
    await pages[3].locator('.rml-trade_window .trade-confirm, #tradeConfirmButton').first().click();
    await expect(pages[2].locator('.rml-trade_window, #tradeWindow')).toHaveCount(0, { timeout: 30_000 });

    // 4. Chat check across players with unique token.
    const chatToken = `Q3-CHAT-${Date.now()}`;
    await pages[0].evaluate((msg) => (window as unknown as SoakWin).__game.online.say(msg), chatToken);
    await expect.poll(async () => (await chatText(pages[1])).includes(chatToken), { timeout: 30_000 }).toBe(true);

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
      await expect(excessPage.locator('#loginError, .login-error')).toContainText(/limit|per-IP|connection|giới hạn/i, { timeout: 30_000 });
    } finally {
      await excessCtx.close();
    }

    // 6. Full 600s soak loop sampling host CPU/RAM and /api/readiness.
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
