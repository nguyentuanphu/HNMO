// N108 live check: die, respawn, open the bag, and verify no item slot canvas is blank.
// Designed to run against a live 1.1.0 trial server with all 4 editions (s6, s9, arena, classic)
// via BASE_URL, TEST_ACCOUNT, and TEST_PASSWORD. Skips cleanly when credentials are not provided.
import { test, expect, type Page } from '@playwright/test';

const EDITIONS = ['s6', 's9', 'arena', 'classic'] as const;
const ACCOUNT = process.env.TEST_ACCOUNT ?? '';
const PASSWORD = process.env.TEST_PASSWORD ?? '';
const SHOTS = process.env.HNMO_SHOTS ?? 'test-results';

async function inspectBagCanvases(page: Page): Promise<{ total: number; blank: number; zeroSize: number }> {
  return page.evaluate(() => {
    const canvases = [...document.querySelectorAll<HTMLCanvasElement>('#my_inventory canvas, .item-window canvas')];
    let blank = 0;
    let zeroSize = 0;
    for (const canvas of canvases) {
      if (canvas.width <= 0 || canvas.height <= 0) {
        zeroSize += 1;
        continue;
      }
      const ctx = canvas.getContext('2d');
      if (!ctx) continue;
      const data = ctx.getImageData(0, 0, canvas.width, canvas.height).data;
      let hasVisiblePixel = false;
      for (let i = 3; i < data.length; i += 4) {
        if (data[i] > 0) {
          hasVisiblePixel = true;
          break;
        }
      }
      if (!hasVisiblePixel) blank += 1;
    }
    return { total: canvases.length, blank, zeroSize };
  });
}

test.describe('N108 bag icons after death and respawn', () => {
  test.skip(!ACCOUNT || !PASSWORD, 'Requires live trial server credentials (TEST_ACCOUNT / TEST_PASSWORD).');

  for (const edition of EDITIONS) {
    test(`no blank bag item icons after death/respawn (${edition})`, async ({ page }) => {
      await page.goto(`/index.html?season=${edition}`);
      await page.fill('#account, input[name="account"]', ACCOUNT);
      await page.fill('#password, input[name="password"]', PASSWORD);
      await page.click('#loginSubmit, button[type="submit"]');
      await page.waitForSelector('body.ready', { timeout: 120_000 });

      // Open the bag before death (baseline).
      await page.keyboard.press('v');
      await page.waitForTimeout(1500);
      const before = await inspectBagCanvases(page);
      await page.screenshot({ path: `${SHOTS}/n108-${edition}-before.png` });
      expect(before.zeroSize, `zero-sized bag canvases before death (${edition})`).toBe(0);
      expect(before.blank, `blank bag canvases before death (${edition})`).toBe(0);

      // Trigger death via GM/self test command if available on the trial server, then wait for respawn.
      await page.keyboard.press('v');
      await page.keyboard.press('Enter');
      await page.keyboard.type('/die');
      await page.keyboard.press('Enter');
      await page.waitForTimeout(4000);

      // Re-open the bag after respawn and verify every item icon canvas has rendered pixels.
      await page.keyboard.press('v');
      await page.waitForTimeout(2000);
      const after = await inspectBagCanvases(page);
      await page.screenshot({ path: `${SHOTS}/n108-${edition}-after.png` });
      expect(after.zeroSize, `zero-sized bag canvases after respawn (${edition})`).toBe(0);
      expect(after.blank, `blank bag canvases after respawn (${edition})`).toBe(0);
    });
  }
});
