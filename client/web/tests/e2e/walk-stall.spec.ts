// A walk keeps up with the clock when the page stands still for a while (a hidden tab, a slow phone, many pages on one
// computer). The server walks the character in real time; the page capped each frame at half a second, so after a
// stall the hero stood behind the server, and its next walk was refused as a speed hack (seen in the Arena's team
// battles: 7 to 9 cells apart). Here the page is held for 3 seconds in the middle of a walk across Lorencia's field:
// afterwards the hero is as far as the time says (3 cells a second), not half a second further.
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

interface WalkGame {
  mapNumber: number;
  hero: { cell: { x: number; y: number }; isWalking: boolean };
  online: { say(text: string): void; walkTo(cell: { x: number; y: number }): boolean; goal?: unknown };
}
type Win = Window & { __game: WalkGame };
const game = <T>(page: Page, f: (g: WalkGame) => T) => page.evaluate(`(${f.toString()})(window.__game)`) as Promise<T>;

// The field east of Lorencia's town: 30 walkable cells in a row.
const START = { x: 176, y: 126 }, END = { x: 206, y: 126 };

// Setup walks only (not what is measured): a walk the hero no longer has while it stands elsewhere is asked for again.
// A teleport answer (OnlineWorld.mapChanged) drops the walk asked for before it; one came right after entering the world
// too (a second "Welcome to Lorencia.", no /move sent), and the hero stood at its spawn cell until the 90 s ran out.
async function walkAndWait(page: Page, cell: { x: number; y: number }): Promise<void> {
  await expect.poll(() => page.evaluate((target) => {
    const g = (window as unknown as Win).__game;
    if (g.hero.isWalking || g.online.goal) return 'walking';
    if (g.hero.cell.x !== target.x || g.hero.cell.y !== target.y) g.online.walkTo(target);
    return `${g.hero.cell.x},${g.hero.cell.y}`;
  }, cell), { timeout: 90_000, intervals: [2_000] }).toBe(`${cell.x},${cell.y}`);
}

test('a walk catches up with the clock after the page stood still', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test8');
  // Warp only from another map. On Lorencia already, /move lorencia is a teleport inside the map: the poll below passed
  // before the server's answer came, and that answer (OnlineWorld.mapChanged) dropped the walk to START asked for
  // meanwhile, so the hero stood where the warp put it (CI: 134,129, 136,127, 145,133) until the 90 s ran out.
  if (await game(page, (g) => g.mapNumber) !== 0) await page.evaluate(() => (window as unknown as Win).__game.online.say('/move lorencia'));
  await expect.poll(() => game(page, (g) => g.mapNumber), { timeout: 60_000 }).toBe(0);
  await walkAndWait(page, START);

  // Start, hold and measure inside one page call, and hold right as the walk starts, before any frame: a walk part holds
  // at most 15 steps (176 + 15 = 191), and the hold needs cells left in it. Waiting for frames first let the hero walk
  // most of the part on a machine whose page stalls for seconds (CI traces: a trivial page call taking 6 to 9 s, the hold
  // starting at 188 or 191 three times in a row). The first frame after the hold is the one that must catch up.
  const { before, after } = await page.evaluate(async ({ end }) => {
    const g = (window as unknown as Win).__game;
    const frame = () => new Promise((resolve) => requestAnimationFrame(resolve));
    g.online.walkTo(end);
    const beforeX = g.hero.cell.x;
    // The page stands still for 3 seconds: no frame is drawn.
    const until = performance.now() + 3000;
    while (performance.now() < until) { /* held */ }
    // One frame later the hero has walked the 3 seconds (9 cells at 3 a second; a run is faster), not half a second.
    await frame(); await frame();
    return { before: beforeX, after: g.hero.cell.x };
  }, { end: END });
  expect(before, 'the hold started near START').toBeLessThanOrEqual(START.x + 6);
  expect(after - before, `from ${before} to ${after}`).toBeGreaterThanOrEqual(6);

  await walkAndWait(page, END);
  await expectNoPageErrors(errors);
});
