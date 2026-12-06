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

// Logs in, picks the first server and the first character, and waits until the world is drawn.
export async function enterWorld(page: Page, account: string): Promise<void> {
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', account);
  await page.fill('#password', account);
  await page.click('button.primary');
  await page.waitForSelector('#servers .choice, #characters .choice', { timeout: 60_000 });
  // HNMO_SEASON_COLUMN=s9 (or arena) picks the first server of that season's column on the start screen; default: the first server.
  const column = process.env.HNMO_SEASON_COLUMN;
  const server = column ? `#servers .season-${column} .choice >> nth=0` : '#servers .choice >> nth=0';
  if (await page.isVisible(server)) await page.click(server);
  await page.waitForSelector('#characters .choice', { timeout: 60_000 });
  await page.click('#characters .choice >> nth=0');
  await page.waitForFunction(() => (window as unknown as { __viewerReady?: boolean }).__viewerReady, null, { timeout: 180_000 });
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

/** Expands the touch-expandable top tools bar (#hudTools) if currently collapsed to the cog icon. */
export async function expandHudTools(page: Page): Promise<void> {
  const toggle = page.locator('#hudToolsToggle');
  await expect(toggle).toBeVisible({ timeout: 30_000 });
  if ((await toggle.getAttribute('aria-expanded')) !== 'true') {
    await toggle.click();
    await expect(page.locator('#hudToolsDrawer')).toBeVisible();
  }
}

/** Switches UI language via the top expandable tools bar in-world. */
export async function pickHudLanguage(page: Page, lang: 'en' | 'vi'): Promise<void> {
  await expandHudTools(page);
  await page.locator(`#hudToolsDrawer .language-picker button[data-lang="${lang}"]`).click();
}
