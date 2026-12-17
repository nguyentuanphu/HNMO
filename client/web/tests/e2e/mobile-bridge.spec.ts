import { test, expect } from '@playwright/test';

test.use({ hasTouch: true, viewport: { width: 844, height: 390 } });

test('MobileBridge enforces Apple 3.1.1 hnmo-store-mode on topup/account, injects safe-area/keyboard vars, and routes Discord window.open externally', async ({ page }) => {
  const openedExternal: string[] = [];
  await page.addInitScript(() => {
    (window as unknown as { __hnmoExt: string[] }).__hnmoExt = [];
    (window as unknown as { HNMONative: Record<string, unknown> }).HNMONative = {
      platform: 'ios',
      isTablet: false,
      storeMode: true,
      openExternalBrowser: (u: string) => {
        (window as unknown as { __hnmoExt: string[] }).__hnmoExt.push(u);
      },
      setKeepAwake: () => {},
      setOrientationMode: () => {},
      getSafeAreaInsets: () => ({ top: 0, right: 47, bottom: 21, left: 47 }),
    };
  });

  await page.route('**/topup/info', (route) => route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify({
      enabled: true,
      accountName: 'test',
      banks: [{ code: 'VCB', name: 'Vietcombank', bin: '970436', account: '123456' }],
      vndPerCoin: 100,
      minimumVnd: 10000,
      coinType: 'WCoinC',
      prefix: 'HNMO',
    }),
  }));

  await page.goto('/topup.html');
  await expect(page.locator('#storeModeTopupNotice')).toBeVisible();
  await expect(page.locator('#topup')).toBeHidden();
  await expect(page.locator('#testPackages')).toBeHidden();

  const htmlClasses = await page.evaluate(() => ({
    storeMode: document.documentElement.classList.contains('hnmo-store-mode'),
    native: document.documentElement.classList.contains('hnmo-native'),
    phone: document.documentElement.classList.contains('hnmo-phone'),
    safeLeft: getComputedStyle(document.documentElement).getPropertyValue('--hnmo-safe-left').trim(),
    safeBottom: getComputedStyle(document.documentElement).getPropertyValue('--hnmo-safe-bottom').trim(),
  }));
  expect(htmlClasses.storeMode).toBe(true);
  expect(htmlClasses.native).toBe(true);
  expect(htmlClasses.phone).toBe(true);
  expect(htmlClasses.safeLeft).toBe('47px');
  expect(htmlClasses.safeBottom).toBe('21px');

  await page.goto('/information.html?page=about');
  await expect(page.locator('a[data-information-label="topup"]')).toBeHidden();
  await expect.poll(async () => page.evaluate(() => document.documentElement.classList.contains('hnmo-store-mode'))).toBe(true);

  await page.goto('/index.html?devlogin=1');
  const routing = await page.evaluate(async () => {
    window.open('https://discord.gg/hnmo-test', '_blank', 'noopener,noreferrer');
    const bridge = (window as unknown as { HNMOMobileBridge?: { openExternalUrl: (u: string) => Promise<void> } }).HNMOMobileBridge;
    await bridge?.openExternalUrl('javascript:alert(1)');
    await bridge?.openExternalUrl('tel:+123456');
    await bridge?.openExternalUrl('intent://scan/#Intent;end');
    await bridge?.openExternalUrl('http://insecure.example');
    const handledEscapes: string[] = [];
    document.addEventListener('keydown', (e) => handledEscapes.push(e.key));
    const backHandled = (window as unknown as { __hnmoHandleBackButton?: () => boolean }).__hnmoHandleBackButton?.();
    return {
      ext: (window as unknown as { __hnmoExt: string[] }).__hnmoExt,
      backHandled,
      handledEscapes,
    };
  });
  openedExternal.push(...routing.ext);
  expect(openedExternal).toEqual(['https://discord.gg/hnmo-test']);
  expect(routing.backHandled).toBe(true);
  expect(routing.handledEscapes).toContain('Escape');
});

test('non-store test-build mode (storeMode: false) keeps topup/cash shop unblocked, and #season=classic / ?season=classic preselect Classic without ticket', async ({ page }) => {
  await page.addInitScript(() => {
    (window as unknown as { HNMONative: Record<string, unknown> }).HNMONative = {
      platform: 'ios',
      isTablet: false,
      storeMode: false,
      openExternalBrowser: () => {},
      setKeepAwake: () => {},
      setOrientationMode: () => {},
      getSafeAreaInsets: () => ({ top: 0, right: 0, bottom: 0, left: 0 }),
    };
  });

  await page.route('**/topup/info', (route) => route.fulfill({
    status: 200,
    contentType: 'application/json',
    body: JSON.stringify({
      enabled: true,
      accountName: 'test',
      banks: [{ code: 'VCB', name: 'Vietcombank', bin: '970436', account: '123456' }],
      vndPerCoin: 100,
      minimumVnd: 10000,
      coinType: 'WCoinC',
      prefix: 'HNMO',
    }),
  }));

  await page.goto('/topup.html');
  await expect(page.locator('#topup')).toBeVisible();
  await expect(page.locator('#storeModeTopupNotice')).toBeHidden();
  expect(await page.evaluate(() => document.documentElement.classList.contains('hnmo-store-mode'))).toBe(false);

  await page.goto('/index.html#season=classic');
  await expect.poll(() => page.evaluate(() => document.body.dataset.preferredSeason ?? '')).toBe('classic');
  await expect(page.locator('#websiteLoginButton')).toHaveAttribute('href', /season=classic/);

  await page.goto('/index.html?season=classic');
  await expect.poll(() => page.evaluate(() => document.body.dataset.preferredSeason ?? '')).toBe('classic');
  await expect(page.locator('#websiteLoginButton')).toHaveAttribute('href', /season=classic/);
});
