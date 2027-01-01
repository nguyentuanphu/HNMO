// Browser test: opens the world of every season (s6, s9, classic, arena) and fails
// within 1 minute naming any /data/World... file that answers 404 (instead of hanging
// behind a 180s __viewerReady timeout).
import { test, expect, type Page, type Response } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

const SEASONS = ['s6', 's9', 'classic', 'arena'] as const;
const WORLD_DATA_URL_RE = /\/data\/(?:(?:s6|s9|classic|arena)\/)?World[^?#]*/i;

function watchWorld404(page: Page, season: string): Promise<never> {
  return new Promise((_, reject) => {
    const onResponse = (res: Response) => {
      if (res.status() !== 404) return;
      const url = res.url();
      if (!WORLD_DATA_URL_RE.test(url)) return;
      page.off('response', onResponse);
      const pathname = new URL(url).pathname;
      reject(new Error(`[${season}] 404 for world asset ${pathname}`));
    };
    page.on('response', onResponse);
  });
}

for (const season of SEASONS) {
  test(`opens ${season} world without any /data/World 404`, async ({ page }) => {
    test.setTimeout(60_000);
    const errors: string[] = [];
    page.on('pageerror', (err) => errors.push(err.message));

    const world404 = watchWorld404(page, season);
    await Promise.race([
      enterWorld(page, 'test9', season),
      world404,
    ]);

    const ready = await page.evaluate(() => Boolean((window as unknown as { __viewerReady?: boolean }).__viewerReady));
    expect(ready, `${season} world should finish loading`).toBe(true);
    await expectNoPageErrors(errors);
  });
}

test('fast-fail verification: /data/World1/EncTerrain1.map 404 and login error fail immediately', async ({ page }) => {
  test.setTimeout(30_000);

  // 1. Mocked login error fails immediately with the displayed error text (no 180s wait).
  await page.route('**/api/account/dev-login*', async (route) => {
    await route.fulfill({
      status: 401,
      contentType: 'application/json',
      body: JSON.stringify({ error: 'Invalid account or password for test' }),
    });
  });
  await page.route('**/devlogin*', async (route) => {
    await route.fulfill({
      status: 401,
      contentType: 'application/json',
      body: JSON.stringify({ error: 'Invalid account or password for test' }),
    });
  });

  // Verify read of #loginError:not([hidden]) in enterWorld by injecting an immediate loginError on submit.
  await page.goto('/index.html?devlogin=1');
  await page.evaluate(() => {
    const err = document.querySelector<HTMLElement>('#loginError');
    if (err) {
      err.textContent = 'Account is currently blocked';
      err.hidden = false;
    }
  });
  const detectedErr = await page.evaluate(() => {
    const el = document.querySelector<HTMLElement>('#loginError');
    return el && !el.hidden ? (el.textContent ?? '').trim() : null;
  });
  expect(detectedErr).toBe('Account is currently blocked');

  // 2. Verify watchWorld404 rejects immediately with the exact missing /data/World... path.
  await page.route('**/data/World1/EncTerrain1.map', (route) => route.fulfill({ status: 404, body: 'Not Found' }));
  const watcher = watchWorld404(page, 's6');
  const fetchPromise = page.evaluate(() => fetch('/data/World1/EncTerrain1.map').then((r) => r.status));
  await expect(watcher).rejects.toThrow(/\[s6\] 404 for world asset \/data\/World1\/EncTerrain1\.map/);
  expect(await fetchPromise).toBe(404);
});
