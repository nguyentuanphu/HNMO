import { test, expect, type Page } from '@playwright/test';

// The account page's "Play on desktop" and "Play now" start the realm the player chose, whichever of the two controls
// (the realm cards, the season list) it was chosen with. Needs only the pages; the server's answers are made up here.

const season = (id: string, name: string, port: number) => ({ id, name, badge: name, port, enabled: true, online: true, state: 'ready' });
const ALL = [season('s6', 'Season 6.3', 44406), season('s9', 'Season 9', 44506), season('arena', 'Arena', 44606), season('classic', 'Classic 0.97d', 44706)];

async function openPlay(page: Page, seasons: typeof ALL, query = ''): Promise<void> {
  await page.route('**/api/website/launcher-info', (route) => route.fulfill({ json: { name: 'HNMO', serverId: 'x', connectPort: 44406, classicEnabled: seasons.some((s) => s.id === 'classic'), seasons } }));
  await page.route('**/portal/session', (route) => route.fulfill({ json: { authenticated: false } }));
  await page.addInitScript(() => {
    const win = window as unknown as { __links: string[]; navigation?: EventTarget };
    win.__links = [];
    win.navigation?.addEventListener('navigate', (event: Event) => {
      const url = (event as Event & { destination?: { url?: string } }).destination?.url ?? '';
      if (url.startsWith('hnmo://')) { event.preventDefault(); win.__links.push(url); }
    });
  });
  // With #play the page loads its play part at once; otherwise it waits for the sign-in.
  await page.goto(`/account.html${query}#play`);
  // The play panel is part of the signed-in page; here it's shown without an account.
  await page.evaluate(() => { for (const id of ['accountDashboard', 'accountPanels', 'account-overview', 'play']) { const part = document.getElementById(id); if (part) part.hidden = false; } });
  await expect(page.locator('#desktopSeasonSelect')).toBeVisible();
}

/** The hnmo:// address the button opens. */
async function desktopLink(page: Page): Promise<URLSearchParams> {
  const links = () => page.evaluate(() => (window as unknown as { __links: string[] }).__links);
  const before = (await links()).length;
  await page.locator('#playDesktopButton').click();
  await expect.poll(async () => (await links()).length).toBe(before + 1);
  const url = (await links())[before];
  return new URLSearchParams(url.slice(url.indexOf('?') + 1));
}

for (const [name, seasons] of [['with Classic (realm cards shown)', ALL], ['without Classic (season list only)', ALL.slice(0, 3)]] as const) {
  test(`Play on desktop follows the season list, ${name}`, async ({ page }) => {
    await openPlay(page, [...seasons]);
    for (const picked of ['s9', 'arena', 's6']) {
      await page.locator('#desktopSeasonSelect').selectOption(picked);
      const link = await desktopLink(page);
      expect(link.get('season')).toBe(picked);
      expect(link.get('port')).toBe(String(ALL.find((s) => s.id === picked)!.port));
      await expect(page.locator('#desktopSeasonSelect')).toHaveValue(picked);
      await expect(page.locator('#downloadDesktopLink')).toHaveAttribute('href', `/download/client?season=${picked}`);
    }
  });
}

test('the realm cards and the season list show the same choice', async ({ page }) => {
  await openPlay(page, ALL);
  await page.locator('#desktopSeasonSelect').selectOption('classic');
  await expect(page.locator('#play-realm-classic')).toHaveAttribute('aria-pressed', 'true');
  await page.locator('#play-realm-arena').click();
  await expect(page.locator('#desktopSeasonSelect')).toHaveValue('arena');
  expect((await desktopLink(page)).get('season')).toBe('arena');
});

test('a season that is not running now is shown but not chosen, and its choice comes back with it', async ({ page }) => {
  const seasons = ALL.map((s) => (s.id === 's9' ? { ...s, online: false } : { ...s }));
  await openPlay(page, seasons, '?season=s9');
  await expect(page.locator('#play-realm-s9')).toBeDisabled();
  await expect(page.locator('#play-realm-s6')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('#desktopSeasonSelect')).toHaveValue('s6');
  await expect(page.locator('#downloadDesktopLink')).toHaveAttribute('href', '/download/client?season=s6');
  expect((await desktopLink(page)).get('season')).toBe('s6');
  // It runs again: the next look at the server shows the player's own choice.
  seasons.find((s) => s.id === 's9')!.online = true;
  await desktopLink(page);
  await expect(page.locator('#play-realm-s9')).toHaveAttribute('aria-pressed', 'true');
  await expect(page.locator('#desktopSeasonSelect')).toHaveValue('s9');
  await expect(page.locator('#downloadDesktopLink')).toHaveAttribute('href', '/download/client?season=s9');
});

test('without the realm cards a short stop of the chosen season does not lose the choice', async ({ page }) => {
  const seasons = ALL.slice(0, 3).map((s) => ({ ...s }));
  await openPlay(page, seasons);
  await page.locator('#desktopSeasonSelect').selectOption('s9');
  seasons[1].online = false;
  expect((await desktopLink(page)).get('season')).toBe('s6');
  await expect(page.locator('#desktopSeasonSelect')).toHaveValue('s6');
  seasons[1].online = true;
  expect((await desktopLink(page)).get('season')).toBe('s9');
  await expect(page.locator('#desktopSeasonSelect')).toHaveValue('s9');
});

test('the season of the address is the first choice', async ({ page }) => {
  await openPlay(page, ALL, '?season=s9');
  await expect(page.locator('#desktopSeasonSelect')).toHaveValue('s9');
  expect((await desktopLink(page)).get('season')).toBe('s9');
});
