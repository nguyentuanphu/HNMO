// Real-server E2E gameplay suite covering live character progression, combat visuals,
// level-up, stat distribution, drop pickup, NPC merchant buy/sell, 2-player trade,
// normal/whisper/party chat, Chaos Machine combination, and CashShop purchase/use.
import { expect, test, type Page } from '@playwright/test';
import {
  BAG,
  BAG_GRID_ORIGIN,
  clickAt,
  expectNoPageErrors,
  gridSlotPoint,
  walkIntoView,
} from './helpers.js';
import {
  bagSnapshot,
  collectMatchingDrops,
  confirmPrimaryDialog,
  ensureDemoWCoinBalance,
  ensureInventoryOpen,
  enterSeasonAccount,
  findAndAttackMonster,
  installCombatObserver,
  moveAndSettle,
  readCombatMetrics,
  restoreBagExtras,
  sayLine,
  walkAndTalkNpc,
  walkOutLorenciaEastGate,
  type BagSnapshotItem,
  type LiveGameWindow,
} from './liveHelpers.js';
import { requireIsolatedDemo } from './server-config-fixture.js';

const HANZO_BLACKSMITH = 251; // Lorencia (116, 141)
const CHAOS_GOBLIN = 238;     // Noria (180, 103)
const MIX_GRID = { firstSlot: 0, columns: 8, rows: 4 };
const MIX_GRID_ORIGIN = { left: 15, top: 110 };

const bagCount = (page: Page) => page.evaluate(() => [...(window as unknown as LiveGameWindow).__game.inventory.items.keys()].filter((s) => s >= 12).length);
const moneyOf = (page: Page) => page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.money);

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
    expect(postHunt.bag, 'inventory item count must include picked up drop').toBeGreaterThan(initialStats.bag);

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
    await lowCtx.close();
  }

  // Part B: Verify real skill cast visuals, animation, and effect creation on a monster with test400 DK.
  const skillCtx = await browser.newContext();
  const skillPage = await skillCtx.newPage();
  skillPage.on('pageerror', (e) => errors.push(`test400: ${e.message}`));
  try {
    await enterSeasonAccount(skillPage, 'test400', 0);
    await moveAndSettle(skillPage, 'lorencia');
    await walkOutLorenciaEastGate(skillPage);
    await installCombatObserver(skillPage);

    const chosenSkill = await skillPage.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      const learned = [...(g.skills?.skills.values() ?? [])].filter((id) => id > 0);
      const preferred = [41, 43, 42, 701, ...learned];
      return preferred.find((id) => learned.includes(id) && g.combat?.castable(id)) ?? null;
    });
    expect(chosenSkill, 'test400 BladeMaster must have a castable attack skill').not.toBeNull();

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

    // Wait past TRADE_WAIT_MS safety timer after gold/item changes before confirming both sides.
    await expect.poll(() => pageA.evaluate(() => performance.now() > ((window as unknown as LiveGameWindow).__game.trade?.view.waitUntil ?? Infinity) + 200), { timeout: 20_000 }).toBe(true);
    await expect.poll(() => pageB.evaluate(() => performance.now() > ((window as unknown as LiveGameWindow).__game.trade?.view.waitUntil ?? Infinity) + 200), { timeout: 20_000 }).toBe(true);

    await pageA.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.pressOk());
    await pageB.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.pressOk());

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

test('chat channels deliver real normal, whisper, and party messages between two players', async ({ browser }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  const ctxA = await browser.newContext();
  const ctxB = await browser.newContext();
  const pageA = await ctxA.newPage();
  const pageB = await ctxB.newPage();
  pageA.on('pageerror', (e) => errors.push(`chatA: ${e.message}`));
  pageB.on('pageerror', (e) => errors.push(`chatB: ${e.message}`));

  try {
    await enterSeasonAccount(pageA, 'test2', 0);
    await enterSeasonAccount(pageB, 'test3', 0);
    await moveAndSettle(pageA, 'lorencia');
    await moveAndSettle(pageB, 'lorencia');
    await walkIntoView(pageA, pageB);

    const runId = String(Date.now()).slice(-6);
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
    await pageA.waitForTimeout(1_150);

    // 3. Form real Party and verify Party channel message delivery.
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
  } finally {
    await ctxA.close();
    await ctxB.close();
  }
  await expectNoPageErrors(errors);
});

test('Chaos Machine mixes a real Jewel recipe and returns mix result + Zen deduction', async ({ page }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test1', 0);
  const bagBefore = await bagSnapshot(page);
  try {
    await moveAndSettle(page, 'noria');
    await walkAndTalkNpc(page, { x: 180, y: 103 }, CHAOS_GOBLIN, '.rml-mix_inventory #panel');
    await expect(page.locator('.mix-method-dialog')).toBeVisible({ timeout: 30_000 });
    await page.click('.mix-method-dialog .choose-option-0');
    await expect(page.locator('.mix-method-dialog')).toBeHidden();

    const jewel = bagBefore.find((i) => i.group === 14 && (i.number === 13 || i.number === 14));
    expect(jewel, 'test1 must hold a Jewel of Bless or Soul for Potion mix').toBeDefined();

    await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, jewel!.slot));
    await clickAt(page, await gridSlotPoint(page, 'mix_inventory', MIX_GRID, MIX_GRID_ORIGIN.left, MIX_GRID_ORIGIN.top, 0));

    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.chaosMachine?.window.recipes?.readyToMix ?? false), { timeout: 30_000 })
      .toBe(true);

    const moneyBefore = await moneyOf(page);
    await page.locator('.rml-mix_inventory').evaluate((host) => {
      host.shadowRoot?.querySelector<HTMLElement>('#btn_mix')?.click();
    });
    await confirmPrimaryDialog(page, 30_000);

    await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.chaosMachine?.window.state), { timeout: 60_000 })
      .toBe(2); // MixState.FINISHED
    await expect.poll(() => moneyOf(page), { timeout: 30_000 }).toBeLessThan(moneyBefore);

    // Move output item out of Chaos Machine back into inventory before closing.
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

    await page.keyboard.press('Escape');
    await expect(page.locator('.rml-mix_inventory')).toHaveCount(0, { timeout: 30_000 });
  } finally {
    await restoreBagExtras(page, bagBefore);
  }
  await expectNoPageErrors(errors);
});

test('CashShop buys a package with WCoinC, lands in storage, and consumes to inventory', async ({ browser, page }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test2', 0);
  const bagBefore = await bagSnapshot(page);
  try {
    await moveAndSettle(page, 'lorencia');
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
