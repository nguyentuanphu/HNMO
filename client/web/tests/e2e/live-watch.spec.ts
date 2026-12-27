// The live view of the account page (i311) with a stream this test plays: the game around a character, only to watch.
import fs from 'node:fs';
import path from 'node:path';
import { expect, test, type Page, type WebSocketRoute } from '@playwright/test';
import { signInWebsiteFixture, websiteAccountFixture } from './fixtures/websiteAccount.js';

const CLIENT_DATA = path.resolve(process.cwd(), '../src/bin/Data');
const CLIENT_DATA_S9 = path.resolve(process.cwd(), '../src/bin/Data_S9');
const PUBLIC_DATA = path.resolve(process.cwd(), 'public/data');
const SHARED_GAME_PICTURES = path.resolve(process.cwd(), '../../server/src/Web/Shared/wwwroot/img/game');
const ITEM_EDITOR_IMG = path.resolve(process.cwd(), '../../server/src/Web/ItemEditor/wwwroot/img');
const ITEM_EDITOR_ITEMS = path.join(ITEM_EDITOR_IMG, 'items');

const TEXTURE_FALLBACK_EXT: Record<string, string> = { '.jpg': '.ozj', '.jpeg': '.ozj', '.tga': '.ozt', '.png': '.ozp' };

function readGameDataFile(filePath: string): { body: Buffer; contentType: string } {
  const bytes = fs.readFileSync(filePath);
  const ext = path.extname(filePath).toLowerCase();
  if (ext === '.ozj') {
    const wrapped = bytes.length > 25 && bytes[24] === 0xff && bytes[25] === 0xd8;
    return { body: wrapped ? bytes.subarray(24) : bytes, contentType: 'image/jpeg' };
  }
  if (ext === '.ozt') {
    return { body: bytes.subarray(Math.min(4, bytes.length)), contentType: 'image/x-tga' };
  }
  if (ext === '.ozp') {
    const wrapped = bytes.length > 8 && bytes[4] === 0x89 && bytes[5] === 0x50 && bytes[6] === 0x4e && bytes[7] === 0x47;
    return { body: wrapped ? bytes.subarray(4) : bytes, contentType: 'image/png' };
  }
  const contentType = ext === '.json' ? 'application/json; charset=utf-8'
    : ext === '.tga' ? 'image/x-tga'
      : ext === '.jpg' || ext === '.jpeg' ? 'image/jpeg'
        : ext === '.png' ? 'image/png'
          : 'application/octet-stream';
  return { body: bytes, contentType };
}

async function routeGameData(page: Page): Promise<void> {
  await page.route('**/data/**', async (route) => {
    const urlPath = new URL(route.request().url()).pathname;
    if (urlPath.startsWith('/data/')) {
      const isS9 = urlPath.startsWith('/data/s9/');
      const rel = isS9 ? urlPath.slice('/data/s9/'.length) : urlPath.slice('/data/'.length);
      const roots = isS9 ? [CLIENT_DATA_S9, PUBLIC_DATA, CLIENT_DATA] : [PUBLIC_DATA, CLIENT_DATA];
      const ext = path.extname(rel).toLowerCase();
      const altExt = TEXTURE_FALLBACK_EXT[ext];
      const relCandidates = altExt ? [rel, rel.slice(0, -ext.length) + altExt] : [rel];
      for (const root of roots) {
        for (const candidateRel of relCandidates) {
          const candidate = path.resolve(root, candidateRel);
          if (!candidate.startsWith(root)) continue;
          if (fs.existsSync(candidate) && fs.statSync(candidate).isFile()) {
            const { body, contentType } = readGameDataFile(candidate);
            await route.fulfill({ status: 200, contentType, body });
            return;
          }
        }
      }
    }
    await route.continue();
  });
}

