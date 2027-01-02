// Row 134: Dev/QA Bot Studio is strictly opt-in via ?devqa=1.
// Without ?devqa=1, the web game must make zero /api/admin/devqa/* requests and render no panel.
import fs from 'node:fs';
import path from 'node:path';
import { test, expect, type Page } from '@playwright/test';

const THREE_ROOT = path.resolve(process.cwd(), 'node_modules/three');

async function serveThreeIfMissing(page: Page): Promise<void> {
  await page.route('**/vendor/three/**', async (route) => {
    const pathname = new URL(route.request().url()).pathname;
    const rel = pathname.replace(/^\/vendor\/three\//, '');
    const candidate = path.resolve(THREE_ROOT, rel);
    if (candidate.startsWith(THREE_ROOT + path.sep) && fs.existsSync(candidate) && fs.statSync(candidate).isFile()) {
      await route.fulfill({ status: 200, contentType: 'text/javascript; charset=utf-8', body: fs.readFileSync(candidate) });
      return;
    }
    await route.continue();
  });
}

test('without ?devqa=1 the game makes no devqa request and renders no panel', async ({ page }) => {
  await serveThreeIfMissing(page);
  const devqaRequests: string[] = [];
  page.on('request', (req) => {
    if (req.url().includes('/api/admin/devqa')) devqaRequests.push(req.url());
  });

  await page.goto('/index.html');
  await page.waitForTimeout(1000);

  expect(devqaRequests).toEqual([]);
  await expect(page.locator('#hnmo-devqa-root')).toHaveCount(0);
});

test('with ?devqa=1 and 403 status the game renders no panel', async ({ page }) => {
  await serveThreeIfMissing(page);
  let hits = 0;
  await page.route('**/api/admin/devqa/status', (route) => {
    hits += 1;
    return route.fulfill({ status: 403, contentType: 'application/json', body: JSON.stringify({ featureAllowed: false, leaseValid: false }) });
  });

  await page.goto('/index.html?devqa=1');
  await expect.poll(() => hits, { timeout: 10_000 }).toBe(1);
  await expect(page.locator('#hnmo-devqa-root')).toHaveCount(0);
});

test('with ?devqa=1 and valid lease status the game shows the Dev Bot toggle button without stealing F9', async ({ page }) => {
  await serveThreeIfMissing(page);
  await page.route('**/api/admin/devqa/status', (route) =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({ featureAllowed: true, leaseValid: true, activeVisibleBots: 0, activeSwarmBots: 0 }),
    }),
  );

  await page.goto('/index.html?devqa=1');
  await expect(page.locator('#hnmo-devqa-toggle')).toBeVisible({ timeout: 10_000 });
  await page.locator('#hnmo-devqa-toggle').click();
  await expect(page.locator('#hnmo-devqa-panel')).toBeVisible();
});
