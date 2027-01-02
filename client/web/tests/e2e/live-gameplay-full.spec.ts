// Real-server E2E gameplay suite covering live progression, combat visuals, drops, NPC shop,
// 2-player trade, normal/whisper/global(/post)/party/guild chat, Chaos Machine, CashShop (+ Classic disabled),
// Escrow (Shift+C / /contract) + Website Account/TradeHistory, VIP (Alt+U), and Group 40 Skill Trial Quest.
import { expect, test as base, type Page } from '@playwright/test';
import {
  BAG,
  BAG_GRID_ORIGIN,
  clickAt,
  expectNoPageErrors,
  gridSlotPoint,
  screenPointOf,
  walkIntoView,
} from './helpers.js';
import {
  bagSnapshot,
  collectMatchingDrops,
  configureEscrowForTest,
  confirmPrimaryDialog,
  countChatMatches,
  detectTargetCompatibility,
  ensureDemoWCoinBalance,
  ensureInventoryOpen,
  enterSeasonAccount,
  findAndAttackMonster,
  hasAuthenticatedHostAdmin,
  installCombatObserver,
  moveAndSettle,
  pressTradeOk,
  readCombatMetrics,
  restoreBagExtras,
  sayLine,
  setQuestMonsterKillRequirementForTest,
  walkAndTalkNpc,
  walkOutLorenciaEastGate,
  walkTowardCell,
  type BagSnapshotItem,
  type LiveGameWindow,
} from './liveHelpers.js';
import { requireIsolatedDemo, test } from './server-config-fixture.js';
import { cashShopPrecheckAction } from './liveQaOutcome.mjs';

const HANZO_BLACKSMITH = 251; // Lorencia (116, 141)
const CHAOS_GOBLIN = 238;     // Noria (180, 103)
const GUILD_MASTER_NPC = 241; // Devias (215, 45)
const ELF_SOLDIER_NPC = 257;  // Lorencia (130, 128)
const IRON_RIDER_MONSTER = 352;
const KNIGHT_CHARGE_SKILL = 703;
const GUILD_STATUS_NONE = 0xff;
const GUILD_STATUS_MASTER = 128;
const MIX_GRID = { firstSlot: 0, columns: 8, rows: 4 };
const MIX_GRID_ORIGIN = { left: 15, top: 110 };

const bagCount = (page: Page) => page.evaluate(() => [...(window as unknown as LiveGameWindow).__game.inventory.items.keys()].filter((s) => s >= 12).length);
const moneyOf = (page: Page) => page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.money);

async function pressLocatorCenter(page: Page, selector: string): Promise<void> {
  const box = await page.locator(selector).first().boundingBox();
  expect(box, `expected ${selector} to have a visible bounding box`).not.toBeNull();
  await clickAt(page, { x: box!.x + box!.width / 2, y: box!.y + box!.height / 2 });
}

async function pageNpcDialogueToAnswers(page: Page, nextSelector: string, answerSelector: string): Promise<void> {
  for (let i = 0; i < 6 && !(await page.locator(answerSelector).first().isVisible()); i++) {
    await page.locator(nextSelector).click();
    await page.waitForTimeout(350);
  }
  await expect(page.locator(answerSelector).first()).toBeVisible({ timeout: 30_000 });
}

async function leaveGuildIfJoined(page: Page, password: string): Promise<boolean> {
  const status = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.social?.guild.status ?? 0xff);
  if (status === GUILD_STATUS_NONE) return false;
  await page.evaluate((pw) => {
    const g = (window as unknown as LiveGameWindow).__game;
    g.social?.guild.kick(g.online.hero.name, pw);
  }, password);
  await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.social?.guild.status ?? 0xff), { timeout: 45_000 })
    .toBe(GUILD_STATUS_NONE);
  return true;
}

test.beforeEach(() => {
  requireIsolatedDemo();
});

