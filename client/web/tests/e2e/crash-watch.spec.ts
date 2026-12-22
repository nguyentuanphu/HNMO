import { expect, test } from '@playwright/test';

test('guide documents Crash watch and legacy /control UI and ack endpoint are removed', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await page.goto('/guide.html');
  await expect(page.locator('body')).toContainText('Crash watch');

  const controlResp = await page.request.get('/control', { maxRedirects: 0 });
  expect([200, 302]).toContain(controlResp.status());
  if (controlResp.status() === 302) {
    const location = controlResp.headers().location ?? '';
    expect(location).toMatch(/\/(create-host-account|server-control)$/);
    expect(location).not.toContain('#host=');
  } else {
    const body = await controlResp.text();
    expect(body).not.toContain('id="cfgCrashDiscord"');
    expect(body).not.toContain('id="crashBanner"');
  }

  const ackResp = await page.request.post('/api/control/crash-watch/ack');
  expect([404, 405]).toContain(ackResp.status());
  expect(errors).toEqual([]);
});
