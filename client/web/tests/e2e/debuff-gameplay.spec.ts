// Debuff pipeline verification (i144):
// 1. Protocol layer: MagicEffectStatus (C1 07 07) through connection.dispatch updates BuffTracker,
//    character bodyTint, and slowedBy on a live monster.
// 2. Real-server gameplay: a character walks out to Lorencia's monsters and casts a debuff skill (Ice/Poison),
//    receiving a genuine MagicEffectStatus packet from the server.
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors, moveAndLand } from './helpers.js';

interface DebuffChar {
  id: number;
  kind: string;
  dead: boolean;
  cell: { x: number; y: number };
  bodyTint: { r: number; g: number; b: number } | null;
  slowedBy: string | null;
}

interface DebuffGame {
  connection: { dispatch(bytes: Uint8Array): void; send(group: string, packet: string, fields: Record<string, unknown>): void };
  online: {
    playerId: number;
    hero: DebuffChar;
    characters: Map<number, DebuffChar>;
    walkTo(cell: { x: number; y: number }): boolean;
    say(text: string): void;
  };
  buffs: { of(id: number): number[]; has(id: number, buff: number): boolean };
  skills: { skills: Map<number, number> };
}

type Win = Window & { __game: DebuffGame };

const sendEffect = (page: Page, on: boolean, id: number, effect: number) =>
  page.evaluate(
    ([flag, targetId, eff]) => {
      const hi = (targetId >> 8) & 0xff;
      const lo = targetId & 0xff;
      (window as unknown as Win).__game.connection.dispatch(new Uint8Array([0xc1, 0x07, 0x07, flag ? 1 : 0, hi, lo, eff]));
    },
    [on ? 1 : 0, id, effect] as const,
  );

test('MagicEffectStatus through connection.dispatch drives BuffTracker, bodyTint, and slowedBy on a live monster', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test400');
  await moveAndLand(page, 'lorencia');

  // Walk outside Lorencia East gate until a real monster is in view (retrying nearby spots if occupied/empty).
  await expect
    .poll(
      () =>
        page.evaluate(() => {
          type G = {
            world?: { flags: Uint8Array };
            online: { hero: { cell: { x: number; y: number }; isWalking: boolean }; characters: Map<number, DebuffChar>; walkTo(cell: { x: number; y: number }): boolean };
          };
          const g = (window as unknown as { __game: G }).__game;
          const m = [...g.online.characters.values()].find((c) => c.kind === 'monster' && !c.dead);
          if (m) return m.id;
          if (g.online.hero.isWalking) return null;
          const { x: hx, y: hy } = g.online.hero.cell;
          const flags = g.world?.flags;
          for (const t of [{ x: 180, y: 127 }, { x: 192, y: 127 }, { x: 180, y: 118 }, { x: 180, y: 136 }]) {
            if (g.online.walkTo(t)) return null;
            if (!flags) continue;
            for (let r = 1; r <= 4; r++) {
              for (let dy = -r; dy <= r; dy++) {
                for (let dx = -r; dx <= r; dx++) {
                  const nx = t.x + dx, ny = t.y + dy;
                  if (nx >= 0 && nx < 256 && ny >= 0 && ny < 256 && (flags[ny * 256 + nx] & 0x0c) === 0 && (nx !== hx || ny !== hy)) {
                    if (g.online.walkTo({ x: nx, y: ny })) return null;
                  }
                }
              }
            }
          }
          return null;
        }),
      { timeout: 60_000, intervals: [500] },
    )
    .not.toBeNull();

  const monsterId = (await page.evaluate(() => {
    const g = (window as unknown as Win).__game;
    return [...g.online.characters.values()].find((c) => c.kind === 'monster' && !c.dead)!.id;
  }))!;

  const readState = (id: number) =>
    page.evaluate((targetId) => {
      const g = (window as unknown as Win).__game;
      const c = g.online.characters.get(targetId);
      return {
        buffs: g.buffs.of(targetId),
        tint: c?.bodyTint ? [Math.round(c.bodyTint.r * 10) / 10, Math.round(c.bodyTint.g * 10) / 10, Math.round(c.bodyTint.b * 10) / 10] : null,
        slowedBy: c?.slowedBy ?? null,
      };
    }, id);

  // Poison (55) ON -> green bodyTint [0.3, 1, 0.5]
  await sendEffect(page, true, monsterId, 55);
  expect(await readState(monsterId)).toEqual({ buffs: [55], tint: [0.3, 1, 0.5], slowedBy: null });

  // Freeze (56) ON alongside Poison -> blended [0.3, 1, 0.8] + slowedBy freeze
  await sendEffect(page, true, monsterId, 56);
  expect(await readState(monsterId)).toEqual({ buffs: [55, 56], tint: [0.3, 1, 0.8], slowedBy: 'freeze' });

  // Poison OFF -> pure Freeze [0.3, 0.5, 1] + slowedBy freeze
  await sendEffect(page, false, monsterId, 55);
  expect(await readState(monsterId)).toEqual({ buffs: [56], tint: [0.3, 0.5, 1], slowedBy: 'freeze' });

  // Freeze OFF, Weakness (76) ON -> no bodyTint, slowedBy null
  await sendEffect(page, false, monsterId, 56);
  await sendEffect(page, true, monsterId, 76);
  expect(await readState(monsterId)).toEqual({ buffs: [76], tint: null, slowedBy: null });

  // Clean up Weakness
  await sendEffect(page, false, monsterId, 76);
  expect(await readState(monsterId)).toEqual({ buffs: [], tint: null, slowedBy: null });
  await expectNoPageErrors(errors);
});

