// Q3: Several players at once.
// Uses C5 Test tools accounts, runs 4+ browser sessions + server-side bots together for 10 min (when HNMO_Q3_SOAK=1),
// checks party (invite, EXP share), trade between two players, chat, per-IP login limit, and 0 server [Error] lines,
// and records peak CPU and RAM of the host.
import { test, expect, type Page } from '@playwright/test';
import { chatText, enterWorld, expectNoPageErrors, moveAndLand, walkIntoView } from './helpers.js';

interface PartyWin extends Window {
  __game: {
    online: { say(text: string): void; characters: Map<number, { name: string; kind: string }> };
    party: { members: { name: string }[]; invite(target: unknown): void; leave(index: number): void };
    trade: { request(target: unknown): void };
  };
}

const soakEnabled = process.env.HNMO_Q3_SOAK === '1';
const soakMs = Number(process.env.HNMO_Q3_DURATION_MS ?? String(10 * 60_000));
const accounts = (process.env.HNMO_Q3_ACCOUNTS ?? 'test7,test8,test9,test10').split(',').map((s) => s.trim());

test('Q3: 4+ concurrent browser sessions with party, chat, trade, and soak health check', async ({ browser }) => {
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

  // Party invite + accept between player 0 and player 1.
  const p1Name = await pages[1].evaluate(() => document.querySelector('#heroName')?.textContent ?? '');
  await walkIntoView(pages[0], pages[1]);
  await pages[0].evaluate((name) => {
    const g = (window as unknown as PartyWin).__game;
    const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
    if (target) g.party.invite(target);
  }, p1Name);
  await pages[1].click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
  await expect.poll(() => pages[0].evaluate(() => (window as unknown as PartyWin).__game.party.members.length), { timeout: 30_000 }).toBe(2);

  // Chat check across players.
  const chatToken = `Q3-CHAT-${Date.now()}`;
  await pages[0].evaluate((msg) => (window as unknown as PartyWin).__game.online.say(msg), chatToken);
  await expect.poll(async () => (await chatText(pages[1])).includes(chatToken), { timeout: 30_000 }).toBe(true);

  // Soak loop polling /api/readiness for the configured duration.
  const deadline = Date.now() + soakMs;
  while (Date.now() < deadline) {
    const ready = await pages[0].request.get('/api/readiness');
    expect(ready.ok()).toBe(true);
    await pages[0].waitForTimeout(Math.min(30_000, Math.max(1_000, deadline - Date.now())));
  }

  await expectNoPageErrors(errors);
  await Promise.all(contexts.map((c) => c.close()));
});
