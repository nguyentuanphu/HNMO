// Q2 (R1 full automated regression): Turning Season 9 on and off on a disposable host.
// Fail-closed: never returns early or skips. Requires HNMO_ADMIN_URL, HNMO_ADMIN_USER, HNMO_ADMIN_PASS, and HNMO_S9_PORT.
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from '../e2e/helpers.js';
import { assertPortClosed, assertQ2BothRealmsReady } from './q2-q3-helpers.mjs';

interface SeasonsPayload {
  realms?: {
    s6?: { state?: string; address?: string };
    s9?: { state?: string; reason?: string; address?: string };
  };
}

function requireEnv(name: string): string {
  const val = process.env[name]?.trim();
  if (!val) throw new Error(`${name} is required for fail-closed Q2 release verification.`);
  return val;
}

async function gotoAdminSeasons(page: Page, adminBase: string, adminUser: string, adminPass: string): Promise<void> {
  await page.goto(`${adminBase}/seasons`, { waitUntil: 'networkidle' });
  if (new URL(page.url()).pathname.toLowerCase().includes('/login')) {
    await page.locator('input[autocomplete="username"], input[type="text"]').first().fill(adminUser);
    await page.locator('input[type="password"]').first().fill(adminPass);
    await page.locator('button[type="submit"]').first().click();
    await page.waitForURL((u) => !u.pathname.toLowerCase().includes('/login'), { timeout: 20_000 });
    if (!new URL(page.url()).pathname.toLowerCase().includes('/seasons')) {
      await page.goto(`${adminBase}/seasons`, { waitUntil: 'networkidle' });
    }
  }

  if (new URL(page.url()).pathname.toLowerCase().includes('/login')) {
    throw new Error('AdminPanel login failed; still on /login.');
  }

  await expect(page.locator('#s9-enabled, input[type="checkbox"]').first()).toBeVisible({ timeout: 20_000 });
}

async function loginToRealmByLabel(page: Page, username: string, realmLabelPattern: RegExp): Promise<string> {
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', username);
  await page.fill('#password', username);
  await page.click('button.primary');

  const matchingColumn = page.locator('#servers .season-column', { hasText: realmLabelPattern });
  await expect(matchingColumn).toHaveCount(1, { timeout: 60_000 });
  await matchingColumn.locator('.choice').first().click();

  await page.waitForSelector('#characters .choice', { timeout: 60_000 });
  await page.locator('#characters .choice').first().click();
  await page.waitForFunction(() => (window as unknown as { __viewerReady?: boolean }).__viewerReady, null, { timeout: 180_000 });
  await expect(page.locator('#hud')).toBeVisible({ timeout: 60_000 });
  return (await page.locator('#heroName').textContent()) ?? '';
}

test('Q2: R1 turning Season 9 on, restarting, logging into both realms, and turning off leaves explicit turned-off state and no orphan listener', async ({ browser }) => {
  test.setTimeout(12 * 60_000);
  const adminBase = requireEnv('HNMO_ADMIN_URL');
  const adminUser = requireEnv('HNMO_ADMIN_USER');
  const adminPass = requireEnv('HNMO_ADMIN_PASS');
  const s9Port = Number(requireEnv('HNMO_S9_PORT'));
  const account = process.env.HNMO_Q2_ACCOUNT ?? 'test7';

  const ctx = await browser.newContext();
  const page = await ctx.newPage();
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  try {
    // 1. Start with S9 off: verify S9 is off and S6.3 logs in cleanly.
    const initialSeasons = (await (await page.request.get('/data/seasons.json')).json()) as SeasonsPayload;
    expect(initialSeasons.realms?.s6?.state).toBe('ready');
    expect(initialSeasons.realms?.s9?.state).toBe('off');
    await enterWorld(page, account);

    // 2. Enable S9 in Admin Panel (/seasons) and restart/sync; fail if S9 does not reach 'ready'.
    await gotoAdminSeasons(page, adminBase, adminUser, adminPass);
    const s9Switch = page.locator('#s9-enabled, input[type="checkbox"]').first();
    if (!(await s9Switch.isChecked())) {
      await s9Switch.check();
      await page.locator('button:has-text("Save"), button:has-text("Lưu")').first().click();
    }

    await expect.poll(async () => {
      const body = (await (await page.request.get('/data/seasons.json')).json()) as SeasonsPayload;
      return `${body.realms?.s6?.state}:${body.realms?.s9?.state}`;
    }, { timeout: 180_000 }).toBe('ready:ready');

    const afterEnable = (await (await page.request.get('/data/seasons.json')).json()) as SeasonsPayload;
    assertQ2BothRealmsReady(afterEnable.realms?.s6?.state, afterEnable.realms?.s9?.state);

    // 3. Connect server / server choice lists BOTH realms by real identity, and a character logs into each.
    const heroS6 = await loginToRealmByLabel(page, account, /6\.3|S6/i);
    const heroS9 = await loginToRealmByLabel(page, account, /Season 9|S9/i);
    expect(heroS6.trim().length).toBeGreaterThan(0);
    expect(heroS9.trim().length).toBeGreaterThan(0);

    // 4. Turn S9 off again and verify S9 slot shows explicit turned-off state, S6.3 still works, and no orphan listener remains.
    await gotoAdminSeasons(page, adminBase, adminUser, adminPass);
    if (await s9Switch.isChecked()) {
      await s9Switch.uncheck();
      await page.locator('button:has-text("Save"), button:has-text("Lưu")').first().click();
    }

    await expect.poll(async () => {
      const body = (await (await page.request.get('/data/seasons.json')).json()) as SeasonsPayload;
      return `${body.realms?.s6?.state}:${body.realms?.s9?.state}`;
    }, { timeout: 120_000 }).toBe('ready:off');

    // Verify S9 is no longer offered in server-choice UI and S6.3 still logs in.
    await page.goto('/index.html?devlogin=1');
    await page.fill('#username', account);
    await page.fill('#password', account);
    await page.click('button.primary');
    await page.waitForSelector('#stageServers .server-row:not(.server-row-sizer), #characters .choice', { timeout: 60_000 });
    await expect(page.locator('#servers .season-s9 .choice')).toHaveCount(0);
    await enterWorld(page, account);

    // Verify no orphan S9 listener remains on s9Port.
    await assertPortClosed('127.0.0.1', s9Port);
    await expectNoPageErrors(errors);
  } finally {
    // Always leave S9 disabled on cleanup.
    try {
      await gotoAdminSeasons(page, adminBase, adminUser, adminPass);
      const s9Switch = page.locator('#s9-enabled, input[type="checkbox"]').first();
      if (await s9Switch.isChecked()) {
        await s9Switch.uncheck();
        await page.locator('button:has-text("Save"), button:has-text("Lưu")').first().click();
      }
    } catch { /* best-effort cleanup */ }
    await ctx.close();
  }
});
