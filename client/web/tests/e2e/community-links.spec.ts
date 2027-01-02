import { expect, test } from '@playwright/test';
import { enterWorld } from './helpers.js';
import { STAGE_GROUPS } from './serverChoice.js';

test('F3: stage and server choice show discreet HNMO + Facebook links, hidden in-world, present in menu', async ({ page }) => {
  test.setTimeout(4 * 60_000);
  await page.route(/^https:\/\/(hnmo\.au|www\.facebook\.com)\//, (route) =>
    route.fulfill({ status: 200, contentType: 'text/html', body: '<html><body>ok</body></html>' }),
  );

  // Desktop 1440: server choice / stage shows both links, clicking opens new tab without navigating away.
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', 'test400');
  await page.fill('#password', 'test400');
  await page.click('button.primary');
  await page.waitForSelector(`${STAGE_GROUPS}, #characters .choice`, { timeout: 60_000 });

  const webLink = page.locator('#hnmoStageWebsite');
  const fbLink = page.locator('#hnmoStageFacebook');
  await expect(webLink).toBeVisible();
  await expect(fbLink).toBeVisible();
  await expect(webLink).toHaveAttribute('href', 'https://hnmo.au');
  await expect(fbLink).toHaveAttribute('href', 'https://www.facebook.com/hnmodevelopments');
  await expect(webLink).toHaveAttribute('target', '_blank');
  await expect(webLink).toHaveAttribute('rel', /noopener/);
  await page.screenshot({ path: 'test-results/f3-stage-desktop-1440.png' });

  const gameUrlBefore = page.url();
  const [popup] = await Promise.all([page.waitForEvent('popup'), webLink.click()]);
  expect(popup.url()).toContain('hnmo.au');
  await popup.close();
  expect(page.url()).toBe(gameUrlBefore);

  // Phone 390: links stay visible and clear of existing controls.
  await page.setViewportSize({ width: 390, height: 844 });
  await expect(webLink).toBeVisible();
  await expect(fbLink).toBeVisible();
  await page.screenshot({ path: 'test-results/f3-stage-phone-390.png' });

  // Enter world: corner links are hidden from the 3D play HUD, and Settings menu has the links row.
  await page.setViewportSize({ width: 1440, height: 900 });
  await enterWorld(page, 'test400');
  await expect(page.locator('#hnmoCommunityCorner')).toBeHidden();

  await page.evaluate(() => (document.activeElement as HTMLElement | null)?.blur());
  await page.keyboard.press('o');
  await page.waitForSelector('.rml-option_window #panel', { timeout: 30_000 });
  const interfaceTab = page.locator('.rml-option_window .option-tab-btn').nth(4);
  if (await interfaceTab.isVisible()) await interfaceTab.click();
  const menuRow = page.locator('#hnmo_community_links');
  await expect(menuRow).toBeVisible({ timeout: 30_000 });
  await expect(menuRow.locator('a[href="https://hnmo.au"]')).toHaveAttribute('target', '_blank');
  await expect(menuRow.locator('a[href="https://www.facebook.com/hnmodevelopments"]')).toHaveAttribute('target', '_blank');
  await menuRow.screenshot({ path: 'test-results/f3-menu-row.png' });
});
