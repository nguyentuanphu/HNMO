// Two players, like on the desktop: a click on a peaceful player starts no fight, with Ctrl held it does; and what one
// of them takes off or puts on is seen by the other.
import { test, expect, type Page } from '@playwright/test';
import {
  BAG, BAG_GRID_ORIGIN, HELM_SLOT_CENTRE, bagSlots, clickAt, dismissOnboarding, enterWorld, expectNoPageErrors, gridSlotPoint,
  moveAndLand, openInventory, panelPoint, screenPointOf, walkIntoView, type GameView,
} from './helpers.js';

interface Seen { name: string; kind: string; dead?: boolean; isWalking?: boolean; equipment?: { helm?: { group: number; number: number } | null } }
interface FightGame {
  hero: { name: string };
  online: {
    characters: Map<number, Seen>; hero: { isWalking: boolean }; walkTo(cell: { x: number; y: number }): boolean;
    connection: { send(direction: string, name: string, fields: { TargetId?: number }): void };
  };
  combat: { target: Seen | null };
}
type Win = Window & { __game: FightGame; __hits?: number[] };
type BagWin = Window & { __game: GameView };

const nameOf = (page: Page) => page.evaluate(() => (window as unknown as Win).__game.hero.name);
const targetOf = (page: Page) => page.evaluate(() => (window as unknown as Win).__game.combat.target?.name ?? null);

/** Waits until both players are standing still and the target's screen point is stable on the canvas. */
async function waitForStandingTargetPoint(attacker: Page, defender: Page, enemy: string): Promise<{ x: number; y: number }> {
  await expect.poll(() => attacker.evaluate(() => (window as unknown as Win).__game.online.hero.isWalking), { timeout: 60_000 }).toBe(false);
  await expect.poll(() => defender.evaluate(() => (window as unknown as Win).__game.online.hero.isWalking), { timeout: 60_000 }).toBe(false);
  await attacker.waitForFunction((name) => {
    const g = (window as unknown as Win).__game;
    const c = [...g.online.characters.values()].find((p) => p.name === name);
    return Boolean(c && !c.dead && !c.isWalking);
  }, enemy, { timeout: 60_000 });

  let point: { x: number; y: number } | null = null;
  await expect.poll(async () => {
    const first = await screenPointOf(attacker, enemy);
    if (!first) return false;
    await attacker.waitForTimeout(150);
    const second = await screenPointOf(attacker, enemy);
    if (!second) return false;
    if (Math.hypot(first.x - second.x, first.y - second.y) > 2) return false;
    const clearOnCanvas = await attacker.evaluate(async ({ x, y }) => {
      const view = document.querySelector('#view');
      if (!view) return false;
      const r = view.getBoundingClientRect();
      if (x < r.left + 4 || x > r.right - 4 || y < r.top + 4 || y > r.bottom - 4
        || document.elementFromPoint(x, y) !== view) return false;
      // Wait until no living monster's pick box covers the point (main.ts pickCharacter gives monsters priority over players).
      type V3Like = { x: number; y: number; z: number };
      type V3 = V3Like & { project(c: unknown): V3Like };
      type Box = { min: V3Like; max: V3Like; isEmpty(): boolean };
      const g = (window as unknown as {
        __game: {
          camera: { updateMatrixWorld(): void };
          online: { characters: Map<number, { kind: string; dead?: boolean; pickBounds(box: Box): void }> };
        };
      }).__game;
      const THREE = await (new Function('name', 'return import(name)'))('three') as {
        Vector3: new (x: number, y: number, z: number) => V3;
        Box3: new () => Box;
      };
      g.camera.updateMatrixWorld();
      const box = new THREE.Box3();
      const pad = 8;
      for (const c of g.online.characters.values()) {
        if (c.kind !== 'monster' || c.dead) continue;
        c.pickBounds(box);
        if (box.isEmpty() || ![box.min.x, box.min.y, box.min.z, box.max.x, box.max.y, box.max.z].every(Number.isFinite)) continue;
        let left = Infinity, right = -Infinity, upper = Infinity, lower = -Infinity, behind = false;
        for (let corner = 0; corner < 8 && !behind; corner++) {
          const v = new THREE.Vector3(corner & 1 ? box.max.x : box.min.x, corner & 2 ? box.max.y : box.min.y, corner & 4 ? box.max.z : box.min.z).project(g.camera);
          if (v.z < -1 || v.z > 1) { behind = true; break; }
          const sx = r.left + (v.x + 1) / 2 * r.width, sy = r.top + (1 - v.y) / 2 * r.height;
          left = Math.min(left, sx); right = Math.max(right, sx); upper = Math.min(upper, sy); lower = Math.max(lower, sy);
        }
        if (behind) continue;
        if (x >= left - pad && x <= right + pad && y >= upper - pad && y <= lower + pad) return false;
      }
      return true;
    }, second);
    if (!clearOnCanvas) return false;
    point = second;
    return true;
  }, { timeout: 60_000 }).toBe(true);
  return point!;
}

