// Browser test: opens the world of every running season (s6, s9, classic, arena) and
// fails immediately naming any /data/World... file that answers 404 (instead of
// hiding behind a 180s __viewerReady timeout). Seasons not running on the host skip
// with their reason.
import { test, expect, type Page, type Response } from '@playwright/test';
import { expectNoPageErrors } from './helpers.js';
import { pickServerInStage, STAGE_GROUPS, stageGroups } from './serverChoice.js';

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

async function throwIfLoginError(page: Page): Promise<void> {
  const err = await page.evaluate(() => {
    const el = document.querySelector<HTMLElement>('#loginError');
    if (!el || el.hidden) return null;
    return (el.textContent ?? '').trim() || 'Login error';
  });
  if (err) throw new Error(`Login error: ${err}`);
}

for (const season of SEASONS) {
  test(`opens ${season} world without any /data/World 404`, async ({ page }) => {
    test.setTimeout(180_000);
    const errors: string[] = [];
    page.on('pageerror', (err) => errors.push(err.message));

    const world404 = watchWorld404(page, season);
    await page.goto('/index.html?devlogin=1');
    await page.fill('#username', 'test9');
    await page.fill('#password', 'test9');
    await page.click('button.primary');
    await page.waitForSelector(`${STAGE_GROUPS}, #characters .choice, #loginError:not([hidden])`, { timeout: 120_000 });
    await throwIfLoginError(page);

    if (await page.isVisible(`${STAGE_GROUPS} >> nth=0`)) {
      const others = await page.locator(STAGE_GROUPS).count() > 1;
      if (others && (await stageGroups(page, season).count()) === 0) {
        test.skip(true, `${season} server is not running on this host`);
      }
      await pickServerInStage(page, { season: others ? season : undefined });
    } else {
      const activeSeason = await page.evaluate(async () => {
        const mod = await import('/js/dataRoot.js' as string) as { currentSeason(): string };
        return mod.currentSeason();
      });
      if (activeSeason !== season) {
        test.skip(true, `only ${activeSeason} is running on this host (${season} skipped)`);
      }
    }

    await page.waitForSelector('#characters .choice, #loginError:not([hidden])', { timeout: 60_000 });
    await throwIfLoginError(page);
    await page.click('#characters .choice >> nth=0');

    await Promise.race([
      page.waitForFunction(
        () => {
          const err = document.querySelector<HTMLElement>('#loginError');
          if (err && !err.hidden && (err.textContent ?? '').trim()) return true;
          return Boolean((window as unknown as { __viewerReady?: boolean }).__viewerReady);
        },
        null,
        { timeout: 150_000 },
      ),
      world404,
    ]);
    await throwIfLoginError(page);

    const ready = await page.evaluate(() => Boolean((window as unknown as { __viewerReady?: boolean }).__viewerReady));
    expect(ready, `${season} world should finish loading`).toBe(true);
    await expectNoPageErrors(errors);
  });
}

test('fast-fail verification: /data/World1/EncTerrain1.map 404 and login error fail immediately', async ({ page }) => {
  test.setTimeout(30_000);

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

  await page.route('**/data/World1/EncTerrain1.map', (route) => route.fulfill({ status: 404, body: 'Not Found' }));
  const watcher = watchWorld404(page, 's6');
  const fetchPromise = page.evaluate(() => fetch('/data/World1/EncTerrain1.map').then((r) => r.status));
  await expect(watcher).rejects.toThrow(/\[s6\] 404 for world asset \/data\/World1\/EncTerrain1\.map/);
  expect(await fetchPromise).toBe(404);
});
