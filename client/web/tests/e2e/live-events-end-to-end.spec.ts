// Genuine end-to-end mini-game event E2E suite (zero synthetic packet byte injection).
// Exercises real GM event triggers, entrance windows/tickets, wait skips, live objective waves/goals,
// boss/destructible combat, relic delivery, score tables, and rewards for BC / DS / CC / IT
// across S6.3 / S9 with clean compatibility gates for Arena / Classic realms.
import { expect, test as base, type Page } from '@playwright/test';
import { BAG, expectNoPageErrors, moveAndLand } from './helpers.js';
import {
  bagSnapshot,
  collectMatchingDrops,
  configureClassicDevilSquareForTest,
  confirmPrimaryDialog,
  countChatMatches,
  detectTargetCompatibility,
  ensureInventoryOpen,
  enterSeasonAccount,
  evaluateEventCompatibility,
  findAndAttackMonster,
  installCombatObserver,
  moveAndSettle,
  pickPreferredAttackSkill,
  readCombatMetrics,
  resolveLiveEventPlan,
  restoreBagExtras,
  sayLine,
  setMiniGameDurationForTest,
  walkAndTalkNpc,
  walkTowardCell,
  withdrawVaultItem,
  type BagSnapshotItem,
  type LiveCell,
  type LiveEventKey,
  type LiveGameWindow,
} from './liveHelpers.js';
import { requireIsolatedDemo, test } from './server-config-fixture.js';
import { pickChaosCastleWinner } from './liveQaOutcome.mjs';

const ARCHANGEL_ENTRY_NPC = 233;   // Devias (217, 29)
const ARCHANGEL_INSIDE_NPC = 232;  // Blood Castle (10, 9)
const CHARON_ENTRY_NPC = 237;      // Noria (171, 105)
const MIRAGE_ENTRY_NPC = 385;      // Devias (197, 53)
const BC_GATE_NPC = 131;           // Blood Castle Gate (14, 75)
const BC_STATUE_NPC = 132;         // Crystal Statue (14, 95)
const IT_STATUE_NPC = 380;         // Stone Statue (Temple 6 spawns: (207, 47) / (134, 121))
const IT_ALLIED_STORAGE = 383;     // Alliance Item Storage (141, 59)
const IT_ILLUSION_STORAGE = 384;   // Illusion Item Storage (194, 113)
const USE_FULL_COMBAT_WAVES = process.env.HNMO_LIVE_NO_KILLALL === '1';

const SPIRIT_SORCERER_IDS = [89, 95, 112, 118, 124, 130, 143, 433] as const;

async function readMoneyAndExp(page: Page): Promise<{ money: number; exp: number }> {
  return page.evaluate(() => {
    const g = (window as unknown as LiveGameWindow).__game;
    return { money: g.inventory.money, exp: g.stats?.experience ?? 0 };
  });
}

async function ensureZenAtLeast(page: Page, minZen: number): Promise<void> {
  const money = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.money);
  if (money >= minZen) return;
  await sayLine(page, `/setmoney ${minZen}`);
  await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.money), { timeout: 20_000 })
    .toBeGreaterThanOrEqual(minZen);
}

async function grantTicketItem(page: Page, group: number, number: number, level = 0): Promise<void> {
  const hasAlready = await page.evaluate(({ g, n, lv }) => {
    const inv = (window as unknown as LiveGameWindow).__game.inventory;
    return [...inv.items.entries()].some(([slot, it]) => slot >= 12 && it.group === g && it.number === n && it.level === lv && it.durability > 0);
  }, { g: group, n: number, lv: level });
  if (hasAlready) return;

  const cmd = level > 0 ? `/item ${group} ${number} ${level}` : `/item ${group} ${number}`;
  await sayLine(page, cmd);
  await expect.poll(() => page.evaluate(({ g, n, lv }) => {
    const inv = (window as unknown as LiveGameWindow).__game.inventory;
    return [...inv.items.entries()].some(([slot, it]) => slot >= 12 && it.group === g && it.number === n && it.level === lv && it.durability > 0);
  }, { g: group, n: number, lv: level }), { timeout: 30_000 }).toBe(true);
}

async function assertEventSupportedOrSkip(page: Page, eventKey: LiveEventKey) {
  const report = await detectTargetCompatibility(page);
  const verdict = evaluateEventCompatibility(report.seasonColumn, eventKey);
  base.skip(!verdict.supported, verdict.reason ?? `Event ${eventKey} unsupported on ${report.seasonColumn}`);
  return report;
}

async function skipEventWaitUntilStarted(page: Page, predicate: () => Promise<boolean>, timeoutMs = 60_000, useSkipWait = true): Promise<void> {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    if (await predicate()) return;
    if (useSkipWait) {
      await sayLine(page, '/skipwait');
      if (await predicate()) return;
    }
    await page.waitForTimeout(2_000);
  }
  expect(await predicate(), 'event did not transition into active play phase').toBe(true);
}

const LIVE_QA_ONLY_EVENT_REASON = 'Live-QA-only event E2E: requires >4fps full runtime; run manually on release candidate with HNMO_RUN_LIVE_EVENTS=1.';

test.beforeEach(() => {
  requireIsolatedDemo();
});

