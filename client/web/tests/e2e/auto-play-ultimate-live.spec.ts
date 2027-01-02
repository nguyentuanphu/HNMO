// Ultimate Autoplay with a real server: a player without VIP gets the admin's Free/VIP policy on entering the world
// (the VIP-only functions are locked in the Alt+Z panel), and when the admin panel's "Ultimate Autoplay" page
// switches a function to Free and saves, the player in the game gets it at once, without entering again.
// Run on a fresh, isolated demo server with the admin panel available.
import { expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';
import { formValues, openAdmin, requireIsolatedDemo, saveAdmin, test, withAdminPage } from './server-config-fixture.js';

interface Extras { policy: { enabled: boolean; isVip: boolean }; isFeatureAllowed(key: string): boolean; isFeatureVipLocked(key: string): boolean }
type Win = Window & { __game: { autoPlayExtras?: Extras } };

const autoplayPath = '/ultimate-autoplay';
const saveButton = '#uap-admin-save';
const potions = '#uap-mode-potions';
const policy = '#uap-admin-settings input, #uap-admin-settings select';

test.describe.configure({ retries: 0 });
test.beforeEach(requireIsolatedDemo);
const allowed = (page: Page, key: string) => page.evaluate((k) => (window as unknown as Win).__game.autoPlayExtras?.isFeatureAllowed(k) ?? null, key);
const vipLocked = (page: Page, key: string) => page.evaluate((k) => (window as unknown as Win).__game.autoPlayExtras?.isFeatureVipLocked(k) ?? null, key);

async function setPotions(admin: Page, mode: string): Promise<void> {
  const input = admin.locator(potions);
  if (await input.inputValue() !== mode) {
    await input.selectOption(mode);
    await saveAdmin(admin, saveButton, /Saved Ultimate Autoplay settings|Đã lưu cài đặt Autoplay Toàn Diện/i);
  }
  await openAdmin(admin, autoplayPath, potions);
  await expect(admin.locator(potions)).toHaveValue(mode);
}

test('the admin page sets Free or VIP, and a player in the game gets it at once', async ({ page, browser, serverConfig }) => {
  test.setTimeout(6 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  const initial = await withAdminPage(browser, async admin => {
    await openAdmin(admin, autoplayPath, potions);
    return { potions: await admin.locator(potions).inputValue(), policy: await formValues(admin.locator(policy)) };
  });
  serverConfig.register(() => withAdminPage(browser, async admin => {
    await openAdmin(admin, autoplayPath, potions);
    await setPotions(admin, initial.potions);
    expect(await formValues(admin.locator(policy)), 'saved Ultimate Autoplay policy').toEqual(initial.policy);
  }));
  await serverConfig.write(() => withAdminPage(browser, async admin => {
    await openAdmin(admin, autoplayPath, potions);
    await setPotions(admin, '3');
    await admin.screenshot({ path: 'test-results/ultimate-autoplay-admin.png', fullPage: true });
  }));

  await enterWorld(page, 'test9');
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.autoPlayExtras?.policy.enabled ?? false), { timeout: 30_000 }).toBe(true);
  expect(await page.evaluate(() => (window as unknown as Win).__game.autoPlayExtras?.policy.isVip)).toBe(false);
  expect(await allowed(page, 'sparkleGuide')).toBe(true);
  expect(await allowed(page, 'manaSdPotions')).toBe(false);
  expect(await vipLocked(page, 'manaSdPotions')).toBe(true);
  await page.keyboard.press('Alt+z');
  const helperCfg = page.locator('.rml-mu_helper_config');
  await expect(helperCfg.locator('#panel')).toBeVisible();
  await expect(helperCfg.locator('#hnmo_autoplay_onepage')).toBeVisible();
  await helperCfg.locator('#hnmo_autoplay_onepage [data-ap-tab="1"]').click();
  await expect(helperCfg.locator('#hnmo_autoplay_onepage [data-ap-section="recovery"]')).toContainText(/VIP 2\+|VIP CAO/);
  await page.screenshot({ path: 'test-results/ultimate-autoplay-locked.png' });
  await helperCfg.locator('#hnmo-ap-close').click();
  await expect(helperCfg).toHaveCount(0);

  // The admin makes the potions free: the player gets it without entering the world again or opening the panel.
  await serverConfig.write(() => withAdminPage(browser, async admin => {
    await openAdmin(admin, autoplayPath, potions);
    await setPotions(admin, '1');
  }));
  await expect.poll(() => allowed(page, 'manaSdPotions'), { timeout: 30_000 }).toBe(true);
  expect(await vipLocked(page, 'manaSdPotions')).toBe(false);
  await expectNoPageErrors(errors);
});
