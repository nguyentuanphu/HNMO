// Season and server are chosen only in the 3D stage: no list on the page beside it, every season named on its own
// button, and when the scene can't load a message with Retry instead of another list. The realms are the test's own
// (fakeRealms.ts), so no game server is needed.
import { test, expect, type Page } from '@playwright/test';
import { fakeRealms, enterRealm, HERO } from './fakeRealms.js';
import { pickServerInStage, STAGE_GROUPS, stageGroups, type StageSeason } from './serverChoice.js';

const shots = process.env.HNMO_SHOTS ?? 'test-results';
const SCENE = /\/World(74|75|94|95)\//i;

const season = (page: Page) => page.evaluate(async () => (await import('/js/dataRoot.js' as string) as { currentSeason(): string }).currentSeason());

/** Breaks the scene's files until the returned function is called. */
async function breakScene(page: Page): Promise<() => void> {
  let broken = true;
  await page.route(SCENE, (route) => (broken ? route.abort('failed') : route.continue()));
  return () => { broken = false; };
}

for (const picked of ['s9', 'classic'] as const satisfies readonly StageSeason[]) {
  test(`without named worlds each season has its own button, and ${picked} is entered as ${picked}`, async ({ page }) => {
    const realms = await fakeRealms(page);
    await page.goto('/index.html#ticket=fixture-0&account=test2');
    await expect(page.locator(STAGE_GROUPS)).toHaveText(['Season 6.3', 'Season 9', 'Classic 0.97d', 'Arena'], { timeout: 120_000 });
    await expect(page.locator('#servers, #quickPlay')).toHaveCount(0);
    await page.screenshot({ path: `${shots}/stage-only-choice.png` });
    await pickServerInStage(page, { season: picked });
    await page.waitForSelector('#characters .choice[data-slot]', { state: 'attached', timeout: 120_000 });
    expect(realms.logins).toEqual([picked]);
    expect(await season(page)).toBe(picked);
  });
}

test('the scene does not load at the server choice: a message with Retry, and Retry brings the choice', async ({ page }) => {
  const realms = await fakeRealms(page);
  const repair = await breakScene(page);
  await page.addInitScript(() => localStorage.setItem('hnmo.language', 'vi'));
  await page.goto('/index.html#ticket=fixture-0&account=test2');
  const message = page.locator('#stageError');
  await expect(message).toContainText('Không thể tải cảnh 3D.', { timeout: 120_000 });
  await expect(page.locator(STAGE_GROUPS)).toHaveCount(0);
  // The button is drawn with the game's own button picture.
  await expect.poll(() => page.locator('#stageRetry').evaluate((b) => getComputedStyle(b).backgroundImage + getComputedStyle(b).borderImageSource), { timeout: 30_000 }).toContain('url(');
  await page.screenshot({ path: `${shots}/stage-error.png` });
  // Still broken: the message comes back.
  await page.locator('#stageRetry').click();
  await expect(message).toBeVisible({ timeout: 120_000 });
  repair();
  await page.locator('#stageRetry').click();
  await expect(stageGroups(page, 's6').first()).toBeVisible({ timeout: 120_000 });
  await expect(message).toHaveCount(0);
  await pickServerInStage(page, { season: 's6' });
  await page.waitForSelector('#characters .choice[data-slot]', { state: 'attached', timeout: 120_000 });
  expect(realms.logins).toEqual(['s6']);
});

test('the scene does not load at the character choice: Retry brings the characters', async ({ page }) => {
  await fakeRealms(page);
  const repair = await breakScene(page);
  await enterRealm(page, 's6');
  await expect(page.locator('#stageError')).toContainText('Could not load the 3D scene.', { timeout: 120_000 });
  repair();
  await page.locator('#stageRetry').click();
  await expect(page.locator('body.character-stage')).toHaveCount(1, { timeout: 120_000 });
  await expect(page.locator('#btn_create')).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('.stage-label', { hasText: HERO })).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('#stageError')).toHaveCount(0);
});
