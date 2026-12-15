import { test, expect, type Page } from '@playwright/test';
import { expectNoPageErrors, moveAndLand } from '../e2e/helpers.js';
import { computeHpRatio, validateQ1CombatAndShop, validateQ1S9Realm } from '../releaseCheckValidators.mjs';

interface GameWin {
  __game: {
    online: {
      hero: { cell: { x: number; y: number }; hp: number; maxHp: number; isWalking: boolean };
      characters: Map<number, { id: number; kind: string; dead: boolean; cell: { x: number; y: number } }>;
      walkTo(cell: { x: number; y: number }): boolean;
    };
    inventory?: { items?: Map<number, unknown> | unknown[] };
    cashShop?: { wCoin?: number; goblinPoints?: number };
    stats?: { kills?: number };
  };
}

async function readHero(page: Page): Promise<{ hp?: number; maxHp?: number } | null> {
  return page.evaluate(() => {
    const h = (window as unknown as GameWin).__game?.online?.hero;
    return h ? { hp: h.hp, maxHp: h.maxHp } : null;
  });
}

async function readInventoryCount(page: Page): Promise<number> {
  return page.evaluate(() => {
    const items = (window as unknown as GameWin).__game?.inventory?.items;
    if (items instanceof Map) return items.size;
    if (Array.isArray(items)) return items.length;
    return 0;
  });
}

test('Q1: S9 character enters world, kills monster, picks up drop, buys from S9 shop, and HP orb drops and recovers', async ({ page }) => {
  test.setTimeout(6 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  const seasonsRes = await page.request.get('/data/seasons.json');
  expect(seasonsRes.ok()).toBe(true);
  const seasons = (await seasonsRes.json()) as { realms?: { s9?: { state?: string } } };
  validateQ1S9Realm(seasons, 's9');

  // Login via devlogin and select the Season 9 server group explicitly.
  const account = process.env.ACCOUNT ?? 'test400';
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', account);
  await page.fill('#password', account);
  await page.click('button.primary');

  const s9Group = page.locator('#stageServers .server-group-btn', { hasText: /Season 9|S9/i }).first();
  await expect(s9Group).toBeVisible({ timeout: 60_000 });
  await s9Group.click();
  await page.locator('#stageServers .server-row').first().click();

  const cards = page.locator('#stageCharacters .character-card');
  if ((await cards.count()) === 0) {
    await page.click('#createCharBtn');
    await page.fill('#charCreateName', `Q1S9${Date.now().toString().slice(-5)}`);
    await page.click('#charCreateConfirm');
    await expect(cards.first()).toBeVisible({ timeout: 30_000 });
  }
  await cards.first().click();
  await page.click('#connectButton');
  await expect(page.locator('#heroName')).toBeVisible({ timeout: 60_000 });

  await moveAndLand(page, 'lorencia');
  const initialHpRatio = computeHpRatio(await readHero(page));
  expect(initialHpRatio).toBeGreaterThan(0);

  const inventoryBeforeDrop = await readInventoryCount(page);
  const killsBefore = await page.evaluate(() => (window as unknown as GameWin).__game?.stats?.kills ?? 0);

  // Move to Lorencia east hunting grounds and engage monsters with Auto Play.
  await page.evaluate(() => (window as unknown as GameWin).__game.online.walkTo({ x: 180, y: 128 }));
  await expect.poll(
    () => page.evaluate(() => (window as unknown as GameWin).__game.online.hero.isWalking),
    { timeout: 45_000 },
  ).toBe(false);

  let minHpRatio = initialHpRatio;
  await page.keyboard.press('Home');
  for (let i = 0; i < 20; i += 1) {
    await page.waitForTimeout(1_000);
    const ratio = computeHpRatio(await readHero(page));
    if (ratio < minHpRatio) minHpRatio = ratio;
  }
  await page.keyboard.press('Home');

  const killsAfter = await page.evaluate(() => (window as unknown as GameWin).__game?.stats?.kills ?? 0);
  const inventoryAfterDrop = await readInventoryCount(page);
  const recoveredHpRatio = computeHpRatio(await readHero(page));

  // Open Cash Shop (X), require it to be visible, and buy one item.
  await page.keyboard.press('x');
  const shop = page.locator('.rml-in_game_shop #panel, #hnmo-cash-shop').first();
  await expect(shop).toBeVisible({ timeout: 15_000 });
  const currencyBeforeShop = await page.evaluate(() => {
    const cs = (window as unknown as GameWin).__game?.cashShop;
    return (cs?.wCoin ?? 0) + (cs?.goblinPoints ?? 0);
  });
  await shop.locator('button:has-text("Buy"), button:has-text("Mua"), .igs-buy-btn').first().click();
  await page.waitForTimeout(2_000);
  const currencyAfterShop = await page.evaluate(() => {
    const cs = (window as unknown as GameWin).__game?.cashShop;
    return (cs?.wCoin ?? 0) + (cs?.goblinPoints ?? 0);
  });
  const inventoryAfterShop = await readInventoryCount(page);
  await page.keyboard.press('Escape');

  validateQ1CombatAndShop({
    killedCount: killsAfter - killsBefore,
    inventoryBeforeDrop,
    inventoryAfterDrop,
    currencyBeforeShop,
    currencyAfterShop,
    inventoryAfterShop,
    initialHpRatio,
    minHpRatio,
    recoveredHpRatio,
  });

  await expectNoPageErrors(errors);
});
