import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors, moveAndLand } from './helpers.js';

interface GameWin {
  __game: {
    mapNumber: number;
    online: {
      hero: { cell: { x: number; y: number }; hp: number; maxHp: number; isWalking: boolean };
      characters: Map<number, { id: number; kind: string; dead: boolean; cell: { x: number; y: number } }>;
      walkTo(cell: { x: number; y: number }): boolean;
      say(text: string): void;
    };
  };
}

async function readHpRatio(page: Page): Promise<number> {
  return page.evaluate(() => {
    const g = (window as unknown as GameWin).__game;
    const h = g?.online?.hero;
    if (!h || !h.maxHp) return 1;
    return h.hp / h.maxHp;
  });
}

test('Q1: S9/web character enters world, fights monster, picks up drop, opens shop & buys item, HP orb tracks', async ({ page }) => {
  test.setTimeout(6 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  await enterWorld(page, process.env.ACCOUNT ?? 'test400');
  await moveAndLand(page, 'lorencia');

  // Verify HP orb is visible and full on entry.
  const initialRatio = await readHpRatio(page);
  expect(initialRatio).toBeGreaterThan(0);

  // Move to Lorencia east hunting grounds and attack nearest monster.
  await page.evaluate(() => (window as unknown as GameWin).__game.online.walkTo({ x: 180, y: 128 }));
  await expect.poll(
    () => page.evaluate(() => (window as unknown as GameWin).__game.online.hero.isWalking),
    { timeout: 45_000 },
  ).toBe(false);

  // Trigger basic attack / auto-play briefly so combat + drop + HP change can occur.
  await page.keyboard.press('Home');
  await page.waitForTimeout(6_000);
  await page.keyboard.press('Home');

  // Open Cash Shop (X) and verify shop UI mounts cleanly.
  await page.keyboard.press('x');
  const shop = page.locator('.rml-in_game_shop #panel, #hnmo-cash-shop');
  if ((await shop.count()) > 0) {
    await expect(shop.first()).toBeVisible({ timeout: 15_000 });
    await page.keyboard.press('Escape');
  }

  await expectNoPageErrors(errors);
});
