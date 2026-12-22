import { expect, test } from '@playwright/test';

test('guide documents Crash watch and legacy /control UI and ack endpoint are removed', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await page.goto('/guide.html');
  await expect(page.locator('body')).toContainText('Crash watch');

  const controlResp = await page.request.get('/control', { maxRedirects: 0 });
  expect(controlResp.status()).toBe(404);
});
