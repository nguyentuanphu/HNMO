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
  await expect(page.locator('#paymentsBetaNotice')).toBeHidden();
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
  await expect(page.locator('#paymentsBetaNotice')).toBeVisible();
  await expect(page.locator('#storeModeTopupNotice')).toBeHidden();
  expect(await page.evaluate(() => document.documentElement.classList.contains('hnmo-store-mode'))).toBe(false);

  await page.goto('/index.html#season=classic');
  await expect.poll(() => page.evaluate(() => document.body.dataset.preferredSeason ?? '')).toBe('classic');
  await expect(page.locator('#websiteLoginButton')).toHaveAttribute('href', /season=classic/);

  await page.goto('/index.html?season=classic');
  await expect.poll(() => page.evaluate(() => document.body.dataset.preferredSeason ?? '')).toBe('classic');
  await expect(page.locator('#websiteLoginButton')).toHaveAttribute('href', /season=classic/);
});

test('hnmoNativeChannel WebMessageListener works in top frame, blocks iframes, and skips passive RmlUi HUD docs (M1/M2)', async ({ page }) => {
  await page.addInitScript(() => {
    (window as unknown as { __hnmoChannelMsgs: Array<Record<string, unknown>> }).__hnmoChannelMsgs = [];
    (window as unknown as { hnmoNativeChannel: { postMessage: (m: string) => void; onmessage: ((ev: { data: string }) => void) | null } }).hnmoNativeChannel = {
      postMessage: (m: string) => {
        (window as unknown as { __hnmoChannelMsgs: Array<Record<string, unknown>> }).__hnmoChannelMsgs.push(JSON.parse(m));
      },
      onmessage: null,
    };
  });

  await page.goto('/index.html');

  const topFrameResult = await page.evaluate(async () => {
    const channel = (window as unknown as { hnmoNativeChannel: { onmessage: ((ev: { data: string }) => void) | null } }).hnmoNativeChannel;
    channel.onmessage?.({ data: JSON.stringify({ top: 44, right: 0, bottom: 20, left: 0 }) });
    const bridge = (window as unknown as {
      HNMOMobileBridge?: {
        isNative: boolean;
        platform: string;
        openExternalUrl: (u: string) => Promise<void>;
        haptic: (k: string) => void;
      };
    }).HNMOMobileBridge;

    await bridge?.openExternalUrl('https://discord.gg/hnmo-channel');

    // M2: Passive HUD docs (rml-siege_warfare, rml-crywolf + custom data-passive="true") must NOT block back navigation
    (window as unknown as { __game?: unknown }).__game = undefined;
    const stage = document.getElementById('stage') as HTMLElement | null;
    if (stage) stage.style.display = 'none';
    for (const overlay of document.querySelectorAll<HTMLElement>('dialog[open], .confirm-dialog, .game-dialog, .hnmo-panel-backdrop, .hnmo-modal, .rml-document')) {
      overlay.hidden = true;
      overlay.style.display = 'none';
      if (overlay instanceof HTMLDialogElement && overlay.open) overlay.close();
    }
    const siege = document.createElement('div');
    siege.className = 'rml-document rml-siege_warfare';
    const crywolf = document.createElement('div');
    crywolf.className = 'rml-document rml-crywolf';
    const customPassive = document.createElement('div');
    customPassive.className = 'rml-document rml-custom_passive';
    customPassive.dataset.passive = 'true';
    document.body.append(siege, crywolf, customPassive);

    const escapeKeys: string[] = [];
    document.addEventListener('keydown', (e) => {
      if (e.key === 'Escape') escapeKeys.push(e.key);
    });
    const handledPassiveBack = (window as unknown as { __hnmoHandleBackButton?: () => boolean }).__hnmoHandleBackButton?.();
    const escapeCountAfterPassive = escapeKeys.length;

    // Verify a non-passive RmlUi dialog STILL dispatches Escape cleanly
    const activeModal = document.createElement('div');
    activeModal.className = 'rml-document rml-inventory_window';
    document.body.append(activeModal);
    const handledModalBack = (window as unknown as { __hnmoHandleBackButton?: () => boolean }).__hnmoHandleBackButton?.();

    return {
      isNative: bridge?.isNative,
      platform: bridge?.platform,
      safeTop: getComputedStyle(document.documentElement).getPropertyValue('--hnmo-safe-top').trim(),
      safeBottom: getComputedStyle(document.documentElement).getPropertyValue('--hnmo-safe-bottom').trim(),
      escapeCountAfterPassive,
      escapeCountAfterModal: escapeKeys.length,
      handledPassiveBack,
      handledModalBack,
      msgs: (window as unknown as { __hnmoChannelMsgs: Array<Record<string, unknown>> }).__hnmoChannelMsgs,
    };
  });

  expect(topFrameResult.isNative).toBe(true);
  expect(topFrameResult.platform).toBe('android');
  expect(topFrameResult.safeTop).toBe('44px');
  expect(topFrameResult.safeBottom).toBe('20px');
  expect(topFrameResult.escapeCountAfterPassive).toBe(0);
  expect(topFrameResult.escapeCountAfterModal).toBe(1);
  expect(topFrameResult.handledPassiveBack).toBe(true);
  expect(topFrameResult.handledModalBack).toBe(true);
  expect(topFrameResult.msgs.some((m) => m.action === 'openExternalBrowser' && m.url === 'https://discord.gg/hnmo-channel')).toBe(true);
  expect(topFrameResult.msgs.some((m) => m.action === 'goToLauncher')).toBe(true);

  // Nested iframe with hnmoNativeChannel exposed MUST NOT post to native channel
  const iframeBlocked = await page.evaluate(async () => {
    const iframe = document.createElement('iframe');
    document.body.appendChild(iframe);
    const iw = iframe.contentWindow as unknown as Window & {
      __iframeMsgs?: string[];
      hnmoNativeChannel?: { postMessage: (m: string) => void; onmessage: null };
    };
    const iframeMsgs: string[] = [];
    iw.hnmoNativeChannel = {
      postMessage: (m: string) => iframeMsgs.push(m),
      onmessage: null,
    };
    const mod = await (iw as unknown as { eval: (s: string) => Promise<{ MobileBridge: new () => { haptic: (k: string) => void; returnToServerPicker: () => void } }> }).eval(
      'import("/js/mobileBridge.js")',
    );
    const b = new mod.MobileBridge();
    b.haptic('crit');
    return iframeMsgs;
  });
  expect(iframeBlocked).toEqual([]);
});
