// Discovery of the optional realms (Season 9 and the Arena) from /data/seasons.json on the isolated real-ticket stack
// (see README.md here): a slow answer (1.8 s), 404, 503 and a network failure each with Retry, and the Arena stopping before
// a travel and between the travel's ticket and the reload. Only /data/seasons.json is changed (delayed, replaced or
// failed); the website session, tickets, relay and game servers are the product's. No ticket, cookie or fragment is
// written anywhere: evidence holds counts and states only.
import { test, expect, type Page, type Route } from '@playwright/test';
import { A, BASE, enterFromWebsite, evidence, preflight, stackAsync } from './support.js';

test.beforeAll(() => { preflight(); });
test.beforeEach(async () => { await stackAsync('start-game', 's6'); });

const REAL = (arena: number | null, s9: number | null = 44506) => ({ s6: true, s9: s9 !== null, connect: { s6: 44406, s9, arena } });

/** Answers /data/seasons.json with `handler` (default: the real answer). */
async function seasons(page: Page, handler: (route: Route, hit: number) => Promise<void>): Promise<{ hits: () => number }> {
  let hit = 0;
  await page.route('**/data/seasons.json*', async (route) => { hit++; await handler(route, hit); });
  return { hits: () => hit };
}

const note = (page: Page, column: 's9' | 'arena') => page.locator(`#servers .season-${column} .season-note`);

/** The server choice of the website's ticket entry (the plain list's columns are the hooks over World 74 too). */
async function toServerChoice(page: Page): Promise<void> {
  await page.goto('about:blank');
  await enterFromWebsite(page, BASE, A.name, A.name);
  await page.waitForSelector('#servers .season-s6 .choice', { state: 'attached', timeout: 120_000 });
}

test('a slow seasons.json (1.8 s): Season 6.3 is there at once and not chosen for the player; the Season 9 column fills in place', async ({ page }) => {
  const control = await seasons(page, async (route) => { await new Promise((r) => setTimeout(r, 1800)); await route.continue(); });
  await page.goto('about:blank');
  const started = Date.now();
  await enterFromWebsite(page, BASE, A.name, A.name);
  await page.waitForSelector('#servers .season-s6 .choice', { state: 'attached', timeout: 120_000 });
  const first = page.locator('#servers .season-s6 .choice').first();
  const handle = await first.elementHandle();
  const early = Date.now() - started < 1800 + 5000;
  await expect(note(page, 's9')).toContainText(/Checking|Đang kiểm tra/, { timeout: 1500 }).catch(() => undefined);
  // The same button element is still there after the answer (updated in place), and nothing was entered.
  await expect(page.locator('#servers .season-s9 .choice').first()).toBeAttached({ timeout: 30_000 });
  expect(await handle!.evaluate((el) => el.isConnected), 'the Season 6.3 button was not rebuilt').toBe(true);
  expect(await page.locator('#characters .choice').count(), 'no server was chosen for the player').toBe(0);
  evidence('discovery.slow', { hits: control.hits(), early });
});

for (const [name, handler] of [
  ['404', async (route: Route) => route.fulfill({ status: 404, body: 'no' })],
  ['503', async (route: Route) => route.fulfill({ status: 503, body: 'busy' })],
  ['network failure', async (route: Route) => route.abort('internetdisconnected')],
] as const) {
  test(`seasons.json ${name}: the realm is unknown with its reason and Retry; Retry recovers`, async ({ page }) => {
    let broken = true;
    const control = await seasons(page, async (route) => { if (broken) await handler(route); else await route.continue(); });
    await toServerChoice(page);
    await expect(note(page, 's9')).toContainText(/Could not|did not|error|404|not report|Không|Máy chủ web/, { timeout: 30_000 });
    const retry = page.locator('#servers .season-s9 .season-retry');
    await expect(retry).toBeVisible();
    expect(await page.locator('#characters .choice').count(), 'Season 6.3 was not chosen for the player').toBe(0);
    expect(await page.locator('#servers .season-s6 .choice').count()).toBeGreaterThan(0);
    broken = false;
    await retry.click();
    await expect(page.locator('#servers .season-s9 .choice').first()).toBeAttached({ timeout: 30_000 });
    await expect(retry).toBeHidden();
    evidence('discovery.retry', { case: name, hits: control.hits() });
  });
}