test('progression & train: combat numbers, skill visuals, monster kill, EXP, level-up, stat add, Zen + item drops', async ({ browser }) => {
  test.setTimeout(12 * 60_000);
  const errors: string[] = [];

  // Part A: Lv1 hero hunts outside Lorencia East Gate until real level-up + Zen drop + item drop + stat point spend.
  const lowCtx = await browser.newContext();
  const page = await lowCtx.newPage();
  page.on('pageerror', (e) => errors.push(`test0: ${e.message}`));

  let cleanupBag: BagSnapshotItem[] | null = null;
  try {
    await enterSeasonAccount(page, 'test0', 0);
    const compat = await detectTargetCompatibility(page);
    base.skip(compat.seasonColumn === 'arena', 'Arena realm does not expose Lorencia field hunting progression.');
    await moveAndSettle(page, 'lorencia');
    cleanupBag = await bagSnapshot(page);
    await installCombatObserver(page);

    const initialStats = await page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return {
        level: g.stats?.level ?? 0,
        exp: g.stats?.experience ?? 0,
        pts: g.stats?.levelUpPoints ?? 0,
        str: g.stats?.strength ?? 0,
        money: g.inventory.money,
        bag: [...g.inventory.items.keys()].filter((s) => s >= 12).length,
        bagUnits: [...g.inventory.items.entries()].filter(([s]) => s >= 12).reduce((sum, [, it]) => sum + Math.max(1, it.durability ?? 1), 0),
      };
    });
    expect(initialStats.level).toBeGreaterThanOrEqual(1);

    await walkOutLorenciaEastGate(page);

    let killedMonsters = 0;
    let sawDamageNumbers = false;
    let sawHpDrop = false;
    let pickedZen = 0;
    let pickedItems = 0;

    for (let round = 0; round < 14; round++) {
      const result = await findAndAttackMonster(page, {
        excludeMonsterNumbers: [43, 78],
        waypoints: [
          { x: 192, y: 129 },
          { x: 202, y: 138 },
          { x: 196, y: 155 },
          { x: 208, y: 118 },
          { x: 189, y: 105 },
        ],
        killTimeoutMs: 35_000,
      });
      if (result.sawHpDrop) sawHpDrop = true;
      if (result.killed) killedMonsters += 1;

      const metrics = await readCombatMetrics(page);
      if (metrics.damageCount > 0 || metrics.overlayNumbers.length > 0) sawDamageNumbers = true;

      if (pickedZen === 0) {
        const zenRes = await collectMatchingDrops(page, 'zen', 8_000);
        pickedZen += zenRes.pickedZen;
      }
      if (pickedItems === 0) {
        const itemRes = await collectMatchingDrops(page, 'item', 8_000);
        pickedItems += itemRes.pickedItems;
      }

      const now = await page.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        return {
          level: g.stats?.level ?? 0,
          exp: g.stats?.experience ?? 0,
          pts: g.stats?.levelUpPoints ?? 0,
        };
      });

      const leveledUp = now.level > initialStats.level && now.pts > initialStats.pts;
      if (killedMonsters >= 1 && sawDamageNumbers && leveledUp && pickedZen >= 1 && pickedItems >= 1) {
        break;
      }
    }

    const postHunt = await page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return {
        level: g.stats?.level ?? 0,
        exp: g.stats?.experience ?? 0,
        pts: g.stats?.levelUpPoints ?? 0,
        str: g.stats?.strength ?? 0,
        money: g.inventory.money,
        bag: [...g.inventory.items.keys()].filter((s) => s >= 12).length,
        bagUnits: [...g.inventory.items.entries()].filter(([s]) => s >= 12).reduce((sum, [, it]) => sum + Math.max(1, it.durability ?? 1), 0),
      };
    });
    const finalMetrics = await readCombatMetrics(page);

    expect(killedMonsters, 'at least one live Lorencia monster must die').toBeGreaterThanOrEqual(1);
    expect(sawHpDrop || killedMonsters >= 1, 'monster HP bar dropped or monster died').toBe(true);
    expect(finalMetrics.swingCount, 'hero swing animation must play').toBeGreaterThanOrEqual(1);
    expect(finalMetrics.damageCount + finalMetrics.overlayNumbers.length, 'real floating damage numbers must appear').toBeGreaterThan(0);
    expect(postHunt.exp > initialStats.exp || postHunt.level > initialStats.level, 'monster kill must grant real EXP').toBe(true);
    expect(postHunt.level, 'Lv1 hero must level up on real EXP').toBeGreaterThan(initialStats.level);
    expect(postHunt.pts, 'level-up must award stat points').toBeGreaterThan(initialStats.pts);
    expect(pickedZen, 'must pick up a genuine dropped Zen pile').toBeGreaterThanOrEqual(1);
    expect(pickedItems, 'must pick up a genuine dropped item').toBeGreaterThanOrEqual(1);
    expect(postHunt.money, 'inventory Zen must reflect picked up Zen').toBeGreaterThan(initialStats.money);
    expect(
      postHunt.bag > initialStats.bag || postHunt.bagUnits > initialStats.bagUnits,
      'inventory must include picked up drop (new slot or increased stack quantity)',
    ).toBe(true);

    // Spend one earned Level-Up point via Character Info UI (C).
    await page.keyboard.press('c');
    const addStrBtn = page.locator('.rml-character_info #btn_stat_str');
    await expect(addStrBtn).toBeVisible({ timeout: 30_000 });
    await addStrBtn.click();
    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.stats?.strength ?? 0), { timeout: 30_000 })
      .toBe(postHunt.str + 1);
    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.stats?.levelUpPoints ?? 0), { timeout: 30_000 })
      .toBe(postHunt.pts - 1);

    await restoreBagExtras(page, cleanupBag);
  } finally {
    const stillOutside = await page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      const cell = g.online?.hero?.cell;
      return Boolean(g.world && cell && g.mapNumber === 0 && (g.world.flags[cell.y * 256 + cell.x] & 0x01) === 0);
    }).catch(() => false);
    if (stillOutside) {
      await walkTowardCell(page, { x: 185, y: 128 }, 3, 25_000).catch(() => undefined);
      await walkTowardCell(page, { x: 175, y: 127 }, 2, 25_000).catch(() => undefined);
    }
    await lowCtx.close();
  }

  // Part B: Verify real skill cast visuals, animation, and effect creation on a monster (realm-safe account selection).
  const skillCtx = await browser.newContext();
  const skillPage = await skillCtx.newPage();
  skillPage.on('pageerror', (e) => errors.push(`skillCast: ${e.message}`));
  try {
    await enterSeasonAccount(skillPage, 'test300', 0);
    const skillCompat = await detectTargetCompatibility(skillPage);
    if (skillCompat.seasonColumn !== 'classic') {
      await enterSeasonAccount(skillPage, 'test400', 0);
    }
    const skillAccount = skillCompat.seasonColumn === 'classic' ? 'test300' : 'test400';
    await moveAndSettle(skillPage, 'lorencia');
    await walkOutLorenciaEastGate(skillPage);
    await installCombatObserver(skillPage);

    const chosenSkill = await skillPage.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      const learned = [...(g.skills?.skills.values() ?? [])].filter((id) => id > 0);
      const preferred = [41, 43, 42, 701, ...learned];
      return preferred.find((id) => learned.includes(id) && g.combat?.castable(id)) ?? null;
    });
    expect(chosenSkill, `${skillAccount} knight must have a castable attack skill`).not.toBeNull();

    const hunt = await findAndAttackMonster(skillPage, {
      skillNumber: chosenSkill!,
      killTimeoutMs: 40_000,
    });
    const skillMetrics = await readCombatMetrics(skillPage);
    const totalEffects = Object.values(skillMetrics.effectCounts).reduce((sum, n) => sum + n, 0);

    expect(skillMetrics.skillIds, 'skill cast hook must fire for hero').toContain(chosenSkill);
    expect(totalEffects, 'skill cast must emit real 3D effect/particle/joint visuals').toBeGreaterThan(0);
    expect(skillMetrics.damageCount + skillMetrics.overlayNumbers.length, 'skill cast must produce real damage numbers').toBeGreaterThan(0);
    expect(hunt.killed || hunt.sawHpDrop, 'skill cast must reduce monster HP or kill it').toBe(true);
  } finally {
    await skillCtx.close();
  }

  await expectNoPageErrors(errors);
});

test('NPC shop buy & sell deducts Zen, adds bag item, and refunds Zen on sellback', async ({ page }) => {
  test.setTimeout(6 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test2', 0);
  const compat = await detectTargetCompatibility(page);
  base.skip(compat.seasonColumn === 'arena', 'Arena realm does not expose Lorencia NPC shops.');
  const beforeBag = await bagSnapshot(page);
  try {
    await moveAndSettle(page, 'lorencia');
    await walkAndTalkNpc(page, { x: 116, y: 141 }, HANZO_BLACKSMITH, '.rml-npc_shop #panel');
    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.shop.size), { timeout: 30_000 }).toBeGreaterThan(0);

    const moneyBefore = await moneyOf(page);
    const slotsBefore = await bagSnapshot(page);

    const shopPick = await page.evaluate(() => {
      const shop = (window as unknown as LiveGameWindow).__game.inventory.shop;
      const slot = Math.min(...shop.keys());
      const item = shop.get(slot)!;
      return { slot, width: item.width, height: item.height };
    });

    const shopPoint = await page.evaluate(({ slot, width, height }) => {
      const panel = document.querySelector('.rml-npc_shop')?.shadowRoot?.querySelector<HTMLElement>('#panel');
      const grid = panel?.querySelector<HTMLElement>('#item_grid');
      if (!panel || !grid) throw new Error('NPC shop panel missing');
      const rect = panel.getBoundingClientRect();
      const scale = rect.width / panel.offsetWidth;
      const x = grid.offsetLeft + ((slot % 8) + width / 2) * 20;
      const y = grid.offsetTop + (Math.floor(slot / 8) + height / 2) * 20;
      return { x: rect.left + x * scale, y: rect.top + y * scale };
    }, shopPick);

    await clickAt(page, shopPoint);
    await expect.poll(() => bagCount(page), { timeout: 30_000 }).toBe(slotsBefore.length + 1);
    await expect.poll(() => moneyOf(page), { timeout: 30_000 }).toBeLessThan(moneyBefore);

    const afterBuyMoney = await moneyOf(page);
    const nowBag = await bagSnapshot(page);
    const beforeSet = new Set(slotsBefore.map((b) => b.slot));
    const bought = nowBag.find((b) => !beforeSet.has(b.slot));
    expect(bought, 'bought item must appear in bag').toBeDefined();

    const sellPoint = await page.evaluate((slot) => {
      const panel = document.querySelector('.rml-my_inventory')?.shadowRoot?.querySelector<HTMLElement>('#panel');
      const grid = panel?.querySelector<HTMLElement>('#item_grid');
      if (!panel || !grid) throw new Error('Inventory panel missing');
      const rect = panel.getBoundingClientRect();
      const scale = rect.width / panel.offsetWidth;
      const idx = slot - 12;
      return {
        x: rect.left + (grid.offsetLeft + (idx % 8) * 20 + 10) * scale,
        y: rect.top + (grid.offsetTop + Math.floor(idx / 8) * 20 + 10) * scale,
      };
    }, bought!.slot);

    await page.mouse.move(sellPoint.x, sellPoint.y, { steps: 4 });
    await page.mouse.click(sellPoint.x, sellPoint.y, { button: 'right' });

    await expect.poll(() => bagCount(page), { timeout: 30_000 }).toBe(slotsBefore.length);
    await expect.poll(() => moneyOf(page), { timeout: 30_000 }).toBeGreaterThan(afterBuyMoney);

    await page.keyboard.press('Escape');
    await expect(page.locator('.rml-npc_shop')).toHaveCount(0, { timeout: 30_000 });
  } finally {
    await restoreBagExtras(page, beforeBag);
  }
  await expectNoPageErrors(errors);
});