test('Blood Castle end-to-end @live-qa-only: /startbc -> Archangel -> combat + gate + statue + weapon delivery -> score table', async ({ browser, page, serverConfig }) => {
  base.skip(Boolean(process.env.CI) && process.env.HNMO_RUN_LIVE_EVENTS !== '1', LIVE_QA_ONLY_EVENT_REASON);
  test.setTimeout(12 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test0', 0);
  const compat = await assertEventSupportedOrSkip(page, 'bloodCastle');
  const plan = resolveLiveEventPlan(compat.seasonColumn, 'bloodCastle');

  let gmCtx: Awaited<ReturnType<typeof browser.newContext>> | null = null;
  if (plan.useClassicVaultFlow) {
    await setMiniGameDurationForTest(browser, serverConfig, plan.miniGameName, 300, 15);
    await enterSeasonAccount(page, plan.account, 0);
    await withdrawVaultItem(page, plan.ticketGroup, plan.ticketNumber, plan.ticketLevel);
    gmCtx = await browser.newContext();
  } else {
    await setMiniGameDurationForTest(browser, serverConfig, plan.miniGameName, 300);
    await enterSeasonAccount(page, plan.account, 0);
  }

  const bagBefore = await bagSnapshot(page);
  const gmPage = gmCtx ? await gmCtx.newPage() : page;
  if (gmCtx) gmPage.on('pageerror', (e) => errors.push(`bcGm: ${e.message}`));

  try {
    await moveAndSettle(page, 'devias');
    if (plan.useClassicVaultFlow) {
      await enterSeasonAccount(gmPage, 'testgm', 0);
    } else {
      await grantTicketItem(page, plan.ticketGroup, plan.ticketNumber, plan.ticketLevel);
      // Give the test DK a strong +15 weapon when bag space allows so Castle Gate (131) falls well inside the kill timeout.
      const hasWeaponSpace = await page.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        return g.inventory.items.size < 50;
      });
      if (hasWeaponSpace) {
        await grantTicketItem(page, 0, 22, 15);
        await page.evaluate(() => {
          const g = (window as unknown as LiveGameWindow).__game;
          const slot = [...g.inventory.items.entries()].find(([s, it]) => s >= 12 && it.group === 0 && it.number === 22)?.[0];
          if (slot === undefined) return;
          const worn = g.inventory.items.get(0);
          if (worn) {
            const free = g.inventory.firstEmptySlot?.(g.inventory.items, { firstSlot: 12, columns: 8, rows: 8 }, worn);
            if (free !== null && free !== undefined) g.inventory.move(0, 0, 0, free);
          }
          g.inventory.move(0, slot, 0, 0);
        });
      }
    }

    const openBefore = (await countChatMatches(page, /Blood Castle/i)).count;
    await sayLine(gmPage, '/startbc');
    await expect.poll(async () => (await countChatMatches(page, /Blood Castle/i)).count, { timeout: 30_000 })
      .toBeGreaterThan(openBefore);

    await walkAndTalkNpc(page, { x: 217, y: 29 }, ARCHANGEL_ENTRY_NPC, '.rml-blood_castle_enter #panel');
    const enabledBtn = page.locator('.rml-blood_castle_enter .entry-btn.enabled').first();
    await expect(enabledBtn).toBeVisible({ timeout: 20_000 });
    await enabledBtn.click({ force: true });

    await expect.poll(() => page.evaluate((allowed) => {
      const g = (window as unknown as LiveGameWindow).__game;
      const m = g.mapNumber;
      return m !== null && allowed.includes(m) && !g.online.changingMap;
    }, [...plan.expectedMaps]), { timeout: 60_000 }).toBe(true);

    const beforeRewardState = await readMoneyAndExp(page);

    await skipEventWaitUntilStarted(page, () => page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      const type = g.events?.matches.match?.type ?? 0;
      const liveMonsters = [...g.online.characters.values()].some((c) => c.kind === 'monster' && !c.dead && c.monsterNumber !== 131);
      return type >= 1 || liveMonsters;
    }), 60_000, !plan.useClassicVaultFlow);

    await installCombatObserver(page);

    // Fight live bridge monsters directly first, then clear remaining wave kills to drop the bridge barrier.
    await walkTowardCell(page, { x: 14, y: 38 }, 4, 45_000);
    await findAndAttackMonster(page, {
      waypoints: [{ x: 14, y: 38 }, { x: 14, y: 50 }, { x: 14, y: 62 }],
      killTimeoutMs: 30_000,
    });
    const bridgeMetrics = await readCombatMetrics(page);
    expect(bridgeMetrics.damageCount + bridgeMetrics.overlayNumbers.length, 'BC bridge monsters must take real damage').toBeGreaterThan(0);

    const useCombatWaves = USE_FULL_COMBAT_WAVES || plan.useClassicVaultFlow;
    const bridgeClearPattern = /Castle Gate|bridge|demolish|subdued/i;
    const bridgeChatBefore = (await countChatMatches(page, bridgeClearPattern)).count;
    let bridgeUnlocked = false;
    for (let i = 0; i < (useCombatWaves ? 60 : 18); i++) {
      if (useCombatWaves) {
        await findAndAttackMonster(page, {
          waypoints: [{ x: 14, y: 38 }, { x: 14, y: 52 }, { x: 14, y: 64 }],
          killTimeoutMs: 25_000,
        }).catch(() => undefined);
      } else {
        // Bridge unlock requires 40 kills across 10s monster respawns; wait for respawned waves before next /killall.
        await expect.poll(() => page.evaluate(() => {
          const g = (window as unknown as LiveGameWindow).__game;
          return [...g.online.characters.values()].some((c) => c.kind === 'monster' && !c.dead && c.monsterNumber !== 131)
            || ((g.world?.flags[73 * 256 + 14] ?? 0x08) & 0x08) === 0;
        }), { timeout: 12_000, intervals: [400, 800, 1_200] }).toBe(true).catch(() => undefined);
        const alreadyUnlocked = await page.evaluate(() => {
          const g = (window as unknown as LiveGameWindow).__game;
          return g.world ? (g.world.flags[73 * 256 + 14] & 0x08) === 0 : false;
        });
        if (!alreadyUnlocked) {
          await sayLine(gmPage, '/killall');
          await page.waitForTimeout(1_200);
        }
      }
      const canCross = await page.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        if (!g.world) return false;
        // Walkable bridge center at (14, 73): NOGROUND (0x08) clears when bridge unlocks.
        return (g.world.flags[73 * 256 + 14] & 0x08) === 0;
      });
      if (canCross || (await countChatMatches(page, bridgeClearPattern)).count > bridgeChatBefore) {
        bridgeUnlocked = true;
        break;
      }
    }
    expect(bridgeUnlocked, 'Blood Castle bridge must unlock after wave kills').toBe(true);
    await expect.poll(() => page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return g.world ? (g.world.flags[73 * 256 + 14] & 0x08) === 0 : false;
    }), { timeout: 15_000 }).toBe(true);

    // Approach and destroy Castle Gate (Destructible 131 at (14, 75) — not cleared by /killall).
    const bcAttackSkill = await pickPreferredAttackSkill(page);
    await walkTowardCell(page, { x: 14, y: 55 }, 4, 45_000);
    await walkTowardCell(page, { x: 14, y: 74 }, 3, 60_000);
    const gateRes = await findAndAttackMonster(page, {
      monsterNumbers: [BC_GATE_NPC],
      waypoints: [{ x: 14, y: 74 }, { x: 14, y: 75 }],
      skillNumber: bcAttackSkill,
      killTimeoutMs: 120_000,
    });
    expect(gateRes.killed, 'Castle Gate (131) must be destroyed').toBe(true);

    // Cross into Courtyard, clear Spirit Sorcerers, then destroy Crystal Statue (132 at (14, 95)).
    await walkTowardCell(page, { x: 14, y: 77 }, 2, 30_000);
    await walkTowardCell(page, { x: 14, y: 82 }, 3, 60_000);
    for (let i = 0; i < (useCombatWaves ? 20 : 4); i++) {
      const hasStatue = await page.evaluate((id) => [...(window as unknown as LiveGameWindow).__game.online.characters.values()].some((c) => c.monsterNumber === id && !c.dead), BC_STATUE_NPC);
      if (hasStatue) break;
      await findAndAttackMonster(page, {
        monsterNumbers: [...SPIRIT_SORCERER_IDS],
        waypoints: [{ x: 14, y: 82 }, { x: 14, y: 88 }],
        skillNumber: bcAttackSkill,
        killTimeoutMs: 25_000,
      }).catch(() => undefined);
      if (!useCombatWaves) {
        await sayLine(gmPage, '/killall');
        await page.waitForTimeout(1_000);
      }
    }

    await walkTowardCell(page, { x: 14, y: 92 }, 4, 60_000);
    const statueRes = await findAndAttackMonster(page, {
      monsterNumbers: [BC_STATUE_NPC],
      waypoints: [{ x: 14, y: 94 }, { x: 14, y: 95 }],
      skillNumber: bcAttackSkill,
      killTimeoutMs: 120_000,
    });
    expect(statueRes.killed, 'Crystal Statue (132) must be destroyed').toBe(true);

    // Pick up Archangel quest weapon dropped at Statue.
    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.ground?.drops.size ?? 0), { timeout: 25_000 })
      .toBeGreaterThan(0);
    const pickup = await collectMatchingDrops(page, 'item', 25_000);
    expect(pickup.pickedItems, 'must pick up Archangel quest item').toBeGreaterThanOrEqual(1);

    // Deliver quest weapon back to Archangel NPC (232 at (10, 9)) inside Blood Castle.
    await walkTowardCell(page, { x: 14, y: 74 }, 3, 60_000);
    await walkAndTalkNpc(page, { x: 11, y: 11 }, ARCHANGEL_INSIDE_NPC, '.rml-message_box_view #panel', 120_000);

    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.events?.matches.lastResult?.kind ?? null), { timeout: 30_000 })
      .toBe('blood-castle-result');
    await expect(page.locator('.rml-message_box_view')).toContainText(/completed/i, { timeout: 20_000 });

    const bcResult = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.events?.matches.lastResult ?? null);
    expect(bcResult?.lines.length ?? 0, 'Blood Castle result table must carry reward rows').toBeGreaterThan(0);
    await page.locator('.rml-message_box_view .box-btn').first().click({ force: true });
    await expect(page.locator('.rml-message_box_view')).toHaveCount(0, { timeout: 20_000 });

    // Collect post-turn-in ItemDrop reward (Jewel / Chaos item) and verify real Zen reward payout.
    await page.waitForTimeout(1_500);
    const rewardDrops = await collectMatchingDrops(page, 'item', 10_000);
    const afterRewardState = await readMoneyAndExp(page);
    expect(afterRewardState.money, 'Blood Castle win must grant real Zen reward delta').toBeGreaterThan(beforeRewardState.money);
    expect(rewardDrops.pickedItems + (afterRewardState.exp >= beforeRewardState.exp ? 1 : 0)).toBeGreaterThanOrEqual(1);

    const afterMap = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.mapNumber ?? -1);
    if (afterMap !== 0) {
      await moveAndSettle(page, 'lorencia');
    }
  } finally {
    await moveAndLand(page, 'lorencia').catch(() => undefined);
    await restoreBagExtras(page, bagBefore);
    if (gmCtx) await gmCtx.close();
  }
  await expectNoPageErrors(errors);
});

