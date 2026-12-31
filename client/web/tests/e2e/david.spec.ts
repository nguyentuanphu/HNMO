// David in Elvenland: the choice between exchanging a ticket and refining a lucky armor, both on the real server.
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

interface BagItem { group: number; number: number; durability: number }
interface DavidGame {
  online: { characters: Map<number, { id: number; monsterNumber: number | null }>; talkTo(npc: unknown): void; say(text: string): void; hero: { cell: { x: number; y: number } } };
  inventory: { items: Map<number, BagItem>; mix: Map<number, BagItem>; openWindow: number | null; move(...move: number[]): void; dropToGround(slot: number, cell: { x: number; y: number }): void };
  mapNumber: number;
}
type Win = Window & { __game: DavidGame };

const DAVID = 579; // Elvenland (20, 214)
const text = (page: Page, selector: string) => page.evaluate((s) => document.querySelector('.rml-lucky_item')?.shadowRoot?.querySelector(s)?.textContent?.replace(/\s+/g, ' ').trim() ?? '', selector);
const mix = (page: Page) => page.evaluate(() => [...(window as unknown as Win).__game.inventory.mix.values()].map((i) => ({ group: i.group, number: i.number, durability: i.durability })));
const slotOf = (page: Page, group: number, numbers: number[]) => page.evaluate(([g, list]) => [...(window as unknown as Win).__game.inventory.items]
  .find(([slot, i]) => slot >= 12 && i.group === g && (list as number[]).includes(i.number))?.[0] ?? null, [group, numbers] as const);
const move = (page: Page, ...args: number[]) => page.evaluate((a) => (window as unknown as Win).__game.inventory.move(...a), args);

async function talk(page: Page, choice: number): Promise<void> {
  const david = () => page.evaluate((n) => [...(window as unknown as Win).__game.online.characters.values()].find((c) => c.monsterNumber === n)?.id ?? null, DAVID);
  await expect.poll(david, { timeout: 60_000 }).not.toBeNull();
  await page.evaluate((id) => { const g = (window as unknown as Win).__game; g.online.talkTo(g.online.characters.get(id)); }, (await david())!);
  await expect(page.locator('.mix-method-dialog')).toBeVisible({ timeout: 60_000 });
  await page.screenshot({ path: 'test-results/david-menu.png' });
  await page.click(`.mix-method-dialog .choose-option-${choice}`);
  await expect(page.locator('.rml-lucky_item #panel')).toBeVisible({ timeout: 60_000 });
}

async function confirmMix(page: Page): Promise<void> {
  await page.locator('.rml-lucky_item').evaluate((host) => (host.shadowRoot!.querySelector('#btn_mix') as HTMLElement).click());
  await expect(page.locator('.confirm-dialog')).toBeVisible({ timeout: 30_000 });
  await page.click('.confirm-dialog .confirm-ok');
}

test('exchanges a ticket and refines the armor at David', async ({ page }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'testgm');
  await page.evaluate(() => (window as unknown as Win).__game.online.say('/move elvenland'));
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.mapNumber), { timeout: 60_000 }).toBe(51);
  await page.waitForTimeout(3_000);
  await page.evaluate(() => (window as unknown as Win).__game.online.say('/teleport 22 215'));
  // The exchange asks for 4 x 4 free cells of the bag, as the installed game.
  await page.evaluate(async () => {
    const { inventory, online } = (window as unknown as Win).__game;
    for (const slot of [...inventory.items.keys()].filter((s) => s >= 12 + 8 * 3)) {
      inventory.dropToGround(slot, online.hero.cell);
      await new Promise((resolve) => setTimeout(resolve, 400));
    }
  });
  await page.evaluate(() => (window as unknown as Win).__game.online.say('/item 13 135'));
  await page.waitForTimeout(3_000);
  await page.screenshot({ path: 'test-results/david-start.png' });
  await expect.poll(() => slotOf(page, 13, [135]), { timeout: 30_000 }).not.toBeNull();

  await talk(page, 0);
  expect(await text(page, '#title')).toBe('Exchange Lucky Item');
  await move(page, 0, (await slotOf(page, 13, [135]))!, 15, 0);
  await expect.poll(() => mix(page)).toHaveLength(1);
  await page.screenshot({ path: 'test-results/david-ticket.png' });
  await confirmMix(page);
  await expect.poll(() => text(page, '#text_lines'), { timeout: 60_000 }).toContain('Exchange has been made.');
  const [armor] = await mix(page);
  expect(armor.group).toBeGreaterThanOrEqual(7);
  expect(armor.durability).toBe(255);
  await page.screenshot({ path: 'test-results/david-exchanged.png' });
  const free = await page.evaluate(() => {
    const inventory = (window as unknown as Win).__game.inventory as unknown as { items: Map<number, unknown>; firstEmptySlot(s: unknown, g: unknown, i: unknown): number };
    return inventory.firstEmptySlot(inventory.items, { firstSlot: 12, columns: 8, rows: 8 }, { width: 2, height: 3 });
  });
  await move(page, 15, 0, 0, free);
  await expect.poll(() => mix(page)).toHaveLength(0);
  await page.keyboard.press('Escape');
  await expect(page.locator('.rml-lucky_item #panel')).toBeHidden();

  await talk(page, 1);
  await move(page, 0, free, 16, 0);
  await expect.poll(() => text(page, '#text_lines')).toContain('Refining Success rate: 60%');
  await page.screenshot({ path: 'test-results/david-refine.png' });
  await confirmMix(page);
  await expect.poll(async () => { const items = await mix(page); return items.length === 0 || items[0].group === 14; }, { timeout: 60_000 }).toBe(true);
  const [stone] = await mix(page);
  if (stone) expect([160, 161]).toContain(stone.number);
  await page.screenshot({ path: 'test-results/david-refined.png' });
  await expectNoPageErrors(errors);
});
