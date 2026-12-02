// Essential HUD/bar RML documents must be mounted before __viewerReady becomes true.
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
