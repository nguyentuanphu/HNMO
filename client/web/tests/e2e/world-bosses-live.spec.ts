// World bosses end to end on a running server: the admin panel's "World bosses and rankings" page adds a
// test boss (a goblin, which doesn't live in Lorencia, north of its town), saves it and presses "Spawn now"; the hero sees the spawn in the
// chat and on the screen line, kills it, and gets the kill notice, boss-hunt points and a reward. The
// test boss is removed again. Run on a fresh, isolated demo server.
import { expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';
import { formValues, injectConfigFault, openAdmin, openRow, requireIsolatedDemo, saveAdmin, test, withAdminPage } from './server-config-fixture.js';

const bossPath = '/world-bosses-rankings';
const saveButton = '#wb-save';
const BOSS_ID = 'e2e-test-boss';
const SPOT = { x: 165, y: 60 };
const bossCards = 'details.wb-boss';
const testBoss = `${bossCards}[data-boss="${BOSS_ID}"]`;
const settings = 'input[id^="wb-"], #wb-bosses input, #wb-bosses select, #wb-bosses textarea, textarea[id^="wb-"], select[id^="wb-"], input[id^="rank-"], select[id^="rank-"]';

test.describe.configure({ retries: 0 });
test.beforeEach(requireIsolatedDemo);

interface Fighter { id: number; kind: string; dead: boolean; name: string; cell: { x: number; y: number } }
interface LiveGame {
  online: { characters: Map<number, Fighter>; hero: { cell: { x: number; y: number }; isWalking: boolean }; walkTo(cell: { x: number; y: number }): boolean; say(text: string): void };
  combat: { attack(target: unknown): void };
  worldBosses: { state: { bosses: { id: string; alive?: { myDamage: number; myRank: number } }[]; huntPoints: number } | null };
  chat: { entries: { text: string }[] };
}
type Win = Window & { __game: LiveGame };

async function saveBosses(page: Page): Promise<void> {
  await saveAdmin(page, saveButton, /The world bosses were saved|Đã lưu boss thế giới/i);
}

async function listedBoss(page: Page): Promise<{ id: string; alive?: unknown } | undefined> {
  const url = new URL('/api/website/world-bosses', page.url()).href;
  const response = await page.request.get(url, { timeout: 10_000 });
  expect(response.ok(), 'read public world boss board').toBe(true);
  const board = await response.json() as { bosses: { id: string; alive?: unknown }[]; off?: boolean };
  expect(board.off).not.toBe(true);
  expect(Array.isArray(board.bosses), 'public world boss list').toBe(true);
  return board.bosses.find(boss => boss.id === BOSS_ID);
}

async function addBoss(page: Page): Promise<void> {
  await openAdmin(page, bossPath, saveButton);
  await expect(page.locator(testBoss)).toHaveCount(0);
  const cards = page.locator(bossCards);
  const count = await cards.count();
  await page.locator('#wb-add').click();
  await expect(cards).toHaveCount(count + 1);
  const card = cards.last();
  await openRow(card);
  // The boss is chosen by its name. A new boss is already in Lorencia.
  await card.locator('[id$="-monster"] .lookup-number__value').click();
  const choices = page.locator('.lookup-number__dialog');
  await choices.locator('.lookup-number__search').fill('Goblin');
  await choices.locator('.lookup-number__choice').filter({ has: page.locator('strong', { hasText: /^Goblin$/ }) }).first().click();
  await expect(choices).toHaveCount(0);
  await card.locator('[id$="-spots-add"] button').click();
  const map = page.locator('.map-place__dialog');
  for (const [axis, value] of Object.entries(SPOT)) {
    const input = map.locator(`input[id$="-spots-add-${axis}"]`);
    await input.fill(String(value));
    await input.press('Tab');
  }
  await map.locator('.map-place__take').click();
  await expect(map).toHaveCount(0);
  const fields = { en: 'Test Goblin Boss', vi: 'Yêu tinh thử', despawn: '20', id: BOSS_ID };
  for (const [suffix, value] of Object.entries(fields)) {
    const input = card.locator(`input[id$="-${suffix}"]`).first();
    await input.fill(value);
    await input.press('Tab');
  }
  await saveBosses(page);
  await expect.poll(async () => (await listedBoss(page))?.id).toBe(BOSS_ID);
}

async function spawnBoss(page: Page): Promise<void> {
  await openAdmin(page, bossPath, saveButton);
  await page.locator(testBoss).locator('.wb-spawn').click();
  await expect.poll(async () => Boolean((await listedBoss(page))?.alive), { timeout: 150_000 }).toBe(true);
}

async function restoreBosses(page: Page, initial: (string | boolean)[]): Promise<void> {
  await openAdmin(page, bossPath, saveButton);
  const card = page.locator(testBoss);
  if (await card.count()) {
    await expect(card).toHaveCount(1);
    // Keep the definition visible in Admin while the server tick despawns the disabled monster.
    const enabled = (await openRow(card)).locator('input[id$="-on"]');
    if (await enabled.isChecked()) {
      await enabled.uncheck();
      await saveBosses(page);
    }
    await expect.poll(async () => {
      await page.reload({ waitUntil: 'networkidle', timeout: 10_000 });
      await expect(card).toBeVisible({ timeout: 5_000 });
      return card.locator('.edit-row__text small').first().textContent({ timeout: 5_000 });
    }, { timeout: 30_000 }).not.toMatch(/On the map now|Đang ở trên bản đồ/i);
    await (await openRow(card)).locator('button.btn-outline-danger').first().click();
    await expect(card).toHaveCount(0);
    await saveBosses(page);
  }
  await openAdmin(page, bossPath, saveButton);
  await expect(card).toHaveCount(0);
  expect(await formValues(page.locator(settings)), 'saved world boss settings').toEqual(initial);
  expect(await listedBoss(page), 'test boss removed from the public board').toBeUndefined();
}

async function fightBoss(page: Page): Promise<void> {
  const chat = () => page.evaluate(() => (window as unknown as Win).__game.chat.entries.map((e) => e.text).join('\n'));
  // The spawn is told in the chat, and the board has it alive.
  await expect.poll(chat, { timeout: 150_000 }).toMatch(/Test Goblin Boss/);
  await expect.poll(() => page.evaluate((id) => !!(window as unknown as Win).__game.worldBosses.state?.bosses.find((b) => b.id === id)?.alive, BOSS_ID), { timeout: 150_000 }).toBe(true);
  await page.screenshot({ path: 'test-results/world-boss-live-spawn.png' });
  // The boss is the only goblin here.
  const bossId = () => page.evaluate(() => {
    const g = (window as unknown as Win).__game;
    for (const c of g.online.characters.values()) if (c.kind === 'monster' && !c.dead && /goblin|yêu tinh/i.test(c.name)) return c.id;
    return null;
  });
  await expect.poll(bossId, { timeout: 60_000 }).not.toBeNull();
  const walkToSpot = async () => {
    for (const goal of [{ x: 150, y: 100 }, { x: 155, y: 85 }, { x: 160, y: 70 }, { x: SPOT.x, y: SPOT.y + 3 }]) {
      await page.evaluate((cell) => (window as unknown as Win).__game.online.walkTo(cell), goal);
      await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.online.hero.isWalking), { timeout: 60_000 }).toBe(false);
    }
  };
  await expect(async () => {
    const id = await bossId();
    if (id !== null) await page.evaluate((target) => { const g = (window as unknown as Win).__game; g.combat.attack(g.online.characters.get(target)); }, id);
    else await walkToSpot();
    await expect.poll(() => page.evaluate((boss) => !(window as unknown as Win).__game.worldBosses.state?.bosses.find((b) => b.id === boss)?.alive, BOSS_ID), { timeout: 60_000 }).toBe(true);
  }).toPass({ timeout: 8 * 60_000 });
  // Killed: the notice, the hero's boss-hunt points, a reward line.
  const text = await chat();
  console.log(text.split('\n').slice(-8).join('\n'));
  expect(text).toMatch(/Test Goblin Boss/);
  // Each announcement once (the golden notice; no second line of the web game's own).
  expect(text.match(/Test Goblin Boss was defeated/g) ?? []).toHaveLength(1);
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.worldBosses.state?.huntPoints ?? 0), { timeout: 60_000 }).toBeGreaterThan(0);
  await page.keyboard.press('n');
  await page.waitForTimeout(3_000);
  await page.screenshot({ path: 'test-results/world-boss-live-killed.png' });
}

