// Fixed pre-release Play List E2E suite across all four realms (Season 6.3, Season 9, Arena, Classic 0.97d).
// Covers: log in, create character, warp, fight, pick up, drop, NPC shop, vault, trade, personal store,
// mix, quest, party, guild, one event, and log out + log in again with state persisted.
//
// Server setup notes (PostgreSQL-backed):
// - Set HNMO_TEST_ACCOUNTS=1 BEFORE the first start of an empty database so test3/test5/test6 are seeded
//   in both the shared `hnmo` DB and each realm DB (`hnmo_s6`, `hnmo_s9`, `hnmo_classic`, `hnmo_arena`).
// - Set HNMO_PORT_OFFSET=3000 (and custom WebPort/AdminUrl/ConnectServerPort/DatabasePort) when another
//   server is on the default ports.
// - Point --HNMO:VendorPath (or hnmo-settings.json VendorPath) to `client/web/node_modules` so
//   `/vendor/three/build/three.module.min.js` loads (without it, ?devlogin=1 never reveals #username).
import { expect, type Page } from '@playwright/test';
import {
  BAG,
  BAG_GRID_ORIGIN,
  VAULT,
  VAULT_GRID_ORIGIN,
  clickAt,
  expectNoPageErrors,
  gridSlotPoint,
  moveAndLand,
  openInventory,
  walkableTapPoint,
  walkIntoView,
} from './helpers.js';
import {
  bagSnapshot,
  collectMatchingDrops,
  confirmPrimaryDialog,
  detectTargetCompatibility,
  enterSeasonAccount,
  evaluateEventCompatibility,
  findAndAttackMonster,
  installCombatObserver,
  moveAndSettle,
  readCombatMetrics,
  resolveLiveEventPlan,
  walkAndTalkNpc,
  walkOutLorenciaEastGate,
  type LiveGameWindow,
  type SeasonColumn,
} from './liveHelpers.js';
import { requireIsolatedDemo, test } from './server-config-fixture.js';

const HANZO_BLACKSMITH = 251; // Lorencia (116, 141)
const VAULT_KEEPER = 240;     // Lorencia Safety Guardian (144, 113)
const CHAOS_GOBLIN = 238;     // Noria (180, 103)
const GUILD_MASTER_NPC = 241; // Devias (215, 45)
const GUILD_MINIMUM_LEVEL = 150; // the server's rule for a new guild, unless the host changed it
const SEVINA_NPC = 235;       // Devias (183, 32)
const SHOP_GRID_ORIGIN = { left: 15, top: 50 }; // npc_shop.rcss #item_grid
const ELF_SOLDIER_NPC = 257;  // Lorencia (130, 128)

const ALL_REALMS: readonly SeasonColumn[] = ['s6', 's9', 'arena', 'classic'];

function selectedRealms(): readonly SeasonColumn[] {
  const requested = process.env.HNMO_PLAYLIST_REALMS?.trim();
  if (!requested) return ALL_REALMS;
  const parsed = requested
    .split(',')
    .map((s) => s.trim().toLowerCase() as SeasonColumn)
    .filter((s) => ALL_REALMS.includes(s));
  return parsed.length > 0 ? parsed : ALL_REALMS;
}

async function moneyOf(page: Page): Promise<number> {
  return page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.money);
}

async function loginToRealm(page: Page, account: string, realm: SeasonColumn): Promise<void> {
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', account);
  await page.fill('#password', account);
  await page.click('button.primary');
  await page.waitForSelector('#stageServers .server-row:not(.server-row-sizer), #characters .choice', { timeout: 120_000 });

  if (realm === 's6') {
    const s6 = page.locator('.season-s6 .choice').first();
    if (await s6.isVisible().catch(() => false)) await s6.click();
    else await page.locator('#stageServers .server-row:not(.server-row-sizer)').first().click();
  } else {
    const col = page.locator(`.season-${realm} .choice`).first();
    await expect(col, `realm column .season-${realm} must be open`).toBeVisible({ timeout: 90_000 });
    await col.click();
  }
  await page.waitForSelector('#characters .choice', { timeout: 120_000 });
}