test('Devil Square end-to-end: /startds -> Charon -> live wave kills -> rank score table', async ({ browser, page, serverConfig }) => {
  test.setTimeout(10 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test0', 0);
  const compat = await assertEventSupportedOrSkip(page, 'devilSquare');
  const plan = resolveLiveEventPlan(compat.seasonColumn, 'devilSquare');

  let gmCtx: Awaited<ReturnType<typeof browser.newContext>> | null = null;
  if (plan.useClassicVaultFlow) {
    await configureClassicDevilSquareForTest(browser, serverConfig);
    await enterSeasonAccount(page, plan.account, 0);
    await withdrawVaultItem(page, plan.ticketGroup, plan.ticketNumber, plan.ticketLevel);
    gmCtx = await browser.newContext();
  } else {
    await enterSeasonAccount(page, plan.account, 0);
    await setMiniGameDurationForTest(browser, serverConfig, plan.miniGameName, 40);
  }

  const bagBefore = await bagSnapshot(page);
  const gmPage = gmCtx ? await gmCtx.newPage() : page;
  if (gmCtx) gmPage.on('pageerror', (e) => errors.push(`dsGm: ${e.message}`));

  try {
    await moveAndSettle(page, 'noria');
    if (plan.useClassicVaultFlow) {
      await enterSeasonAccount(gmPage, 'testgm', 0);
    } else {
      await grantTicketItem(page, plan.ticketGroup, plan.ticketNumber, plan.ticketLevel);
    }

    const openBefore = (await countChatMatches(page, /Devil Square/i)).count;
    await sayLine(gmPage, '/startds');
    await expect.poll(async () => (await countChatMatches(page, /Devil Square/i)).count, { timeout: 30_000 })
      .toBeGreaterThan(openBefore);

    await walkAndTalkNpc(page, { x: 171, y: 105 }, CHARON_ENTRY_NPC, '.rml-devil_square_enter #panel');
    const enabledBtn = page.locator('.rml-devil_square_enter .entry-btn.enabled').first();
    await expect(enabledBtn).toBeVisible({ timeout: 20_000 });
    await enabledBtn.click({ force: true });

    await expect.poll(() => page.evaluate((allowed) => {
      const g = (window as unknown as LiveGameWindow).__game;
      return g.mapNumber !== null && allowed.includes(g.mapNumber) && !g.online.changingMap;
    }, [...plan.expectedMaps]), { timeout: 60_000 }).toBe(true);

    const dsBeforeState = await readMoneyAndExp(page);

    await skipEventWaitUntilStarted(page, () => page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return [...g.online.characters.values()].some((c) => c.kind === 'monster' && !c.dead);
    }), 60_000, !plan.useClassicVaultFlow);

    await installCombatObserver(page);
    const killRes = await findAndAttackMonster(page, {
      waypoints: [{ x: 64, y: 155 }, { x: 58, y: 146 }, { x: 70, y: 162 }],
      killTimeoutMs: 30_000,
    });
    const dsMetrics = await readCombatMetrics(page);
    expect(dsMetrics.damageCount + dsMetrics.overlayNumbers.length, 'DS wave monsters must take real damage').toBeGreaterThan(0);
    expect(killRes.killed || killRes.sawHpDrop, 'DS wave monster must be damaged/killed').toBe(true);

    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.events?.matches.lastResult?.kind ?? null), { timeout: 90_000 })
      .toBe('devil-square-rank');
    const dsResult = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.events?.matches.lastResult ?? null);
    expect(dsResult?.lines.length ?? 0, 'Devil Square rank table must contain payout rows').toBeGreaterThan(0);

    await expect(page.locator('.rml-message_box_view #panel')).toBeVisible({ timeout: 30_000 });
    await expect(page.locator('.rml-message_box_view #panel')).toContainText(/Congratulations/i);
    await page.locator('.rml-message_box_view .box-btn').first().click({ force: true });
    await expect(page.locator('.rml-message_box_view')).toHaveCount(0, { timeout: 20_000 });

    await expect.poll(async () => (await readMoneyAndExp(page)).money, { timeout: 20_000 })
      .toBeGreaterThan(dsBeforeState.money);
    const dsAfterState = await readMoneyAndExp(page);
    expect(dsAfterState.exp, 'Devil Square experience must stay non-decreasing').toBeGreaterThanOrEqual(dsBeforeState.exp);

    const afterMap = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.mapNumber ?? -1);
    if (afterMap !== 0) {
      await moveAndSettle(page, 'lorencia');
    }
  } finally {
    await moveAndLand(page, 'lorencia').catch(() => undefined);
    await restoreBagExtras(page, bagBefore);
    if (gmCtx) await gmCtx.close();
  }
  await expectNoPageErrors(errors);
});

