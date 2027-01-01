// Shared steps of the browser tests: logging in like a player and reading the game's state.
import { expect, type Page } from '@playwright/test';

// What the tests read of the page's debug object (window.__game, see src/main.ts).
export interface GameView {
  inventory: {
    items: Map<number, { group: number; number: number; width: number; height: number }>;
    vault: Map<number, { group: number; number: number; width: number; height: number }>;
    money: number;
    openWindow: number | null;
    fits(storage: Map<number, unknown>, grid: { firstSlot: number; columns: number; rows: number }, slot: number, item: unknown, ignoreSlot: number | null): boolean;
  };
  hero: { name: string; cell: { x: number; y: number }; group: { uuid: string } };
  online: { characters: Map<number, { id: number; name: string; kind: string; cell: { x: number; y: number } }>; say(text: string): void; talkTo(character: unknown): void };
  itemWindows: { toggle(): Promise<void> };
  mapNumber: number;
}

export const BAG = { firstSlot: 12, columns: 8, rows: 8 };
export const VAULT = { firstSlot: 0, columns: 8, rows: 15 };
const CELL = 20;
const PANEL_WIDTH = 190;

async function readLoginError(page: Page): Promise<string | null> {
  return page.evaluate(() => {
    const el = document.querySelector<HTMLElement>('#loginError');
    if (!el || el.hidden) return null;
    const text = (el.textContent ?? '').trim();
    return text || 'Login error';
  });
}

async function throwIfLoginError(page: Page): Promise<void> {
  const err = await readLoginError(page);
  if (err) throw new Error(`Login error: ${err}`);
}

// Logs in, picks the first server and the first character, and waits until the world is drawn.
export async function enterWorld(page: Page, account: string, seasonColumn = process.env.HNMO_SEASON_COLUMN): Promise<void> {
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', account);
  await page.fill('#password', account);
  await page.click('button.primary');
  await page.waitForSelector('#servers .choice, #characters .choice, #loginError:not([hidden])', { timeout: 60_000 });
  await throwIfLoginError(page);
  // HNMO_SEASON_COLUMN=s9 (or arena) picks the first server of that season's column on the start screen; default: the first server.
  const server = seasonColumn ? `#servers .season-${seasonColumn} .choice >> nth=0` : '#servers .choice >> nth=0';
  if (await page.isVisible(server)) await page.click(server);
  await page.waitForSelector('#characters .choice, #loginError:not([hidden])', { timeout: 60_000 });
  await throwIfLoginError(page);
  await page.click('#characters .choice >> nth=0');
  await page.waitForFunction(
    () => {
      const err = document.querySelector<HTMLElement>('#loginError');
      if (err && !err.hidden && (err.textContent ?? '').trim()) return true;
      return Boolean((window as unknown as { __viewerReady?: boolean }).__viewerReady);
    },
    null,
    { timeout: 180_000 },
  );
  await throwIfLoginError(page);
}

/** Closes the new-player guide before testing a window which shares its screen position. */
export async function dismissOnboarding(page: Page): Promise<void> {
  const guide = page.locator('.rml-hnmo_onboarding');
  await guide.waitFor({ state: 'attached', timeout: 3_000 }).catch(() => undefined);
  if (await guide.count() > 0) await guide.locator('.ob-close').click();
  await expect(guide).toHaveCount(0);
}

/** Ensures the hero is standing in Lorencia's safe zone (earlier tests on shared accounts may leave them outside town). */
export async function ensureLorenciaSafeZone(page: Page): Promise<void> {
  const isSafe = () => page.evaluate(() => {
    const g = (window as unknown as {
      __game: {
        mapNumber: number | null;
        world?: { flags: Uint8Array } | null;
        online?: { hero: { cell: { x: number; y: number }; isWalking: boolean } };
      };
    }).__game;
    const cell = g.online?.hero.cell;
    if (!g.world || !cell || g.online?.hero.isWalking) return false;
    return g.mapNumber === 0 && (g.world.flags[cell.y * 256 + cell.x] & 0x01) !== 0;
  });
  if (await isSafe()) return;
  await page.evaluate(() => (window as unknown as { __game: GameView }).__game.online.say('/move lorencia'));
  await expect.poll(isSafe, { timeout: 90_000 }).toBe(true);
}

/**
 * `/move <map>` and waits for the server's answer to have landed. On the same map the move is a teleport inside it:
 * `mapNumber` is already right, so a poll on it passes before the answer, and the answer (OnlineWorld.mapChanged) then
 * drops a walk or talk asked for meanwhile and clears the characters seen. Waits for that answer itself (watched in the
 * page) and for the client to be ready on the map again.
 */
