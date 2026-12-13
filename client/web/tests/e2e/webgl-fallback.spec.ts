import { test, expect } from '@playwright/test';

test('shows clear EN/VI message with no uncaught error when WebGL is unavailable', async ({ page }) => {
  const pageErrors: string[] = [];
  page.on('pageerror', (err) => pageErrors.push(err.message));

  const autoErrorPayloads: Record<string, unknown>[] = [];
  await page.route('**/api/auto-error', async (route) => {
    autoErrorPayloads.push(route.request().postDataJSON() as Record<string, unknown>);
    await route.continue();
  });

  await page.addInitScript(() => {
    const orig = HTMLCanvasElement.prototype.getContext;
    HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement, type: string, ...args: unknown[]) {
      if (type === 'webgl' || type === 'webgl2' || type === 'experimental-webgl') return null;
      return orig.call(this, type, ...(args as []));
    } as typeof orig;
  });

  await page.goto('/index.html');

  const card = page.locator('#webgl-unavailable');
  await expect(card).toBeVisible();
  await expect(card).toContainText("Your browser or device can't run the 3D game");
  await expect(card).toContainText('Chrome');
  await expect(card).toContainText('Edge');
  await expect(card).toContainText('Safari');
  await expect(card).toContainText('Update the browser');
  await expect(card).toContainText('Try another device');

  // Switch to Vietnamese
  await card.getByRole('button', { name: 'Tiếng Việt' }).click();
  await expect(card).toContainText('Trình duyệt hoặc thiết bị của bạn không thể chạy game 3D');
  await expect(card).toContainText('Cập nhật trình duyệt');
  await expect(card).toContainText('Thử thiết bị khác');

  expect(pageErrors).toEqual([]);
  await expect.poll(() => autoErrorPayloads.length).toBe(1);
  expect(autoErrorPayloads[0]?.kind).toBe('webgl');
});

test('shows context-loss message and does not loop reload more than once per minute', async ({ page }) => {
  await page.addInitScript(() => {
    // Pretend an automatic reload already happened 5 seconds ago so the page stays open for assertions.
    window.sessionStorage.setItem('hnmo.webgl.lastReloadAt', String(Date.now() - 5_000));
  });

  await page.goto('/index.html');
  await page.waitForFunction(() => Boolean((window as unknown as { __game?: unknown }).__game));

  await page.evaluate(() => {
    const canvas = document.getElementById('view');
    canvas?.dispatchEvent(new Event('webglcontextlost', { cancelable: true }));
  });

  const banner = page.locator('#webgl-context-lost');
  await expect(banner).toBeVisible();
  await expect(banner).toContainText('Graphics stopped');
  await expect(banner.getByRole('button', { name: 'Reload' })).toBeVisible();
});

test('shows reloading message and reloads at most once per minute on first context loss', async ({ page }) => {
  await page.goto('/index.html');
  await page.waitForFunction(() => Boolean((window as unknown as { __game?: unknown }).__game));

  const reloaded = page.waitForEvent('load');
  await page.evaluate(() => {
    const canvas = document.getElementById('view');
    canvas?.dispatchEvent(new Event('webglcontextlost', { cancelable: true }));
  });

  const banner = page.locator('#webgl-context-lost');
  await expect(banner).toBeVisible();
  await expect(banner).toContainText('Graphics stopped, reloading…');
  await reloaded;
  const lastReloadAt = await page.evaluate(() => window.sessionStorage.getItem('hnmo.webgl.lastReloadAt'));
  expect(Number(lastReloadAt)).toBeGreaterThan(0);
});
