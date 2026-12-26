// The test speed (i230) in the real game: the host's own test player picks x10 in the settings window, walks much faster,
// and another player sees it arrive at the same place, so the server agrees with it.
import { createHmac, randomBytes } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test, type Page } from '@playwright/test';
import { enterWorld, ensureLorenciaSafeZone, expectNoPageErrors, walkIntoView } from './helpers.js';

const WINDOW = '.rml-option_window';
interface Cell { x: number; y: number }
interface SpeedGame {
  debug: { testSpeed: { snapshot: { eligible: boolean; blockReason: string | null }; uiState: { visible: boolean; speedMultiplier: number; waiting: boolean }; effectiveMultiplier(): number } };
  hero: { name: string };
  world: { flags: Uint8Array };
  online: {
    hero: { cell: Cell; isWalking: boolean };
    characters: Map<number, { name: string; cell: Cell }>;
    walkTo(cell: Cell): void;
  };
}

/** Walks to a cell and gives back the milliseconds it took. */
const walk = (page: Page, cell: Cell) => page.evaluate(async (cell) => {
  const { online } = (window as unknown as { __game: SpeedGame }).__game;
  const start = performance.now();
  online.walkTo(cell);
  while (online.hero.cell.x !== cell.x || online.hero.cell.y !== cell.y) {
    if (performance.now() - start > 60_000) throw new Error(`still at ${online.hero.cell.x},${online.hero.cell.y}`);
    await new Promise((done) => requestAnimationFrame(done));
  }
  return performance.now() - start;
}, cell);

/**
 * Two cells of a straight free line, ten cells apart. It starts at the nearest cell which has one and which the hero can walk
 * to: the server puts a character at a different place of the town each time, and some of them stand between walls.
 */
const line = (page: Page) => page.evaluate(() => {
  const g = (window as unknown as { __game: SpeedGame }).__game;
  const isFree = (x: number, y: number) => x >= 0 && y >= 0 && x < 256 && y < 256 && (g.world.flags[y * 256 + x] & 0x0c) === 0;
  const ways = [[1, 0], [-1, 0], [0, 1], [0, -1]];
  const cells = [g.online.hero.cell], known = new Set([g.online.hero.cell.y * 256 + g.online.hero.cell.x]);
  for (let next = 0; next < cells.length && next < 1500; next++) {
    const { x, y } = cells[next];
    for (const [dx, dy] of ways) {
      if (Array.from({ length: 10 }, (_, i) => i + 1).every((i) => isFree(x + dx * i, y + dy * i))) {
        return { from: { x, y }, to: { x: x + dx * 10, y: y + dy * 10 } };
      }
    }
    for (const [dx, dy] of ways) {
      const key = (y + dy) * 256 + x + dx;
      if (!isFree(x + dx, y + dy) || known.has(key)) continue;
      known.add(key);
      cells.push({ x: x + dx, y: y + dy });
    }
  }
  return null;
});

const heroName = (page: Page) => page.evaluate(() => (window as unknown as { __game: SpeedGame }).__game.hero.name);
// By name: each client has its own id for its own player.
const seenAt = (page: Page, name: string) => page.evaluate((name) => {
  const cell = [...(window as unknown as { __game: SpeedGame }).__game.online.characters.values()].find((character) => character.name === name)?.cell;
  return cell ? `${cell.x},${cell.y}` : 'not seen';
}, name);
const speed = (page: Page) => page.evaluate(() => (window as unknown as { __game: SpeedGame }).__game.debug.testSpeed.effectiveMultiplier());

/**
 * Makes the browser the host's own one, like the button "Open the game as host" of the test tools page. That page needs the
 * secret of the web client; without PLAY_AS_HOST_URL (its address) the test makes the code itself (HostPlayerLink.cs).
 */
async function openAsHost(page: Page): Promise<void> {
  await page.goto(process.env.PLAY_AS_HOST_URL ?? `/api/host-player?code=${hostCode()}`);
  expect(new URL(page.url()).pathname, 'the game itself').toBe('/index.html');
  const cookies = await page.context().cookies(page.url());
  expect(cookies.map((cookie) => cookie.name)).toContain('hnmo_host_player');
}

function hostCode(): string {
  const file = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../save/host-setup.token');
  const secret = (process.env.HNMO_HOST_SETUP_TOKEN ?? fs.readFileSync(file, 'utf8')).trim();
  const content = `${Math.floor(Date.now() / 1000) + 60}.${randomBytes(16).toString('hex')}`;
  return `${content}.${createHmac('sha256', secret).update(`hnmo-host-player:code:${content}`).digest('hex')}`;
}

async function chooseSpeed(page: Page, label: string): Promise<void> {
  const row = page.locator(`${WINDOW} #hnmo_test_speed`);
  await row.locator('.option-dropdown-value').click();
  await row.locator('.option-dropdown-option').getByText(label, { exact: true }).click();
}

test('the host\'s test player walks faster at x10 and the server agrees', async ({ page, browser }) => {
  test.setTimeout(10 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await openAsHost(page);
  await enterWorld(page, 'test5');
  await ensureLorenciaSafeZone(page);
  const other = await (await browser.newContext()).newPage();
  await openAsHost(other);
  await enterWorld(other, 'test6');
  await ensureLorenciaSafeZone(other);

  // Both play test accounts on the host computer, so the speed is theirs to choose; otherwise this names the reason.
  for (const tab of [page, other]) {
    await expect.poll(() => tab.evaluate(() => {
      const { eligible, blockReason } = (window as unknown as { __game: SpeedGame }).__game.debug.testSpeed.snapshot;
      return eligible ? 'eligible' : `refused: ${blockReason}`;
    }), { timeout: 20_000 }).toBe('eligible');
  }

  await page.evaluate(() => (document.activeElement as HTMLElement | null)?.blur());
  await page.keyboard.press('o');
  await page.waitForSelector(`${WINDOW} #panel`, { timeout: 90_000 });
  await page.locator(`${WINDOW} .option-tab-btn`).getByText('Interface', { exact: true }).click();
  // The server keeps the last choice, so an earlier run may have left another speed.
  await chooseSpeed(page, 'Off (1x)');
  await expect.poll(() => speed(page)).toBe(1);

  const path = await line(page);
  expect(path, 'a free line of ten cells').not.toBeNull();
  const { from, to } = path!;
  // The other player stands beside the middle of the line: a player sees about 12 cells far.
  await walk(page, { x: (from.x + to.x) / 2, y: (from.y + to.y) / 2 });
  await walkIntoView(page, other);
  await walk(page, from);

  const normal = await walk(page, to);
  await walk(page, from);

  await chooseSpeed(page, 'x10');
  await expect.poll(() => speed(page)).toBe(10);

  const fast = await walk(page, to);
  console.log(`ten cells: ${Math.round(normal)} ms at x1, ${Math.round(fast)} ms at x10`);
  expect(fast).toBeLessThan(normal / 2);
  const name = await heroName(page);
  await expect.poll(() => seenAt(other, name)).toBe(`${to.x},${to.y}`);

  // No correction by the server afterwards: the hero stays where it went.
  await page.waitForTimeout(3000);
  expect(await page.evaluate(() => (window as unknown as { __game: SpeedGame }).__game.online.hero.cell)).toMatchObject(to);

  await chooseSpeed(page, 'Off (1x)');
  await expect.poll(() => speed(page)).toBe(1);
  expect(await walk(page, from)).toBeGreaterThan(normal / 2);
  await expect.poll(() => seenAt(other, name)).toBe(`${from.x},${from.y}`);
  await expectNoPageErrors(errors);
});