export async function moveAndLand(page: Page, map: string, timeout = 90_000): Promise<void> {
  await page.evaluate((map) => {
    type Online = { say(text: string): void; mapChanged(packet: unknown): Promise<void>; __landed?: number };
    const online = (window as unknown as { __game: { online: Online } }).__game.online;
    if (!Object.prototype.hasOwnProperty.call(online, 'mapChanged')) {
      const original = online.mapChanged;
      online.mapChanged = async function (this: Online, packet: unknown) {
        try { await original.call(this, packet); } finally { this.__landed = (this.__landed ?? 0) + 1; }
      };
    }
    online.__landed = 0;
    online.say(`/move ${map}`);
  }, map);
  await expect.poll(() => page.evaluate(() => {
    const online = (window as unknown as { __game: { online: { __landed?: number; changingMap: boolean } } }).__game.online;
    return (online.__landed ?? 0) > 0 && !online.changingMap;
  }), { timeout }).toBe(true);
}

/**
 * Brings two players into each other's view: `walker` walks to a walkable cell beside `stander` until each page lists the
 * other's character. Two heroes in the same town aren't in view by themselves: `/move lorencia` (and a saved position)
 * can put them up to 17 cells apart, and the server shows only what is within its view range (InfoRange 12, handed out
 * in 4-cell buckets). A fixed `cell + 2` can be a NOMOVE cell (walkTo is then false and nothing moves), so the cell comes
 * from `cellNextTo`, and each try starts again from where both stand now (a late map answer drops a walk).
 */
export async function walkIntoView(stander: Page, walker: Page, timeout = 150_000): Promise<void> {
  type Online = { hero: { cell: { x: number; y: number } }; characters: Map<number, { name: string; kind: string }>; cellNextTo(cell: { x: number; y: number }): { x: number; y: number } | null; walkTo(cell: { x: number; y: number }): boolean };
  type Seen = Window & { __game: { hero: { name: string }; online: Online } };
  const nameOf = (page: Page) => page.evaluate(() => (window as unknown as Seen).__game.hero.name);
  const [standerName, walkerName] = [await nameOf(stander), await nameOf(walker)];
  // One wait inside the page, not a page round trip per poll: those took many seconds each on slow runners.
  const sees = (page: Page, name: string) => page.waitForFunction((n) => [...(window as unknown as Seen).__game.online.characters.values()].some((c) => c.kind === 'player' && c.name === n), name, { timeout: 30_000, polling: 500 });
  await expect(async () => {
    const at = await stander.evaluate(() => ({ ...(window as unknown as Seen).__game.online.hero.cell }));
    await walker.evaluate((cell) => {
      const online = (window as unknown as Seen).__game.online;
      const next = online.cellNextTo(cell);
      if (next) online.walkTo(next);
    }, at);
    await sees(stander, walkerName);
    await sees(walker, standerName);
  }).toPass({ timeout });
}

export async function openInventory(page: Page): Promise<void> {
  await page.keyboard.press('i');
  await page.waitForFunction(() => document.querySelector('.rml-my_inventory'), null, { timeout: 90_000 });
}

export function bagSlots(page: Page): Promise<number[]> {
  return page.evaluate(() => [...(window as unknown as { __game: GameView }).__game.inventory.items.keys()].sort((a, b) => a - b));
}

// The screen point of a reference point (x, y) of a window's panel (my_inventory or storage).
export async function panelPoint(page: Page, documentName: string, x: number, y: number): Promise<{ x: number; y: number }> {
  return page.evaluate(([name, px, py]) => {
    const panel = document.querySelector(`.rml-${name}`)?.shadowRoot?.querySelector('#panel');
    if (!panel) throw new Error(`window ${name} is not open`);
    const rect = panel.getBoundingClientRect();
    const scale = rect.width / 190;
    return { x: rect.left + Number(px) * scale, y: rect.top + Number(py) * scale };
  }, [documentName, x, y] as const);
}

// The centre of an item at a grid slot, in screen pixels.
export function gridSlotPoint(page: Page, documentName: string, grid: { firstSlot: number; columns: number }, gridLeft: number, gridTop: number, slot: number, size = { width: 1, height: 1 }) {
  const index = slot - grid.firstSlot;
  const x = gridLeft + (index % grid.columns) * CELL + size.width * CELL / 2;
  const y = gridTop + Math.floor(index / grid.columns) * CELL + size.height * CELL / 2;
  return panelPoint(page, documentName, x, y);
}

