// The start screen after logging in: the worlds of the worlds list in the stage's server window.
// The website's worlds list is replaced with one Season 6.3 world and one Season 9 world, so the test needs no
// Season 9 server; nothing is entered, so the account stays free.
import { test, expect } from '@playwright/test';
import { STAGE_GROUPS } from './serverChoice.js';

const SHOTS = process.env.SHOTS_DIR;

for (const language of ['en', 'vi'] as const) {
  test(`the two worlds are the groups of the server window, both Season 6.3 (${language})`, async ({ page }) => {
    await page.addInitScript((lang) => { try { localStorage.setItem('hnmo.language', lang); } catch { /* private window */ } }, language);
    // Even server ids in the first world, odd ones in the second, which the list calls Season 9.
    const ids = Array.from({ length: 20 }, (_, i) => i);
    await page.route('**/website/data', (route) => route.fulfill({
      contentType: 'application/json',
      body: JSON.stringify({
        worlds: [
          { worldId: 'classic', season: 's6', nameEn: 'Classic', nameVi: 'Cổ điển', isOpen: true, servers: ids.filter((i) => i % 2 === 0).map((id) => ({ id })) },
          { worldId: 'new', season: 's9', nameEn: 'New world', nameVi: 'Thế giới mới', isOpen: true, servers: ids.filter((i) => i % 2 === 1).map((id) => ({ id })) },
        ],
        servers: [],
      }),
    }));
    await page.goto('/index.html?devlogin=1');
    await page.fill('#username', 'test8');
    await page.fill('#password', 'test8');
    await page.click('button.primary');
    await page.waitForSelector(`${STAGE_GROUPS}, #characters .choice`, { timeout: 120_000 });
    const groups = page.locator(STAGE_GROUPS);
    test.skip(!(await groups.first().isVisible()), 'The connect server lists one game server: the start screen is skipped.');

    // The two worlds are the groups of the window, in the order of the worlds list. Both stand on the Season 6.3
    // program, so neither is offered as another season, whatever its entry in the worlds list says.
    await expect(groups).toHaveCount(2, { timeout: 30_000 });
    await expect(groups.nth(0)).toContainText(language === 'vi' ? 'Cổ điển' : 'Classic');
    await expect(groups.nth(1)).toContainText(language === 'vi' ? 'Thế giới mới' : 'New world');
    await expect(groups.nth(1)).not.toContainText('S9');
    await expect(page.locator('#servers')).toHaveCount(0);
    if (SHOTS) await page.screenshot({ path: `${SHOTS}/season-start-screen-${language}.png` });
  });
}
