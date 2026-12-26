// A time-limited item of the cash shop: test4 gets coins from the admin panel, buys the Golden Oak Charm for a day and
// takes it out of the shop's storage. The item keeps its end after a new login, and its tooltip shows the time left.
// Coins need ADMIN_USER / ADMIN_PASSWORD, or accounts which already have some (TIMED_ITEM_HAS_COINS=1).
// TIMED_ITEM_SHORT=<package>:<seconds> names a package whose first product was given a short time on the server under
// test: then the item must leave the bag by itself, with the server's notice.
import { test, expect, type Browser, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors, openInventory } from './helpers.js';
import { ensureDemoWCoinBalance, hasAuthenticatedHostAdmin } from './liveHelpers.js';

interface Pack { seq: number; name: string; itemCode: number }
interface TimedGame {
  mapNumber: number;
  online: { say(text: string): void };
  chat: { entries: { text: string }[] };
  inventory: { items: Map<number, { group: number; number: number; expiresAt?: number }> };
  cashShop: {
    coins: { wCoinC: number };
    displayPackages: Pack[];
    storageItems: { itemCode: number }[];
    script: { categoriesOf(zone: unknown): unknown[]; packagesOf(category: unknown): Pack[]; zones(): unknown[] } | null;
  };
}

const canPay = process.env.HNMO_E2E_ISOLATED_DEMO === '1' && (hasAuthenticatedHostAdmin() || process.env.TIMED_ITEM_HAS_COINS === '1');
const game = <T, A>(page: Page, read: (g: TimedGame, arg: A) => T, arg: A): Promise<T> =>
  page.evaluate(`(${read.toString()})(window.__game, ${JSON.stringify(arg)})`);

async function clickIn(page: Page, documentName: string, selector: string, index = 0): Promise<void> {
  const box = await page.evaluate(({ documentName, selector, index }) => {
    const r = document.querySelector(`.rml-${documentName}`)!.shadowRoot!.querySelectorAll<HTMLElement>(selector)[index].getBoundingClientRect();
    return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
  }, { documentName, selector, index });
  await page.mouse.move(box.x, box.y, { steps: 4 });
  await page.mouse.click(box.x, box.y);
}

async function okMessage(page: Page, title: string): Promise<void> {
  await expect(page.locator('.message-dialog')).toBeVisible({ timeout: 60_000 });
  expect(await page.locator('.message-dialog .message-title').textContent()).toBe(title);
  await page.click('.message-dialog .confirm-ok');
}

const endsOf = (page: Page, code: number) => game(page, (g, c) => [...g.inventory.items.entries()]
  .filter(([slot, item]) => slot >= 12 && item.group * 512 + item.number === c)
  .map(([slot, item]) => ({ slot, end: item.expiresAt ?? 0 })), code);

// Buys a package of the first zone and takes it out of the shop's storage into the bag.
async function buyAndTake(page: Page, seq: number): Promise<{ code: number; slot: number; end: number }> {
  await page.keyboard.press('x');
  await expect(page.locator('.rml-in_game_shop #panel')).toBeVisible({ timeout: 90_000 });
  const place = await game(page, (g, s) => {
    const script = g.cashShop.script!;
    for (const [category, value] of script.categoriesOf(script.zones()[0]).entries()) {
      const packs = script.packagesOf(value);
      const index = packs.findIndex((p) => p.seq === s);
      if (index >= 0) return { category, index, code: packs[index].itemCode };
    }
    return null;
  }, seq);
  expect(place, `package ${seq} is in the shop`).not.toBeNull();
  const { category, index, code } = place!;
  const before = (await endsOf(page, code)).map((i) => i.slot);
  await clickIn(page, 'in_game_shop', '.igs-category', category);
  for (let i = 0; i < Math.floor(index / 9); i++) await clickIn(page, 'in_game_shop', '#igs_page_next');
  await expect.poll(() => game(page, (g) => g.cashShop.displayPackages.map((p) => p.seq), 0)).toContain(seq);
  await clickIn(page, 'in_game_shop', '.igs-buy', index % 9);
  // A package with several times shows them as a list; the first one is the shortest.
  await expect(page.locator('.rml-igs_buy_select #panel')).toBeVisible({ timeout: 60_000 });
  await page.waitForTimeout(1_000);
  await clickIn(page, 'igs_buy_select', '.igs-option', 0);
  await clickIn(page, 'igs_buy_select', '.igs-btn', 0);
  await expect(page.locator('.igs-confirm')).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('.igs-confirm #panel')).toContainText('Duration: 1 Day');
  await page.click('.igs-confirm .confirm-ok');
  await okMessage(page, 'Purchase Completed');

  const row = () => game(page, (g, c) => g.cashShop.storageItems.findIndex((i) => i.itemCode === c), code);
  await expect.poll(row, { timeout: 30_000 }).toBeGreaterThanOrEqual(0);
  await clickIn(page, 'in_game_shop', '.igs-row', await row());
  await clickIn(page, 'in_game_shop', '#igs_use');
  for (let i = 0; i < 2; i++) {
    await expect(page.locator('.igs-confirm')).toBeVisible({ timeout: 30_000 });
    await page.click('.igs-confirm .confirm-ok');
  }
  await okMessage(page, 'Item Used');
  await page.keyboard.press('Escape');
  await expect(page.locator('.rml-in_game_shop')).toHaveCount(0, { timeout: 30_000 });
  const added = async () => (await endsOf(page, code)).find((i) => !before.includes(i.slot) && i.end > 0);
  await expect.poll(added, { timeout: 60_000 }).toBeTruthy();
  return { code, ...(await added())! };
}

