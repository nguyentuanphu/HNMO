// HNMO extra of auto play: a trip to town — walk to the potion seller, buy healing potions, walk
// back to the hunting spot and carry on hunting.
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

interface TownGame {
  online: { hero: { cell: { x: number; y: number }; isWalking: boolean }; walkTo(cell: { x: number; y: number }): boolean; say(text: string): void };
  inventory: { items: Map<number, { group: number; number: number; durability: number }> };
  autoPlay: { active: boolean; setConfig(config: unknown): void };
  autoPlayExtras: { onTrip: boolean; goToTown(): void; settings: { potionsToBuy: number } };
}
type Win = Window & { __game: TownGame };

const potions = (page: Page) => page.evaluate(() => {
  let n = 0;
  for (const [slot, item] of (window as unknown as Win).__game.inventory.items) if (slot >= 12 && item.group === 14 && item.number <= 3) n += item.durability;
  return n;
});

test('auto play goes to town for potions and comes back to hunt', async ({ page }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test8');
  await page.evaluate(() => (window as unknown as Win).__game.online.say('/move lorencia'));
  await page.waitForTimeout(8_000);
  for (const goal of [{ x: 150, y: 100 }, { x: 155, y: 88 }]) {
    await page.evaluate((cell) => (window as unknown as Win).__game.online.walkTo(cell), goal);
    await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.online.hero.isWalking), { timeout: 60_000 }).toBe(false);
  }
  const spot = await page.evaluate(() => ({ ...(window as unknown as Win).__game.online.hero.cell }));
  const before = await potions(page);
  // Extras town automation requires VIP (Lv 1+); grant VIP Lv 1 policy before starting the trip.
  await page.evaluate(async () => {
    const { write } = await import('/js/net/packets.js' as string) as { write(g: string, n: string, v: Record<string, unknown>): Uint8Array };
    const g = (window as unknown as { __game: { connection: { dispatch(b: Uint8Array): void } } }).__game;
    g.connection.dispatch(write('ServerToClient', 'HnmoUltimateAutoPlayPolicy', {
      Json: JSON.stringify({
        v: 2, enabled: true, isVip: true, vipLevel: 1,
        features: {
          sparkleGuide: { mode: 1, allowed: true, vipRequired: false, requiredVipLevel: 0 },
          extrasTown: { mode: 2, allowed: true, vipRequired: false, requiredVipLevel: 1 },
        },
      }),
    }));
  });
  await page.evaluate((target) => {
    const g = (window as unknown as Win).__game;
    g.autoPlayExtras.settings.potionsToBuy = target;
    g.autoPlayExtras.goToTown();
  }, before + 3);
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.autoPlayExtras.onTrip)).toBe(true);
  // It buys healing potions from the potion seller, walks back and starts hunting again.
  await expect.poll(() => potions(page), { timeout: 180_000 }).toBeGreaterThan(before);
  await page.screenshot({ path: 'test-results/auto-play-town.png' });
  // Where the hero is when the trip ends, read in the page at that moment: auto play hunts again at once, and the
  // hero walks to a monster within 100 ms (a local trace: back at 155,88, then at 149,87 two seconds later), so a
  // page round trip later it can already be a few cells away.
  const back = await page.evaluate(async () => {
    const g = (window as unknown as Win).__game;
    const end = performance.now() + 180_000;
    while (g.autoPlayExtras.onTrip && performance.now() < end) await new Promise((resolve) => setTimeout(resolve, 20));
    return g.autoPlayExtras.onTrip ? null : { ...g.online.hero.cell };
  });
  expect(back, 'the trip ended').not.toBeNull();
  expect(Math.hypot(back!.x - spot.x, back!.y - spot.y)).toBeLessThanOrEqual(2);
  await expectNoPageErrors(errors);
});
