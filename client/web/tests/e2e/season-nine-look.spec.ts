// The windows only Season 9 has are drawn with that season's own pictures: every text and button stays inside the frame
// at each size and in both languages, the other seasons keep their look, and a missing picture never locks a window.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { test, expect, type Page } from '@playwright/test';

const PICTURES = fileURLToPath(new URL('../../../src/bin/Data_S9/Interface/GFx', import.meta.url));
type Look = Window & { __open(): void; __close(): void };

const long = 'Jewel of Creation with a very long name';
const WINDOWS: Record<string, { module: string; type: string; packet: string; state: unknown }> = {
  muun: { module: 'muunWindow', type: 'MuunWindow', packet: 'HnmoMuunState', state: {
    v: 1, enabled: true, energy: 12345, stones: 40, converters: 1,
    active: { slot: 0, group: 16, number: 0, name: 'Tibetton', level: 3, maxLevel: 5, evolved: false, bonusEn: 'Increase Defense +44', bonusVi: 'Tăng phòng thủ +44', bonus: 44, applies: true,
      conditionEn: 'From 18:00 to 24:59 (Sydney time)', conditionVi: 'Từ 18:00 đến 24:59 (giờ Sydney)', canEvolve: true, levelUpCost: 50 },
    bag: [1, 2, 3, 4, 5, 6].map((slot) => ({ slot, group: 16, number: 3, name: 'Hyde', level: 1, evolved: false, active: false, energy: 20 })),
    exchange: [{ index: 0, name: 'Hyde', muunGroup: 16, muunNumber: 3, stones: 10, evolutionStones: 1, rewardNameEn: 'Evolution Stone', rewardNameVi: 'Đá Tiến Hóa' }] } },
  gremory: { module: 's9ExtraWindows', type: 'GremoryCaseWindow', packet: 'HnmoGremoryCaseList', state: { ok: true, rewards: [1, 2, 3, 4, 5, 6, 7, 8].map((i) => ({
    id: String(i).repeat(32), storage: 'character', group: 14, number: 13, level: 0, name: long, nameVi: long, source: 'Blood Castle', sourceVi: 'Huyết Lâu', auth: i, bound: true, expiresAtUtc: null })) } },
  rummy: { module: 's9ExtraWindows', type: 'EventInventoryRummyWindow', packet: 'HnmoMuRummyState', state: {
    action: 'start', ok: true, enabled: true, error: null, message: 'Started.', pieces: 24, requiredPieces: 24, decks: 10, active: true, rev: 1, score: 1200, deckLeft: 14, rewardScoreFirst: 250, rewardScoreSecond: 400,
    hand: [{ color: 1, number: 1 }, { color: 2, number: 2 }, { color: 3, number: 3 }, { color: 2, number: 7 }, { color: 3, number: 9 }], reward: long } },
  matching: { module: 's9ExtraWindows', type: 'MatchingWindow', packet: 'HnmoMatchingState', state: {
    kind: 'party', action: 'list', ok: true, error: null, message: null, myListingId: null, myApplication: null, applicants: [],
    listings: [1, 2, 3, 4].map((id) => ({ id, leader: 'WWWWWWWWWW', title: 'W'.repeat(40), minLevel: 350, maxLevel: 400, members: 3, maxMembers: 5, guild: 'WWWWWWWW', mine: false })) } },
  store: { module: 's9ExtraWindows', type: 'StoreSearchWindow', packet: 'HnmoStoreSearchResult', state: { ok: true, message: null, total: 90, results: [1, 2, 3, 4, 5, 6].map((i) => ({
    seller: 'WWWWWWWWWW', sellerId: i, store: 'W'.repeat(20), map: 0, mapName: 'Swamp of Calmness', x: 140, y: 125, name: long, level: 9, excellent: true, price: 1999999999, currency: 'Zen' })) } },
};