export const BAG_GRID_ORIGIN = { left: 15, top: 200 };   // my_inventory.rcss #item_grid
export const VAULT_GRID_ORIGIN = { left: 15, top: 36 };  // storage.rcss #item_grid
export const HELM_SLOT_CENTRE = { x: 75 + 23, y: 44 + 23 }; // my_inventory.rcss #slot_helm

// Clicks like a player: move there first, then click.
export async function clickAt(page: Page, point: { x: number; y: number }): Promise<void> {
  await page.mouse.move(point.x, point.y, { steps: 4 });
  await page.mouse.click(point.x, point.y);
}

export async function expectNoPageErrors(errors: string[]): Promise<void> {
  expect(errors, errors.join('\n')).toEqual([]);
}

export { PANEL_WIDTH };

/** Every line of the chat log and the system log, one per line ("name : text" for said lines). */
export function chatText(page: Page): Promise<string> {
  return page.evaluate(() => (window as unknown as { __game: { chat: { entries: { text: string }[] } } }).__game.chat.entries.map((line) => line.text).join('\n'));
}

/** Where a character (by name) stands on the screen: its body, a little over its feet. */
export function screenPointOf(page: Page, name: string): Promise<{ x: number; y: number } | null> {
  return page.evaluate((n) => {
    type V3 = { project(c: unknown): { x: number; y: number } };
    const g = (window as unknown as { __game: { camera: { position: { constructor: new (x: number, y: number, z: number) => unknown }; updateMatrixWorld(): void }; online: { characters: Map<number, { name: string; group: { position: { x: number; y: number; z: number }; parent: { localToWorld(v: unknown): V3 } } }> } } }).__game;
    const c = [...g.online.characters.values()].find((p) => p.name === n);
    if (!c) return null;
    const V = g.camera.position.constructor;
    const p = c.group.position;
    const w = c.group.parent.localToWorld(new V(p.x, p.y, p.z + 80));
    g.camera.updateMatrixWorld();
    const s = w.project(g.camera);
    const r = document.querySelector('#view')!.getBoundingClientRect();
    return { x: r.left + (s.x + 1) / 2 * r.width, y: r.top + (1 - s.y) / 2 * r.height };
  }, name);
}

/** No-op after #hudTools removal; kept for specs that previously opened the top tools drawer. */
export async function expandHudTools(_page: Page): Promise<void> {}

/** Switches UI language via Menu > System (Esc -> #btn_language) in-world. */
export async function pickHudLanguage(page: Page, lang: 'en' | 'vi'): Promise<void> {
  await page.keyboard.press('Escape');
  const btn = page.locator('.rml-sys_menu #btn_language');
  await expect(btn).toBeVisible({ timeout: 30_000 });
  const text = (await btn.textContent()) ?? '';
  const isVi = text.includes('VN');
  if ((lang === 'vi' && !isVi) || (lang === 'en' && isVi)) {
    await btn.click();
  }
  await page.keyboard.press('Escape');
}

/**
 * A screen point (CSS pixels) of the ground a few cells from the hero where a tap walks: the cell under it is walkable by the
 * map's data (no NOMOVE / NOGROUND flag) and reachable, it is projected through the real camera and the game's own pick
 * (the ray main.ts casts at the terrain) gives the same cell back, also a few pixels around it, and nothing else (the touch
 * bar, a monster's or an NPC's pick box, the edge of the canvas) is under it. Test accounts spawn on a random cell of the
 * Lorencia gate, so a fixed screen point is sometimes on a planter or a wall.
 */