async function routeGamePictures(page: Page): Promise<void> {
  await page.route('**/website/game-pictures/**', async (route) => {
    const urlPath = new URL(route.request().url()).pathname;
    const fileName = path.basename(decodeURIComponent(urlPath));
    for (const dir of [SHARED_GAME_PICTURES, ITEM_EDITOR_ITEMS, ITEM_EDITOR_IMG]) {
      const candidate = path.resolve(dir, fileName);
      if (!candidate.startsWith(dir + path.sep)) continue;
      if (fs.existsSync(candidate) && fs.statSync(candidate).isFile()) {
        const ext = path.extname(candidate).toLowerCase();
        const contentType = ext === '.webp' ? 'image/webp' : ext === '.png' ? 'image/png' : 'application/octet-stream';
        await route.fulfill({ status: 200, contentType, body: fs.readFileSync(candidate) });
        return;
      }
    }
    await route.fulfill({ status: 404 });
  });
}

const HERO = 0x0201, SPIDER = 0x0301;
const packet = (...bytes: number[]): Buffer => Buffer.from(bytes);
const le = (value: number): [number, number] => [value & 0xff, value >> 8];
const be = (value: number): [number, number] => [value >> 8, value & 0xff];

/** A Dark Knight without items: 27 bytes of appearance (class 4 = 0x40), then no effects. */
function addHero(id: number, x: number, y: number): Buffer {
  const name = Buffer.alloc(10);
  name.write('Watched');
  const appearance = Buffer.alloc(28, 0xff);
  appearance[0] = 0x40;
  appearance[27] = 0;
  const body = Buffer.concat([packet(...le(id), x, y, x, y, 0x10, 0, 10, 0, 10, 0), name, appearance]);
  return Buffer.concat([packet(0xc2, (body.length + 4) >> 8, (body.length + 4) & 0xff, 0x12), body]);
}
const addSpider = (id: number, x: number, y: number): Buffer => packet(0xc2, 0, 15, 0x13, 1, ...be(id), ...be(3), x, y, x, y, 0x50, 0);
const hello = JSON.stringify({ type: 'hello', realm: 's6', character: 'Watched', clientVersion: 'test', range: 20 });
const map = (mapId: number, x: number, y: number): string => JSON.stringify({ type: 'map', mapId, mapName: '', x, y, objectId: HERO, isOffline: false });

interface Watch { view: { frames: number; counts(): { map: number | null; players: number; monsters: number }; watched: { cell: { x: number; y: number }; ownHero?: boolean } | null } }

async function open(page: Page, played: (socket: WebSocketRoute) => void): Promise<{ sent: () => number; sockets: WebSocketRoute[]; urls: string[] }> {
  let sent = 0;
  const sockets: WebSocketRoute[] = [], urls: string[] = [];
  await page.routeWebSocket(/\/portal\/account\/live\/spectate/, (socket) => {
    sockets.push(socket);
    urls.push(socket.url());
    socket.onMessage(() => { sent++; });
    played(socket);
  });
  await page.route('**/account-stub.html', (route) => route.fulfill({
    contentType: 'text/html',
    body: '<!DOCTYPE html><html lang="en"><body style="margin:0;background:#111"><div id="host" style="width:100%;aspect-ratio:16/9;max-height:100vh"></div></body></html>',
  }));
  await page.goto('/account-stub.html');
  await page.evaluate(async () => {
    const { mountLiveWatch } = await import('/js/ui/liveWatch.js' as string);
    const state = window as unknown as { ends: (string | undefined)[]; lang: string; watch: { dispose(): void } };
    state.ends = [];
    state.lang = localStorage.getItem('test.lang') ?? 'en';
    state.watch = mountLiveWatch(document.getElementById('host')!, {
      realm: 's6', character: 'Watched', getLanguage: () => state.lang, onEnd: (code?: string) => state.ends.push(code),
    });
  });
  return { sent: () => sent, sockets, urls };
}

