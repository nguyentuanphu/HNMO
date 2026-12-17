import { expect, test } from '@playwright/test';

test('accountPage supports classic coinRealm across Coins ledger and Transaction History', async ({ page }) => {
  const portalRequests: string[] = [];

  await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic', googleClientId: '' } }));
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));
  await page.route('**/portal/**', (route) => {
    const url = new URL(route.request().url());
    portalRequests.push(`${url.pathname}${url.search}`);

    if (url.pathname === '/portal/session') {
      return route.fulfill({ json: { authenticated: true } });
    }
    if (url.pathname === '/portal/account/overview') {
      const season = url.searchParams.get('season') ?? 's6';
      const wCoinC = season === 'classic' ? 777 : season === 's9' ? 999 : 666;
      return route.fulfill({
        json: {
          loginName: 'testacc',
          season,
          accountOnline: false,
          balances: { wCoinC, wCoinP: 50, goblinPoints: 25 },
          vipLevel: 0,
          vipEnabled: true,
          characters: [],
          history: [],
          marketHistory: [],
          jewelBankHistory: [],
          topUpHistory: [],
          giftCodeHistory: [],
          page: 0,
          hasMore: false,
        },
      });
    }
    if (url.pathname === '/portal/account/vip/state') {
      return route.fulfill({ json: { enabled: false, active: false, level: 0, offers: [] } });
    }
    if (url.pathname === '/portal/market/account') {
      return route.fulfill({
        json: {
          v: 1,
          state: { enabled: true, pendingZen: 0, deliveries: [], listings: [], history: [] },
        },
      });
    }
    if (url.pathname === '/portal/escrow/account') {
      return route.fulfill({
        json: {
          enabled: false,
          reputation: { completedCount: 0, defaultCount: 0 },
          contracts: [],
          owedDeliveries: [],
        },
      });
    }
    return route.fulfill({ json: { enabled: false, gifts: [], missions: [], logins: [], trusted: [] } });
  });

  await page.goto('/account.html?season=classic');
  await expect(page.locator('#accountDashboard')).toBeVisible();

  await page.locator('#accountNav button[data-account-section="coins"]').click();
  const classicBtn = page.locator('#accountCoinRealms button[data-coin-realm="classic"]');
  await expect(classicBtn).toBeVisible({ timeout: 5000 });
  await expect(classicBtn).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('#account-coins .account-balances dd').first()).toHaveText('777');
  expect(portalRequests).toContain('/portal/account/overview?season=classic');

  await page.locator('#accountCoinRealms button[data-coin-realm="s9"]').click();
  await expect(page.locator('#account-coins .account-balances dd').first()).toHaveText('999');
  expect(portalRequests).toContain('/portal/account/overview?season=s9');

  await classicBtn.click();
  await expect(classicBtn).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('#account-coins .account-balances dd').first()).toHaveText('777');

  await page.locator('#accountNav button[data-account-section="history"]').click();
  await expect.poll(() => portalRequests.some((r) => r === '/portal/market/account?season=classic')).toBe(true);
});
