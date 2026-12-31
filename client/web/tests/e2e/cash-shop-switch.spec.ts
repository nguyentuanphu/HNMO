// The cash shop switch of a season: when the admin panel turns the cash shop off, a player entering the game hides
// the SHOP buttons completely, X opens nothing, and the phone menus' entries are gone. Turned on again, the button
// shows and opens the shop. The switch is always turned on again at the end.
import { test, expect, type Page, type Browser } from '@playwright/test';
import { enterWorld } from './helpers.js';
import { openAdmin } from './server-config-fixture.js';

const ADMIN = process.env.ADMIN_URL ?? 'http://127.0.0.1:8095';

async function setSwitch(browser: Browser, on: boolean): Promise<void> {
  const admin = await browser.newPage();
  try {
    await openAdmin(admin, '/cash-shop-catalog', '#cash-shop-enabled');
    const toggle = admin.locator('#cash-shop-enabled');
    await expect(admin.locator('#cash-shop-note')).toContainText(/classic/i);
    // The page answers clicks once its live connection is up: click until the state shows.
    // Turning off opens a confirmation banner (#cash-shop-confirm-btn).
    await expect(async () => {
      if ((await toggle.isChecked()) !== on) await toggle.click();
      if (!on) {
        const confirm = admin.locator('#cash-shop-confirm-btn');
        if (await confirm.isVisible()) await confirm.click();
      }
      await expect(admin.locator('#cash-shop-state')).toHaveText(on ? /^(On|Bật)$/ : /^(Off|Tắt)/, { timeout: 2_000 });
    }).toPass({ timeout: 60_000 });
    await admin.screenshot({ path: `test-results/cash-shop-switch-${on ? 'on' : 'off'}.png` });
  } finally {
    await admin.close();
  }
}

async function shopButtonShown(page: Page): Promise<boolean> {
  return page.evaluate(() => {
    const button = document.querySelector('.rml-main_frame')?.shadowRoot?.querySelector<HTMLElement>('#btn_cshop');
    if (!button) return false;
    const style = getComputedStyle(button);
    return style.display !== 'none' && style.visibility !== 'hidden';
  });
}

async function emptyShopSlotCovered(page: Page): Promise<boolean> {
  return page.evaluate(() => {
    const root = document.querySelector('.rml-main_frame')?.shadowRoot;
    const slot = root?.querySelector<HTMLElement>('#frame_cshop_empty');
    if (!slot) return false;
    const style = getComputedStyle(slot);
    const rect = slot.getBoundingClientRect();
    return style.display !== 'none' && style.visibility !== 'hidden' && rect.width > 0 && rect.height > 0 && style.backgroundImage !== 'none';
  });
}

async function clickShopButton(page: Page): Promise<void> {
  await page.locator('.rml-main_frame #btn_cshop').click();
}

// The switch is a server setting shared by every spec after this one on the same demo server (one worker, one shard).
// The `finally` below turns it on again after a failed check, but not after a test timeout, when Playwright stops the
// test body: then the shop would stay off for the rest of the shard (cash-shop, auto-play-*, bottom-hud-bar ...). This
// hook has its own time and runs in both cases; turning on a switch that is already on does nothing.
test.afterAll(async ({ browser }, testInfo) => {
  testInfo.setTimeout(3 * 60_000);
  await setSwitch(browser, true);
});

test('a season whose cash shop is off hides the SHOP button completely, and X opens nothing', async ({ page, browser }) => {
  test.setTimeout(8 * 60_000);
  try {
    await setSwitch(browser, false);
    await enterWorld(page, 'test5');
    await expect(page.locator('.rml-main_frame #hud_layout')).toBeVisible({ timeout: 60_000 });
    await page.waitForTimeout(3_000);
    await expect(page.locator('body.hnmo-no-cash-shop')).toHaveCount(1);
    // When Cash Shop is OFF, the shop button must not be shown at all, #frame_cshop_empty covers the slot, and X opens nothing.
    expect(await shopButtonShown(page)).toBe(false);
    expect(await emptyShopSlotCovered(page)).toBe(true);
    await page.keyboard.press('x');
    await page.waitForTimeout(2_000);
    await expect(page.locator('.rml-in_game_shop')).toHaveCount(0);
    await expect(page.locator('.message-dialog')).toHaveCount(0);
    await page.screenshot({ path: 'test-results/cash-shop-off-game.png' });
    // No free coins either: the missions window (J) promises none.
    await page.keyboard.press('j');
    const missionsText = () => page.evaluate(() => document.querySelector('.rml-hnmo_missions')?.shadowRoot?.textContent ?? '');
    await expect.poll(async () => (await missionsText()).length, { timeout: 60_000 }).toBeGreaterThan(40);
    await page.waitForTimeout(2_000);
    expect(await missionsText()).not.toMatch(/Goblin Point|W Coin/);
    await page.screenshot({ path: 'test-results/cash-shop-off-missions.png' });
    await page.keyboard.press('j');
  } finally {
    await setSwitch(browser, true);
  }

  // On again: a player entering the game has the button.
  await enterWorld(page, 'test5');
  await expect(page.locator('.rml-main_frame #hud_layout')).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('body.hnmo-no-cash-shop')).toHaveCount(0, { timeout: 30_000 });
  expect(await shopButtonShown(page)).toBe(true);
  await clickShopButton(page);
  await expect(page.locator('.rml-in_game_shop #panel')).toBeVisible({ timeout: 90_000 });
});