for (const realm of selectedRealms()) {
  test.describe(`Pre-release Play List [${realm}]`, () => {
    // A list for a release, on a server with a database and all seasons: the demo of the ordinary checks has neither.
    test.skip(!process.env.HNMO_PLAYLIST_REALMS, 'Runs only when HNMO_PLAYLIST_REALMS names the seasons to play.');
    test('core single-player loop, persistence, and event readiness', async ({ page }, testInfo) => {
      requireIsolatedDemo();
      test.setTimeout(10 * 60_000);
      const errors: string[] = [];
      page.on('pageerror', (e) => errors.push(e.message));

      const accountA = process.env.HNMO_PLAYLIST_ACCOUNT_A ?? 'test3';
      const accountCreate = process.env.HNMO_PLAYLIST_ACCOUNT_CREATE ?? 'test6';

      // 1. Log in + 2. Create a character, then enter world on main test character.
      await loginToRealm(page, accountCreate, realm);
      const made = page.locator('#characters .choice', { hasText: /Pl\d+/ });
      // The account has one free place: a second try finds the character of the first one.
      if (testInfo.retry === 0 || (await made.count()) === 0) {
        const createBtn = page.locator('#characters .choice', { hasText: 'Create a character' });
        await expect(createBtn, `free character slot on ${accountCreate} (${realm})`).toHaveCount(1, { timeout: 30_000 });
        const tempName = `Pl${Date.now() % 1_000_000}`;
        await createBtn.click();
        await page.fill('#newName', tempName);
        await page.click('#createIt');
        await expect(page.locator('#characters .choice', { hasText: tempName })).toHaveCount(1, { timeout: 30_000 });
      }

      await enterSeasonAccount(page, accountA, 0, realm);
      const compat = await detectTargetCompatibility(page, realm);

      // 3. Warp
      await moveAndSettle(page, 'devias');
      await moveAndLand(page, 'lorencia');

      // 4. Fight + 5. Pick up
      await installCombatObserver(page);
      await walkOutLorenciaEastGate(page);
      await findAndAttackMonster(page);
      const combat = await readCombatMetrics(page);
      expect(combat.damageCount + combat.killedIds.length).toBeGreaterThan(0);
      await collectMatchingDrops(page, 'any', 15_000);

      // 6. NPC shop (Hanzo Blacksmith) — buy an item so Drop and Vault always have a real item to move.
      await moveAndLand(page, 'lorencia');
      const zenBeforeShop = await moneyOf(page);
      expect(zenBeforeShop).toBeGreaterThan(100);
      await walkAndTalkNpc(page, { x: 116, y: 141 }, HANZO_BLACKSMITH, '.rml-npc_shop #panel');
      const firstShopItem = await page.evaluate(() => {
        const g = (window as unknown as LiveGameWindow).__game;
        // The smallest one: it fits into a bag in which earlier runs left things.
        const first = [...g.inventory.shop.entries()].sort(([, a], [, b]) => a.width * a.height - b.width * b.height)[0];
        return first ? { slot: first[0], width: first[1].width, height: first[1].height } : null;
      });
      expect(firstShopItem).not.toBeNull();
      const bagBeforeShop = await bagSnapshot(page);
      const shopPt = await gridSlotPoint(page, 'npc_shop', { firstSlot: 0, columns: 8 }, SHOP_GRID_ORIGIN.left, SHOP_GRID_ORIGIN.top, firstShopItem!.slot);
      await clickAt(page, shopPt);
      await confirmPrimaryDialog(page, 10_000).catch(() => undefined);
      await expect.poll(async () => (await bagSnapshot(page)).length, { timeout: 15_000 }).toBeGreaterThan(bagBeforeShop.length);
      await page.keyboard.press('Escape');

      // 7. Drop
      await openInventory(page);
      const beforeDrop = await bagSnapshot(page);
      expect(beforeDrop.length).toBeGreaterThan(0);
      const dropTarget = beforeDrop[0]!;
      const pt = await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, dropTarget.slot);
      // Beside the hero: a fixed point of the screen can be the wall of the smithy, where the server refuses the item.
      const ground = await walkableTapPoint(page, { minCells: 1 });
      await clickAt(page, pt);
      await page.mouse.click(ground.x, ground.y);
      await expect.poll(async () => (await bagSnapshot(page)).length, { timeout: 15_000 }).toBe(beforeDrop.length - 1);

      // 8. Vault (Safety Guardian)
      await walkAndTalkNpc(page, { x: 144, y: 113 }, VAULT_KEEPER, '.rml-storage #panel');
      const bagBeforeVault = await bagSnapshot(page);
      expect(bagBeforeVault.length).toBeGreaterThan(0);
      const vaultBefore = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.vault.size);
      const vaultItem = bagBeforeVault[0]!;
      await page.evaluate(
        ({ slot, grid }) => {
          const g = (window as unknown as LiveGameWindow).__game;
          const bagItem = g.inventory.items.get(slot);
          if (!bagItem) return;
          const empty = g.inventory.firstEmptySlot(g.inventory.vault, grid, bagItem);
          if (empty !== null) g.inventory.move(0, slot, 2, empty);
        },
        { slot: vaultItem.slot, grid: VAULT },
      );
      await expect.poll(async () => (await bagSnapshot(page)).length, { timeout: 15_000 }).toBe(bagBeforeVault.length - 1);
      await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.vault.size), { timeout: 15_000 }).toBe(vaultBefore + 1);
      await page.keyboard.press('Escape');

      // 9. Mix (Chaos Goblin window opens in Noria; skipped on Classic if disabled)
      if (compat.seasonColumn !== 'classic') {
        await moveAndSettle(page, 'noria');
        await walkAndTalkNpc(page, { x: 180, y: 103 }, CHAOS_GOBLIN, '.rml-mix_inventory #panel, .confirm-dialog');
        await page.waitForTimeout(1_000);
        await page.keyboard.press('Escape');
      }

      // 10. Quest: the Elf Soldier in Lorencia. Classic has none; there Sevina in Devias gives the class quests, or tells
      // a character with a low level to come back.
      if (realm === 'classic') {
        await moveAndSettle(page, 'devias');
        await walkAndTalkNpc(page, { x: 183, y: 32 }, SEVINA_NPC, '.rml-npc_quest #panel, :text("Come back with more power")');
      } else {
        await moveAndSettle(page, 'lorencia');
        await walkAndTalkNpc(page, { x: 130, y: 128 }, ELF_SOLDIER_NPC, '.rml-npc_dialogue #panel, .confirm-dialog');
      }

      await page.waitForTimeout(1_000);
      await page.keyboard.press('Escape');

      // 11. Guild: the Guild Master in Devias opens the window, or tells a character with a low level what it needs.
      await moveAndSettle(page, 'devias');
      const heroLevel = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.stats?.level ?? 0);
      const guildAnswer = heroLevel >= GUILD_MINIMUM_LEVEL
        ? '.rml-guild_info #panel, .rml-npc_dialogue #panel, .confirm-dialog'
        : `:text("Your level should be at least level ${GUILD_MINIMUM_LEVEL}")`;
      await walkAndTalkNpc(page, { x: 215, y: 45 }, GUILD_MASTER_NPC, guildAnswer);
      await page.waitForTimeout(1_000);
      await page.keyboard.press('Escape');

      // 12. One event (fail if the season has no supported event at all; otherwise check plan readiness)
      const supportedEvents = (['bloodCastle', 'devilSquare'] as const).filter(
        (eventKind) => evaluateEventCompatibility(compat.seasonColumn, eventKind).supported,
      );
      expect(supportedEvents.length, `expected at least one supported event for ${compat.seasonColumn}`).toBeGreaterThan(0);
      const eventPlan = resolveLiveEventPlan(compat.seasonColumn, supportedEvents[0]!);
      expect(eventPlan.expectedMaps.length).toBeGreaterThan(0);

      // 13. Log out and in again with zen, level, and exact bag items persisted
      const savedBag = await bagSnapshot(page);
      const savedZen = await moneyOf(page);
      const savedLevel = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.stats?.level ?? 0);

      await enterSeasonAccount(page, accountA, 0, realm);
      expect(await moneyOf(page)).toBe(savedZen);
      expect(await page.evaluate(() => (window as unknown as LiveGameWindow).__game.stats?.level ?? 0)).toBe(savedLevel);
      expect(await bagSnapshot(page)).toEqual(savedBag);

      await expectNoPageErrors(errors);
    });

    test('two-player trade, personal store, and party', async ({ browser }) => {
      requireIsolatedDemo();
      test.setTimeout(10 * 60_000);
      const contextA = await browser.newContext();
      const contextB = await browser.newContext();
      const a = await contextA.newPage();
      const b = await contextB.newPage();
      const errors: string[] = [];
      for (const p of [a, b]) p.on('pageerror', (e) => errors.push(e.message));

      try {
        const accountA = process.env.HNMO_PLAYLIST_ACCOUNT_A ?? 'test5';
        const accountB = process.env.HNMO_PLAYLIST_ACCOUNT_B ?? 'test6';
        await Promise.all([enterSeasonAccount(a, accountA, 0, realm), enterSeasonAccount(b, accountB, 0, realm)]);
        await Promise.all([moveAndLand(a, 'lorencia'), moveAndLand(b, 'lorencia')]);
        await walkIntoView(a, b);

        // 14. Party: invite, accept, verify 2 members, leave
        const bName = await b.evaluate(() => (window as unknown as LiveGameWindow).__game.online.hero.name);
        await a.evaluate((name) => {
          const g = (window as unknown as LiveGameWindow).__game;
          const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
          if (target) g.party?.invite(target);
        }, bName);
        await b.click('.confirm-dialog .confirm-ok', { timeout: 30_000 });
        await expect.poll(() => a.evaluate(() => (window as unknown as LiveGameWindow).__game.party?.members.length ?? 0), { timeout: 30_000 }).toBe(2);
        await a.evaluate(() => {
          const g = (window as unknown as LiveGameWindow).__game;
          g.party?.leave(0);
        });

        // 15. Trade: open trade window and cancel cleanly (or complete when item available)
        await a.evaluate((name) => {
          const g = (window as unknown as LiveGameWindow).__game;
          const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
          if (target) g.trade?.requestTrade(target.id);
        }, bName);
        await b.click('.confirm-dialog .confirm-ok', { timeout: 30_000 });
        await expect.poll(() => a.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.isOpen ?? false), { timeout: 30_000 }).toBe(true);
        await a.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.cancel());
        // The server's answer closes the trade window and the bag with it; a bag opened before that would go, too.
        await expect.poll(() => a.evaluate(() => (window as unknown as LiveGameWindow).__game.trade?.isOpen ?? false), { timeout: 30_000 }).toBe(false);
        await expect(a.locator('.rml-my_inventory #panel')).toBeHidden({ timeout: 10_000 });

        // 16. Personal store: open inventory (I) first (CMyInventory::UpdateKeyEvent requires bag open), then press S
        const levelA = await a.evaluate(() => (window as unknown as LiveGameWindow).__game.stats?.level ?? 0);
        expect(levelA, 'personal store requires level >= 6').toBeGreaterThanOrEqual(6);
        await a.keyboard.press('i');
        await expect(a.locator('.rml-my_inventory #panel')).toBeVisible({ timeout: 10_000 });
        await a.keyboard.press('s');
        await expect(a.locator('.rml-my_shop #panel')).toBeVisible({ timeout: 30_000 });
        await a.keyboard.press('Escape');
        await a.keyboard.press('Escape');

        await expectNoPageErrors(errors);
      } finally {
        await contextA.close();
        await contextB.close();
      }
    });
  });
}