/** Opens a window in a season, filled by an answer of the server; `broken`: a picture which can't be read. */
async function open(page: Page, name: string, season: string, language: string, broken: () => string = () => ''): Promise<void> {
  await page.route('**/data/s9/Interface/GFx/*.ozd', (route) => {
    const file = path.join(PICTURES, path.basename(new URL(route.request().url()).pathname));
    return path.basename(file, '.ozd') === broken() || !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  await page.evaluate(async ({ module, type, packet, state, season, language }) => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own modules, without their types
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const nothing = () => undefined;
    const one = new (await load(`ui/${module}`))[type]({ send: nothing, sendBytes: nothing, message: nothing, level: () => 400, nearbyStores: () => [{ id: 1 }], openStore: nothing });
    const w = window as unknown as Look;
    const bytes = (await load('net/packets')).write('ServerToClient', packet, { Json: JSON.stringify(state) });
    w.__open = () => { one.open(); one.handle(bytes); };
    w.__close = () => { one.close(); };
    w.__open();
  }, { ...WINDOWS[name]!, season, language });
}

/** What lies outside the frame, is cut at its side, or is too small for a finger. */
const faults = (page: Page, touch: boolean) => page.evaluate((touch) => {
  const panel = document.querySelector('.hnmo-panel-backdrop:not([hidden]) .hnmo-panel')!;
  const body = panel.querySelector<HTMLElement>('.hnmo-panel-body')!;
  const frame = panel.getBoundingClientRect(), inside = body.getBoundingClientRect(), found: string[] = [];
  if (frame.left < 0 || frame.top < 0 || frame.right > innerWidth + 0.5 || frame.bottom > innerHeight + 0.5) found.push('the window is larger than the screen');
  if (body.scrollWidth > body.clientWidth + 1) found.push(`the list is wider than the window: ${body.scrollWidth} > ${body.clientWidth}`);
  const walker = document.createTreeWalker(body, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    if (!node.textContent?.trim()) continue;
    const range = document.createRange();
    range.selectNodeContents(node);
    const drawn = range.getBoundingClientRect();
    if (drawn.width > 0 && (drawn.left < inside.left - 1 || drawn.right > inside.right + 1)) found.push(`outside: ${node.textContent}`);
    const button = node.parentElement!.closest('button')?.getBoundingClientRect();
    if (button && (drawn.left < button.left - 0.5 || drawn.right > button.right + 0.5)) found.push(`wider than its button: ${node.textContent}`);
  }
  if (touch) {
    for (const element of panel.querySelectorAll('button, input')) {
      const box = element.getBoundingClientRect();
      if (box.height < 43.5) found.push(`${element.textContent || element.id}: ${box.height.toFixed(1)} high`);
    }
  }
  return found;
}, touch);

for (const [size, width, height, touch] of [['desktop', 1280, 720, false], ['small', 1024, 600, false], ['phone', 667, 375, true], ['upright', 390, 844, true]] as const) {
  test.describe(size, () => {
    test.use({ viewport: { width, height }, hasTouch: touch, isMobile: touch });
    for (const name of Object.keys(WINDOWS)) {
      for (const language of ['en', 'vi']) {
        test(`${name} stands in the frame of Season 9 (${size}, ${language})`, async ({ page }) => {
          await open(page, name, 's9', language);
          await expect(page.locator('.hnmo-panel-backdrop.hnmo-s9')).toBeVisible();
          if (process.env.PICTURES) await page.screenshot({ path: `${process.env.PICTURES}/${name}-${language}-${size}.png` });
          expect(await faults(page, touch)).toEqual([]);
        });
      }
    }
  });
}

test('another season keeps its own look', async ({ page }) => {
  await open(page, 'gremory', 's6', 'en');
  await expect(page.locator('.hnmo-gremory-row')).toHaveCount(8);
  await expect(page.locator('.hnmo-s9')).toHaveCount(0);
  await expect(page.locator('#hnmo-s9-look')).toHaveCount(0);
});

for (const season of ['s6', 's9']) {
  test(`the scrollbar is the game's, not the page's (${season})`, async ({ page }) => {
    await open(page, 'muun', season, 'en');
    if (season === 's9') await expect(page.locator('.hnmo-panel-backdrop.hnmo-s9')).toBeVisible();
    // A browser which gets a colour or a width here leaves the pictures of the scrollbar out.
    const style = await page.locator('.hnmo-panel-body').evaluate((body) => {
      const { scrollbarColor, scrollbarWidth } = getComputedStyle(body);
      return { scrollbarColor, scrollbarWidth };
    });
    expect(style).toEqual({ scrollbarColor: 'auto', scrollbarWidth: 'auto' });
  });
}

test('with a missing picture the window works in the older look, and the next opening tries again', async ({ page }) => {
  let missing = 'popup_bg03';
  const failed = page.waitForEvent('console', (message) => message.text().includes('Season 9 interface'));
  await open(page, 'gremory', 's9', 'en', () => missing);
  await failed;
  await expect(page.locator('.hnmo-gremory-row')).toHaveCount(8);
  await expect(page.locator('.hnmo-s9')).toHaveCount(0);
  missing = '';
  await page.evaluate(() => { (window as unknown as Look).__close(); (window as unknown as Look).__open(); });
  await expect(page.locator('.hnmo-panel-backdrop.hnmo-s9')).toBeVisible();
});