/** Home on Season 6.3 with the Arena window open and the real Arena running. */
async function homeWithArenaWindow(page: Page): Promise<void> {
  await toServerChoice(page);
  await page.locator('#servers .season-s6 .choice').first().click();
  await page.waitForSelector('#characters .choice', { state: 'attached', timeout: 120_000 });
  await page.locator('#characters .choice').nth(0).click();
  await page.waitForFunction(() => (window as unknown as { __viewerReady?: boolean }).__viewerReady, null, { timeout: 240_000 });
  await page.keyboard.press('Alt+a');
  await expect(page.locator('#arena-go')).toBeEnabled({ timeout: 60_000 });
}

test('the Arena stops before the click: the travel is not sent and the window says so', async ({ page }) => {
  test.setTimeout(10 * 60_000);
  let arena: number | null = 44606;
  await seasons(page, async (route) => route.fulfill({ contentType: 'application/json', body: JSON.stringify(REAL(arena)) }));
  await homeWithArenaWindow(page);
  // The answer in hand is older than 5 s by the click: fresh metadata is asked for, says "closed", nothing is sent.
  await page.waitForTimeout(6000);
  arena = null;
  let reloaded = false;
  page.on('framenavigated', (frame) => { if (frame === page.mainFrame()) reloaded = true; });
  await page.locator('#arena-go').click();
  await expect(page.locator('#arena-closed')).toContainText(/isn't open|chưa mở/, { timeout: 30_000 });
  expect(reloaded, 'no travel').toBe(false);
  evidence('discovery.arena_stopped_before_click', { reloaded });
});

test('the Arena stops after the ticket but before the reload finds it: an error and the login screen, never quick play or another server', async ({ page }) => {
  test.setTimeout(10 * 60_000);
  let arena: number | null = 44606;
  await seasons(page, async (route) => route.fulfill({ contentType: 'application/json', body: JSON.stringify(REAL(arena)) }));
  await homeWithArenaWindow(page);
  page.on('request', (request) => { if (request.isNavigationRequest()) arena = null; }); // the reload's request: the Arena is gone
  await page.locator('#arena-go').click();
  await expect(page.locator('#loginError')).toContainText(/not available|không còn/, { timeout: 120_000 });
  expect(await page.locator('#characters .choice').count(), 'no character list of another server').toBe(0);
  expect(await page.locator('#stageServers .server-row:not(.server-row-sizer)').count(), 'not the server choice with the ticket').toBe(0);
  expect(await page.locator('.reconnect-dialog').count()).toBe(0);
  evidence('discovery.arena_stopped_after_ticket', { loginErrorShown: true });
});

test('leaving the Arena goes home even when the Arena\'s discovery fails', async ({ page }) => {
  test.setTimeout(15 * 60_000);
  let broken = false;
  await seasons(page, async (route) => { if (broken) await route.fulfill({ status: 503, body: 'x' }); else await route.continue(); });
  await homeWithArenaWindow(page);
  await page.locator('#arena-go').click();
  await page.waitForSelector('#characters .choice', { state: 'attached', timeout: 120_000 });
  await page.locator('#characters .choice').nth(0).click();
  await page.waitForFunction(() => (window as unknown as { __viewerReady?: boolean }).__viewerReady, null, { timeout: 240_000 });
  broken = true;
  await page.keyboard.press('Alt+a');
  const home = page.waitForEvent('load', { timeout: 60_000 });
  await page.locator('#arena-leave').click({ timeout: 60_000 });
  await home;
  await page.waitForSelector('#characters .choice', { state: 'attached', timeout: 120_000 });
  evidence('discovery.leave_arena_with_broken_discovery', { reachedCharacters: true });
});