test('2-player live trade transfers both item and Zen cleanly across browsers', async ({ browser }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  const ctxA = await browser.newContext();
  const ctxB = await browser.newContext();
  const pageA = await ctxA.newPage();
  const pageB = await ctxB.newPage();
  pageA.on('pageerror', (e) => errors.push(`p1: ${e.message}`));
  pageB.on('pageerror', (e) => errors.push(`p2: ${e.message}`));

  try {
    await enterSeasonAccount(pageA, 'test2', 0);
    const compat = await detectTargetCompatibility(pageA);
    base.skip(compat.seasonColumn === 'arena', 'Arena realm skips Lorencia 2-player item trade.');
    await enterSeasonAccount(pageB, 'test3', 0);
    await moveAndSettle(pageA, 'lorencia');
    await moveAndSettle(pageB, 'lorencia');
    await walkIntoView(pageA, pageB);

    const zenA0 = await moneyOf(pageA);
    const zenB0 = await moneyOf(pageB);
    const bagA0 = await bagSnapshot(pageA);
    const bagB0 = await bagSnapshot(pageB);

    // Pick a small 1x1 potion from test2Dk's bag (AddTestJewelsAndPotions seeds potions in slots 36..46).
    const offered = bagA0.find((i) => i.group === 14 && i.number <= 8) ?? bagA0[bagA0.length - 1];
    expect(offered, 'player A must hold an item to trade').toBeDefined();

    const partnerId = await pageA.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      const other = [...g.online.characters.values()].find((c) => c.kind === 'player');
      return other?.id ?? null;
    });
    expect(partnerId).not.toBeNull();

    await pageA.evaluate((id) => (window as unknown as LiveGameWindow).__game.trade?.requestTrade(id), partnerId!);
    await confirmPrimaryDialog(pageB, 30_000);

    await expect.poll(() => pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.isOpen ?? false), { timeout: 30_000 }).toBe(true);
    await expect.poll(() => pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.isOpen ?? false), { timeout: 30_000 }).toBe(true);

    // Player A places item in trade slot 0 + offers 2000 Zen; Player B offers 500 Zen (net +1500 to B).
    await pageA.evaluate((slot) => {
      const g = (window as unknown as LiveGameWindow).__game;
      g.inventory.move(0, slot, 1, 0);
    }, offered!.slot);
    await expect.poll(() => pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.trade.size), { timeout: 30_000 }).toBe(1);
    await expect.poll(() => pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.view.partner.size ?? 0), { timeout: 30_000 }).toBe(1);

    await pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.setGold(2_000));
    await pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.setGold(500));

    await expect.poll(() => pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.view.partnerGold ?? 0), { timeout: 30_000 }).toBe(2_000);
    await expect.poll(() => pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.view.partnerGold ?? 0), { timeout: 30_000 }).toBe(500);

    await pressTradeOk(pageA);
    await pressTradeOk(pageB);

    await expect.poll(() => pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.isOpen ?? false), { timeout: 30_000 }).toBe(false);
    await expect.poll(() => pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.isOpen ?? false), { timeout: 30_000 }).toBe(false);

    await expect.poll(() => moneyOf(pageA), { timeout: 30_000 }).toBe(zenA0 - 1_500);
    await expect.poll(() => moneyOf(pageB), { timeout: 30_000 }).toBe(zenB0 + 1_500);

    const bagB1 = await bagSnapshot(pageB);
    expect(bagB1.length).toBe(bagB0.length + 1);
    const matchingOnB = bagB1.filter((i) => i.group === offered!.group && i.number === offered!.number).length;
    const matchingBeforeB = bagB0.filter((i) => i.group === offered!.group && i.number === offered!.number).length;
    expect(matchingOnB).toBe(matchingBeforeB + 1);
  } finally {
    await ctxA.close();
    await ctxB.close();
  }
  await expectNoPageErrors(errors);
});