const watch = async <T>(page: Page, read: (w: Watch) => T): Promise<T> => {
  const frame = page.frames().find((f) => f.url().endsWith('/live-watch.html'))!;
  return frame.evaluate(`(${read.toString()})(window.__liveWatch)`) as Promise<T>;
};

test('shows the character, follows it, and sends nothing', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  const stream = await open(page, (socket) => {
    socket.send(hello);
    socket.send(map(0, 145, 128));
    socket.send(addHero(HERO, 145, 128));
    socket.send(addSpider(SPIDER, 146, 128));
  });
  await expect.poll(() => watch(page, (w) => w.view?.watched?.cell.x ?? null).catch(() => null), { timeout: 60_000 }).toBe(145);
  await expect.poll(() => watch(page, (w) => w.view.counts().monsters)).toBe(1);
  expect(stream.urls[0]).toContain('season=s6');
  expect(stream.urls[0]).toContain('character=Watched');

  await expect(page.frameLocator('iframe').locator('#liveNames .watched')).toHaveText('Watched');

  const [socket] = stream.sockets;
  // Two steps east, then a blow at the spider: the animation, the hit and the death.
  socket.send(packet(0xc1, 11, 0xd4, ...be(HERO), 145, 128, 147, 128, 0x31, 0x33));
  await expect.poll(() => watch(page, (w) => w.view.watched?.cell.x)).toBe(147);
  socket.send(packet(0xc1, 9, 0x18, ...be(HERO), 3, 120, ...be(SPIDER)));
  socket.send(packet(0xc1, 16, 0x11, 0, ...le(SPIDER), 100, 0, 42, 0, 0, 0, 0, 0, 0, 0));
  await page.waitForTimeout(300);
  if (process.env.LIVE_WATCH_PICTURES) await page.screenshot({ path: `${process.env.LIVE_WATCH_PICTURES}/watch.png` });
  const frames = await watch(page, (w) => w.view.frames);
  await expect.poll(() => watch(page, (w) => w.view.frames)).toBeGreaterThan(frames);

  const inside = page.frameLocator('iframe');
  await expect(inside.locator('#liveLine')).toHaveText('Live · watch only');
  await expect(inside.locator('#liveSound')).toHaveText('Turn sound on');
  const saved = await page.evaluate(() => JSON.stringify({ ...localStorage }));
  await inside.locator('#liveSound').click();
  await expect(inside.locator('#liveSound')).toHaveText('Turn sound off');
  expect(await page.evaluate(() => JSON.stringify({ ...localStorage })), 'the saved sound settings stay').toBe(saved);
  // Clicks and keys on the picture do nothing.
  await inside.locator('#view').click({ position: { x: 200, y: 150 } });
  await page.keyboard.press('i');
  await page.waitForTimeout(500);
  expect(stream.sent()).toBe(0);
  expect(errors).toEqual([]);
});

test('goes to another map with the character, and tells the end once', async ({ page }) => {
  const stream = await open(page, (socket) => {
    socket.send(hello);
    socket.send(map(0, 145, 128));
    socket.send(addHero(HERO, 145, 128));
  });
  await expect.poll(() => watch(page, (w) => w.view?.counts().players ?? 0).catch(() => 0), { timeout: 60_000 }).toBe(1);
  const [socket] = stream.sockets;
  socket.send(map(3, 175, 112));
  socket.send(addHero(HERO, 175, 112));
  await expect.poll(() => watch(page, (w) => (w.view.counts().map === 3 ? w.view.watched?.cell.x : null)), { timeout: 60_000 }).toBe(175);
  socket.send(JSON.stringify({ type: 'end', reason: 'time_over' }));
  await expect.poll(() => page.evaluate(() => (window as unknown as { ends: string[] }).ends)).toEqual(['time_over']);
  await expect(page.locator('iframe')).toHaveCount(0);
  expect(stream.sent()).toBe(0);
});

