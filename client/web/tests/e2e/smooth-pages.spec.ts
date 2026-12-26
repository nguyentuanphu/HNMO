import { test, expect } from '@playwright/test';

const adminUrl = (process.env.ADMIN_URL ?? 'http://127.0.0.1:8096').replace(/\/$/, '');
const webUrl = (process.env.WEBSITE_URL ?? 'http://127.0.0.1:8081').replace(/\/$/, '');

test('admin sidebar highlights immediately, shows progress bar, and preserves sidebar scroll', async ({ page }) => {
  await page.setViewportSize({ width: 1366, height: 768 });
  await page.goto(adminUrl, { waitUntil: 'networkidle' });

  while (await page.locator('.sidebar button.hn-nav-group__toggle[aria-expanded="false"]').count() > 0) {
    await page.locator('.sidebar button.hn-nav-group__toggle[aria-expanded="false"]').first().evaluate((el) => (el as HTMLElement).click());
    await page.waitForTimeout(40);
  }

  await page.evaluate(() => {
    const s = document.querySelector('.sidebar .nav-scrollable');
    if (s) s.scrollTop = 180;
  });

  const target = page.locator('.sidebar a[href="qol-settings"]').first();
  if (await target.count()) {
    await target.evaluate((el) => (el as HTMLElement).click());
    await page.waitForFunction(() => location.pathname.includes('/qol-settings'));
    const scrollTop = await page.evaluate(() => document.querySelector('.sidebar .nav-scrollable')?.scrollTop ?? 0);
    expect(scrollTop).toBeGreaterThan(100);

    // Subsequent scroll + live content mutation must NOT jump the sidebar back to 180
    await page.evaluate(() => {
      const s = document.querySelector('.sidebar .nav-scrollable');
      if (s) s.scrollTop = 420;
      const content = document.querySelector('main article.content');
      if (content) content.appendChild(document.createComment('live-update'));
    });
    await page.waitForTimeout(60);
    const afterLive = await page.evaluate(() => document.querySelector('.sidebar .nav-scrollable')?.scrollTop ?? 0);
    expect(afterLive).toBeGreaterThan(350);

    // Clicking the currently active item must NOT activate the 6s progress bar
    await target.evaluate((el) => (el as HTMLElement).click());
    const progressActive = await page.evaluate(() => document.getElementById('hn-nav-progress')?.classList.contains('is-active') ?? false);
    expect(progressActive).toBe(false);
  }
});

test('website prefetches html links on hover, respects reduced motion, and does not blank on prevented click', async ({ page }) => {
  await page.setViewportSize({ width: 1366, height: 768 });
  await page.goto(`${webUrl}/home.html`, { waitUntil: 'networkidle' });

  const accountLink = page.locator('a[href*="account.html"]:visible').first();
  await accountLink.dispatchEvent('pointerenter');
  const prefetchCount = await page.locator('head link[rel="prefetch"][href*="account.html"]').count();
  expect(prefetchCount).toBe(1);

  // Simulate browser without CSSViewTransitionRule + prevented click (e.g. Play button)
  await page.evaluate(() => {
    delete (window as unknown as Record<string, unknown>).CSSViewTransitionRule;
    const link = document.querySelector('a[href*="account.html"]');
    link?.addEventListener('click', (e) => e.preventDefault(), { once: true });
  });
  await accountLink.click();
  const hasLeaving = await page.evaluate(() => document.documentElement.classList.contains('hn-leaving'));
  expect(hasLeaving).toBe(false);

  await page.emulateMedia({ reducedMotion: 'reduce' });
  await accountLink.click();
  await page.waitForURL(/account\.html/);
});