test('chat channels deliver real normal, whisper, global /post, party, and guild messages between two players', async ({ browser }) => {
  test.setTimeout(10 * 60_000);
  const errors: string[] = [];
  const ctxA = await browser.newContext();
  const ctxB = await browser.newContext();
  const pageA = await ctxA.newPage();
  const pageB = await ctxB.newPage();
  pageA.on('pageerror', (e) => errors.push(`chatA: ${e.message}`));
  pageB.on('pageerror', (e) => errors.push(`chatB: ${e.message}`));

  let createdGuild = false;
  try {
    await enterSeasonAccount(pageA, 'test300', 0);
    const compat = await detectTargetCompatibility(pageA);
    base.skip(compat.seasonColumn === 'arena', 'Arena disables Devias Guild Master channel setup.');
    await enterSeasonAccount(pageB, 'test4', 0);
    await pageA.waitForTimeout(3_000);

    // Ensure clean starting guild state on both accounts before forming a temporary guild.
    await leaveGuildIfJoined(pageB, 'test4');
    if (await leaveGuildIfJoined(pageA, 'test300')) {
      await enterSeasonAccount(pageA, 'test300', 0);
      await pageA.waitForTimeout(3_000);
    }

    await moveAndSettle(pageA, 'lorencia');
    await moveAndSettle(pageB, 'lorencia');
    await walkIntoView(pageA, pageB);

    const runId = String(Date.now()).slice(-6);
    const nameA = await pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.online.hero.name);
    const nameB = await pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.online.hero.name);

    // 1. Normal public chat via chat UI input.
    const normalToken = `pub-${runId}`;
    await pageA.keyboard.press('Enter');
    await expect(pageA.locator('.rml-chat_input #chat_field')).toBeVisible({ timeout: 20_000 });
    await pageA.locator('.rml-chat_input #chat_field').fill(normalToken);
    await pageA.keyboard.press('Enter');
    await expect.poll(() => pageB.evaluate((tok) => (window as unknown as LiveGameWindow).__game.chat.entries.some((e) => e.kind === 'chat' && e.text.includes(tok)), normalToken), { timeout: 30_000 })
      .toBe(true);
    await pageA.waitForTimeout(1_150);

    // 2. Whisper chat via social whisperTo helper + chat_field.
    const whisperToken = `wh-${runId}`;
    await pageA.evaluate((targetName) => (window as unknown as LiveGameWindow).__game.social?.whisperTo(targetName), nameB);
    await expect(pageA.locator('.rml-chat_input #chat_field')).toBeVisible({ timeout: 20_000 });
    await pageA.locator('.rml-chat_input #chat_field').fill(whisperToken);
    await pageA.keyboard.press('Enter');
    await expect.poll(() => pageB.evaluate((tok) => (window as unknown as LiveGameWindow).__game.chat.entries.some((e) => e.kind === 'whisper' && e.text.includes(tok)), whisperToken), { timeout: 30_000 })
      .toBe(true);
    // Clear whisper target so subsequent Party (#btn_type_1) chat doesn't get routed as a whisper.
    await pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.chat?.setWhisperTarget?.(''));
    await expect(pageA.locator('.rml-chat_input #whisper_field')).toHaveValue('');
    await pageA.waitForTimeout(1_150);

    // 3. Global /post via chat_field: verifies [POST] Gens broadcast and 1,000 Zen deduction.
    const moneyBeforePost = await moneyOf(pageA);
    const postToken = `post-${runId}`;
    await pageA.keyboard.press('Enter');
    await expect(pageA.locator('.rml-chat_input #chat_field')).toBeVisible({ timeout: 20_000 });
    await pageA.locator('.rml-chat_input #chat_field').fill(`/post ${postToken}`);
    await pageA.keyboard.press('Enter');
    await expect.poll(() => pageB.evaluate((tok) => (window as unknown as LiveGameWindow).__game.chat.entries.some((e) => (e.kind === 'chat' || e.kind === 'gens') && e.text.includes('[POST]') && e.text.includes(tok)), postToken), { timeout: 30_000 })
      .toBe(true);
    await expect.poll(() => moneyOf(pageA), { timeout: 20_000 }).toBe(moneyBeforePost - 1_000);
    await pageA.waitForTimeout(1_150);

    // 4. Form real Party (clearing any leftover retry state first) and verify Party channel (#btn_type_1) delivery.
    for (const p of [pageA, pageB]) {
      const cnt = await p.evaluate(() => (window as unknown as LiveGameWindow).__game.party?.count ?? 0);
      if (cnt > 0) {
        await p.evaluate(() => (window as unknown as LiveGameWindow).__game.party?.leave(1));
        await expect.poll(() => p.evaluate(() => (window as unknown as LiveGameWindow).__game.party?.count ?? 0), { timeout: 20_000 }).toBe(0);
      }
    }
    await pageA.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      const other = [...g.online.characters.values()].find((c) => c.kind === 'player');
      if (other) g.party?.invite(other);
    });
    await confirmPrimaryDialog(pageB, 30_000);
    await expect.poll(() => pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.party?.count ?? 0), { timeout: 30_000 }).toBe(2);
    await expect.poll(() => pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.party?.count ?? 0), { timeout: 30_000 }).toBe(2);

    const partyToken = `pty-${runId}`;
    await pageA.keyboard.press('Enter');
    await expect(pageA.locator('.rml-chat_input #btn_type_1')).toBeVisible({ timeout: 20_000 });
    await pageA.locator('.rml-chat_input #btn_type_1').click({ force: true });
    await pageA.locator('.rml-chat_input #chat_field').fill(partyToken);
    await pageA.keyboard.press('Enter');
    await expect.poll(() => pageB.evaluate((tok) => (window as unknown as LiveGameWindow).__game.chat.entries.some((e) => e.kind === 'party' && e.text.includes(tok)), partyToken), { timeout: 30_000 })
      .toBe(true);

    // Cleanly disband party so accounts stay clean.
    await pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.party?.leave(1));
    await expect.poll(() => pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.party?.count ?? 0), { timeout: 20_000 }).toBe(0);

    // 5. Form real Guild in Devias and verify Guild chat (#btn_type_2 -> kind === 'guild').
    await moveAndSettle(pageA, 'devias');
    await moveAndSettle(pageB, 'devias');
    await walkAndTalkNpc(pageA, { x: 213, y: 47 }, GUILD_MASTER_NPC, '.rml-guild_make #panel');
    await pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.online.walkTo({ x: 211, y: 47 }));

    const guildName = `Lq${runId}`;
    await pressLocatorCenter(pageA, '.rml-guild_make #btn_make');
    await expect(pageA.locator('.rml-guild_make #name_field')).toBeVisible({ timeout: 20_000 });
    await pageA.locator('.rml-guild_make #name_field').fill(guildName);
    await pressLocatorCenter(pageA, '.rml-guild_make .gm-palette .gm-cell >> nth=4');
    for (const cell of [18, 19, 20, 21]) {
      await pressLocatorCenter(pageA, `.rml-guild_make .gm-grid .gm-cell >> nth=${cell}`);
    }
    await pressLocatorCenter(pageA, '.rml-guild_make #btn_next');
    await expect(pageA.locator('.rml-guild_make #result')).toContainText(guildName, { timeout: 30_000 });
    await pressLocatorCenter(pageA, '.rml-guild_make #btn_next');
    await expect.poll(() => pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.social?.guild.status ?? 0xff), { timeout: 45_000 })
      .toBe(GUILD_STATUS_MASTER);
    createdGuild = true;

    await expect.poll(async () => (await screenPointOf(pageB, nameA)) !== null, { timeout: 60_000 }).toBe(true);
    await pageB.evaluate((masterName) => {
      const g = (window as unknown as LiveGameWindow).__game;
      const master = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === masterName);
      if (master) g.social?.guild.requestJoin(master);
    }, nameA);
    await confirmPrimaryDialog(pageA, 30_000);
    await expect.poll(() => pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.social?.guild.status ?? 0xff), { timeout: 45_000 })
      .toBe(0);

    const guildToken = `gld-${runId}`;
    await pageA.waitForTimeout(1_150);
    await pageA.keyboard.press('Enter');
    await expect(pageA.locator('.rml-chat_input #btn_type_2')).toBeVisible({ timeout: 20_000 });
    await pageA.locator('.rml-chat_input #btn_type_2').click({ force: true });
    await pageA.locator('.rml-chat_input #chat_field').fill(guildToken);
    await pageA.keyboard.press('Enter');
    await expect.poll(() => pageB.evaluate((tok) => (window as unknown as LiveGameWindow).__game.chat.entries.some((e) => e.kind === 'guild' && e.text.includes(tok)), guildToken), { timeout: 30_000 })
      .toBe(true);

    // Return channel mode cleanly back to Normal (#btn_type_0).
    await pageA.keyboard.press('Enter');
    await expect(pageA.locator('.rml-chat_input #btn_type_0')).toBeVisible({ timeout: 20_000 });
    await pageA.locator('.rml-chat_input #btn_type_0').click({ force: true });
    await pageA.keyboard.press('Escape');
  } finally {
    if (createdGuild) {
      await leaveGuildIfJoined(pageB, 'test4').catch(() => undefined);
      await leaveGuildIfJoined(pageA, 'test300').catch(() => undefined);
    }
    await ctxA.close();
    await ctxB.close();
  }
  await expectNoPageErrors(errors);
});

