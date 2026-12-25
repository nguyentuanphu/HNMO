import { expect, test } from '@playwright/test';
import { signInWebsiteFixture, websiteAccountFixture } from './fixtures/websiteAccount.js';

test('play panel stays hidden under #security and failed tab import can retry', async ({ page }) => {
  await websiteAccountFixture(page, 'tester', 'fixture-secret');
  await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
  await page.route('**/website/gift-codes', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/resets', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/account-safety', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/portal/account/missions/state', (route) => route.fulfill({ json: { status: 'off', boardJson: null, characterOnline: false } }));
  await page.route('**/portal/account/vip/state', (route) => route.fulfill({ json: { enabled: false, active: null, offers: [], pending: null, daily: { available: false, claimed: false } } }));
  await page.route('**/portal/account/email/state', (route) => route.fulfill({ json: { enabled: false, email: 'tester@example.test' } }));
  await page.route('**/portal/topup-milestones/account', (route) => route.fulfill({ json: { enabled: false, totalVnd: 0, nextThresholdVnd: 0, steps: [] } }));
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));

  let failVipOnce = true;
  await page.route('**/js/accountVip.js', async (route) => {
    if (failVipOnce) {
      failVipOnce = false;
      await route.abort();
      return;
    }
    await route.continue();
  });

  await page.goto('/account.html#security');
  await signInWebsiteFixture(page, 'tester', 'fixture-secret');

  // #play must NOT be visible under #security
  await expect(page.locator('#play')).toBeHidden();

  // First click on VIP aborts accountVip.js -> failed promise must NOT be cached
  const vipBtn = page.locator('#accountNav button[data-account-section="vip"]');
  await vipBtn.click();
  await page.waitForTimeout(200);

  // Second click retries accountVip.js and loads VIP panel
  await vipBtn.click();
  await expect(page.locator('#account-vip')).toBeVisible();

  // #play is inside #account-overview when overview is opened
  await page.locator('#accountNav button[data-account-section="overview"]').click();
  await expect(page.locator('#play')).toBeVisible();
});
