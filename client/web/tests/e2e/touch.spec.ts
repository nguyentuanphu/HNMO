// Playing on a touch screen (HNMO extra): the button bar shows, its buttons open what the keys open,
// a tap walks, two fingers pinch to zoom and turn the camera.
import { test, expect } from '@playwright/test';
import { openTopRow } from './mobileHudHelpers.js';
import { enterWorld, expectNoPageErrors, walkableTapPoint } from './helpers.js';

interface TouchGame { view: { yaw: number; distance: number }; online: { hero: { isWalking: boolean; cell: { x: number; y: number } } } }
type Win = Window & { __game: TouchGame };
const game = <T>(page: import('@playwright/test').Page, read: (g: TouchGame) => T): Promise<T> => page.evaluate(`(${read.toString()})(window.__game)`);

test.use({ hasTouch: true });

// Where on the screen a tap walks and where it does not, read from the scene: a point on the ground whose cell and its
// eight neighbours are walkable, a few cells from the hero, with the canvas (not a window) under it; and a point on a cell
// the game does not let anyone stand on (a planter, a wall), also with the canvas under it. A fixed pixel tapped a planter
// whenever the hero started next to one (the shard before decides where it stands).
interface TapPoints { walkable: { x: number; y: number; cell: { x: number; y: number } } | null; blocked: { x: number; y: number; cell: { x: number; y: number } } | null }
async function tapPoints(page: import('@playwright/test').Page): Promise<TapPoints> {
  return page.evaluate(async () => {
    const THREE = await import('three');
    type Pickable = { dead?: boolean; pickBounds(box: import('three').Box3): void };
    type G = { camera: import('three').PerspectiveCamera; world: { flags: Uint8Array; terrain: import('three').Object3D }; online: { characters: Map<number, Pickable>; hero: { cell: { x: number; y: number }; group: { parent: import('three').Object3D } } } };
    const g = (window as unknown as { __game: G }).__game;
    const SIZE = 256, SCALE = 100, BLOCK = 0x04 | 0x08;
    const view = document.querySelector('#view')!;
    const rect = view.getBoundingClientRect();
    const root = g.online.hero.group.parent;
    g.camera.updateMatrixWorld();
    const ray = new THREE.Raycaster();
    const cellAt = (x: number, y: number): { x: number; y: number } | null => {
      ray.setFromCamera(new THREE.Vector2(((x - rect.left) / rect.width) * 2 - 1, -((y - rect.top) / rect.height) * 2 + 1), g.camera);
      const hit = ray.intersectObject(g.world.terrain, false)[0];
      if (!hit) return null;
      const local = root.worldToLocal(hit.point.clone());
      return { x: Math.floor(local.x / SCALE), y: Math.floor(local.y / SCALE) };
    };
    // The screen rectangles of every character (monsters, NPCs, players): a tap inside one talks or attacks instead of walking.
    const rects: { left: number; right: number; top: number; bottom: number }[] = [];
    const box = new THREE.Box3();
    for (const character of g.online.characters.values()) {
      if (character.dead) continue;
      character.pickBounds(box);
      if (box.isEmpty()) continue;
      let left = Infinity, right = -Infinity, top = Infinity, bottom = -Infinity, behind = false;
      for (let corner = 0; corner < 8 && !behind; corner++) {
        const v = new THREE.Vector3(corner & 1 ? box.max.x : box.min.x, corner & 2 ? box.max.y : box.min.y, corner & 4 ? box.max.z : box.min.z).project(g.camera);
        if (v.z < -1 || v.z > 1) { behind = true; break; }
        const x = rect.left + ((v.x + 1) / 2) * rect.width, y = rect.top + ((1 - v.y) / 2) * rect.height;
        left = Math.min(left, x); right = Math.max(right, x); top = Math.min(top, y); bottom = Math.max(bottom, y);
      }
      if (!behind && Number.isFinite(left)) rects.push({ left: left - 24, right: right + 24, top: top - 24, bottom: bottom + 24 });
    }
    const onCharacter = (x: number, y: number): boolean => rects.some((r) => x >= r.left && x <= r.right && y >= r.top && y <= r.bottom);
    const open = (c: { x: number; y: number }): boolean => c.x > 0 && c.y > 0 && c.x < SIZE - 1 && c.y < SIZE - 1 && (g.world.flags[c.y * SIZE + c.x] & BLOCK) === 0;
    const roomy = (c: { x: number; y: number }): boolean => { for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) if (!open({ x: c.x + dx, y: c.y + dy })) return false; return true; };
    const hero = g.online.hero.cell;
    const found: TapPoints = { walkable: null, blocked: null };
    for (let radius = 70; radius <= 300 && !(found.walkable && found.blocked); radius += 10) {
      for (let a = 0; a < 360; a += 15) {
        const x = rect.left + rect.width / 2 + Math.cos((a * Math.PI) / 180) * radius, y = rect.top + rect.height / 2 + Math.sin((a * Math.PI) / 180) * radius;
        if (x < rect.left + 20 || x > rect.right - 20 || y < rect.top + 20 || y > rect.bottom - 120) continue; // the bottom edge holds the bar
        if (document.elementFromPoint(x, y) !== view) continue;
        if (onCharacter(x, y)) continue;
        const cell = cellAt(x, y);
        if (!cell) continue;
        const distance = Math.max(Math.abs(cell.x - hero.x), Math.abs(cell.y - hero.y));
        if (distance < 3 || distance > 9) continue;
        if (!found.walkable && roomy(cell)) found.walkable = { x, y, cell };
        if (!found.blocked && !open(cell)) found.blocked = { x, y, cell };
      }
    }
    return found;
  });
}