test('a refused stream is told, and dispose() is silent', async ({ page }) => {
  await open(page, (socket) => { void socket.close(); });
  await expect.poll(() => page.evaluate(() => (window as unknown as { ends: string[] }).ends), { timeout: 30_000 }).toEqual(['spectator_stream_unavailable']);

  const stream = await open(page, (socket) => { socket.send(hello); });
  await expect.poll(() => stream.sockets.length, { timeout: 30_000 }).toBeGreaterThan(0);
  await page.evaluate(() => (window as unknown as { watch: { dispose(): void } }).watch.dispose());
  await expect(page.locator('iframe')).toHaveCount(0);
  await page.waitForTimeout(300);
  expect(await page.evaluate(() => (window as unknown as { ends: string[] }).ends)).toEqual([]);
});

test('the page alone shows nothing and asks for nothing', async ({ page }) => {
  let asked = 0;
  await page.routeWebSocket(/\/portal\/account\/live\//, () => { asked++; });
  await page.goto('/live-watch.html');
  await page.waitForTimeout(1000);
  expect(asked).toBe(0);
  await expect(page.locator('#liveButtons')).toBeHidden();
  await expect(page.locator('#liveLine')).toHaveText('');
});

test('in Vietnamese on a phone the texts stay inside', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.addInitScript(() => { localStorage.setItem('test.lang', 'vi'); });
  await open(page, (socket) => {
    socket.send(hello);
    socket.send(map(0, 145, 128));
    socket.send(addHero(HERO, 145, 128));
  });
  const inside = page.frameLocator('iframe');
  await expect(inside.locator('#liveLine')).toHaveText('Trực tiếp · chỉ xem', { timeout: 60_000 });
  await expect(inside.locator('#liveFullscreen')).toHaveText('Toàn màn hình');
  await expect.poll(() => watch(page, (w) => w.view?.counts().players ?? 0).catch(() => 0), { timeout: 60_000 }).toBe(1);
  for (const id of ['#liveSound', '#liveFullscreen']) {
    const box = (await inside.locator(id).boundingBox())!;
    expect(box.height).toBeGreaterThanOrEqual(44);
    expect(box.x + box.width).toBeLessThanOrEqual(390);
    expect(await inside.locator(`${id} span`).evaluate((el) => el.scrollWidth <= el.clientWidth)).toBe(true);
  }
  await page.waitForTimeout(1500);
  if (process.env.LIVE_WATCH_PICTURES) await page.screenshot({ path: `${process.env.LIVE_WATCH_PICTURES}/watch-390.png` });
});

test('fits 1024x768 and phone sideways (844x390 landscape) cleanly without horizontal overflow', async ({ page }) => {
  for (const viewport of [
    { width: 1024, height: 768 },
    { width: 844, height: 390 },
  ]) {
    await page.setViewportSize(viewport);
    await page.addInitScript(() => { localStorage.setItem('test.lang', 'vi'); });
    await open(page, (socket) => {
      socket.send(hello);
      socket.send(map(0, 145, 128));
      socket.send(addHero(HERO, 145, 128));
    });
    const inside = page.frameLocator('iframe');
    await expect(inside.locator('#liveLine')).toHaveText('Trực tiếp · chỉ xem', { timeout: 60_000 });
    await expect(inside.locator('#liveTurn')).toHaveText('');
    await expect.poll(() => watch(page, (w) => w.view?.counts().players ?? 0).catch(() => 0), { timeout: 60_000 }).toBe(1);
    const noOverflow = await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
    expect(noOverflow, `no horizontal overflow at ${viewport.width}x${viewport.height}`).toBe(true);
    for (const id of ['#liveSound', '#liveFullscreen']) {
      const box = (await inside.locator(id).boundingBox())!;
      expect(box.height).toBeGreaterThanOrEqual(44);
      expect(box.x + box.width).toBeLessThanOrEqual(viewport.width);
      expect(box.y + box.height).toBeLessThanOrEqual(viewport.height);
    }
    if (process.env.LIVE_WATCH_PICTURES) {
      await page.screenshot({ path: `${process.env.LIVE_WATCH_PICTURES}/watch-${viewport.width}x${viewport.height}.png` });
    }
  }
});