export async function walkableTapPoint(page: Page, { minCells = 2, maxCells = 4 }: { minCells?: number; maxCells?: number } = {}): Promise<{ x: number; y: number; cell: { x: number; y: number } }> {
  return page.evaluate(async ({ minCells, maxCells }) => {
    type V3 = { project(c: unknown): { x: number; y: number; z: number }; clone(): V3; toArray(): number[] };
    type Box = { min: V3Like; max: V3Like };
    type V3Like = { x: number; y: number; z: number };
    const g = (window as unknown as {
      __game: {
        camera: { updateMatrixWorld(): void };
        world: { flags: Uint8Array; heights: Float32Array; terrain: { parent: { localToWorld(v: unknown): V3; worldToLocal(v: unknown): V3Like } } };
        online: { hero: { cell: { x: number; y: number } }; characters: Map<number, { kind: string; dead: boolean; pickBounds(box: unknown): Box }> };
      };
    }).__game;
    // Dynamic import written so that the test runner's transpiler leaves it as it is: the page's import map names 'three'.
    const THREE = await (new Function('name', 'return import(name)'))('three') as {
      Vector3: new (x: number, y: number, z: number) => V3; Vector2: new (x: number, y: number) => unknown; Box3: new () => Box;
      Raycaster: new () => { setFromCamera(p: unknown, c: unknown): void; intersectObject(o: unknown, r: boolean): { point: V3 }[] };
    };
    const SIZE = 256, SCALE = 100, BLOCKING = 0x04 | 0x08;
    const canvas = document.querySelector('#view') as HTMLCanvasElement;
    const camera = g.camera as unknown as object;
    const walkable = (x: number, y: number) => x >= 0 && y >= 0 && x < SIZE && y < SIZE && (g.world.flags[y * SIZE + x] & BLOCKING) === 0;
    const root = g.world.terrain.parent;
    const rect = canvas.getBoundingClientRect();
    const toScreen = (cx: number, cy: number) => {
      const world = root.localToWorld(new THREE.Vector3((cx + 0.5) * SCALE, (cy + 0.5) * SCALE, g.world.heights[cy * SIZE + cx]));
      g.camera.updateMatrixWorld();
      const ndc = world.project(camera);
      return { x: rect.left + (ndc.x + 1) / 2 * rect.width, y: rect.top + (1 - ndc.y) / 2 * rect.height, z: ndc.z };
    };
    const raycaster = new THREE.Raycaster();
    const pick = (x: number, y: number) => { // main.ts pickCell
      raycaster.setFromCamera(new THREE.Vector2(((x - rect.left) / rect.width) * 2 - 1, -((y - rect.top) / rect.height) * 2 + 1), camera);
      const hit = raycaster.intersectObject(g.world.terrain, false)[0];
      if (!hit) return null;
      const local = root.worldToLocal(hit.point.clone());
      return { x: Math.floor(local.x / SCALE), y: Math.floor(local.y / SCALE) };
    };
    const boxes: number[][] = [];
    const box = new THREE.Box3();
    for (const c of g.online.characters.values()) {
      if (c.dead || (c.kind !== 'monster' && c.kind !== 'npc')) continue;
      c.pickBounds(box);
      let left = Infinity, right = -Infinity, top = Infinity, bottom = -Infinity;
      for (let k = 0; k < 8; k++) {
        const s = new THREE.Vector3(k & 1 ? box.max.x : box.min.x, k & 2 ? box.max.y : box.min.y, k & 4 ? box.max.z : box.min.z).project(camera);
        const x = rect.left + (s.x + 1) / 2 * rect.width, y = rect.top + (1 - s.y) / 2 * rect.height;
        left = Math.min(left, x); right = Math.max(right, x); top = Math.min(top, y); bottom = Math.max(bottom, y);
      }
      boxes.push([left - 24, top - 24, right + 24, bottom + 24]);
    }
    const bar = document.querySelector('#touchBar')?.getBoundingClientRect();
    const hero = g.online.hero.cell;
    // The cells reachable on foot from the hero's cell (eight neighbours, like the game's path search), up to 14 steps away.
    const steps = new Map<number, number>([[hero.y * SIZE + hero.x, 0]]);
    const queue: [number, number][] = [[hero.x, hero.y]];
    for (let i = 0; i < queue.length; i++) {
      const [x, y] = queue[i];
      const d = steps.get(y * SIZE + x)!;
      if (d >= 14) continue;
      for (let dx = -1; dx <= 1; dx++) for (let dy = -1; dy <= 1; dy++) {
        const key = (y + dy) * SIZE + x + dx;
        if ((dx || dy) && !steps.has(key) && walkable(x + dx, y + dy)) { steps.set(key, d + 1); queue.push([x + dx, y + dy]); }
      }
    }
    const margin = 140, ring: [number, number][] = [[-6, 0], [6, 0], [0, -6], [0, 6]];
    let best: { x: number; y: number; cell: { x: number; y: number }; distance: number } | null = null;
    for (let dy = -maxCells; dy <= maxCells; dy++) for (let dx = -maxCells; dx <= maxCells; dx++) {
      const reach = Math.max(Math.abs(dx), Math.abs(dy));
      if (reach < minCells || reach > maxCells) continue;
      const cx = hero.x + dx, cy = hero.y + dy;
      if (!steps.has(cy * SIZE + cx)) continue;
      // The cell and its eight neighbours are open ground: a tap that lands a little off still walks.
      let open = true;
      for (let ox = -1; ox <= 1; ox++) for (let oy = -1; oy <= 1; oy++) if (!walkable(cx + ox, cy + oy)) open = false;
      if (!open) continue;
      const s = toScreen(cx, cy);
      if (s.z < -1 || s.z > 1 || s.x < rect.left + margin || s.x > rect.right - margin || s.y < rect.top + margin || s.y > rect.bottom - margin) continue;
      if (bar && s.x > bar.left - 80 && s.x < bar.right + 80 && s.y > bar.top - 80 && s.y < bar.bottom + 80) continue;
      if (boxes.some((b) => s.x > b[0] && s.x < b[2] && s.y > b[1] && s.y < b[3])) continue;
      const back = pick(s.x, s.y);
      if (!back || back.x !== cx || back.y !== cy) continue;
      if (ring.some(([ox, oy]) => { const near = pick(s.x + ox, s.y + oy); return !near || near.x !== cx || near.y !== cy; })) continue;
      if (document.elementFromPoint(Math.round(s.x), Math.round(s.y)) !== canvas) continue;
      const distance = Math.hypot(s.x - 760, s.y - 420); // near where the test used to tap
      if (!best || distance < best.distance) best = { x: Math.round(s.x), y: Math.round(s.y), cell: { x: cx, y: cy }, distance };
    }
    if (!best) throw new Error(`no walkable cell ${minCells}-${maxCells} cells from the hero at (${hero.x}, ${hero.y}) is on screen and picks back to itself`);
    return { x: best.x, y: best.y, cell: best.cell };
  }, { minCells, maxCells });
}

