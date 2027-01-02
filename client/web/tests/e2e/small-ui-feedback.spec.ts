// Small UI feedback items:
// 9. Vault zen uses an in-game dialog instead of window.prompt().
// 10. Alt toggles always-show ground item names.
import { test, expect } from '@playwright/test';
import { dismissOnboarding, enterWorld, expectNoPageErrors, moveAndLand } from './helpers.js';

interface UiFeedbackGame {
  hero: { name: string; cell: { x: number; y: number } };
  ground: { namesShown: boolean };
  mapNumber: number;
  online: {
    hero: { cell: { x: number; y: number } };
    cellNextTo(cell: { x: number; y: number }): { x: number; y: number } | null;
    walkTo(cell: { x: number; y: number }): boolean;
    talkTo(c: unknown): void;
    characters: Map<number, { id: number; name: string }>;
  };
  itemWindows: { askMoney(toVault: boolean): Promise<void>; closeAll(): void };
  trade: { isOpen: boolean; requestTrade(id: number): void; askGold(): Promise<void>; cancel(): void };
  connection: { dispatch(bytes: Uint8Array): void };
}

test('vault and trade zen in-game dialogs and Alt ground-names toggle', async ({ page, browser }) => {
  test.setTimeout(5 * 60_000);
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

  // 9b. Trade zen uses .trade-zen-dialog instead of browser prompt() (open a real trade between test0 and test1 first,
  // since askGold() requires an open trade since 6914d0eca).
  const peerCtx = await browser.newContext();
  try {
    const peer = await peerCtx.newPage();
    await enterWorld(peer, 'test1');
    await dismissOnboarding(peer);
    const peerOnLorencia = await peer.evaluate(() => (window as unknown as { __game: UiFeedbackGame }).__game.mapNumber === 0);
    if (!peerOnLorencia) await moveAndLand(peer, 'lorencia');
    const nameB = await peer.evaluate(() => (window as unknown as { __game: UiFeedbackGame }).__game.hero.name);
    const idOfB = () => page.evaluate((n) => {
      for (const c of (window as unknown as { __game: UiFeedbackGame }).__game.online.characters.values()) {
        if (c.name === n) return c.id;
      }
      return null;
    }, nameB);
    await expect(async () => {
      const at = await page.evaluate(() => ({ ...(window as unknown as { __game: UiFeedbackGame }).__game.online.hero.cell }));
      await peer.evaluate((cell) => {
        const o = (window as unknown as { __game: UiFeedbackGame }).__game.online;
        const n = o.cellNextTo(cell);
        if (n) o.walkTo(n);
      }, at);
      await expect.poll(idOfB, { timeout: 30_000 }).not.toBeNull();
    }).toPass({ timeout: 120_000 });
    await page.evaluate((id) => (window as unknown as { __game: UiFeedbackGame }).__game.trade.requestTrade(id), (await idOfB())!);
    await peer.click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
    await expect.poll(() => page.evaluate(() => (window as unknown as { __game: UiFeedbackGame }).__game.trade.isOpen), { timeout: 30_000 }).toBe(true);

    await page.evaluate(() => { void (window as unknown as { __game: UiFeedbackGame }).__game.trade.askGold(); });
    await expect(page.locator('.trade-zen-dialog #panel')).toBeVisible({ timeout: 30_000 });
    expect(promptCalled).toBe(false);
    await page.locator('.trade-zen-dialog #gcd_btn_cancel').click();
    await expect(page.locator('.trade-zen-dialog')).toHaveCount(0);
    await page.evaluate(() => { (window as unknown as { __game: UiFeedbackGame }).__game.trade.cancel(); });
    await expect.poll(() => page.evaluate(() => (window as unknown as { __game: UiFeedbackGame }).__game.trade.isOpen), { timeout: 30_000 }).toBe(false);
  } finally {
    await peerCtx.close().catch(() => undefined);
  }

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