test('account page Live View tabs fit 1024x768 and phone sideways (844x390) without horizontal overflow', async ({ page }) => {
  await routeGamePictures(page);
  await websiteAccountFixture(page, 'tester', 'fixture-secret');
  await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
  await page.route('**/website/gift-codes', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/resets', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/account-safety', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));
  await page.route('**/api/website/launcher-info', (route) => route.fulfill({ json: { seasons: [{ id: 's6', name: 'Season 6.3' }, { id: 's9', name: 'Season 9' }] } }));
  await page.route('**/portal/account/overview', (route) => route.fulfill({
    json: {
      loginName: 'tester',
      accountOnline: true,
      balances: { wCoinC: 100, wCoinP: 50, goblinPoints: 25 },
      vipLevel: 1,
      characters: [{ name: 'Hero', className: 'Blade Master', classNameVi: 'Kiếm Sư', level: 400, resets: 5, map: 0, online: true }],
      history: [],
      page: 0,
      hasMore: false,
    },
  }));
  await page.route('**/portal/account/live/state*', (route) => route.fulfill({
    json: {
      realm: 's6',
      character: {
        characterName: 'Hero', realm: 's6', mode: 'offlevel', level: 400, masterLevel: 20, mapId: 0, mapName: 'Lorencia',
        x: 125, y: 130, currentHealth: 4500, maxHealth: 5000, currentMana: 100, maxMana: 200, currentZen: 2000000000,
        pickupEnabled: true, expPerHour: 1250000, kills: 12, deaths: 0, rareDrops: 2, healingPotions: 150,
        timeRemainingSeconds: 7200, experiencePercent: 45.2, huntingArea: { x: 125, y: 130, range: 6 },
      },
      bag: { cols: 8, rows: 8, usedSlots: 1, totalSlots: 64, full: false, items: [{ slot: 12, gridX: 0, gridY: 0, width: 2, height: 3, group: 0, index: 19, level: 13, nameEn: 'Sword' }] },
      isAlive: true,
      vipLevel: 1,
    },
  }));
  await page.route('**/portal/account/live/minimap*', (route) => route.fulfill({
    json: {
      mapId: 0,
      mapName: 'Lorencia',
      centerX: 125,
      centerY: 130,
      markers: [
        { kind: 'monster', x: 128, y: 133 },
        { kind: 'drop', x: 123, y: 128 },
      ],
    },
  }));
  await page.route('**/portal/account/live/loot*', (route) => route.fulfill({ json: { filter: 'all', items: [] } }));
  await page.route('**/portal/account/live/history*', (route) => route.fulfill({
    json: { realm: 's6', characterName: 'Hero', days: [{ dateSydney: '2026-12-20', expGained: 500000, zenGained: 10000, zenSpent: 1000, kills: 10, deaths: 0, rareDrops: 1, activeSeconds: 3600 }] },
  }));
  await page.route('**/portal/account/live/alerts/state*', (route) => route.fulfill({ json: { subscriptions: [], vapidPublicKey: null } }));
  await page.route('**/portal/account/live/stream*', (route) => route.fulfill({ status: 200, contentType: 'text/event-stream', body: '' }));

  await page.goto('/account.html#live-view');
  await signInWebsiteFixture(page, 'tester', 'fixture-secret');
  await expect(page.locator('#account-live-view .hnmo-live-name')).toHaveText('Hero');
  await expect(page.locator('#account-title-live-view')).toHaveText('Live character view');

  for (const viewport of [
    { width: 1024, height: 768 },
    { width: 1280, height: 720 },
    { width: 844, height: 390 },
    { width: 390, height: 844 },
  ]) {
    await page.setViewportSize(viewport);
    for (const tab of ['stats', 'loot', 'map', 'controls', 'alerts']) {
      await page.evaluate(() => window.scrollTo(0, 0));
      await page.locator(`#hnmoLiveTab-${tab}`).click();
      if (tab === 'map') {
        const pic = page.locator('#account-live-view .hnmo-live-map-picture');
        await expect(pic).toBeVisible();
        await expect.poll(() => pic.evaluate((img: HTMLImageElement) => img.complete && img.naturalWidth > 0)).toBe(true);
        const hasCanvasPixels = await page.locator('#account-live-view .hnmo-live-map-points').evaluate((canvas: HTMLCanvasElement) => {
          const ctx = canvas.getContext('2d');
          if (!ctx) return false;
          const data = ctx.getImageData(0, 0, canvas.width, canvas.height).data;
          for (let i = 3; i < data.length; i += 4) if (data[i] > 0) return true;
          return false;
        });
        expect(hasCanvasPixels, 'map points canvas must render hero dot').toBe(true);
      }
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
      expect(overflow, `no horizontal overflow on tab ${tab} at ${viewport.width}x${viewport.height}`).toBe(false);
      const checkHomeOverlap = () => page.evaluate(() => {
        const home = document.querySelector<HTMLElement>('.website-back-home');
        if (!home) return null;
        const style = getComputedStyle(home);
        if (style.display === 'none' || style.visibility === 'hidden') return null;
        const hr = home.getBoundingClientRect();
        if (hr.width === 0 || hr.height === 0) return null;
        const overlaps = (r: DOMRect) =>
          r.width > 0 && r.height > 0
          && hr.left < r.right && hr.right > r.left
          && hr.top < r.bottom && hr.bottom > r.top;
        for (const el of document.querySelectorAll<HTMLElement>('main .hnmo-live-stat-card, main .hnmo-live-metrics .coin, main h2, main h3, main p, main span, main strong, main small, main td, main th, main label, main button, main a')) {
          if (el === home || !el.textContent?.trim()) continue;
          const es = getComputedStyle(el);
          if (es.display === 'none' || es.visibility === 'hidden') continue;
          if (overlaps(el.getBoundingClientRect())) {
            return `${el.tagName}.${el.className}: ${el.textContent.trim().slice(0, 40)}`;
          }
        }
        return null;
      });
      expect(await checkHomeOverlap(), `.website-back-home must not overlap page text on tab ${tab} at ${viewport.width}x${viewport.height}`).toBeNull();
      if (process.env.LIVE_WATCH_PICTURES && (tab === 'stats' || tab === 'map')) {
        if (tab === 'map') {
          await page.locator('#account-live-view .hnmo-live-map-frame').scrollIntoViewIfNeeded();
          expect(await checkHomeOverlap(), `.website-back-home must not overlap when scrolled to map at ${viewport.width}x${viewport.height}`).toBeNull();
        }
        await page.screenshot({ path: `${process.env.LIVE_WATCH_PICTURES}/account-live-${viewport.width}x${viewport.height}-${tab}.png` });
      }
    }
  }
});