test('touch: the button bar, a tap walks, two fingers zoom and turn', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test6');
  await openTopRow(page);
  const bar = page.locator('#touchBar');
  await expect(bar).toBeVisible();
  // The I button opens the inventory, again closes it.
  await page.tap('#touchBar button[data-key="i"]');
  await expect(page.locator('.rml-my_inventory #panel')).toBeVisible({ timeout: 90_000 });
  // Negative control 2: a tap on the open window is the window's, the ground under it is not walked to.
  const heroBeforeWindowTap = await game(page, (g) => ({ ...g.online.hero.cell }));
  const panel = (await page.locator('.rml-my_inventory #panel').boundingBox())!;
  await page.touchscreen.tap(panel.x + panel.width / 2, panel.y + panel.height - 8);
  await page.waitForTimeout(2_000);
  expect(await game(page, (g) => ({ ...g.online.hero.cell })), 'a tap on the open inventory window must not walk').toEqual(heroBeforeWindowTap);
  await page.tap('#touchBar button[data-key="i"]');
  await expect(page.locator('.rml-my_inventory')).toHaveCount(0, { timeout: 30_000 });
  // A tap on the ground a little away walks there. Use walkableTapPoint (reachable, open 3x3 ground, verified against pick)
  // while keeping tapPoints' blocked-cell negative control and the /move lorencia fallback when stuck in a fenced corner.
  let before = await game(page, (g) => ({ ...g.online.hero.cell }));
  let points = await tapPoints(page);
  let ground = await walkableTapPoint(page).catch(() => null);
  if (!ground) {
    // The shared server keeps test6 where an earlier test left it, e.g. in a fenced corner by a wall with no open
    // ground in reach: warp it to the town's open spawn area and look again.
    console.log('TOUCH_REPOSITIONED', JSON.stringify(before));
    await page.evaluate(() => (window as unknown as { __game: { online: { say(text: string): void } } }).__game.online.say('/move lorencia'));
    await expect.poll(() => game(page, (g) => ({ ...g.online.hero.cell })), { timeout: 60_000 }).not.toEqual(before);
    await page.waitForTimeout(3_000);
    before = await game(page, (g) => ({ ...g.online.hero.cell }));
    points = await tapPoints(page);
    ground = await walkableTapPoint(page).catch(() => null);
  }
  const walkable = ground ?? points.walkable;
  expect(walkable, 'a walkable ground point a few cells from the hero with the canvas under it').not.toBeNull();
  console.log('TOUCH_TAP_POINTS', JSON.stringify({ hero: before, walkable, blocked: points.blocked }));
  // Negative control 1: a tap on a cell nobody can stand on does not walk the hero.
  if (points.blocked) {
    await page.touchscreen.tap(points.blocked.x, points.blocked.y);
    await page.waitForTimeout(3_000);
    const still = await game(page, (g) => ({ ...g.online.hero.cell }));
    expect(still, `a tap on the blocked cell ${JSON.stringify(points.blocked.cell)} must not walk`).toEqual(before);
  }
  await page.touchscreen.tap(walkable!.x, walkable!.y);
  await expect.poll(async () => { const now = await game(page, (g) => ({ ...g.online.hero.cell })); return now.x !== before.x || now.y !== before.y; }, { timeout: 30_000, message: `a tap on the walkable cell ${JSON.stringify(walkable!.cell)} walks` }).toBe(true);
  // Two fingers moving apart zoom in; sliding sideways turns.
  const cdp = await page.context().newCDPSession(page);
  const touch = (type: 'touchStart' | 'touchMove' | 'touchEnd', points: { x: number; y: number }[]) =>
    cdp.send('Input.dispatchTouchEvent', { type, touchPoints: points.map((p, id) => ({ x: p.x, y: p.y, id })) });
  const view0 = await game(page, (g) => ({ ...g.view }));
  await touch('touchStart', [{ x: 560, y: 300 }, { x: 720, y: 300 }]);
  for (let i = 1; i <= 5; i++) await touch('touchMove', [{ x: 560 - i * 20 + i * 15, y: 300 }, { x: 720 + i * 20 + i * 15, y: 300 }]);
  await touch('touchEnd', []);
  const view1 = await game(page, (g) => ({ ...g.view }));
  expect(view1.distance).toBeLessThan(view0.distance);
  expect(view1.yaw).not.toBe(view0.yaw);
  await page.screenshot({ path: 'test-results/touch.png' });
  await expectNoPageErrors(errors);
});

