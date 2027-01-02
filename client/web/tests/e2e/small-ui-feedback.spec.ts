// Small UI feedback items:
// 9. Vault zen uses an in-game dialog instead of window.prompt().
// 10. Alt toggles always-show ground item names.
import { test, expect } from '@playwright/test';
import { dismissOnboarding, enterWorld, expectNoPageErrors, moveAndLand } from './helpers.js';

interface UiFeedbackGame {
  hero: { cell: { x: number; y: number } };
  ground: { namesShown: boolean };
  mapNumber: number;
  online: { walkTo(cell: { x: number; y: number }): boolean; talkTo(c: unknown): void; characters: Map<number, { name: string }> };
  itemWindows: { askMoney(toVault: boolean): Promise<void>; closeAll(): void };
  trade: { askGold(): Promise<void> };
  connection: { dispatch(bytes: Uint8Array): void };
}

test('vault and trade zen in-game dialogs and Alt ground-names toggle', async ({ page }) => {
  test.setTimeout(3 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));

  await enterWorld(page, 'test0');
  await dismissOnboarding(page);

  // 9a. Vault zen uses .vault-zen-dialog instead of browser prompt() (open the vault first, since askMoney requires it).
  // test0 starts at level 1 in Lorencia (map 0), and /move lorencia requires level 10 and 2000 Zen (VersionSeasonSix/Gates.cs:54).
  const onLorencia = await page.evaluate(() => (window as unknown as { __game: UiFeedbackGame }).__game.mapNumber === 0);
  if (!onLorencia) await moveAndLand(page, 'lorencia');
  await expect.poll(() => page.evaluate(() => (window as unknown as { __game: UiFeedbackGame }).__game.mapNumber), { timeout: 60_000 }).toBe(0);
  await expect.poll(() => page.evaluate(() => {
    const g = (window as unknown as { __game: UiFeedbackGame }).__game;
    g.online.walkTo({ x: 144, y: 113 });
    const keeper = [...g.online.characters.values()].find((c) => /Safety Guardian/.test(c.name));
    if (keeper) g.online.talkTo(keeper);
    return keeper !== undefined;
  }), { timeout: 90_000 }).toBe(true);
  await page.waitForFunction(() => document.querySelector('.rml-storage'), null, { timeout: 120_000 });

  let promptCalled = false;
  page.on('dialog', (dialog) => {
    if (dialog.type() === 'beforeunload') {
      void dialog.dismiss();
      return;
    }
    promptCalled = true;
    void dialog.dismiss();
  });
  await page.evaluate(() => { void (window as unknown as { __game: UiFeedbackGame }).__game.itemWindows.askMoney(true); });
  await expect(page.locator('.vault-zen-dialog #panel')).toBeVisible({ timeout: 30_000 });
  expect(promptCalled).toBe(false);
  await page.locator('.vault-zen-dialog #gcd_btn_cancel').click();
  await expect(page.locator('.vault-zen-dialog')).toHaveCount(0);
  await page.evaluate(() => { (window as unknown as { __game: UiFeedbackGame }).__game.itemWindows.closeAll(); });

  // 9b. Trade zen uses .trade-zen-dialog instead of browser prompt()
  await page.evaluate(() => { void (window as unknown as { __game: UiFeedbackGame }).__game.trade.askGold(); });
  await expect(page.locator('.trade-zen-dialog #panel')).toBeVisible({ timeout: 30_000 });
  expect(promptCalled).toBe(false);
  await page.locator('.trade-zen-dialog #gcd_btn_cancel').click();
  await expect(page.locator('.trade-zen-dialog')).toHaveCount(0);

  // 10. Alt alone toggles always-show names; Alt+Z chord does NOT toggle them
  await page.evaluate(async () => {
    const { write } = await import('/js/net/packets.js' as string) as { write(g: string, n: string, v: Record<string, unknown>): Uint8Array };
    const g = (window as unknown as { __game: UiFeedbackGame }).__game;
    g.connection.dispatch(write('ServerToClient', 'MoneyDroppedExtended', { IsFreshDrop: true, Id: 0x2234, PositionX: g.hero.cell.x, PositionY: g.hero.cell.y, Amount: 1000 }));
  });
  await page.keyboard.press('Alt+z');
  expect(await page.evaluate(() => (window as unknown as { __game: UiFeedbackGame }).__game.ground.namesShown)).toBe(false);
  await page.keyboard.press('Alt+z');
  await page.keyboard.press('Alt');
  expect(await page.evaluate(() => (window as unknown as { __game: UiFeedbackGame }).__game.ground.namesShown)).toBe(true);
  await page.keyboard.press('Alt');
  expect(await page.evaluate(() => (window as unknown as { __game: UiFeedbackGame }).__game.ground.namesShown)).toBe(false);

  await expectNoPageErrors(errors);
});