test('SPA hashchange to #live-view/map updates without reload and WS refusal re-queries 429 limit reason', async ({ page }) => {
  await routeGamePictures(page);
  await websiteAccountFixture(page, 'tester', 'fixture-secret');
  await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
  await page.route('**/website/gift-codes', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/resets', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/account-safety', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));
  await page.route('**/api/website/launcher-info', (route) => route.fulfill({ json: { seasons: [{ id: 's6', name: 'Season 6.3' }, { id: 's9', name: 'Season 9' }] } }));
  await page.route('**/portal/account/overview', (route) => route.fulfill({
    json: {
      loginName: 'tester', accountOnline: true, balances: { wCoinC: 100, wCoinP: 50, goblinPoints: 25 }, vipLevel: 1,
      characters: [{ name: 'Hero', className: 'Blade Master', level: 400, resets: 5, map: 0, online: true }], history: [], page: 0, hasMore: false,
    },
  }));
  await page.route('**/portal/account/live/state*', (route) => route.fulfill({
    json: {
      realm: 's6',
      character: {
        characterName: 'Hero', realm: 's6', mode: 'offlevel', level: 400, masterLevel: 0, mapId: 0, mapName: 'Lorencia',
        x: 125, y: 130, currentHealth: 4500, maxHealth: 5000, currentMana: 100, maxMana: 200, currentZen: 100000,
        pickupEnabled: true, expPerHour: 1000, kills: 1, deaths: 0, rareDrops: 0, healingPotions: 50, timeRemainingSeconds: 3600,
      },
      bag: { cols: 8, rows: 8, usedSlots: 0, totalSlots: 64, full: false, items: [] }, isAlive: true, vipLevel: 1,
    },
  }));
  await page.route('**/portal/account/live/minimap*', (route) => route.fulfill({
    json: {
      mapId: 0,
      mapName: 'Lorencia',
      centerX: 125,
      centerY: 130,
      markers: [
        { kind: 'monster', x: 128, y: 133 },
        { kind: 'drop', x: 123, y: 128 },
      ],
    },
  }));
  await page.route('**/portal/account/live/loot*', (route) => route.fulfill({ json: { filter: 'all', items: [] } }));
  await page.route('**/portal/account/live/history*', (route) => route.fulfill({ json: { realm: 's6', characterName: 'Hero', days: [] } }));
  await page.route('**/portal/account/live/alerts/state*', (route) => route.fulfill({ json: { subscriptions: [], vapidPublicKey: null } }));
  await page.route('**/portal/account/live/stream*', (route) => route.fulfill({ status: 200, contentType: 'text/event-stream', body: '' }));

  let spectateChecks = 0;
  await page.route('**/portal/account/live/spectate*', (route) => {
    spectateChecks++;
    if (spectateChecks === 1) {
      return route.fulfill({ status: 200, json: { ok: true } });
    }
    return route.fulfill({ status: 429, json: { error: 'spectator_limit_reached' } });
  });
  await page.routeWebSocket(/\/portal\/account\/live\/spectate/, (socket) => {
    void socket.close();
  });

  await page.goto('/account.html#overview');
  await signInWebsiteFixture(page, 'tester', 'fixture-secret');
  await expect(page.locator('#account-overview')).toBeVisible();

  // Hash change to #live-view/map switches section and selects Map tab without reload, keeping section heading "Live character view".
  await page.evaluate(() => { location.hash = '#live-view/map'; });
  await expect(page.locator('#account-live-view')).toBeVisible();
  await expect(page.locator('#account-title-live-view')).toHaveText('Live character view');
  await expect(page.locator('#hnmoLiveTab-map')).toHaveAttribute('aria-selected', 'true');
  await expect(page.locator('#account-title-live-view')).toHaveText('Live character view');

  // Opening Watch live when preflight passes first and WS closes immediately re-queries and renders 429 message.
  await page.locator('#hnmoLiveTab-watch').click();
  await expect(page.locator('#account-live-view')).toContainText('Too many people are watching this character or this server right now.');
  expect(spectateChecks).toBeGreaterThanOrEqual(2);
});