// Phones (HNMO): the fight button attacks the nearest monster, the more button opens the other
// windows (here the command window), the manifest lets the game go on the home screen, and a phone
// held upright is asked to turn.
test.describe('on a phone', () => {
  test.use({ hasTouch: true, isMobile: true, viewport: { width: 844, height: 390 } });

test('touch: fight, more windows, home screen manifest, turn hint', async ({ page, request }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  const manifest = await (await request.get('/manifest.webmanifest')).json() as { name: string; display: string; icons: unknown[] };
  expect(manifest.display).toBe('fullscreen');
  expect(manifest.icons.length).toBe(2);
  expect(manifest.name.length).toBeGreaterThan(0);
  await enterWorld(page, 'test5');
  await page.evaluate(() => (window as unknown as { __game: { online: { say(t: string): void } } }).__game.online.say('/move lorencia'));
  await page.waitForTimeout(3000);
  await openTopRow(page);
  await page.locator('#touchBar button.more').tap();
  const modernMenu = page.locator('#mobileMenuGroups');
  if (await modernMenu.isVisible()) {
    await modernMenu.locator('button[data-group="social"]').tap();
    await modernMenu.locator('button[data-key="d"]').tap();
  } else {
    await page.locator('#touchMore button[data-key="d"]').tap();
  }
  await expect(page.locator('.rml-command_window')).toHaveCount(1, { timeout: 30_000 });
  await page.keyboard.press('Escape');
  await expect(page.locator('#touchFight .fight')).toBeVisible();
  await expect(page.locator('#touchFight button')).toHaveCount(10);
  await page.screenshot({ path: 'test-results/touch-phone.png' });
  const exitFullscreen = async () => {
    await page.evaluate(async () => { if (document.fullscreenElement) await document.exitFullscreen(); });
    await page.waitForFunction(() => !document.fullscreenElement);
    // Chromium headless can lag transitioning OS windowState out of fullscreen/maximized before setViewportSize.
    const cdp = await page.context().newCDPSession(page);
    try {
      const { windowId } = await cdp.send('Browser.getWindowForTarget');
      await cdp.send('Browser.setWindowBounds', { windowId, bounds: { windowState: 'normal' } });
    } catch {
      // Ignore if target/browser does not expose Browser.setWindowBounds.
    } finally {
      await cdp.detach().catch(() => {});
    }
  };
  await exitFullscreen();
  // Upright: the landscape blocker shows and cannot be dismissed until rotated to landscape.
  await page.setViewportSize({ width: 390, height: 844 });
  await page.evaluate(() => window.dispatchEvent(new Event('resize')));
  await expect(page.locator('#touchRotate')).toBeVisible();
  await page.locator('#touchRotate button').tap();
  await expect(page.locator('#touchRotate')).toBeVisible();
  await exitFullscreen();
  await page.setViewportSize({ width: 844, height: 390 });
  await page.evaluate(() => window.dispatchEvent(new Event('resize')));
  await expect(page.locator('#touchRotate')).toBeHidden();
  await expectNoPageErrors(errors);
});
});
