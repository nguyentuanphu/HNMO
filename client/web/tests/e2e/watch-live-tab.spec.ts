// Account page "Watch live" / "Xem live" tab (#hnmoLiveTab-watch): mounts the live-watch.html
// iframe across desktop & phone viewports in EN and VI without horizontal overflow, and disposes
// the iframe when switching to another tab.
import { test, expect, type Page } from '@playwright/test';
import { signInWebsiteFixture, websiteAccountFixture } from './fixtures/websiteAccount.js';

async function setupWatchLiveAccount(page: Page, language: 'en' | 'vi'): Promise<void> {
  await websiteAccountFixture(page, 'tester', 'fixture-secret');
  await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
  await page.route('**/website/gift-codes', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/resets', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/account-safety', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));
  await page.route('**/api/website/launcher-info', (route) => route.fulfill({ json: { seasons: [{ id: 's6', name: 'Season 6.3' }, { id: 's9', name: 'Season 9' }] } }));
  await page.route('**/portal/account/overview', (route) => route.fulfill({
    json: {
      loginName: 'tester',
      accountOnline: true,
      balances: { wCoinC: 100, wCoinP: 50, goblinPoints: 25 },
      vipLevel: 1,
      characters: [{ name: 'Hero', className: 'Blade Master', classNameVi: 'Kiếm Sư', level: 400, resets: 5, map: 0, online: true }],
      history: [],
      page: 0,
      hasMore: false,
    },
  }));
  await page.route('**/portal/account/live/state*', (route) => route.fulfill({
    json: {
      realm: 's6',
      character: {
        characterName: 'Hero', realm: 's6', mode: 'offlevel', level: 400, masterLevel: 20, mapId: 0, mapName: 'Lorencia',
        x: 125, y: 130, currentHealth: 4500, maxHealth: 5000, currentMana: 100, maxMana: 200, currentZen: 2000000000,
        pickupEnabled: true, expPerHour: 1250000, kills: 12, deaths: 0, rareDrops: 2, healingPotions: 150,
        timeRemainingSeconds: 7200, experiencePercent: 45.2, huntingArea: { x: 125, y: 130, range: 6 },
      },
      bag: { cols: 8, rows: 8, usedSlots: 0, totalSlots: 64, full: false, items: [] },
      isAlive: true,
      vipLevel: 1,
    },
  }));
  await page.route('**/portal/account/live/minimap*', (route) => route.fulfill({ json: { mapId: 0, mapName: 'Lorencia', centerX: 125, centerY: 130, markers: [] } }));
  await page.route('**/portal/account/live/loot*', (route) => route.fulfill({ json: { filter: 'all', items: [] } }));
  await page.route('**/portal/account/live/history*', (route) => route.fulfill({ json: { realm: 's6', characterName: 'Hero', days: [] } }));
  await page.route('**/portal/account/live/alerts/state*', (route) => route.fulfill({ json: { subscriptions: [], vapidPublicKey: null } }));
  await page.route('**/portal/account/live/spectate*', (route) => route.fulfill({ json: { ok: true } }));
  await page.route('**/portal/account/live/stream*', (route) => route.fulfill({ status: 200, contentType: 'text/event-stream', body: '' }));

  await page.goto(`/account.html?lang=${language}#live-view`);
  await signInWebsiteFixture(page, 'tester', 'fixture-secret');
  const langButton = page.locator(`[data-site-language="${language}"]`).first();
  if (await langButton.isVisible().catch(() => false)) {
    await langButton.click();
  }
}

for (const lang of ['en', 'vi'] as const) {
  test(`Watch live tab mounts live-watch frame and disposes on tab switch (${lang})`, async ({ page }) => {
    await setupWatchLiveAccount(page, lang);
    const watchTab = page.locator('#hnmoLiveTab-watch');
    await expect(watchTab).toBeVisible();
    await expect(watchTab).toHaveText(lang === 'vi' ? 'Xem live' : 'Watch live');

    for (const vp of [
      { width: 1024, height: 768 },
      { width: 844, height: 390 },
      { width: 390, height: 844 },
    ]) {
      await page.setViewportSize(vp);
      await watchTab.click();
      const frame = page.locator('#account-live-view iframe[src="/live-watch.html"]');
      await expect(frame).toBeVisible();
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1);
      expect(overflow, `watch-live overflow (${lang}, ${vp.width}x${vp.height})`).toBe(false);
    }

    await page.locator('#hnmoLiveTab-stats').click();
    await expect(page.locator('#account-live-view iframe[src="/live-watch.html"]')).toHaveCount(0);
  });
}