test('VIP 0 below PushVipTier sees one VIP sentence with no Alerts tab', async ({ page }) => {
  await websiteAccountFixture(page, 'tester', 'fixture-secret');
  await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
  await page.route('**/website/gift-codes', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/resets', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/website/account-safety', (route) => route.fulfill({ json: { enabled: false } }));
  await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));
  await page.route('**/api/website/launcher-info', (route) => route.fulfill({ json: { seasons: [{ id: 's6', name: 'Season 6.3' }] } }));
  await page.route('**/portal/account/overview', (route) => route.fulfill({
    json: {
      loginName: 'tester', accountOnline: true, balances: { wCoinC: 0, wCoinP: 0, goblinPoints: 0 }, vipLevel: 0,
      characters: [{ name: 'Hero', className: 'Dark Knight', level: 100, resets: 0, map: 0, online: true }], history: [], page: 0, hasMore: false,
    },
  }));
  await page.route('**/portal/account/live/state*', (route) => route.fulfill({ status: 403, json: { error: 'vip_tier_required', requiredVipLevel: 1, currentVipLevel: 0 } }));
  await page.route('**/portal/account/live/history*', (route) => route.fulfill({ status: 403, json: { error: 'vip_tier_required', requiredVipLevel: 1, currentVipLevel: 0 } }));
  await page.route('**/portal/account/live/alerts/state*', (route) => route.fulfill({ status: 403, json: { error: 'vip_tier_required', requiredVipLevel: 1, currentVipLevel: 0 } }));

  await page.goto('/account.html#live-view');
  await signInWebsiteFixture(page, 'tester', 'fixture-secret');
  await expect(page.locator('#account-title-live-view')).toHaveText('Live character view');
  await expect(page.locator('#account-live-view')).toContainText('VIP 1 is required for this Live View feature (current: VIP 0).');
  await expect(page.locator('#account-live-view .hnmo-live-tabs')).toBeHidden();
});

