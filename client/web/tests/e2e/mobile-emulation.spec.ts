import { expect, test } from '@playwright/test';

// I5: Verify mobile portrait & landscape layout on login/stage without horizontal text overflow.
for (const vp of [
  { name: 'iphone-portrait', width: 390, height: 844 },
  { name: 'iphone-landscape', width: 844, height: 390 },
  { name: 'android-portrait', width: 412, height: 915 },
]) {
  test(`mobile viewport ${vp.name} renders without horizontal overflow`, async ({ page }) => {
    await page.setViewportSize({ width: vp.width, height: vp.height });
    await page.goto('/index.html?devlogin=1');
    await page.waitForLoadState('domcontentloaded');
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    expect(overflow).toBeLessThanOrEqual(2);
  });
}
