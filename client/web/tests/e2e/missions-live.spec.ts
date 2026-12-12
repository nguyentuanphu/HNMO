// The missions end to end on a running server: the admin panel's "Missions and rewards" page lowers
// the daily kill mission to one monster (the running game uses it at once), the hero kills a monster,
// the missions window shows the mission done, the claim pays its zen and the chat says so. The page
// is put back afterwards. Run on a fresh, isolated demo server.
//
// The hero is quest3's first character, a level 400 Dark Knight with an excellent Kris +13 (TestAccounts/Quest400.cs),
// which no other spec plays, so its daily missions are fresh. It used to be test5's level 51 Dark Knight: base stats,
// a Small Axe +0 and not always full life, so a Bull Fighter took many blows and the packs north of Lorencia
// sometimes killed it first ("You died."), back in town with no monster near, and the hunt timed out.
import { expect, type Locator, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors, moveAndLand } from './helpers.js';
import { formValues, injectConfigFault, openAdmin, requireIsolatedDemo, saveAdmin, test, withAdminPage } from './server-config-fixture.js';

const missionPath = '/missions-rewards';
const saveButton = '#missions-save';
const missionId = 'daily-kill';
const testTarget = '1';

test.describe.configure({ retries: 0 });
test.beforeEach(requireIsolatedDemo);

interface Fighter { id: number; kind: string; dead: boolean; cell: { x: number; y: number } }
interface LiveGame {
  online: { characters: Map<number, Fighter>; hero: { cell: { x: number; y: number }; isWalking: boolean; money?: number }; walkTo(cell: { x: number; y: number }): boolean; say(text: string): void };
  combat: { attack(target: unknown): void };
  missions: { isOpen: boolean; state: { missions: { id: string; value: number; target: number; claimed: boolean; reward: { zen: number } }[] } | null };
  chat: { entries: { text: string }[] };
  inventory: { money: number };
}
type Win = Window & { __game: LiveGame };

async function targetInput(page: Page): Promise<Locator> {
  const ids = await formValues(page.locator('#missions-table tbody tr td:nth-child(2) input'));
  expect(ids.filter(id => id === missionId), 'one daily-kill mission').toHaveLength(1);
  return page.locator('#missions-table tbody tr').nth(ids.indexOf(missionId)).locator('td:nth-child(5) input');
}

async function setKillTarget(page: Page, target: string): Promise<void> {
  const input = await targetInput(page);
  if (await input.inputValue() !== target) {
    await input.fill(target);
    await input.press('Tab');
    await saveAdmin(page, saveButton, /The missions and rewards were saved|Đã lưu nhiệm vụ và phần thưởng/i);
  }
  await openAdmin(page, missionPath, saveButton);
  await expect(await targetInput(page), 'saved daily-kill target').toHaveValue(target);
}

async function playAndClaim(page: Page, rewardZen: number): Promise<void> {
  await page.keyboard.press('j');
  // Out to the Bull Fighters north of Lorencia and kill one. The hero starts in Devias: the walk waits until the move
  // has landed and Lorencia is ready (a walk asked for before the server's answer is dropped).
  await moveAndLand(page, 'lorencia');
  const nearest = () => page.evaluate(() => {
    const g = (window as unknown as Win).__game;
    const hero = g.online.hero.cell;
    let best: Fighter | null = null, bestDistance = Infinity;
    for (const c of g.online.characters.values()) {
      if (c.kind !== 'monster' || c.dead) continue;
      const d = Math.hypot(c.cell.x - hero.x, c.cell.y - hero.y);
      if (d < bestDistance) { best = c; bestDistance = d; }
    }
    return best ? best.id : null;
  });
  // The server may still count the hero as changing maps when the first steps go out (it waits for the client's ready
  // after the move): it then puts the hero back in town ("walked while changing maps"), sometimes after the walk looked
  // done, far from every monster. So the walk is done again from where the hero stands until a monster is in view.
  await expect(async () => {
    for (const goal of [{ x: 150, y: 100 }, { x: 155, y: 85 }, { x: 160, y: 70 }, { x: 170, y: 58 }, { x: 185, y: 45 }, { x: 200, y: 35 }]) {
      await page.evaluate((cell) => (window as unknown as Win).__game.online.walkTo(cell), goal);
      await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.online.hero.isWalking), { timeout: 60_000 }).toBe(false);
      if (goal.y <= 70 && await nearest()) break;
    }
    await expect.poll(nearest, { timeout: 20_000 }).not.toBeNull();
  }).toPass({ timeout: 4 * 60_000 });
  await expect(async () => {
    const id = await nearest();
    if (id !== null) await page.evaluate((target) => { const g = (window as unknown as Win).__game; g.combat.attack(g.online.characters.get(target)); }, id);
    await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.chat.entries.map((e) => e.text).join('\n')), { timeout: 60_000 })
      .toMatch(/Mission complete|Nhiệm vụ/i);
  }).toPass({ timeout: 5 * 60_000 });
  // The window shows it done; claim it.
  await page.keyboard.press('j');
  const claim = page.locator(`.rml-hnmo_missions [data-mission="${missionId}"] .mi-btn.claim`);
  await expect(claim).toBeVisible({ timeout: 60_000 });
  await page.screenshot({ path: 'test-results/missions-live-done.png' });
  const zenBefore = await page.evaluate(() => (window as unknown as Win).__game.inventory.money);
  await claim.click();
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.missions.state?.missions.find((m) => m.id === 'daily-kill')?.claimed ?? false), { timeout: 60_000 }).toBe(true);
  const chat = await page.evaluate(() => (window as unknown as Win).__game.chat.entries.map((e) => e.text).join('\n'));
  console.log(chat.split('\n').slice(-6).join('\n'));
  expect(chat).toMatch(/Reward of .* received|Đã nhận phần thưởng/);
  // The configured mission reward is in the bag.
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.inventory.money), { timeout: 30_000 }).toBeGreaterThanOrEqual(zenBefore + rewardZen);
  await page.screenshot({ path: 'test-results/missions-live-claimed.png' });
}

test('a mission set in the admin panel is done in the game and its claim pays', async ({ browser, page, serverConfig }, info) => {
  test.setTimeout(12 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  const initial = await withAdminPage(browser, async admin => {
    await openAdmin(admin, missionPath, saveButton);
    await expect(admin.locator('#missions-active')).toBeChecked();
    return (await targetInput(admin)).inputValue();
  });
  serverConfig.register(() => withAdminPage(browser, async admin => {
    await openAdmin(admin, missionPath, saveButton);
    await setKillTarget(admin, initial);
  }));
  await serverConfig.write(() => withAdminPage(browser, async admin => {
    await openAdmin(admin, missionPath, saveButton);
    await setKillTarget(admin, testTarget);
    await injectConfigFault('setup', info);
  }));
  await injectConfigFault('timeout', info);
  await enterWorld(page, process.env.MISSIONS_ACCOUNT ?? 'quest3');
  await page.keyboard.press('j');
  const mission = () => page.evaluate(id => (window as unknown as Win).__game.missions.state?.missions.find(row => row.id === id), missionId);
  await expect.poll(async () => (await mission())?.target, { timeout: 60_000 }).toBe(Number(testTarget));
  const before = await mission();
  if (!before) throw new Error('Daily-kill is absent from the in-game mission board.');
  expect(before.claimed, 'Daily-kill is already claimed. Use a fresh demo account to exercise reward payment.').toBe(false);
  expect(before.reward.zen, 'daily-kill must pay Zen on this demo').toBeGreaterThan(0);
  await playAndClaim(page, before.reward.zen);
  await expectNoPageErrors(errors);
});
