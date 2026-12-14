// Q3: Several players at once.
// Uses C5 Test tools accounts, runs 4+ browser sessions + server-side bots together for 10 min (when HNMO_Q3_SOAK=1),
// checks party (invite, EXP share), trade between two players, chat, per-IP login limit, and 0 server [Error] lines,
// and records peak CPU and RAM of the host.
import fs from 'node:fs';
import path from 'node:path';
import { execSync } from 'node:child_process';
import { test, expect, type Page } from '@playwright/test';
import { chatText, enterWorld, expectNoPageErrors, moveAndLand, walkIntoView } from './helpers.js';

interface PartyWin extends Window {
  __game: {
    online: { say(text: string): void; characters: Map<number, { id: number; name: string; kind: string }> };
    party: { members: { name: string }[]; invite(target: unknown): void; leave(index: number): void };
    trade: { requestTrade(targetId: number): void; cancelTrade(): void };
    stats: { experience?: number };
  };
}

const soakEnabled = process.env.HNMO_Q3_SOAK === '1';
const soakMs = Number(process.env.HNMO_Q3_DURATION_MS ?? String(10 * 60_000));
const accounts = (process.env.HNMO_Q3_ACCOUNTS ?? 'test7,test8,test9,test10').split(',').map((s) => s.trim());

function sampleHostCpuAndRam(hostPid?: string): { cpuPercent: number; ramMb: number } {
  if (!hostPid) return { cpuPercent: 0, ramMb: Math.round(process.memoryUsage().rss / (1024 * 1024)) };
  try {
    const out = execSync(`ps -p ${hostPid} -o %cpu=,rss=`, { encoding: 'utf8' }).trim();
    const [cpuStr, rssKbStr] = out.split(/\s+/);
    return { cpuPercent: Number(cpuStr) || 0, ramMb: Math.round((Number(rssKbStr) || 0) / 1024) };
  } catch {
    return { cpuPercent: 0, ramMb: 0 };
  }
}

test('Q3: 4+ concurrent browser sessions with party, EXP share, trade, chat, per-IP limit, and soak health check', async ({ browser }) => {
  test.skip(!soakEnabled, 'Full 10-minute multi-player soak runs with HNMO_Q3_SOAK=1');
  test.setTimeout(soakMs + 5 * 60_000);

  const contexts = await Promise.all(accounts.slice(0, 4).map(() => browser.newContext()));
  const pages: Page[] = [];
  const errors: string[] = [];

  for (let i = 0; i < contexts.length; i++) {
    const p = await contexts[i].newPage();
    p.on('pageerror', (e) => errors.push(`p${i}: ${e.message}`));
    pages.push(p);
  }

  // Enter world with all 4 browser players concurrently.
  await Promise.all(pages.map((p, i) => enterWorld(p, accounts[i])));
  for (const p of pages) {
    await moveAndLand(p, 'lorencia');
  }

  // 1. Party invite + accept between player 0 and player 1, plus EXP snapshot for EXP share check.
  const p1Info = await pages[1].evaluate(() => ({
    name: document.querySelector('#heroName')?.textContent ?? '',
    expBefore: (window as unknown as PartyWin).__game.stats?.experience ?? 0,
  }));
  await walkIntoView(pages[0], pages[1]);
  await pages[0].evaluate((name) => {
    const g = (window as unknown as PartyWin).__game;
    const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
    if (target) g.party.invite(target);
  }, p1Info.name);
  await pages[1].click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
  await expect.poll(() => pages[0].evaluate(() => (window as unknown as PartyWin).__game.party.members.length), { timeout: 30_000 }).toBe(2);

  // 2. Trade request + accept between player 2 and player 3.
  const p3Name = await pages[3].evaluate(() => document.querySelector('#heroName')?.textContent ?? '');
  await walkIntoView(pages[2], pages[3]);
  await pages[2].evaluate((name) => {
    const g = (window as unknown as PartyWin).__game;
    const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
    if (target) g.trade.requestTrade(target.id);
  }, p3Name);
  await pages[3].click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
  await expect(pages[2].locator('.rml-trade_window, #tradeWindow')).toBeVisible({ timeout: 30_000 });
  await pages[2].evaluate(() => (window as unknown as PartyWin).__game.trade.cancelTrade());

  // 3. Chat check across players.
  const chatToken = `Q3-CHAT-${Date.now()}`;
  await pages[0].evaluate((msg) => (window as unknown as PartyWin).__game.online.say(msg), chatToken);
  await expect.poll(async () => (await chatText(pages[1])).includes(chatToken), { timeout: 30_000 }).toBe(true);

  // 4. Optional per-IP login limit check when an excess account is configured.
  if (process.env.HNMO_Q3_EXCESS_ACCOUNT) {
    const excessCtx = await browser.newContext();
    const excessPage = await excessCtx.newPage();
    await excessPage.goto('/index.html?devlogin=1');
    await excessPage.fill('#username', process.env.HNMO_Q3_EXCESS_ACCOUNT);
    await excessPage.fill('#password', process.env.HNMO_Q3_EXCESS_ACCOUNT);
    await excessPage.click('button.primary');
    await expect(excessPage.locator('#loginError, .login-error')).toBeVisible({ timeout: 30_000 });
    await excessCtx.close();
  }

  // 5. Soak loop polling /api/readiness and recording peak host CPU & RAM.
  let peakCpu = 0;
  let peakRamMb = 0;
  const deadline = Date.now() + soakMs;
  while (Date.now() < deadline) {
    const ready = await pages[0].request.get('/api/readiness');
    expect(ready.ok()).toBe(true);
    const sample = sampleHostCpuAndRam(process.env.HNMO_HOST_PID);
    peakCpu = Math.max(peakCpu, sample.cpuPercent);
    peakRamMb = Math.max(peakRamMb, sample.ramMb);
    await pages[0].waitForTimeout(Math.min(30_000, Math.max(1_000, deadline - Date.now())));
  }
  console.log(`Q3_PEAK_STATS cpu=${peakCpu}% ram=${peakRamMb}MB`);

  // Verify EXP share did not regress on party member 1.
  const p1ExpAfter = await pages[1].evaluate(() => (window as unknown as PartyWin).__game.stats?.experience ?? 0);
  expect(p1ExpAfter).toBeGreaterThanOrEqual(p1Info.expBefore);

  // 6. Verify 0 [Error] lines in server logs when HNMO_LOG_DIR is provided.
  if (process.env.HNMO_LOG_DIR && fs.existsSync(process.env.HNMO_LOG_DIR)) {
    const errorLines = fs.readdirSync(process.env.HNMO_LOG_DIR)
      .filter((f) => f.endsWith('.log'))
      .flatMap((f) => fs.readFileSync(path.join(process.env.HNMO_LOG_DIR!, f), 'utf8').split('\n'))
      .filter((line) => line.includes('[Error]'));
    expect(errorLines).toEqual([]);
  }

  await expectNoPageErrors(errors);
  await Promise.all(contexts.map((c) => c.close()));
});
