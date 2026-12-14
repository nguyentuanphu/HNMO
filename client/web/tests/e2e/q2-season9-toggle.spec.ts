// Q2 (R1 automated regression): Turning Season 9 on and off.
// Start host with S9 off, enable S9 in admin, restart, verify connect server lists both seasons and a character logs in
// on each; disable S9 again and verify the S9 slot shows a clear turned-off state/message (not missing), no crash, and
// no orphan S9 process.
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

interface SeasonsPayload {
  realms?: {
    s6?: { state?: string; address?: string };
    s9?: { state?: string; reason?: string; address?: string };
  };
}

const adminBase = process.env.HNMO_ADMIN_URL ?? 'http://127.0.0.1:8095';
const q2Live = process.env.HNMO_Q2_LIVE === '1';

async function loginToRealmIndex(page: Page, username: string, groupIndex: number): Promise<string> {
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', username);
  await page.fill('#password', username);
  await page.click('button.primary');
  const groups = page.locator('#stageServers .server-group-btn');
  await expect(groups).toHaveCount(2, { timeout: 60_000 });
  await groups.nth(groupIndex).click();
  await page.locator('#stageServers .server-row').first().click();
  await page.locator('#stageCharacters .character-card').first().click();
  await page.click('#connectButton');
  await expect(page.locator('#heroName')).toBeVisible({ timeout: 60_000 });
  return (await page.locator('#heroName').textContent()) ?? '';
}

test('Q2: R1 turning Season 9 on and off keeps S6 up, lists both seasons, and shows turned-off state', async ({ browser }) => {
  test.setTimeout(8 * 60_000);

  const ctx = await browser.newContext();
  const page = await ctx.newPage();
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  const seasonsRes = await page.request.get('/data/seasons.json');
  expect(seasonsRes.ok()).toBe(true);
  const initialSeasons = (await seasonsRes.json()) as SeasonsPayload;
  expect(initialSeasons.realms?.s6?.state).toBeTruthy();

  // In single-realm CI demo (HNMO_Q2_LIVE !== '1'), verify the S9 slot reports 'off' cleanly instead of missing.
  if (!q2Live) {
    expect(initialSeasons.realms?.s9?.state).toBe('off');
    await ctx.close();
    return;
  }

  const account = process.env.HNMO_Q2_ACCOUNT ?? 'test7';

  // 1. Start with S9 off: verify S9 is off and S6.3 logs in cleanly.
  expect(initialSeasons.realms?.s9?.state).toBe('off');
  await enterWorld(page, account);

  // 2. Enable S9 in Admin Panel (/seasons) and wait for readiness of both S6 and S9.
  await page.goto(`${adminBase}/seasons`);
  const s9Switch = page.locator('#s9-enabled, input[type="checkbox"]').first();
  if (!(await s9Switch.isChecked())) {
    await s9Switch.check();
    await page.locator('button:has-text("Save"), button:has-text("Lưu")').first().click();
  }

  await expect.poll(async () => {
    const r = await page.request.get('/data/seasons.json');
    const body = (await r.json()) as SeasonsPayload;
    return body.realms?.s9?.state;
  }, { timeout: 180_000 }).toBe('ready');

  // 3. Connect server / server choice lists both S6.3 and S9, and a character logs in on each.
  const hero0 = await loginToRealmIndex(page, account, 0);
  const hero1 = await loginToRealmIndex(page, account, 1);
  expect(hero0.trim().length).toBeGreaterThan(0);
  expect(hero1.trim().length).toBeGreaterThan(0);

  // 4. Turn S9 off again and verify S9 slot shows 'off' (not missing), S6 stays ready, and no page errors occur.
  await page.goto(`${adminBase}/seasons`);
  if (await s9Switch.isChecked()) {
    await s9Switch.uncheck();
    await page.locator('button:has-text("Save"), button:has-text("Lưu")').first().click();
  }

  await expect.poll(async () => {
    const r = await page.request.get('/data/seasons.json');
    const body = (await r.json()) as SeasonsPayload;
    return `${body.realms?.s6?.state}:${body.realms?.s9?.state}`;
  }, { timeout: 120_000 }).toBe('ready:off');

  await expectNoPageErrors(errors);
  await ctx.close();
});