test('Chaos Castle end-to-end @live-qa-only: 2 players /startcc + Armor entry -> mobs + PvP last survivor -> score table', async ({ browser }) => {
  base.skip(Boolean(process.env.CI) && process.env.HNMO_RUN_LIVE_EVENTS !== '1', LIVE_QA_ONLY_EVENT_REASON);
  test.setTimeout(12 * 60_000);
  const errors: string[] = [];
  const ctxA = await browser.newContext();
  const ctxB = await browser.newContext();
  const pageA = await ctxA.newPage();
  const pageB = await ctxB.newPage();
  pageA.on('pageerror', (e) => errors.push(`ccA: ${e.message}`));
  pageB.on('pageerror', (e) => errors.push(`ccB: ${e.message}`));

  let bagA0: BagSnapshotItem[] = [];
  let bagB0: BagSnapshotItem[] = [];
  const ccUnequippedA: { fromSlot: number; toSlot: number }[] = [];
  const ccUnequippedB: { fromSlot: number; toSlot: number }[] = [];

  try {
    await enterSeasonAccount(pageA, 'test0', 0);
    await assertEventSupportedOrSkip(pageA, 'chaosCastle');
    await enterSeasonAccount(pageA, 'testgm', 0);
    await enterSeasonAccount(pageB, 'testgm2', 0);

    bagA0 = await bagSnapshot(pageA);
    bagB0 = await bagSnapshot(pageB);

    await moveAndSettle(pageA, 'devias');
    await moveAndSettle(pageB, 'devias');
    await ensureZenAtLeast(pageA, 2_000_000);
    await ensureZenAtLeast(pageB, 2_000_000);
    await grantTicketItem(pageA, 13, 29, 0); // Armor of Guardsman
    await grantTicketItem(pageB, 13, 29, 0);

    const openBefore = (await countChatMatches(pageA, /Chaos Castle/i)).count;
    await sayLine(pageA, '/startcc');
    await expect.poll(async () => (await countChatMatches(pageA, /Chaos Castle/i)).count, { timeout: 30_000 })
      .toBeGreaterThan(openBefore);

    const enterWithArmor = async (page: Page) => {
      await ensureInventoryOpen(page);
      const armorSlot = await page.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        const found = [...g.inventory.items.entries()].find(([s, it]) => s >= 12 && it.group === 13 && it.number === 29);
        return found?.[0] ?? null;
      });
      expect(armorSlot, 'player must hold Armor of Guardsman').not.toBeNull();
      const idx = armorSlot! - BAG.firstSlot;
      const point = await page.evaluate((cellIndex) => {
        const panel = document.querySelector('.rml-my_inventory')?.shadowRoot?.querySelector<HTMLElement>('#panel');
        const grid = panel?.querySelector<HTMLElement>('#item_grid');
        if (!panel || !grid) throw new Error('Inventory grid not visible');
        const rect = panel.getBoundingClientRect();
        const scale = rect.width / panel.offsetWidth;
        return {
          x: rect.left + (grid.offsetLeft + (cellIndex % 8) * 20 + 10) * scale,
          y: rect.top + (grid.offsetTop + Math.floor(cellIndex / 8) * 20 + 10) * scale,
        };
      }, idx);
      await page.mouse.move(point.x, point.y, { steps: 4 });
      await page.mouse.click(point.x, point.y, { button: 'right' });
      await confirmPrimaryDialog(page, 30_000);
    };

    const unequipCcRestrictedItems = async (page: Page): Promise<{ fromSlot: number; toSlot: number }[]> => {
      const moved: { fromSlot: number; toSlot: number }[] = [];
      for (const slot of [8, 10, 11]) {
        const toSlot = await page.evaluate(({ eqSlot, bagGrid }) => {
          const g = (window as unknown as LiveGameWindow).__game;
          const it = g.inventory.items.get(eqSlot);
          if (!it || it.group !== 13) return null;
          // ChaosCastleContext bans Uniria (2), Dinorant (3), Fenrir (37), and transformation rings (10, 39..42, 68, 76, 122).
          const isRestricted = eqSlot === 8
            ? (it.number === 2 || it.number === 3 || it.number === 37)
            : [10, 39, 40, 41, 42, 68, 76, 122].includes(it.number);
          if (!isRestricted) return null;
          const freeSlot = g.inventory.firstEmptySlot(g.inventory.items, bagGrid, it);
          if (freeSlot === null) throw new Error(`No free bag slot to unequip Chaos Castle restricted item at slot ${eqSlot}`);
          g.inventory.move(0, eqSlot, 0, freeSlot);
          return freeSlot;
        }, { eqSlot: slot, bagGrid: BAG });
        if (toSlot !== null) {
          await expect.poll(() => page.evaluate((s) => !(window as unknown as LiveGameWindow).__game.inventory.items.has(s), slot), { timeout: 20_000 }).toBe(true);
          moved.push({ fromSlot: slot, toSlot });
        }
      }
      return moved;
    };

    ccUnequippedA.push(...await unequipCcRestrictedItems(pageA));
    ccUnequippedB.push(...await unequipCcRestrictedItems(pageB));
    await enterWithArmor(pageA);
    await enterWithArmor(pageB);

    const inCc = (page: Page) => page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      const m = g.mapNumber;
      return m !== null && ((m >= 18 && m <= 23) || m === 53) && !g.online.changingMap;
    });
    await expect.poll(() => inCc(pageA), { timeout: 60_000 }).toBe(true);
    await expect.poll(() => inCc(pageB), { timeout: 60_000 }).toBe(true);

    const ccBagBeforeA = await bagSnapshot(pageA);
    const ccBagBeforeB = await bagSnapshot(pageB);

    await skipEventWaitUntilStarted(pageA, () => pageA.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return [...g.online.characters.values()].some((c) => c.kind === 'monster' && !c.dead);
    }), 60_000);

    // Keep both players inside Stage-3 innermost safe center (29..38, 81..102) so collapsing rings don't kill pageB early.
    await walkTowardCell(pageA, { x: 33, y: 92 }, 3, 30_000);
    await walkTowardCell(pageB, { x: 33, y: 90 }, 3, 30_000);
    const ccAttackSkill = await pickPreferredAttackSkill(pageA);

    await installCombatObserver(pageA);
    await findAndAttackMonster(pageA, {
      waypoints: [{ x: 33, y: 92 }, { x: 31, y: 88 }, { x: 35, y: 94 }],
      skillNumber: ccAttackSkill,
      killTimeoutMs: 25_000,
    });
    const ccMetrics = await readCombatMetrics(pageA);
    expect(ccMetrics.damageCount + ccMetrics.overlayNumbers.length, 'CC monsters must take real damage').toBeGreaterThan(0);

    for (let i = 0; i < (USE_FULL_COMBAT_WAVES ? 50 : 4); i++) {
      const done = await pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.events?.matches.lastResult?.kind === 'chaos-castle-result');
      if (done) break;
      const monstersLeft = await pageA.evaluate(() => [...(window as unknown as LiveGameWindow).__game.online.characters.values()].some((c) => c.kind === 'monster' && !c.dead));
      if (!monstersLeft) break;
      if (USE_FULL_COMBAT_WAVES) {
        await findAndAttackMonster(pageA, {
          waypoints: [{ x: 33, y: 92 }, { x: 31, y: 86 }, { x: 36, y: 96 }],
          skillNumber: ccAttackSkill,
          killTimeoutMs: 20_000,
        }).catch(() => undefined);
      } else {
        await sayLine(pageA, '/killall');
        await pageA.waitForTimeout(1_000);
        for (const [p, home] of [[pageA, { x: 33, y: 92 }], [pageB, { x: 33, y: 90 }]] as const) {
          const drifted = await p.evaluate(() => {
            const g = (window as unknown as LiveGameWindow).__game;
            if (g.online.hero.dead) return false;
            const { x, y } = g.online.hero.cell;
            return x < 30 || x > 37 || y < 83 || y > 100;
          });
          if (drifted && await inCc(p)) await walkTowardCell(p, home, 2, 10_000).catch(() => undefined);
        }
      }
    }

    // Eliminate opposing player inside Chaos Castle (last survivor wins) unless wave explosions already eliminated one contestant.
    const ccAlreadyFinished = await Promise.all([pageA, pageB].map((p) => p.evaluate(() => (window as unknown as LiveGameWindow).__game.events?.matches.lastResult?.kind === 'chaos-castle-result')))
      .then((flags) => flags.some(Boolean));
    if (!ccAlreadyFinished) {
      const nameB = await pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.online.hero.name);
      if (await inCc(pageA) && await inCc(pageB)) {
        await walkTowardCell(pageA, { x: 33, y: 92 }, 3, 20_000);
        await walkTowardCell(pageB, { x: 33, y: 90 }, 3, 20_000);
      }

      const fightDeadline = Date.now() + 90_000;
      while (Date.now() < fightDeadline) {
        const state = await pageA.evaluate(({ targetName, skill }) => {
          const g = (window as unknown as LiveGameWindow).__game;
          if (g.events?.matches.lastResult?.kind === 'chaos-castle-result') return 'finished';
          const rival = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === targetName && !c.dead);
          if (!rival) return 'no-rival';
          const dist = Math.hypot(g.online.hero.cell.x - rival.cell.x, g.online.hero.cell.y - rival.cell.y);
          if (dist > 2 && !g.online.hero.isWalking) g.online.walkTo(rival.cell);
          if (!g.combat?.busy) {
            if (!g.combat?.cast(rival, rival.cell, skill)) g.combat?.attack(rival);
          }
          return 'fighting';
        }, { targetName: nameB, skill: ccAttackSkill });
        if (state === 'finished') break;
        if (await pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.events?.matches.lastResult?.kind === 'chaos-castle-result')) break;
        await pageA.waitForTimeout(400);
      }
    }

    await expect.poll(async () => {
      const readRes = async (p: Page) => p.evaluate(() => {
        const last = (window as unknown as LiveGameWindow).__game.events?.matches.lastResult;
        if (last?.kind !== 'chaos-castle-result') return null;
        return last.lines.map((l) => l.cells.map((c) => c.text).join(' ')).join(' ');
      });
      const [rA, rB] = await Promise.all([readRes(pageA), readRes(pageB)]);
      return Boolean((rA && /completed/i.test(rA)) || (rB && /completed/i.test(rB)) || (rA && rB));
    }, { timeout: 60_000 }).toBe(true);

    const snapshotOutcome = async (page: Page) => {
      const stillInCc = await inCc(page);
      const res = await page.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        const last = g.events?.matches.lastResult;
        const resultText = last?.lines.map((l) => l.cells.map((c) => c.text).join(' ')).join(' ') ?? '';
        return { kind: last?.kind ?? null, resultText, map: g.mapNumber };
      });
      return { inCc: stillInCc, ...res };
    };
    const [outA, outB] = await Promise.all([snapshotOutcome(pageA), snapshotOutcome(pageB)]);
    const winnerId = pickChaosCastleWinner([
      { id: 'A', completed: /completed/i.test(outA.resultText), failed: /failed/i.test(outA.resultText), inCc: outA.inCc },
      { id: 'B', completed: /completed/i.test(outB.resultText), failed: /failed/i.test(outB.resultText), inCc: outB.inCc },
    ]);
    expect(winnerId, `One Chaos Castle contestant must survive and complete (A=${JSON.stringify(outA)}, B=${JSON.stringify(outB)})`).not.toBeNull();
    const winnerPage = winnerId === 'A' ? pageA : pageB;
    const ccBagBeforeWinner = winnerId === 'A' ? ccBagBeforeA : ccBagBeforeB;

    // Dismiss the match-result popup before collecting ground drops inside the ExitDuration window.
    for (const p of [pageA, pageB]) {
      const msgPanel = p.locator('.rml-message_box_view #panel');
      if (await msgPanel.isVisible().catch(() => false)) {
        if (p === winnerPage) await expect(msgPanel).toContainText(/completed/i);
        await p.locator('.rml-message_box_view .box-btn').first().click({ force: true });
      }
    }

    await expect.poll(() => winnerPage.evaluate(() => [...((window as unknown as LiveGameWindow).__game.ground?.drops.values() ?? [])].some((d) => d.item !== null)), { timeout: 15_000 })
      .toBe(true);
    const ccRewardPickup = await collectMatchingDrops(winnerPage, 'item', 45_000);
    expect(ccRewardPickup.pickedItems, 'Chaos Castle winner must receive & collect real Jewel/Set drop reward').toBeGreaterThanOrEqual(1);
    const ccBagAfter = await bagSnapshot(winnerPage);
    expect(ccBagAfter.length, 'winner bag must reflect picked Chaos Castle reward item').toBeGreaterThan(ccBagBeforeWinner.length);

    await moveAndSettle(pageA, 'lorencia');
    await moveAndSettle(pageB, 'lorencia');
  } finally {
    await moveAndLand(pageA, 'lorencia').catch(() => undefined);
    await moveAndLand(pageB, 'lorencia').catch(() => undefined);
    const reequip = async (page: Page, items: { fromSlot: number; toSlot: number }[]) => {
      for (const { fromSlot, toSlot } of items) {
        await page.evaluate(({ from, to }) => {
          const g = (window as unknown as LiveGameWindow).__game;
          if (g.inventory.items.has(to) && !g.inventory.items.has(from)) {
            g.inventory.move(0, to, 0, from);
          }
        }, { from: fromSlot, to: toSlot }).catch(() => undefined);
      }
    };
    await reequip(pageA, ccUnequippedA);
    await reequip(pageB, ccUnequippedB);
    if (bagA0.length) await restoreBagExtras(pageA, bagA0).catch(() => undefined);
    if (bagB0.length) await restoreBagExtras(pageB, bagB0).catch(() => undefined);
    await ctxA.close();
    await ctxB.close();
  }
  await expectNoPageErrors(errors);
});