async function enterWithCoins(page: Page, browser: Browser, account: string): Promise<void> {
  if (hasAuthenticatedHostAdmin()) await ensureDemoWCoinBalance(browser, account, 1_000);
  await enterWorld(page, account);
  if (await game(page, (g) => g.mapNumber, 0) !== 0) {
    await game(page, (g) => g.online.say('/move lorencia'), 0);
    await expect.poll(() => game(page, (g) => g.mapNumber, 0), { timeout: 90_000 }).toBe(0);
    await page.waitForTimeout(3_000);
  }
}

test('a charm for a day shows its end and keeps it after a new login', async ({ page, browser }) => {
  test.skip(!canPay, 'needs an isolated demo server, and a host account or accounts with coins');
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWithCoins(page, browser, 'test4');

  const { code, slot, end } = await buyAndTake(page, 354);
  const seconds = end - Date.now() / 1000;
  expect(seconds).toBeGreaterThan(86_400 - 300);
  expect(seconds).toBeLessThanOrEqual(86_400 + 5);

  // The tooltip: the time left, on the item in the bag.
  await openInventory(page);
  const cell = { x: (slot - 12) % 8, y: Math.floor((slot - 12) / 8) };
  const origin = await page.evaluate(() => {
    const r = document.querySelector('.rml-my_inventory')!.shadowRoot!.querySelector('#item_grid')!.getBoundingClientRect();
    return { left: r.left, top: r.top, size: r.width / 8 };
  });
  await expect(async () => {
    await page.mouse.move(origin.left - 40, origin.top - 40);
    await page.mouse.move(origin.left + (cell.x + 0.5) * origin.size, origin.top + (cell.y + 0.5) * origin.size, { steps: 3 });
    await expect(page.locator('.rml-tooltip')).toContainText(/23 Hour 5\d Minute|1 Day 0 Hour/, { timeout: 5_000 });
  }).toPass({ timeout: 60_000 });
  await page.screenshot({ path: 'test-results/timed-item.png' });

  // A new login gives the same end.
  await page.goto('about:blank');
  await expect(async () => { await enterWorld(page, 'test4'); }).toPass({ timeout: 180_000 });
  await expect.poll(async () => (await endsOf(page, code)).find((i) => i.slot === slot)?.end, { timeout: 60_000 }).toBe(end);
  await expectNoPageErrors(errors);
});

test('a short item leaves the bag by itself', async ({ page, browser }) => {
  const [seq, seconds] = (process.env.TIMED_ITEM_SHORT ?? '').split(':').map(Number);
  test.skip(!canPay || !seq || !seconds, 'needs TIMED_ITEM_SHORT=<package>:<seconds>');
  test.setTimeout(8 * 60_000);
  await enterWithCoins(page, browser, 'test5');
  const { slot, end, code } = await buyAndTake(page, seq);
  expect(end - Date.now() / 1000).toBeLessThanOrEqual(seconds + 5);
  const gone = async () => !(await endsOf(page, code)).some((i) => i.slot === slot);
  await expect.poll(gone, { timeout: (seconds + 90) * 1000 }).toBe(true);
  expect(Date.now() / 1000, 'not before its end').toBeGreaterThanOrEqual(end - 2);
  test.info().annotations.push({ type: 'note', description: (await game(page, (g) => g.chat.entries.slice(-4).map((e) => e.text), 0)).join(' | ') });
  await page.screenshot({ path: 'test-results/timed-item-gone.png' });
});
