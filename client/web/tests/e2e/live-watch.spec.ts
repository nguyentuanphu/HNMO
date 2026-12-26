// The live view of the account page (i311) with a stream this test plays: the game around a character, only to watch.
import { expect, test, type Page, type WebSocketRoute } from '@playwright/test';
import { signInWebsiteFixture, websiteAccountFixture } from './fixtures/websiteAccount.js';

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

interface Watch { view: { frames: number; counts(): { map: number | null; players: number; monsters: number }; watched: { cell: { x: number; y: number } } | null } }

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
    socket.send(map(0, 140, 128));
    socket.send(addHero(HERO, 140, 128));
    socket.send(addSpider(SPIDER, 141, 128));
  });
  await expect.poll(() => watch(page, (w) => w.view?.watched?.cell.x ?? null).catch(() => null), { timeout: 60_000 }).toBe(140);
  await expect.poll(() => watch(page, (w) => w.view.counts().monsters)).toBe(1);
  expect(stream.urls[0]).toContain('season=s6');
  expect(stream.urls[0]).toContain('character=Watched');

  await expect(page.frameLocator('iframe').locator('#liveNames .watched')).toHaveText('Watched');

  const [socket] = stream.sockets;
  // Two steps east, then a blow at the spider: the animation, the hit and the death.
  socket.send(packet(0xc1, 11, 0xd4, ...be(HERO), 140, 128, 142, 128, 0x31, 0x33));
  await expect.poll(() => watch(page, (w) => w.view.watched?.cell.x)).toBe(142);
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
    socket.send(map(0, 140, 128));
    socket.send(addHero(HERO, 140, 128));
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
    socket.send(map(0, 140, 128));
    socket.send(addHero(HERO, 140, 128));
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
      socket.send(map(0, 140, 128));
      socket.send(addHero(HERO, 140, 128));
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
  await page.route('**/portal/account/live/minimap*', (route) => route.fulfill({ json: { mapId: 0, mapName: 'Lorencia', centerX: 125, centerY: 130, markers: [] } }));
  await page.route('**/portal/account/live/loot*', (route) => route.fulfill({ json: { filter: 'all', items: [] } }));
  await page.route('**/portal/account/live/history*', (route) => route.fulfill({
    json: { realm: 's6', characterName: 'Hero', days: [{ dateSydney: '2026-12-20', expGained: 500000, zenGained: 10000, zenSpent: 1000, kills: 10, deaths: 0, rareDrops: 1, activeSeconds: 3600 }] },
  }));
  await page.route('**/portal/account/live/alerts/state*', (route) => route.fulfill({ json: { subscriptions: [], vapidPublicKey: null } }));
  await page.route('**/portal/account/live/stream*', (route) => route.fulfill({ status: 200, contentType: 'text/event-stream', body: '' }));

  await page.goto('/account.html#live-view');
  await signInWebsiteFixture(page, 'tester', 'fixture-secret');
  await expect(page.locator('#account-live-view .hnmo-live-name')).toHaveText('Hero');

  for (const viewport of [
    { width: 1024, height: 768 },
    { width: 1280, height: 720 },
    { width: 844, height: 390 },
    { width: 390, height: 844 },
  ]) {
    await page.setViewportSize(viewport);
    for (const tab of ['stats', 'loot', 'map', 'controls', 'alerts']) {
      await page.locator(`#hnmoLiveTab-${tab}`).click();
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
      expect(overflow, `no horizontal overflow on tab ${tab} at ${viewport.width}x${viewport.height}`).toBe(false);
      const overlap = await page.evaluate(() => {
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
      expect(overlap, `.website-back-home must not overlap page text on tab ${tab} at ${viewport.width}x${viewport.height}`).toBeNull();
      if (process.env.LIVE_WATCH_PICTURES && (tab === 'stats' || tab === 'map')) {
        await page.screenshot({ path: `${process.env.LIVE_WATCH_PICTURES}/account-live-${viewport.width}x${viewport.height}-${tab}.png` });
      }
    }
  }
});