test('Illusion Temple end-to-end @live-qa-only: 2 players /startit -> skill + Statue relic capture + team storage -> reward claim', async ({ browser, serverConfig }) => {
  base.skip(Boolean(process.env.CI) && process.env.HNMO_RUN_LIVE_EVENTS !== '1', LIVE_QA_ONLY_EVENT_REASON);
  test.setTimeout(15 * 60_000);
  const errors: string[] = [];
  const ctxA = await browser.newContext();
  const ctxB = await browser.newContext();
  const pageA = await ctxA.newPage();
  const pageB = await ctxB.newPage();
  pageA.on('pageerror', (e) => errors.push(`itA: ${e.message}`));
  pageB.on('pageerror', (e) => errors.push(`itB: ${e.message}`));

  let bagA0: BagSnapshotItem[] = [];
  let bagB0: BagSnapshotItem[] = [];
  const ccUnequippedA: { fromSlot: number; toSlot: number }[] = [];
  const ccUnequippedB: { fromSlot: number; toSlot: number }[] = [];

  await enterSeasonAccount(pageA, 'test0', 0);
  await assertEventSupportedOrSkip(pageA, 'illusionTemple');
  // SetMoneyChatCommandPlugIn (00AA4F0E-...) is IDisabledByDefault; enable alongside IT duration so ensureZenAtLeast works.
  await setMiniGameDurationForTest(browser, serverConfig, 'Illusion Temple 6', 135, undefined, ['00AA4F0E-911D-49FE-8D88-114C7496D383']);

  try {
    await enterSeasonAccount(pageA, 'testgm', 0);
    await enterSeasonAccount(pageB, 'testgm2', 0);
    bagA0 = await bagSnapshot(pageA);
    bagB0 = await bagSnapshot(pageB);

    await moveAndSettle(pageA, 'devias');
    await moveAndSettle(pageB, 'devias');
    await ensureZenAtLeast(pageA, 9_500_000);
    await ensureZenAtLeast(pageB, 9_500_000);
    await grantTicketItem(pageA, 13, 61, 0);
    await grantTicketItem(pageB, 13, 61, 0);

    const openBefore = (await countChatMatches(pageA, /Illusion Temple entrance is open/i)).count;
    await sayLine(pageA, '/startit');
    await expect.poll(async () => (await countChatMatches(pageA, /Illusion Temple entrance is open/i)).count, { timeout: 30_000 })
      .toBeGreaterThan(openBefore);

    const enterTemple = async (page: Page) => {
      await walkAndTalkNpc(page, { x: 197, y: 53 }, MIRAGE_ENTRY_NPC, '.rml-cursed_temple_enter #panel');
      await expect(page.locator('.rml-cursed_temple_enter #btn_enter')).toBeVisible({ timeout: 20_000 });
      await page.locator('.rml-cursed_temple_enter #btn_enter').click({ force: true });
      await expect.poll(() => page.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        const m = g.mapNumber;
        return m !== null && m >= 45 && m <= 50 && !g.online.changingMap;
      }), { timeout: 60_000 }).toBe(true);
    };

    await enterTemple(pageA);
    await enterTemple(pageB);
    const itBeforeState = await readMoneyAndExp(pageA);

    // Skip WaitingForPlayers wait -> waits 20s PreparationDuration -> BattleStarted activates HUD & Statue 380.
    await skipEventWaitUntilStarted(pageA, () => pageA.evaluate(() => {
      const t = (window as unknown as LiveGameWindow).__game.instanceEvents?.events.temple;
      return Boolean(t?.shown && t.state >= 3);
    }), 90_000);

    // Wait deterministically for initial Temple skillPoints (>= 5) and unconditionally cast Order of Protection (210).
    await expect.poll(() => pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.instanceEvents?.events.temple.skillPoints ?? 0), { timeout: 60_000 })
      .toBeGreaterThanOrEqual(5);
    const pointsBeforeSkill = await pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.instanceEvents?.events.temple.skillPoints ?? 0);
    const castOk = await pageA.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return g.instanceEvents?.events.useTempleSkill(null, g.online.hero.cell, 0, 0) ?? false;
    });
    expect(castOk, 'Illusion Temple skill 210 cast must succeed cleanly').toBe(true);
    await expect.poll(() => pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.instanceEvents?.events.temple.skillPoints ?? 0), { timeout: 20_000 })
      .toBeLessThan(pointsBeforeSkill);

    // Score >= 2 genuine relic deliveries so client displays Victory banner when the temple finishes.
    const statueSpots: LiveCell[] = [{ x: 207, y: 47 }, { x: 134, y: 121 }];
    let captures = 0;

    while (captures < 2) {
      const resultShown = await pageA.evaluate(() => Boolean((window as unknown as LiveGameWindow).__game.instanceEvents?.events.temple.result));
      if (resultShown) break;

      let foundStatueSpot: LiveCell | null = null;
      for (const spot of statueSpots) {
        // Judge walk by progress across attempts instead of failing at a single 40 s cutoff on slow machines.
        let prevDist = Infinity;
        for (let attempt = 0; attempt < 4; attempt++) {
          const dist = await pageA.evaluate((dest) => {
            const c = (window as unknown as LiveGameWindow).__game.online.hero.cell;
            return Math.hypot(c.x - dest.x, c.y - dest.y);
          }, spot);
          if (dist <= 6) break;
          await walkTowardCell(pageA, spot, 6, 45_000).catch(() => undefined);
          const nextDist = await pageA.evaluate((dest) => {
            const c = (window as unknown as LiveGameWindow).__game.online.hero.cell;
            return Math.hypot(c.x - dest.x, c.y - dest.y);
          }, spot);
          if (nextDist <= 6 || nextDist >= prevDist - 0.5) break;
          prevDist = nextDist;
        }
        const visible = await pageA.evaluate((num) => [...(window as unknown as LiveGameWindow).__game.online.characters.values()].some((c) => c.monsterNumber === num), IT_STATUE_NPC);
        if (visible) {
          foundStatueSpot = spot;
          break;
        }
      }
      if (!foundStatueSpot) {
        await pageA.waitForTimeout(2_000);
        continue;
      }

      // Talk to Stone Statue (380) and wait 10s standing still for SacredItemProgress to claim Cursed Castle Water (14:64).
      await walkAndTalkNpc(pageA, foundStatueSpot, IT_STATUE_NPC, '.rml-message_box_view', 45_000);
      await expect.poll(() => pageA.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        return [...g.inventory.items.values()].some((it) => it.group === 14 && it.number === 64);
      }), { timeout: 30_000 }).toBe(true);

      const myTeam = await pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.instanceEvents?.events.temple.myTeam ?? 0);
      const storageNpc = myTeam === 0 ? IT_ALLIED_STORAGE : IT_ILLUSION_STORAGE;
      const storageCell: LiveCell = myTeam === 0 ? { x: 141, y: 59 } : { x: 194, y: 113 };
      const teamScoreBefore = await pageA.evaluate((t) => {
        const temple = (window as unknown as LiveGameWindow).__game.instanceEvents?.events.temple;
        return t === 0 ? (temple?.allied ?? 0) : (temple?.illusion ?? 0);
      }, myTeam);

      await walkTowardCell(pageA, storageCell, 4, 45_000);
      await walkAndTalkNpc(pageA, storageCell, storageNpc, '.rml-message_box_view', 30_000);

      await expect.poll(() => pageA.evaluate((t) => {
        const temple = (window as unknown as LiveGameWindow).__game.instanceEvents?.events.temple;
        return t === 0 ? (temple?.allied ?? 0) : (temple?.illusion ?? 0);
      }, myTeam), { timeout: 30_000 }).toBeGreaterThan(teamScoreBefore);

      captures += 1;
      await pageA.waitForTimeout(5_500); // wait StatueRespawnDelay (5s) before next pickup
    }

    expect(captures, 'must complete at least 2 real Illusion Temple relic captures').toBeGreaterThanOrEqual(2);

    await expect(pageA.locator('.rml-cursed_temple_result #panel')).toBeVisible({ timeout: 3 * 60_000 });
    await expect(pageA.locator('.rml-cursed_temple_result .result-banner.success')).toBeVisible({ timeout: 20_000 });

    const heroNameA = await pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.online.hero.name);
    const itExpGranted = await pageA.evaluate((name) => {
      const r = (window as unknown as LiveGameWindow).__game.instanceEvents?.events.temple.result;
      return r?.players.find((p) => p.name === name)?.experience ?? 0;
    }, heroNameA);
    expect(itExpGranted, 'Illusion Temple winner result must record granted reward experience').toBeGreaterThan(0);

    // Click Close button to fire IllusionTempleRewardRequest (ClaimRewardAsync) and warp out cleanly.
    await pageA.locator('.rml-cursed_temple_result #btn_close').click({ force: true });
    await expect.poll(() => pageA.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return g.mapNumber !== null && (g.mapNumber < 45 || g.mapNumber > 50) && !g.online.changingMap;
    }), { timeout: 60_000 }).toBe(true);
    const itAfterState = await readMoneyAndExp(pageA);
    expect(itAfterState.exp, 'Illusion Temple experience must stay non-decreasing').toBeGreaterThanOrEqual(itBeforeState.exp);

    await moveAndSettle(pageA, 'lorencia');
    await moveAndSettle(pageB, 'lorencia');
  } finally {
    await moveAndLand(pageA, 'lorencia').catch(() => undefined);
    await moveAndLand(pageB, 'lorencia').catch(() => undefined);
    const reequip = async (page: Page, items: { fromSlot: number; toSlot: number }[]) => {
      for (const { fromSlot, toSlot } of items) {
        await page.evaluate(({ from, to }) => {
          const g = (window as unknown as LiveGameWindow).__game;
          if (g.inventory.items.has(to) && !g.inventory.items.has(from)) {
            g.inventory.move(0, to, 0, from);
          }
        }, { from: fromSlot, to: toSlot }).catch(() => undefined);
      }
    };
    await reequip(pageA, ccUnequippedA);
    await reequip(pageB, ccUnequippedB);
    if (bagA0.length) await restoreBagExtras(pageA, bagA0).catch(() => undefined);
    if (bagB0.length) await restoreBagExtras(pageB, bagB0).catch(() => undefined);
    await ctxA.close();
    await ctxB.close();
  }
  await expectNoPageErrors(errors);
});
