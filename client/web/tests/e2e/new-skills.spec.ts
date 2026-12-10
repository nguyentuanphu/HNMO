// HNMO's own skills (700-727; NEW_SKILLS.md): a level-400 Dark Knight has learnt its class's skills A, B
// and C by level; they show on the skill list with their recoloured icons; outside town Iron Guard
// puts its buff (180) on the hero and Earth Splitter plays its effect.
import { test, expect } from '@playwright/test';
import { enterWorld, expectNoPageErrors, moveAndLand } from './helpers.js';

interface NewSkillsGame {
  world?: { flags: Uint8Array };
  skills: { count: number; skillAt(index: number): number };
  combat: { cast(target: unknown, cell: { x: number; y: number } | null, skill?: number): boolean };
  buffs: { has(id: number, buff: number): boolean };
  online: { playerId: number; say(text: string): void; walkTo(cell: { x: number; y: number }): boolean; goal: { x: number; y: number } | null; hero: { isWalking: boolean; cell: { x: number; y: number } } };
  effects?: { counts(): { effects: number; particles: number; joints: number; sprites: number }; root: { children: { name: string }[] } };
  mapNumber: number | null;
}
type Win = Window & { __game: NewSkillsGame };
const game = <T>(page: import('@playwright/test').Page, read: (g: NewSkillsGame) => T): Promise<T> => page.evaluate(`(${read.toString()})(window.__game)`);

test('a Dark Knight has its new skills by level and casts them', async ({ page }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test400');
  // Learnt on entering (levels 80, 150, 220).
  const known = () => game(page, (g) => { const list: number[] = []; for (let i = 0; i < 80; i++) { const s = g.skills.skillAt(i); if (s) list.push(s); } return list; });
  await expect.poll(async () => (await known()).filter((s) => s >= 700 && s <= 702).sort(), { timeout: 60_000 }).toEqual([700, 701, 702]);
  // Out of town (no skills in a safe zone). Wait for moveAndLand so an already-in-Lorencia warp settles first,
  // then BFS on world.flags for a walkable cell 4 steps outside the safe zone (0x01) and walk until we are outside it.
  await moveAndLand(page, 'lorencia');
  const fieldTarget = await game(page, (g) => {
    const flags = g.world!.flags;
    const start = g.online.hero.cell;
    const seen = new Set<number>([start.y * 256 + start.x]);
    const queue = [{ x: start.x, y: start.y, outside: 0 }];
    while (queue.length) {
      const cell = queue.shift()!;
      const outside = (flags[cell.y * 256 + cell.x] & 0x01) === 0 ? cell.outside + 1 : 0;
      if (outside >= 4) return { x: cell.x, y: cell.y };
      for (const [dx, dy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const x = cell.x + dx, y = cell.y + dy;
        if (x < 0 || y < 0 || x > 255 || y > 255 || seen.has(y * 256 + x) || (flags[y * 256 + x] & 0x0c)) continue;
        seen.add(y * 256 + x);
        queue.push({ x, y, outside });
      }
    }
    return { x: 180, y: 127 };
  });
  await expect
    .poll(
      () =>
        page.evaluate((target) => {
          const g = (window as unknown as Win).__game;
          const { x, y } = g.online.hero.cell;
          const outsideSafe = (g.world!.flags[y * 256 + x] & 0x01) === 0;
          if (!g.online.hero.isWalking && !g.online.goal && !outsideSafe) g.online.walkTo(target);
          return outsideSafe && !g.online.hero.isWalking;
        }, fieldTarget),
      { timeout: 60_000, intervals: [500] },
    )
    .toBe(true);
  // Iron Guard: the buff on the hero and on the strip.
  expect(await game(page, (g) => g.combat.cast(null, { ...g.online.hero.cell }, 702))).toBe(true);
  await expect.poll(() => game(page, (g) => g.buffs.has(g.online.playerId, 180)), { timeout: 30_000 }).toBe(true);
  await expect(page.locator('.rml-buff_strip .buff-icon, .rml-buff_strip [data-decorator]').first()).toBeVisible({ timeout: 30_000 });
  // Earth Splitter around the hero: its effect plays.
  await page.waitForTimeout(3_500); // Iron Guard's cooldown doesn't block it, but its animation does
  const before = await game(page, (g) => g.effects?.counts() ?? null);
  expect(await game(page, (g) => g.combat.cast(null, { ...g.online.hero.cell }, 700))).toBe(true);
  await expect.poll(async () => { const now = await game(page, (g) => g.effects?.counts() ?? null); return (now?.particles ?? 0) + (now?.effects ?? 0) > (before?.particles ?? 0) + (before?.effects ?? 0); }, { timeout: 20_000 }).toBe(true);
  // HNMO's mark: the "HN" letters fly out of the caster.
  await expect.poll(() => game(page, (g) => g.effects?.root.children.filter((c) => c.name === 'hn-mark').length ?? 0), { timeout: 10_000 }).toBeGreaterThan(0);
  await page.screenshot({ path: 'test-results/new-skill.png' });
  // Their own sounds are there (made for them, one per skill).
  const sounds = await page.evaluate(async () => (await Promise.all([700, 713, 727].map((n) => fetch(`/data/Sound/hnmo/${n}.mp3`).then((r) => r.ok && (r.headers.get('content-type') ?? '').includes('audio'))))));
  expect(sounds).toEqual([true, true, true]);
  await page.evaluate(() => (window as unknown as Win).__game.online.say('/move lorencia'));
  await expectNoPageErrors(errors);
});