/** Opens the in-game Help / Guide overlay through the Menu (or #guideButton if present), replacing the removed #hudToolsToggle drawer. */
export async function openGuideThroughMenu(page: Page): Promise<void> {
  const guide = page.locator('#guide');
  if (await guide.isVisible()) return;
  const guideBtn = page.locator('#guideButton');
  if (await guideBtn.isVisible().catch(() => false)) {
    await guideBtn.click();
    return;
  }
  await page.keyboard.press('u');
  const menuHost = page.locator('.rml-window_menu');
  if (await menuHost.waitFor({ state: 'attached', timeout: 5_000 }).then(() => true).catch(() => false)) {
    const clicked = await page.evaluate(() => {
      const host = document.querySelector('.rml-window_menu');
      const rows = [...(host?.shadowRoot?.querySelectorAll('.menu-row') ?? [])];
      const help = rows.find((r) => /Help|F1|Hướng dẫn/i.test(r.textContent ?? ''));
      if (help instanceof HTMLElement) { help.click(); return true; }
      return false;
    });
    if (clicked) return;
  }
  await page.keyboard.press('F1');
}

/** Toggles the in-game EN/VI language via System Menu (#btn_language), replacing the removed #hudToolsToggle drawer. */
export async function toggleLanguageThroughMenu(page: Page): Promise<void> {
  const sysHost = page.locator('.rml-sys_menu');
  const openedHere = !(await sysHost.isVisible().catch(() => false));
  if (openedHere) {
    await page.keyboard.press('u');
    const menuHost = page.locator('.rml-window_menu');
    if (await menuHost.waitFor({ state: 'attached', timeout: 5_000 }).then(() => true).catch(() => false)) {
      await page.evaluate(() => {
        const host = document.querySelector('.rml-window_menu');
        const rows = [...(host?.shadowRoot?.querySelectorAll('.menu-row') ?? [])];
        const sys = rows.find((r) => /System|Hệ thống/i.test(r.textContent ?? ''));
        if (sys instanceof HTMLElement) sys.click();
      });
    } else {
      await page.keyboard.press('Escape');
    }
    await sysHost.waitFor({ state: 'attached', timeout: 5_000 });
  }
  await page.evaluate(() => {
    const btn = document.querySelector('.rml-sys_menu')?.shadowRoot?.getElementById('btn_language');
    if (btn instanceof HTMLElement) btn.click();
  });
  if (openedHere) {
    await page.evaluate(() => {
      const close = document.querySelector('.rml-sys_menu')?.shadowRoot?.querySelector<HTMLElement>('[data-event-click="sys_menu_close"], .sys-menu-close, #btn_close');
      if (close) close.click();
    });
    if (await sysHost.isVisible().catch(() => false)) {
      await page.keyboard.press('Escape');
    }
    await sysHost.waitFor({ state: 'detached', timeout: 5_000 }).catch(() => {});
  }
}