async function pair(browser: import('@playwright/test').Browser, first: string, second: string) {
  const contexts = [await browser.newContext(), await browser.newContext()];
  const pages = [await contexts[0].newPage(), await contexts[1].newPage()];
  const errors: string[] = [];
  for (const page of pages) page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(pages[0], first);
  await enterWorld(pages[1], second);
  await Promise.all(pages.map((page) => dismissOnboarding(page)));
  await Promise.all(pages.map((page) => moveAndLand(page, 'lorencia')));
  return { a: pages[0], b: pages[1], errors, close: () => Promise.all(contexts.map((context) => context.close())) };
}

test('a click on another player attacks only with Ctrl', async ({ browser }) => {
  test.setTimeout(10 * 60_000);
  const { a, b, errors, close } = await pair(browser, 'test7', 'test8');
  try {
    // Out of the town's safe zone, on the way to the spiders (combat.spec.ts).
    const isSafeZone = (page: Page) => page.evaluate(() => {
      const g = (window as unknown as {
        __game: {
          world?: { flags: Uint8Array } | null;
          online?: { hero: { cell: { x: number; y: number } } };
        };
      }).__game;
      const cell = g.online?.hero.cell;
      if (!g.world || !cell) return true;
      return (g.world.flags[cell.y * 256 + cell.x] & 0x01) !== 0;
    });
    // Both leave through the north gate together; each goal is a cell one can stand on. Retry if a walk stops early
    // or a monster sends the hero back to town before both stand outside the safe zone.
    const heroCellOf = (page: Page) => page.evaluate(() => (window as unknown as { __game: { online?: { hero: { cell: { x: number; y: number } } } } }).__game.online?.hero.cell ?? null);
    const walkOut = async (page: Page) => {
      await expect(async () => {
        // Walk just past the Lorencia north gate safe-zone border first (avoiding the deeper Bull Fighter spawns at y=70).
        for (const goal of [{ x: 134, y: 100 }, { x: 134, y: 94 }, { x: 155, y: 85 }]) {
          await expect(async () => {
            const started = await page.evaluate((cell) => (window as unknown as Win).__game.online.walkTo(cell), goal);
            expect(started).toBe(true);
          }).toPass({ timeout: 30_000 });
          await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.online.hero.isWalking), { timeout: 60_000 }).toBe(false);
          if (!(await isSafeZone(page))) return;
        }
        const safe = await isSafeZone(page);
        const cell = await heroCellOf(page);
        expect(safe, `player still in safe zone at ${JSON.stringify(cell)}`).toBe(false);
      }).toPass({ timeout: 3 * 60_000 });
    };
    const ensureBothOutsideAndNear = async () => {
      const [safeA, safeB] = await Promise.all([isSafeZone(a), isSafeZone(b)]);
      if (safeA || safeB) {
        await Promise.all([safeA ? walkOut(a) : Promise.resolve(), safeB ? walkOut(b) : Promise.resolve()]);
        await walkIntoView(a, b);
        await expect.poll(() => b.evaluate(() => (window as unknown as Win).__game.online.hero.isWalking), { timeout: 60_000 }).toBe(false);
      }
    };
    await Promise.all([walkOut(a), walkOut(b)]);
    await walkIntoView(a, b);
    await expect.poll(() => b.evaluate(() => (window as unknown as Win).__game.online.hero.isWalking), { timeout: 60_000 }).toBe(false);
    await ensureBothOutsideAndNear();
    expect(await isSafeZone(a), `attacker must stay outside safe zone before PvP (at ${JSON.stringify(await heroCellOf(a))})`).toBe(false);
    expect(await isSafeZone(b), `defender must also be outside safe zone before PvP (at ${JSON.stringify(await heroCellOf(b))})`).toBe(false);
    const enemy = await nameOf(b);
    await a.evaluate(() => {
      const w = window as unknown as Win, { connection } = w.__game.online, send = connection.send;
      w.__hits = [];
      connection.send = function (direction, name, fields) {
        if (name === 'HitRequest') w.__hits!.push(fields.TargetId ?? -1);
        return send.call(this, direction, name, fields);
      };
    });
    const id = await a.evaluate((name) => [...(window as unknown as Win).__game.online.characters].find(([, c]) => c.name === name)?.[0], enemy);

    await ensureBothOutsideAndNear();
    const peacePoint = await waitForStandingTargetPoint(a, b, enemy);
    await clickAt(a, peacePoint);
    await a.waitForTimeout(2_000);
    expect(await targetOf(a)).not.toBe(enemy);
    expect(await a.evaluate(() => (window as unknown as Win).__hits)).not.toContain(id);

    await a.keyboard.down('Control');
    await expect(async () => {
      await ensureBothOutsideAndNear();
      if ((await targetOf(a)) !== enemy) {
        const targetPoint = await waitForStandingTargetPoint(a, b, enemy);
        await clickAt(a, targetPoint);
      }
      await expect.poll(() => targetOf(a), { timeout: 5_000 }).toBe(enemy);
    }).toPass({ timeout: 2 * 60_000 });
    try {
      await expect.poll(() => a.evaluate(() => (window as unknown as Win).__hits), { timeout: 30_000 }).toContain(id);
    } catch (err) {
      const diag = await a.evaluate((name) => {
        const g = (window as unknown as Win).__game as unknown as {
          hero: { name: string; cell: { x: number; y: number }; position: { distanceTo(p: unknown): number }; isWalking: boolean; isPlayingOnce: boolean; dead: boolean };
          online: {
            characters: Map<number, { name: string; cell: { x: number; y: number }; position: unknown; dead?: boolean; isWalking?: boolean }>;
            world: { flags: Uint8Array };
            cellNextTo(c: { x: number; y: number }): { x: number; y: number } | null;
          };
          combat: { target: { name: string; id: number } | null };
        };
        const target = [...g.online.characters.values()].find((c) => c.name === name) ?? null;
        const idx = g.hero.cell.y * 256 + g.hero.cell.x;
        return {
          heroCell: g.hero.cell,
          heroFlag: g.online.world.flags[idx] ?? null,
          inSafeZone: ((g.online.world.flags[idx] ?? 0) & 1) !== 0,
          heroWalking: g.hero.isWalking,
          heroPlayingOnce: g.hero.isPlayingOnce,
          heroDead: g.hero.dead,
          targetName: g.combat.target?.name ?? null,
          targetId: g.combat.target?.id ?? null,
          enemyCell: target?.cell ?? null,
          enemyDead: target?.dead ?? null,
          enemyWalking: target?.isWalking ?? null,
          cellNextTo: target ? g.online.cellNextTo(target.cell) : null,
          distanceInCells: target ? Number((g.hero.position.distanceTo(target.position) / 100).toFixed(2)) : null,
          hits: (window as unknown as Win).__hits ?? [],
        };
      }, enemy);
      console.error('player-attack diag:', JSON.stringify(diag));
      throw new Error(`${(err as Error).message}\nplayer-attack diag: ${JSON.stringify(diag)}`);
    }
    await a.screenshot({ path: 'test-results/player-attack.png' });
    await a.keyboard.up('Control');
    await expectNoPageErrors(errors);
  } finally {
    await Promise.all([moveAndLand(a, 'lorencia'), moveAndLand(b, 'lorencia')]).catch(() => undefined);
    await close();
  }
});