test('Chaos Machine mixes a real Jewel recipe (Bless/Soul 100% on S6/S9, Fruit 90% on Classic 0.97d) and returns result + Zen deduction', async ({ page }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test1', 0);
  const compat = await detectTargetCompatibility(page);
  base.skip(compat.seasonColumn === 'arena', 'Arena realm focuses on PvP rather than Noria Chaos Machine mixes.');

  if (compat.seasonColumn === 'classic') {
    // Classic 0.97d removes Potion of Bless/Soul (mixes 15/16) and supports Fruit (mix 6: Chaos + Creation -> Fruits, 90% rate, 3M Zen).
    await enterSeasonAccount(page, 'test5', 2);
  }
  const bagBefore = await bagSnapshot(page);
  try {
    await moveAndSettle(page, 'noria');
    await walkAndTalkNpc(page, { x: 180, y: 103 }, CHAOS_GOBLIN, '.rml-mix_inventory #panel');
    await expect(page.locator('.mix-method-dialog')).toBeVisible({ timeout: 30_000 });
    await page.click('.mix-method-dialog .choose-option-0');
    await expect(page.locator('.mix-method-dialog')).toBeHidden();

    let expectedResultItem: { group: number; number: number; countBefore: number };

    if (compat.seasonColumn === 'classic') {
      const countFruitsBefore = await page.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        return [...g.inventory.items.entries()].filter(([s, it]) => s >= 12 && it.group === 13 && it.number === 15).length;
      });
      let createdFruit = false;
      for (let attempt = 0; attempt < 3 && !createdFruit; attempt++) {
        if (attempt > 0) {
          await page.keyboard.press('Escape');
          await expect(page.locator('.rml-mix_inventory')).toHaveCount(0, { timeout: 30_000 });
          await walkAndTalkNpc(page, { x: 180, y: 103 }, CHAOS_GOBLIN, '.rml-mix_inventory #panel');
          await expect(page.locator('.mix-method-dialog')).toBeVisible({ timeout: 30_000 });
          await page.click('.mix-method-dialog .choose-option-0');
          await expect(page.locator('.mix-method-dialog')).toBeHidden();
        }
        const currentBag = await bagSnapshot(page);
        const chaos = currentBag.find((i) => i.group === 12 && i.number === 15);
        const creation = currentBag.find((i) => i.group === 14 && i.number === 22);
        expect(chaos, 'test5 Elf must hold a Jewel of Chaos (12:15) for Classic Fruit mix').toBeDefined();
        expect(creation, 'test5 Elf must hold a Jewel of Creation (14:22) for Classic Fruit mix').toBeDefined();

        await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, chaos!.slot));
        await clickAt(page, await gridSlotPoint(page, 'mix_inventory', MIX_GRID, MIX_GRID_ORIGIN.left, MIX_GRID_ORIGIN.top, 0));
        await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, creation!.slot));
        await clickAt(page, await gridSlotPoint(page, 'mix_inventory', MIX_GRID, MIX_GRID_ORIGIN.left, MIX_GRID_ORIGIN.top, 1));

        await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.chaosMachine?.window.recipes?.readyToMix ?? false), { timeout: 30_000 })
          .toBe(true);
        expect(await page.evaluate(() => (window as unknown as LiveGameWindow).__game.chaosMachine?.window.recipes?.successRate ?? 0)).toBe(90);
        await expect(page.locator('.rml-mix_inventory .mix-success')).toContainText('90%', { timeout: 20_000 });

        const moneyBefore = await moneyOf(page);
        await page.locator('.rml-mix_inventory #btn_mix').click();
        await confirmPrimaryDialog(page, 30_000);

        await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.chaosMachine?.window.state), { timeout: 60_000 })
          .toBe(2); // MixState.FINISHED
        await expect.poll(() => moneyOf(page), { timeout: 30_000 }).toBeLessThan(moneyBefore);

        createdFruit = await page.evaluate(() => {
          const g = (window as unknown as LiveGameWindow).__game;
          return [...g.inventory.mix.values()].some((it) => it.group === 13 && it.number === 15);
        });
      }
      expect(createdFruit, 'Classic 0.97d Fruit mix (90%) must produce Fruits (13:15) within 3 tries').toBe(true);
      expectedResultItem = { group: 13, number: 15, countBefore: countFruitsBefore };
    } else {
      const jewel = bagBefore.find((i) => i.group === 14 && (i.number === 13 || i.number === 14));
      expect(jewel, 'test1 must hold a Jewel of Bless or Soul for Potion mix').toBeDefined();
      const expectedPotionNumber = jewel!.number === 13 ? 7 : 8; // 14:7 Potion of bless, 14:8 Potion of soul

      await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, jewel!.slot));
      await clickAt(page, await gridSlotPoint(page, 'mix_inventory', MIX_GRID, MIX_GRID_ORIGIN.left, MIX_GRID_ORIGIN.top, 0));

      await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.chaosMachine?.window.recipes?.readyToMix ?? false), { timeout: 30_000 })
        .toBe(true);
      expect(await page.evaluate(() => (window as unknown as LiveGameWindow).__game.chaosMachine?.window.recipes?.successRate ?? 0)).toBe(100);
      await expect(page.locator('.rml-mix_inventory .mix-success')).toContainText('100%', { timeout: 20_000 });

      const countBeforePotion = await page.evaluate((num) => {
        const g = (window as unknown as LiveGameWindow).__game;
        return [...g.inventory.items.entries()].filter(([s, it]) => s >= 12 && it.group === 14 && it.number === num).length;
      }, expectedPotionNumber);

      const moneyBefore = await moneyOf(page);
      await page.locator('.rml-mix_inventory #btn_mix').click();
      await confirmPrimaryDialog(page, 30_000);

      await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.chaosMachine?.window.state), { timeout: 60_000 })
        .toBe(2); // MixState.FINISHED
      await expect.poll(() => moneyOf(page), { timeout: 30_000 }).toBeLessThan(moneyBefore);

      await expect.poll(() => page.evaluate((num) => {
        const g = (window as unknown as LiveGameWindow).__game;
        return [...g.inventory.mix.values()].some((it) => it.group === 14 && it.number === num);
      }, expectedPotionNumber), { timeout: 30_000 }).toBe(true);

      expectedResultItem = { group: 14, number: expectedPotionNumber, countBefore: countBeforePotion };
    }

    // Move mix output out of Chaos Machine back into inventory before closing.
    const mixResultSlots = await page.evaluate(() => [...(window as unknown as LiveGameWindow).__game.inventory.mix.keys()]);
    for (const mSlot of mixResultSlots) {
      await page.evaluate((fromSlot) => {
        const g = (window as unknown as LiveGameWindow).__game;
        const item = g.inventory.mix.get(fromSlot);
        if (!item) return;
        const free = g.inventory.firstEmptySlot(g.inventory.items, { firstSlot: 12, columns: 8, rows: 8 }, item);
        if (free !== null) g.inventory.move(3, fromSlot, 0, free);
      }, mSlot);
    }
    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.mix.size), { timeout: 30_000 }).toBe(0);
    await expect.poll(() => page.evaluate((exp) => {
      const g = (window as unknown as LiveGameWindow).__game;
      return [...g.inventory.items.entries()].filter(([s, it]) => s >= 12 && it.group === exp.group && it.number === exp.number).length;
    }, expectedResultItem), { timeout: 30_000 }).toBeGreaterThan(expectedResultItem.countBefore);

    await page.keyboard.press('Escape');
    await expect(page.locator('.rml-mix_inventory')).toHaveCount(0, { timeout: 30_000 });
  } finally {
    await restoreBagExtras(page, bagBefore);
  }
  await expectNoPageErrors(errors);
});

