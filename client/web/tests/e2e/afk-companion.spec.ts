import { expect, test } from '@playwright/test';
import { signInWebsiteFixture, websiteAccountFixture } from './fixtures/websiteAccount.js';

test('AFK watch shows level, map, health, found items, stop button, EN/VI, and phone viewport', async ({ page }) => {
  let autoPlayEnabled = true;
  let offLevelEnabled = false;
  const actions: string[] = [];

  await websiteAccountFixture(page, 'player1', 'secret123');
  await page.route('**/portal/account/overview*', async (route) => {
    await route.fulfill({
      json: {
        loginName: 'player1',
        accountOnline: true,
        balances: { wCoinC: 0, wCoinP: 0, goblinPoints: 0 },
        vipLevel: 0,
        characters: [{ name: 'KnightHero', className: 'Blade Knight', level: 325, resets: 4, map: 57, online: true }],
        history: [],
        page: 0,
        hasMore: false,
      },
    });
  });

  await page.route('**/portal/afk-companion/status*', async (route) => {
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        schemaVersion: 1,
        realmKey: 's6',
        characterName: 'KnightHero',
        level: 325,
        reset: 4,
        expPerHour: 120000,
        hp: 1450,
        maxHp: 2100,
        mp: 400,
        maxMp: 500,
        sd: 800,
        maxSd: 1000,
        mapId: 57,
        mapName: 'Kanturu',
        x: 112,
        y: 88,
        potionsLeft: 42,
        freeBagSlots: 19,
        autoPlayEnabled,
        offLevelEnabled,
        summary: { durationSeconds: 1800, levelsGained: 3, resetsGained: 0, rareDrops: ['Jewel of Bless'], deaths: 0, zenDelta: 55000 },
        lootFeed: [
          {
            itemName: 'Jewel of Bless',
            tooltipSummary: 'Upgrade jewel',
            level: 0,
            isExcellent: false,
            isAncient: false,
            isRare: true,
          },
          {
            itemName: 'Dragon Armor &amp; Helm',
            tooltipSummary: '+9 Luck',
            level: 9,
            isExcellent: true,
            isAncient: false,
            isRare: false,
          },
        ],
        alerts: [],
      }),
    });
  });

  await page.route('**/portal/afk-companion/action*', async (route) => {
    const body = route.request().postDataJSON() as { action?: string };
    actions.push(body.action ?? '');
    if (body.action === 'ToggleAutoPlay') autoPlayEnabled = false;
    if (body.action === 'ToggleOffLevel') offLevelEnabled = false;
    await route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        success: true,
        action: body.action ?? '',
        appliedState: false,
        message: 'stopped_autoplay',
      }),
    });
  });

  await page.setViewportSize({ width: 375, height: 667 });
  await page.goto('/account.html#afk-companion');
  await signInWebsiteFixture(page, 'player1', 'secret123');

  const section = page.locator('#account-afk-companion');
  await expect(section).toBeVisible();
  await expect(section).toContainText('325 (Reset 4)');
  await expect(section).toContainText('Kanturu (112, 88)');
  await expect(section).toContainText('1450 / 2100 (69%)');
  await expect(section).toContainText('400 / 500 (80%)');
  await expect(section).toContainText('800 / 1000 (80%)');
  await expect(section).toContainText('Jewel of Bless');
  await expect(section).toContainText('Dragon Armor & Helm +9');

  await section.getByRole('button', { name: 'Stop Auto Play' }).click();
  expect(actions).toEqual(['ToggleAutoPlay']);
  await expect(section).toContainText('Auto Play: OFF');

  await page.locator('header [data-account-language="vi"]').click();
  await expect(section).toContainText('Cấp độ');
  await expect(section).toContainText('Bản đồ');
  await expect(section).toContainText('Máu (HP)');
  await expect(section).toContainText('Đồ đã nhặt');

  const noHorizontalOverflow = await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1);
  expect(noHorizontalOverflow).toBe(true);
});

test('AFK watch tab is hidden when Hub or host turns mobile_afk_companion off', async ({ page }) => {
  await websiteAccountFixture(page, 'player1', 'secret123');
  await page.route('**/portal/account/overview*', async (route) => {
    await route.fulfill({
      json: {
        loginName: 'player1',
        accountOnline: true,
        balances: { wCoinC: 0, wCoinP: 0, goblinPoints: 0 },
        vipLevel: 0,
        characters: [{ name: 'KnightHero', className: 'Blade Knight', level: 325, resets: 4, map: 57, online: true }],
        history: [],
        page: 0,
        hasMore: false,
      },
    });
  });
  await page.route('**/portal/afk-companion/status*', async (route) => {
    await route.fulfill({
      status: 403,
      contentType: 'application/json',
      body: JSON.stringify({ error: 'feature_disabled', feature: 'mobile_afk_companion' }),
    });
  });

  await page.setViewportSize({ width: 1280, height: 720 });
  await page.goto('/account.html');
  await signInWebsiteFixture(page, 'player1', 'secret123');

  await expect(page.locator('#accountDashboard')).toBeVisible();
  for (const tab of await page.locator('[data-account-section="afk-companion"]').all()) {
    await expect(tab).toBeHidden();
  }
});