test('what a player takes off and puts on is seen by the others', async ({ browser }) => {
  test.setTimeout(10 * 60_000);
  const { a, b, errors, close } = await pair(browser, 'test8', 'test400');
  try {
    await walkIntoView(a, b);
    const wearer = await nameOf(b);
    const helmSeen = () => a.evaluate((name) => {
      const seen = [...(window as unknown as Win).__game.online.characters.values()].find((c) => c.name === name);
      return seen ? Boolean(seen.equipment?.helm) : null;
    }, wearer);
    await openInventory(b);
    test.skip(!(await bagSlots(b)).includes(2), 'this character wears no helm');
    await expect.poll(helmSeen).toBe(true);
    const free = await b.evaluate((bag) => {
      const inventory = (window as unknown as BagWin).__game.inventory, helm = inventory.items.get(2)!;
      for (let s = bag.firstSlot; s < bag.firstSlot + bag.columns * bag.rows; s++) if (inventory.fits(inventory.items, bag, s, helm, null)) return { slot: s, width: helm.width, height: helm.height };
      return null;
    }, BAG);
    test.skip(!free, 'no room in the bag for the helm');
    const helm = await panelPoint(b, 'my_inventory', HELM_SLOT_CENTRE.x, HELM_SLOT_CENTRE.y);
    await clickAt(b, helm);
    await clickAt(b, await gridSlotPoint(b, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, free!.slot, free!));
    await expect.poll(helmSeen).toBe(false);
    await clickAt(b, await gridSlotPoint(b, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, free!.slot));
    await clickAt(b, helm);
    await expect.poll(helmSeen).toBe(true);
    await expectNoPageErrors(errors);
  } finally {
    await close();
  }
});
