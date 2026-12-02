// Essential HUD/bar RML documents must be mounted before __viewerReady becomes true,
// and Alt+Z must open mu_helper_config promptly without being blocked by non-essential RML prewarms.
import { test, expect } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

test('essential UI is mounted when __viewerReady becomes true even when RML fetches are delayed', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));

  await page.route('**/Interface/RmlUi/**/main_frame.rml', async (route) => {
    await new Promise((resolve) => setTimeout(resolve, 2_000));
    await route.continue();
  });
  await page.route('**/Interface/RmlUi/**/mu_helper_bar.rml', async (route) => {
    await new Promise((resolve) => setTimeout(resolve, 2_000));
    await route.continue();
  });

  await enterWorld(page, 'test6');

  // Synchronous check right after __viewerReady: no polling, no waiting.
  const mounted = await page.evaluate(() => ({
    hudLayout: document.querySelector('.rml-main_frame')?.shadowRoot?.querySelector('#hud_layout') !== null,
    itemSlots: document.querySelector('.rml-main_frame')?.shadowRoot?.querySelector('#item_slots') !== null,
    helperBar: document.querySelector('.rml-mu_helper_bar')?.shadowRoot?.querySelector('#panel') !== null,
    buffStrip: document.querySelector('.rml-buff_strip') !== null,
  }));
  expect(mounted).toEqual({
    hudLayout: true,
    itemSlots: true,
    helperBar: true,
    buffStrip: true,
  });

  await expect(page.locator('.rml-main_frame #hud_layout')).toBeVisible();
  await expect(page.locator('.rml-main_frame #item_slots')).toBeVisible();
  await expect(page.locator('.rml-mu_helper_bar #panel')).toBeVisible();
  await expectNoPageErrors(errors);
});

test('Alt+Z opens mu_helper_config promptly without waiting on slow non-essential RML prewarms', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));

  await page.route('**/Interface/RmlUi/**/{siege_warfare,crywolf,duel_window,gens_ranking,castle_window}.rml', async (route) => {
    await new Promise((resolve) => setTimeout(resolve, 15_000));
    await route.continue();
  });

  await enterWorld(page, 'test6');
  const start = Date.now();
  await page.keyboard.press('Alt+z');
  await expect(page.locator('.rml-mu_helper_config #panel')).toBeVisible({ timeout: 10_000 });
  expect(Date.now() - start).toBeLessThan(10_000);
  await expectNoPageErrors(errors);
});
