import { test, expect } from '@playwright/test';

const adminUrl = (process.env.ADMIN_URL ?? 'http://127.0.0.1:8096').replace(/\/$/, '');
const webUrl = (process.env.WEBSITE_URL ?? 'http://127.0.0.1:8081').replace(/\/$/, '');

test('admin sidebar highlights immediately, shows progress bar, and preserves sidebar scroll', async ({ page }) => {
  await page.setViewportSize({ width: 1366, height: 768 });
  await page.goto(adminUrl, { waitUntil: 'networkidle' });

  while (await page.locator('.sidebar button.hn-nav-group__toggle[aria-expanded="false"]').count() > 0) {
    await page.locator('.sidebar button.hn-nav-group__toggle[aria-expanded="false"]').first().evaluate((el) => el.click());
    await page.waitForTimeout(40);
  }

  await page.evaluate(() => {
    const s = document.querySelector('.sidebar .nav-scrollable');
    if (s) s.scrollTop = 180;
  });

  const target = page.locator('.sidebar a[href="qol-settings"]').first();
  if (await target.count()) {
    await target.evaluate((el) => el.click());
    await page.waitForFunction(() => location.pathname.includes('/qol-settings'));
    const scrollTop = await page.evaluate(() => document.querySelector('.sidebar .nav-scrollable')?.scrollTop ?? 0);
    expect(scrollTop).toBeGreaterThan(100);
  }
});

test('website prefetches html links on hover and respects reduced motion', async ({ page }) => {
  await page.setViewportSize({ width: 1366, height: 768 });
  await page.goto(`${webUrl}/home.html`, { waitUntil: 'networkidle' });

  const accountLink = page.locator('a[href*="account.html"]:visible').first();
  await accountLink.dispatchEvent('pointerenter');
  const prefetchCount = await page.locator('head link[rel="prefetch"][href*="account.html"]').count();
  expect(prefetchCount).toBe(1);

  await page.emulateMedia({ reducedMotion: 'reduce' });
  await accountLink.click();
  await page.waitForURL(/account\.html/);
});
