// Floating Ultimate Autoplay HUD bar (#hnmo-ultimate-hud) is removed/unified into Window 1 (i542).
import { test, expect } from '@playwright/test';
import { dismissOnboarding, enterWorld, expectNoPageErrors } from './helpers.js';

test('Floating Ultimate HUD bar stays hidden and unified inside Window 1 (i542)', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  await enterWorld(page, 'test400');
  await dismissOnboarding(page);

  const hud = page.locator('#hnmo-ultimate-hud');
  await expect(hud).toBeHidden({ timeout: 60_000 });

  await page.keyboard.press('Alt+z');
  const setupCfg = page.locator('.rml-mu_helper_config');
  await expect(setupCfg.locator('#panel')).toBeVisible({ timeout: 90_000 });
  await expect(setupCfg.locator('#hnmo_autoplay_onepage')).toBeVisible();
  await expect(setupCfg.locator('#hnmo_autoplay_onepage input[data-uap-key="showUltimateHud"]')).toHaveCount(0);
  await setupCfg.locator('#btn_exit').click();
  await expect(setupCfg).toHaveCount(0);
  await expect(hud).toBeHidden({ timeout: 60_000 });
  await expectNoPageErrors(errors);
});