test('CashShop buys & consumes on S6/S9, and verifies Classic disables CashShop on X key', async ({ browser, page }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test2', 0);
  const compat = await detectTargetCompatibility(page);
  base.skip(compat.seasonColumn === 'arena', 'Arena disables normal CashShop browsing.');

  const bagBefore = await bagSnapshot(page);
  try {
    await moveAndSettle(page, 'lorencia');
    const shopState = await page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return {
        cashShopAvailable: Boolean(g.cashShop?.available),
        hasNoCashShopClass: document.body.classList.contains('hnmo-no-cash-shop'),
      };
    });
    const precheck = cashShopPrecheckAction({
      seasonColumn: compat.seasonColumn,
      cashShopAvailable: shopState.cashShopAvailable,
      hasNoCashShopClass: shopState.hasNoCashShopClass,
    });
    if (precheck === 'verify-disabled') {
      await page.keyboard.press('x');
      await page.waitForTimeout(1_000);
      await expect(page.locator('.rml-in_game_shop')).toHaveCount(0);
      const noShop = await page.evaluate(() => ({
        available: Boolean((window as unknown as LiveGameWindow).__game.cashShop?.script),
        bodyClass: document.body.classList.contains('hnmo-no-cash-shop'),
      }));
      expect(noShop.available, 'Classic must keep CashShop script disabled').toBe(false);
      expect(noShop.bodyClass, 'Classic must mark body.hnmo-no-cash-shop').toBe(true);
      await expectNoPageErrors(errors);
      return;
    }
    if (precheck === 'skip-hidden') {
      await expect(page.locator('.rml-main_frame #btn_cshop')).not.toBeVisible();
      await page.keyboard.press('x');
      await page.waitForTimeout(500);
      await expect(page.locator('.rml-in_game_shop')).toHaveCount(0);
      const reason = 'closed case checked, buying not run (host closing-mode active and test2 holds 0 coins/items)';
      console.log(`CASHSHOP_OUTCOME: ${reason}`);
      test.info().annotations.push({ type: 'cashshop', description: reason });
      base.skip(true, reason);
    }

    await page.keyboard.press('x');
    await expect(page.locator('.rml-in_game_shop #panel')).toBeVisible({ timeout: 90_000 });

    const targetPack = await page.evaluate(() => {
      const shop = (window as unknown as LiveGameWindow).__game.cashShop;
      const script = shop?.script;
      if (!shop || !script) return null;
      const zone = script.zones()[0];
      if (!zone) return null;
      let best: { category: number; index: number; price: number; itemCode: number; name: string; seq: number } | null = null;
      script.categoriesOf(zone).forEach((cat, cIdx) => {
        script.packagesOf(cat).forEach((pack, pIdx) => {
          if (pack.price <= 0 || pack.salesFlag !== 182 || pack.priceCount !== 1 || pack.productSeqs.length !== 1) return;
          if (!(pack.itemCode >> 9 === 13 || pack.itemCode >> 9 === 14)) return;
          if (/seal|scroll|aura|charm|horseshoe|statue|card|ticket|back|certificate|fruit/i.test(pack.name)) return;
          if (!best || pack.price < best.price) {
            best = { category: cIdx, index: pIdx, price: pack.price, itemCode: pack.itemCode, name: pack.name, seq: pack.seq };
          }
        });
      });
      return best as { category: number; index: number; price: number; itemCode: number; name: string; seq: number } | null;
    });
    expect(targetPack, 'CashShop script must expose at least one buyable inventory item').not.toBeNull();

    const currentCoins = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.cashShop?.coins.wCoinC ?? 0);
    if (currentCoins < targetPack!.price) {
      await page.keyboard.press('Escape');
      await expect(page.locator('.rml-in_game_shop')).toHaveCount(0, { timeout: 20_000 });
      test.skip(!hasAuthenticatedHostAdmin(), 'K3 host-only CashShop coin grant requires ADMIN_USER/ADMIN_PASSWORD in isolated -demo when test2 starts at 0 WCoinC.');
      await ensureDemoWCoinBalance(browser, 'test2', targetPack!.price + 500);
      await page.keyboard.press('x');
      await expect(page.locator('.rml-in_game_shop #panel')).toBeVisible({ timeout: 90_000 });
      await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.cashShop?.coins.wCoinC ?? 0), { timeout: 30_000 })
        .toBeGreaterThanOrEqual(targetPack!.price);
    }

    const coinsBefore = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.cashShop?.coins.wCoinC ?? 0);
    const invCountBefore = await page.evaluate((code) => {
      const g = (window as unknown as LiveGameWindow).__game;
      return [...g.inventory.items.entries()].filter(([slot, it]) => slot >= 12 && it.group * 512 + it.number === code).length;
    }, targetPack!.itemCode);

    const clickShop = async (docName: string, selector: string, index = 0) => {
      const pt = await page.evaluate(({ d, s, i }) => {
        const host = document.querySelector(`.rml-${d}`);
        const el = host?.shadowRoot?.querySelectorAll<HTMLElement>(s)[i];
        if (!el) throw new Error(`Missing ${s}[${i}] in .rml-${d}`);
        const r = el.getBoundingClientRect();
        return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
      }, { d: docName, s: selector, i: index });
      await clickAt(page, pt);
    };

    await clickShop('in_game_shop', '.igs-category', targetPack!.category);
    for (let p = 0; p < Math.floor(targetPack!.index / 9); p++) {
      await clickShop('in_game_shop', '#igs_page_next');
    }
    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.cashShop?.displayPackages.map((p) => p.seq) ?? []))
      .toContain(targetPack!.seq);

    await clickShop('in_game_shop', '.igs-buy', targetPack!.index % 9);
    await expect(page.locator('.rml-igs_buy_package #panel')).toBeVisible({ timeout: 60_000 });
    await clickShop('igs_buy_package', '.igs-btn', 0);
    await expect(page.locator('.igs-confirm .confirm-ok')).toBeVisible({ timeout: 30_000 });
    await page.click('.igs-confirm .confirm-ok');

    await expect(page.locator('.message-dialog .message-title')).toHaveText('Purchase Completed', { timeout: 30_000 });
    await page.click('.message-dialog .confirm-ok');

    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.cashShop?.coins.wCoinC ?? 0), { timeout: 30_000 })
      .toBe(coinsBefore - targetPack!.price);
    await expect.poll(() => page.evaluate((code) => (window as unknown as LiveGameWindow).__game.cashShop?.storageItems.some((s) => s.itemCode === code) ?? false, targetPack!.itemCode), { timeout: 30_000 })
      .toBe(true);

    const rowIdx = await page.evaluate((code) => (window as unknown as LiveGameWindow).__game.cashShop?.storageItems.findIndex((s) => s.itemCode === code) ?? -1, targetPack!.itemCode);
    await clickShop('in_game_shop', '.igs-row', rowIdx);
    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.cashShop?.selectedRow ?? -1)).toBe(rowIdx);

    await clickShop('in_game_shop', '#igs_use');
    await expect(page.locator('.igs-confirm .confirm-ok')).toBeVisible({ timeout: 30_000 });
    await page.click('.igs-confirm .confirm-ok');
    await expect(page.locator('.igs-confirm .confirm-ok')).toBeVisible({ timeout: 30_000 });
    await page.click('.igs-confirm .confirm-ok');
    await expect(page.locator('.message-dialog .message-title')).toHaveText('Item Used', { timeout: 30_000 });
    await page.click('.message-dialog .confirm-ok');

    await expect.poll(() => page.evaluate((code) => {
      const g = (window as unknown as LiveGameWindow).__game;
      return [...g.inventory.items.entries()].filter(([slot, it]) => slot >= 12 && it.group * 512 + it.number === code).length;
    }, targetPack!.itemCode), { timeout: 30_000 }).toBe(invCountBefore + 1);

    await page.keyboard.press('Escape');
    await expect(page.locator('.rml-in_game_shop')).toHaveCount(0, { timeout: 30_000 });
    await ensureInventoryOpen(page);
    await sayLine(page, 'CashShop live E2E complete');
  } finally {
    await restoreBagExtras(page, bagBefore);
  }
  await expectNoPageErrors(errors);
});