test('renders 3D live picture in Season 9, Arena, and Classic with ownHero lighting', async ({ page }) => {
  await routeGameData(page);
  const seasons = [
    { realm: 's9', mapId: 95, x: 38, y: 28 },
    { realm: 'arena', mapId: 6, x: 64, y: 115 },
    { realm: 'classic', mapId: 0, x: 145, y: 128 },
  ];
  for (const scenario of seasons) {
    const errors: string[] = [];
    page.on('pageerror', (error) => errors.push(error.message));
    await page.routeWebSocket(/\/portal\/account\/live\/spectate/, (socket) => {
      socket.send(JSON.stringify({ type: 'hello', realm: scenario.realm, character: 'Watched', clientVersion: 'test', range: 20 }));
      socket.send(JSON.stringify({ type: 'map', mapId: scenario.mapId, mapName: '', x: scenario.x, y: scenario.y, objectId: HERO, isOffline: false }));
      socket.send(addHero(HERO, scenario.x, scenario.y));
    });
    await page.route('**/account-stub.html', (route) => route.fulfill({
      contentType: 'text/html',
      body: '<!DOCTYPE html><html lang="en"><body style="margin:0;background:#111"><div id="host" style="width:100%;aspect-ratio:16/9;max-height:100vh"></div></body></html>',
    }));
    await page.goto('/account-stub.html');
    await page.evaluate(async (realm) => {
      const { mountLiveWatch } = await import('/js/ui/liveWatch.js' as string);
      const state = window as unknown as { ends: (string | undefined)[]; watch: { dispose(): void } };
      state.ends = [];
      state.watch = mountLiveWatch(document.getElementById('host')!, {
        realm, character: 'Watched', getLanguage: () => 'en', onEnd: (code?: string) => state.ends.push(code),
      });
    }, scenario.realm);
    await expect.poll(() => watch(page, (w) => w.view?.watched?.cell.x ?? null).catch(() => null), { timeout: 60_000 }).toBe(scenario.x);
    expect(await watch(page, (w) => w.view.counts().map)).toBe(scenario.mapId);
    expect(await watch(page, (w) => Boolean(w.view.watched?.ownHero))).toBe(true);
    const startFrames = await watch(page, (w) => w.view.frames);
    await expect.poll(() => watch(page, (w) => w.view.frames)).toBeGreaterThan(startFrames);
    await page.waitForTimeout(300);
    if (process.env.LIVE_WATCH_PICTURES) {
      await page.screenshot({ path: `${process.env.LIVE_WATCH_PICTURES}/watch-${scenario.realm}.png` });
    }
    expect(errors, `zero pageerrors in ${scenario.realm}`).toEqual([]);
    await page.evaluate(() => (window as unknown as { watch?: { dispose(): void } }).watch?.dispose());
  }
});
