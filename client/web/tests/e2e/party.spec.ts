// The party like the desktop's: one player invites another (PartyInviteRequest), the other is asked
// and accepts, both get the member list and its cards (party_list.rml), and leaving ends it.
import { test, expect, type Page } from '@playwright/test';
import { chatText, enterWorld, expectNoPageErrors, moveAndLand, walkIntoView } from './helpers.js';

interface PartyGame {
  online: { characters: Map<number, { id: number; name: string; kind: string }>; say(text: string): void };
  party: { members: { name: string }[]; invite(target: unknown): void; leave(index: number): void };
}
type Win = Window & { __game: PartyGame };

// Where a client is and what it knows of the party and the players around (logged around the invitation).
const state = (page: Page) => page.evaluate(() => {
  const g = (window as unknown as { __game: { mapNumber: number; online: { hero: { cell: { x: number; y: number } }; characters: Map<number, { name: string; kind: string; cell: { x: number; y: number } }> }; party: { members: { name: string }[] } } }).__game;
  const players = [...g.online.characters.values()].filter((c) => c.kind === 'player').map((c) => `${c.name}@${c.cell.x},${c.cell.y}`);
  return JSON.stringify({ me: document.querySelector('#heroName')?.textContent, map: g.mapNumber, cell: g.online.hero.cell, party: g.party.members.map((m) => m.name), players });
});
const members = (page: Page) => page.evaluate(() => (window as unknown as Win).__game.party.members.map((m) => m.name));

test('a party of two: invite, accept, the cards, leave', async ({ browser }) => {
  test.setTimeout(6 * 60_000);
  const contextA = await browser.newContext(), contextB = await browser.newContext();
  const a = await contextA.newPage(), b = await contextB.newPage();
  const errors: string[] = [];
  for (const page of [a, b]) page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(a, 'test7');
  await enterWorld(b, 'test8');
  // Both land in town before looking for each other. Waits for each warp's answer: on Lorencia already it is a teleport
  // inside the map that came later than a fixed wait on a slow server, and a player in the middle of it is in no state to
  // be asked (the server drops the invitation without a word) or has left the other's view.
  for (const page of [a, b]) await moveAndLand(page, 'lorencia');
  // A party kept from an earlier run comes back on entering: leave it first.
  for (const page of [a, b]) {
    await page.evaluate(() => { const g = (window as unknown as Win).__game; const me = document.querySelector('#heroName')?.textContent; const i = g.party.members.findIndex((m) => m.name === me); if (i >= 0) g.party.leave(i); });
    await expect.poll(() => members(page), { timeout: 30_000 }).toHaveLength(0);
  }
  // A sees B's character (the server takes an invitation only for a player in the inviter's view). The warp lands
  // anywhere in the town's gate area, up to 17 cells apart, wider than the view: B walks over to A first.
  const bName = await b.evaluate(() => [...document.querySelectorAll('#heroName')].map((e) => e.textContent ?? '')[0]);
  await walkIntoView(a, b);
  console.log('PARTY_BEFORE_INVITE', await state(a), await state(b));
  await a.evaluate((name) => {
    const g = (window as unknown as Win).__game;
    const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
    if (target) g.party.invite(target);
  }, bName);
  try {
    await b.click('.confirm-dialog .confirm-ok', { timeout: 60_000 }); // B is asked in the game and accepts
  } catch (error) {
    console.log('PARTY_NO_DIALOG', await state(a), await state(b), JSON.stringify((await chatText(a)).split(String.fromCharCode(10)).slice(-8)));
    throw error;
  }
  await expect.poll(() => members(a), { timeout: 60_000 }).toHaveLength(2);
  await expect.poll(() => members(b), { timeout: 60_000 }).toHaveLength(2);
  await expect(a.locator('.rml-party_list .card')).toHaveCount(2, { timeout: 60_000 });
  await a.screenshot({ path: 'test-results/party.png' });
  // P opens the party window: a row per member with the map and the life; P closes it.
  await a.keyboard.press('p');
  await expect(a.locator('.rml-party_info #panel')).toBeVisible({ timeout: 90_000 });
  await expect(a.locator('.rml-party_info .party-row')).toHaveCount(2, { timeout: 30_000 });
  await expect(a.locator('.rml-party_info .party-map').first()).toHaveText('Lorencia');
  await a.waitForTimeout(1_000);
  await a.screenshot({ path: 'test-results/party-window.png' });
  await a.keyboard.press('p');
  await expect(a.locator('.rml-party_info')).toHaveCount(0);
  // B leaves: the party is over for both (a party of one isn't kept).
  await b.evaluate(() => { const g = (window as unknown as Win).__game; g.party.leave(g.party.members.findIndex((m) => m.name === document.querySelector('#heroName')?.textContent)); });
  await expect.poll(() => members(b), { timeout: 60_000 }).toHaveLength(0);
  await expectNoPageErrors(errors);
  await contextA.close();
  await contextB.close();
});