// Skipped as fixme until #714 merges (#506 Main 7881513266).
test.fixme('Escrow contracts (Shift+C / /contract) & Trade History settle atomically and appear in /portal/escrow/account & /portal/account-safety/account', async ({ browser, serverConfig }) => {
  test.setTimeout(10 * 60_000);
  const errors: string[] = [];
  const ctxA = await browser.newContext();
  const ctxB = await browser.newContext();
  const pageA = await ctxA.newPage();
  const pageB = await ctxB.newPage();
  pageA.on('pageerror', (e) => errors.push(`escrowA: ${e.message}`));
  pageB.on('pageerror', (e) => errors.push(`escrowB: ${e.message}`));

  await configureEscrowForTest(browser, serverConfig);
  await enterSeasonAccount(pageA, 'test2', 0);
  const compat = await detectTargetCompatibility(pageA);
  base.skip(compat.seasonColumn === 'arena', 'Arena disables normal Lorencia Escrow contract workflow.');

  const bagA0 = await bagSnapshot(pageA);
  const bagB0: BagSnapshotItem[] = [];

  try {
    await enterSeasonAccount(pageB, 'test3', 0);
    bagB0.push(...await bagSnapshot(pageB));
    await pageA.bringToFront();
    await pageA.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      (g.online as unknown as { ping?: () => void }).ping?.();
    });
    await moveAndSettle(pageA, 'lorencia');
    await moveAndSettle(pageB, 'lorencia');
    await pageA.bringToFront();

    const nameB = await pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.online.hero.name);
    const zenB0 = await moneyOf(pageB);

    // 1. Open Escrow with Shift+C and close cleanly via Escape (the /contract chat command bug is tracked in the separate fixme below).
    await pageA.keyboard.press('Shift+C');
    await expect(pageA.locator('#hnmo-escrow-panel')).toBeVisible({ timeout: 30_000 });
    await pageA.keyboard.press('Escape');
    await expect(pageA.locator('#hnmo-escrow-panel')).toBeHidden({ timeout: 20_000 });
    await pageA.keyboard.press('Shift+C');
    await expect(pageA.locator('#hnmo-escrow-panel')).toBeVisible({ timeout: 30_000 });

    // 2. Create a targeted Zen escrow contract for one potion from test2 -> test3.
    const createTab = pageA.locator('#hnmo-escrow-panel button', { hasText: /Create Contract|Tạo hợp đồng/i }).first();
    await createTab.click();
    const firstItemCheckbox = pageA.locator('#hnmo-escrow-panel input[type="checkbox"]').first();
    await expect(firstItemCheckbox).toBeVisible({ timeout: 20_000 });
    await firstItemCheckbox.check();

    const askingInputs = pageA.locator('#hnmo-escrow-panel input[type="number"]');
    // Inputs in Create tab: Escrow Zen (0), Jewel Qty (1), Asking Amount (2), Deadline (3)
    await askingInputs.nth(2).fill('500');
    const currencySelect = pageA.locator('#hnmo-escrow-panel select').nth(1);
    await currencySelect.selectOption('Zen');
    const targetInput = pageA.locator('#hnmo-escrow-panel input[type="text"]').first();
    await targetInput.fill(nameB);

    await pageA.locator('#hnmo-escrow-panel button', { hasText: /Lock Goods & Create Safe Trade|Khóa đồ & Tạo giao dịch bảo đảm/i }).click();
    await expect.poll(() => bagCount(pageA), { timeout: 30_000 }).toBe(bagA0.length - 1);

    // 3. Player B opens Escrow via Shift+C, refreshes, and accepts contract atomically.
    await pageB.keyboard.press('Shift+C');
    await expect(pageB.locator('#hnmo-escrow-panel')).toBeVisible({ timeout: 30_000 });
    const acceptBtn = pageB.locator('#hnmo-escrow-panel button', { hasText: /Accept & Pay|Chấp nhận & Trả/i }).first();
    await expect(async () => {
      await pageB.locator('#hnmo-escrow-panel button', { hasText: /Refresh|Làm mới/i }).first().click();
      await expect(acceptBtn).toBeVisible({ timeout: 5_000 });
    }).toPass({ timeout: 30_000 });
    await acceptBtn.click();

    await expect.poll(() => bagCount(pageB), { timeout: 30_000 }).toBe(bagB0.length + 1);
    await expect.poll(() => moneyOf(pageB), { timeout: 30_000 }).toBeLessThan(zenB0);

    // 4. Verify in-game History & Owed tab records the completed contract.
    await pageA.locator('#hnmo-escrow-panel button', { hasText: /History & Owed|Lịch sử & Chờ nhận/i }).first().click();
    await pageA.locator('#hnmo-escrow-panel button', { hasText: /Refresh|Làm mới/i }).first().click();
    await expect(pageA.locator('#hnmo-escrow-panel')).toContainText(/\[Completed\]/i, { timeout: 30_000 });

    // 5. Verify website portal Escrow & AccountSafety endpoints reflect the real state when portal is configured.
    const portalStatus = await pageA.request.get('/portal/status')
      .then((r) => (r.ok() ? (r.json() as Promise<{ ready?: boolean }>) : null))
      .catch(() => null);
    const escrowRes = await pageA.request.post('/portal/escrow/account', {
      data: { loginName: 'test2', password: 'test2' },
    });
    if (portalStatus?.ready) {
      expect(escrowRes.ok(), 'POST /portal/escrow/account must succeed').toBe(true);
      const escrowJson = (await escrowRes.json()) as { enabled?: boolean; contracts?: readonly { status?: string }[] };
      expect(escrowJson.enabled).toBe(true);
      expect(escrowJson.contracts?.some((c) => c.status === 'Completed')).toBe(true);

      const safetyRes = await pageA.request.post('/portal/account-safety/account', {
        data: { loginName: 'test2', password: 'test2' },
      });
      if (safetyRes.status() !== 403) {
        expect(safetyRes.ok(), 'POST /portal/account-safety/account must succeed when plugin enabled').toBe(true);
        const safetyJson = (await safetyRes.json()) as { trades?: readonly unknown[] };
        expect(Array.isArray(safetyJson.trades), 'AccountSafety response must expose server-backed trades history').toBe(true);
      }
    } else {
      expect(escrowRes.status(), 'POST /portal/escrow/account returns 503 when portal api-key.txt is unconfigured').toBe(503);
    }
  } finally {
    await restoreBagExtras(pageA, bagA0).catch(() => undefined);
    if (bagB0.length) await restoreBagExtras(pageB, bagB0).catch(() => undefined);
    await ctxA.close();
    await ctxB.close();
  }
  await expectNoPageErrors(errors);
});

test('/contract chat command opens #hnmo-escrow-panel', async ({ browser, page, serverConfig }) => {
  await enterSeasonAccount(page, 'test2', 0);
  const compat = await detectTargetCompatibility(page);
  base.skip(compat.seasonColumn === 'arena', 'Arena disables normal Lorencia Escrow contract workflow.');
  await configureEscrowForTest(browser, serverConfig);
  await moveAndSettle(page, 'lorencia');
  await sayLine(page, '/contract');
  await expect(page.locator('#hnmo-escrow-panel')).toBeVisible({ timeout: 30_000 });
});

test('VIP panel (Alt+U) follows /website/settings?season= vipEnabled across realms including Classic', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test0', 0);
  const compat = await detectTargetCompatibility(page);
  const settingsUrl = compat.seasonColumn === 's6'
    ? '/website/settings'
    : `/website/settings?season=${encodeURIComponent(compat.seasonColumn)}`;

  const vipGate = await page.evaluate(async (url) => {
    let vipEnabled: boolean | null = null;
    try {
      const res = await fetch(url, { cache: 'no-store' });
      if (res.ok) {
        const json = (await res.json()) as { vipEnabled?: boolean };
        if (typeof json.vipEnabled === 'boolean') vipEnabled = json.vipEnabled;
      }
    } catch {
      // Keep null if settings unavailable
    }
    return {
      vipEnabled,
      noVipClass: document.body.classList.contains('hnmo-no-vip'),
    };
  }, settingsUrl);

  const expectsVipDisabled = vipGate.vipEnabled === false || vipGate.noVipClass;
  await page.keyboard.press('Alt+u');
  if (expectsVipDisabled) {
    await page.waitForTimeout(1_000);
    await expect(page.locator('#hnmo-vip-panel')).toBeHidden();
  } else {
    await expect(page.locator('#hnmo-vip-panel')).toBeVisible({ timeout: 30_000 });
    await expect(page.locator('#hnmo-vip-panel .hnmo-panel')).toBeVisible({ timeout: 20_000 });
    await expect(page.locator('#accountVip')).toBeVisible({ timeout: 30_000 });
    await page.keyboard.press('Escape');
    await expect(page.locator('#hnmo-vip-panel')).toBeHidden({ timeout: 20_000 });
  }
  await expectNoPageErrors(errors);
});