test('real server debuff skill (Ice or Poison) sends MagicEffectStatus to the client', async ({ page }) => {
  test.setTimeout(3 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));

  const serverEffects: { id: number; on: boolean; effect: number }[] = [];
  page.on('websocket', (socket) =>
    socket.on('framereceived', (frame) => {
      const p = frame.payload;
      if (typeof p !== 'string' && p.length >= 7 && p[0] === 0xc1 && p[2] === 0x07) {
        serverEffects.push({ on: p[3] === 1, id: (p[4] << 8) | p[5], effect: p[6] });
      }
    }),
  );

  // testgm's Dark Wizard knows every wizard skill including Ice (7) and Poison (1).
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', 'testgm');
  await page.fill('#password', 'testgm');
  await page.click('button.primary');
  await page.waitForSelector('#stageServers .server-row:not(.server-row-sizer), #characters .choice', { timeout: 60_000 });
  const column = process.env.HNMO_SEASON_COLUMN;
  const server = column ? `#servers .season-${column} .choice >> nth=0` : '#servers .choice >> nth=0';
  if (await page.isVisible(server)) await page.click(server);
  await page.waitForSelector('#characters .choice', { timeout: 60_000 });
  const dwChoice = page.locator('#characters .choice').filter({ hasText: /Grand\s*Master|Soul\s*Master|Dark\s*Wizard|Dw|Wiz/i }).first();
  if ((await dwChoice.count()) > 0) await dwChoice.click();
  else await page.click('#characters .choice >> nth=0');
  await page.waitForFunction(() => (window as unknown as { __viewerReady?: boolean }).__viewerReady, null, { timeout: 180_000 });

  // Move to Tarkan and step toward Mutant spawns around (148, 53), checking terrain flags so we never aim at a rock/cliff.
  await moveAndLand(page, 'tarkan');
  await expect
    .poll(
      () =>
        page.evaluate(() => {
          type G = {
            world?: { flags: Uint8Array };
            online: { hero: { cell: { x: number; y: number }; isWalking: boolean }; characters: Map<number, DebuffChar>; walkTo(cell: { x: number; y: number }): boolean };
          };
          const g = (window as unknown as { __game: G }).__game;
          const hasMonster = [...g.online.characters.values()].some((c) => c.kind === 'monster' && !c.dead);
          if (hasMonster || g.online.hero.isWalking) return hasMonster;
          const { x: hx, y: hy } = g.online.hero.cell;
          const flags = g.world?.flags;
          const targets = hx > 172 ? [{ x: 170, y: 55 }] : [{ x: 148, y: 53 }, { x: 155, y: 40 }, { x: 148, y: 66 }, { x: 162, y: 55 }];
          for (const t of targets) {
            if (g.online.walkTo(t)) return false;
            if (!flags) continue;
            for (let r = 1; r <= 5; r++) {
              for (let dy = -r; dy <= r; dy++) {
                for (let dx = -r; dx <= r; dx++) {
                  const nx = t.x + dx, ny = t.y + dy;
                  if (nx >= 0 && nx < 256 && ny >= 0 && ny < 256 && (flags[ny * 256 + nx] & 0x0c) === 0 && (nx !== hx || ny !== hy)) {
                    if (g.online.walkTo({ x: nx, y: ny })) return false;
                  }
                }
              }
            }
          }
          return false;
        }),
      { timeout: 60_000, intervals: [500] },
    )
    .toBe(true);

  // Pick a debuff skill the character knows (Ice=7, Poison=1, IceArrow=51, Decay=38, IceStorm=39)
  const debuffSkill = await page.evaluate(() => {
    const known = [...(window as unknown as Win).__game.skills.skills.values()];
    return [7, 1, 51, 38, 39].find((s) => known.includes(s)) ?? null;
  });
  expect(debuffSkill).not.toBeNull();

  // Cast TargetedSkill at the nearest live monster (walking closer if needed) until server sends MagicEffectStatus
  await expect
    .poll(
      async () => {
        await page.evaluate((skill) => {
          const g = (window as unknown as Win).__game;
          const hx = g.online.hero.cell.x;
          const hy = g.online.hero.cell.y;
          const monsters = [...g.online.characters.values()]
            .filter((c) => c.kind === 'monster' && !c.dead)
            .sort((a, b) => Math.hypot(a.cell.x - hx, a.cell.y - hy) - Math.hypot(b.cell.x - hx, b.cell.y - hy));
          const m = monsters[0];
          if (!m) return;
          if (Math.hypot(m.cell.x - hx, m.cell.y - hy) > 6) {
            g.online.walkTo(m.cell);
            return;
          }
          g.connection.send('ClientToServer', 'TargetedSkill', { SkillId: skill, TargetId: m.id });
        }, debuffSkill!);
        const trackerHasDebuff = await page.evaluate(() => {
          const g = (window as unknown as Win).__game;
          return [...g.online.characters.values()].some((c) => c.kind === 'monster' && (g.buffs.has(c.id, 55) || g.buffs.has(c.id, 56)));
        });
        return trackerHasDebuff || serverEffects.some((e) => e.on && (e.effect === 55 || e.effect === 56));
      },
      { timeout: 30_000, intervals: [500] },
    )
    .toBe(true);

  await expectNoPageErrors(errors);
});