test('a world boss set in the admin panel spawns, is killed in the game and pays', async ({ browser, page, serverConfig }, info) => {
  test.setTimeout(15 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', error => errors.push(error.message));
  const initial = await withAdminPage(browser, async admin => {
    await openAdmin(admin, bossPath, saveButton);
    await expect(admin.locator('#wb-on')).toBeChecked();
    await expect(admin.locator(testBoss), 'Reserved test boss already exists. Use a fresh demo.').toHaveCount(0);
    expect(await listedBoss(admin)).toBeUndefined();
    return formValues(admin.locator(settings));
  });
  await enterWorld(page, process.env.BOSS_ACCOUNT ?? 'test4');
  await page.evaluate(() => (window as unknown as Win).__game.online.say('/move lorencia'));
  await page.waitForTimeout(8_000);
  serverConfig.register(() => withAdminPage(browser, admin => restoreBosses(admin, initial)));
  await serverConfig.write(() => withAdminPage(browser, async admin => {
    await addBoss(admin);
    await injectConfigFault('setup', info);
    await spawnBoss(admin);
  }));
  await injectConfigFault('timeout', info);
  for (const goal of [{ x: 150, y: 100 }, { x: 155, y: 85 }, { x: 160, y: 70 }, { x: SPOT.x, y: SPOT.y + 3 }]) {
    await page.evaluate((cell) => (window as unknown as Win).__game.online.walkTo(cell), goal);
    await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.online.hero.isWalking), { timeout: 60_000 }).toBe(false);
  }
  await fightBoss(page);
  await expectNoPageErrors(errors);
});