test('Group 40 Trial quest (QuestRewardType.Skill) rewards real skill on S6/S9', async ({ browser, page, serverConfig }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test0', 0);
  const compat = await detectTargetCompatibility(page);
  base.skip(compat.seasonColumn === 'classic' || compat.seasonColumn === 'arena', 'Group 40 Skill Trial Quest requires Lv 250+ on S6.3/S9.');

  // Use test400Dk (Lv400 !AddAllSkills) so KnightCharge (703) is unlearned before Trial of Strength; testgm spawns items/mob.
  await enterSeasonAccount(page, 'test400', 0);
  await setQuestMonsterKillRequirementForTest(browser, serverConfig, 'Iron Rider', 1);

  const gmCtx = await browser.newContext();
  const gmPage = await gmCtx.newPage();
  gmPage.on('pageerror', (e) => errors.push(`trialGm: ${e.message}`));
  await enterSeasonAccount(gmPage, 'testgm', 0);

  const bagBefore = await bagSnapshot(page);

  try {
    await moveAndSettle(page, 'lorencia');
    await moveAndSettle(gmPage, 'lorencia');

    const alreadyKnowsSkill = await page.evaluate((id) => [...((window as unknown as LiveGameWindow).__game.skills?.skills.values() ?? [])].includes(id), KNIGHT_CHARGE_SKILL);
    expect(alreadyKnowsSkill, 'test400 must not already hold KnightCharge (703) before Group 40 Trial quest').toBe(false);

    // Ensure 5x Jewel of Chaos (12:15) in test400Dk's bag via testgm trade if not already present.
    const haveChaos = await page.evaluate(() => [...(window as unknown as LiveGameWindow).__game.inventory.items.entries()].filter(([s, it]) => s >= 12 && it.group === 12 && it.number === 15).length);
    if (haveChaos < 5) {
      await walkIntoView(gmPage, page);
      for (let need = 5 - haveChaos; need > 0; need--) {
        await sayLine(gmPage, '/item 12 15');
      }
      await expect.poll(() => gmPage.evaluate(() => [...(window as unknown as LiveGameWindow).__game.inventory.items.entries()].filter(([s, it]) => s >= 12 && it.group === 12 && it.number === 15).length), { timeout: 30_000 })
        .toBeGreaterThanOrEqual(5 - haveChaos);

      const heroIdOnGm = await gmPage.evaluate((heroName) => {
        const g = (window as unknown as LiveGameWindow).__game;
        return [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === heroName)?.id ?? null;
      }, await page.evaluate(() => (window as unknown as LiveGameWindow).__game.online.hero.name));
      expect(heroIdOnGm).not.toBeNull();
      await gmPage.evaluate((id) => (window as unknown as LiveGameWindow).__game.trade?.requestTrade(id), heroIdOnGm!);
      await confirmPrimaryDialog(page, 30_000);
      await expect.poll(() => gmPage.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.isOpen ?? false), { timeout: 30_000 }).toBe(true);
      const needed = 5 - haveChaos;
      for (let idx = 0; idx < needed; idx++) {
        await gmPage.evaluate((toSlot) => {
          const g = (window as unknown as LiveGameWindow).__game;
          const slot = [...g.inventory.items.entries()]
            .filter(([s, it]) => s >= 12 && it.group === 12 && it.number === 15)
            .map(([s]) => s)[0];
          if (slot !== undefined) g.inventory.move(0, slot, 1, toSlot);
        }, idx);
        await expect.poll(() => gmPage.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.trade.size), { timeout: 20_000 })
          .toBe(idx + 1);
      }
      // The player sees all jewels before either side confirms.
      await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.view.partner.size ?? 0), { timeout: 30_000 }).toBe(needed);
      await pressTradeOk(gmPage);
      await pressTradeOk(page);
      await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.isOpen ?? false), { timeout: 30_000 }).toBe(false);
      await expect.poll(() => page.evaluate(() => [...(window as unknown as LiveGameWindow).__game.inventory.items.entries()].filter(([s, it]) => s >= 12 && it.group === 12 && it.number === 15).length), { timeout: 30_000 })
        .toBeGreaterThanOrEqual(5);
    }

    // Accept Group 40 Trial of Strength from Elf Soldier (257).
    await walkAndTalkNpc(page, { x: 131, y: 130 }, ELF_SOLDIER_NPC, '.rml-npc_dialogue #panel');
    await pageNpcDialogueToAnswers(page, '.rml-npc_dialogue #btn_npc_next', '.rml-npc_dialogue .nd-answer-row');
    await page.locator('.rml-npc_dialogue .nd-answer-row', { hasText: 'Accept a quest.' }).click();
    await expect(page.locator('.rml-npc_dialogue .nd-answer-row', { hasText: 'Trial of Strength' })).toBeVisible({ timeout: 30_000 });
    await page.locator('.rml-npc_dialogue .nd-answer-row', { hasText: 'Trial of Strength' }).click();

    await expect(page.locator('.rml-quest_progress #panel')).toBeVisible({ timeout: 30_000 });
    await pageNpcDialogueToAnswers(page, '.rml-quest_progress #btn_next', '.rml-quest_progress .qp-answer-row');
    await page.locator('.rml-quest_progress .qp-answer-row').first().click();
    await expect(page.locator('.rml-quest_progress .qp-reward-list')).toContainText(/Iron Rider|Jewel of Chaos/i, { timeout: 30_000 });
    await page.keyboard.press('Escape');
    await expect(page.locator('.rml-quest_progress')).toHaveCount(0, { timeout: 20_000 });

    // Walk outside Lorencia East Gate, have GM spawn 1 Iron Rider (352), and slay it in live combat.
    await walkOutLorenciaEastGate(page);
    await walkOutLorenciaEastGate(gmPage);
    await sayLine(gmPage, `/spawn ${IRON_RIDER_MONSTER}`);
    const killRes = await findAndAttackMonster(page, {
      monsterNumbers: [IRON_RIDER_MONSTER],
      waypoints: [{ x: 192, y: 129 }],
      spawnWaitMs: 35_000,
      killTimeoutMs: 60_000,
    });
    expect(killRes.killed, 'spawned Iron Rider (352) must be killed for Group 40 Trial quest').toBe(true);

    // Return to Elf Soldier (257) and turn in the completed quest to earn Skill 703 (KnightCharge).
    await moveAndSettle(page, 'lorencia');
    await walkAndTalkNpc(page, { x: 131, y: 130 }, ELF_SOLDIER_NPC, '.rml-npc_dialogue #panel');
    await pageNpcDialogueToAnswers(page, '.rml-npc_dialogue #btn_npc_next', '.rml-npc_dialogue .nd-answer-row');
    await page.locator('.rml-npc_dialogue .nd-answer-row', { hasText: 'Accept a quest.' }).click();
    await page.locator('.rml-npc_dialogue .nd-answer-row', { hasText: 'Trial of Strength' }).click();

    await expect(page.locator('.rml-quest_progress #panel')).toBeVisible({ timeout: 30_000 });
    await expect(page.locator('.rml-quest_progress #btn_complete')).not.toHaveClass(/disabled/, { timeout: 30_000 });
    await page.locator('.rml-quest_progress #btn_complete').click();

    await expect.poll(
      () => page.evaluate((id) => [...((window as unknown as LiveGameWindow).__game.skills?.skills.values() ?? [])].includes(id), KNIGHT_CHARGE_SKILL),
      { timeout: 30_000 },
    ).toBe(true);
  } finally {
    await restoreBagExtras(page, bagBefore).catch(() => undefined);
    await gmCtx.close();
  }
  await expectNoPageErrors(errors);
});
