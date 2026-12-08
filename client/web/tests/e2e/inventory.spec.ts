// The inventory and vault work like the desktop client's: the server's items are shown, items
// move and equip by clicking, the vault keeper opens the vault, items go into the vault and back.
import { test, expect } from '@playwright/test';
import {
  BAG, BAG_GRID_ORIGIN, HELM_SLOT_CENTRE, VAULT, VAULT_GRID_ORIGIN,
  bagSlots, clickAt, dismissOnboarding, enterWorld, expectNoPageErrors, gridSlotPoint, moveAndLand, openInventory, panelPoint, type GameView,
} from './helpers.js';

type Win = Window & { __game: GameView };

test('logs in, enters the world and shows the inventory from the server', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test1');
  const hero = await page.evaluate(() => (window as unknown as Win).__game.hero.name);
  expect(hero.length).toBeGreaterThan(0);
  await openInventory(page);
  const state = await page.evaluate(() => {
    const inventory = (window as unknown as Win).__game.inventory;
    return { items: inventory.items.size, money: inventory.money };
  });
  expect(state.items).toBeGreaterThan(0);
  await expect(page.locator('.rml-my_inventory #panel')).toBeVisible();
  await expectNoPageErrors(errors);
});

test('moves an item inside the bag by clicking it and clicking a free place', async ({ page }) => {
  await enterWorld(page, 'test2');
  await openInventory(page);
  const before = await bagSlots(page);
  const from = before.find((slot) => slot >= BAG.firstSlot);
  test.skip(from === undefined, 'this account has nothing in its bag');
  const plan = await page.evaluate(([slot, bag]) => {
    const inventory = (window as unknown as Win).__game.inventory;
    const item = inventory.items.get(slot)!;
    for (let s = bag.firstSlot + bag.columns * bag.rows - 1; s >= bag.firstSlot; s--) {
      if (s !== slot && inventory.fits(inventory.items, bag, s, item, slot)) return { to: s, width: item.width, height: item.height };
    }
    return null;
  }, [from!, BAG] as const);
  test.skip(!plan, 'no free place in the bag');
  await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, from!));
  await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, plan!.to, plan!));
  await expect.poll(() => bagSlots(page)).toContain(plan!.to);
  expect(await bagSlots(page)).not.toContain(from);
});

// A level 400 character, so the server lets it wear the helm again (it refuses items whose
// requirements the character doesn't meet, as test0-9's starting gear can be).
test('takes the helm off into the bag and puts it back on; the character changes with it', async ({ page }) => {
  await enterWorld(page, 'test400');
  await openInventory(page);
  const hasHelm = (await bagSlots(page)).includes(2);
  test.skip(!hasHelm, 'this character wears no helm');
  const heroBefore = await page.evaluate(() => (window as unknown as Win).__game.hero.group.uuid);
  const free = await page.evaluate((bag) => {
    const inventory = (window as unknown as Win).__game.inventory;
    const helm = inventory.items.get(2)!;
    for (let s = bag.firstSlot; s < bag.firstSlot + bag.columns * bag.rows; s++) if (inventory.fits(inventory.items, bag, s, helm, null)) return { slot: s, width: helm.width, height: helm.height };
    return null;
  }, BAG);
  test.skip(!free, 'no room in the bag for the helm');
  await clickAt(page, await panelPoint(page, 'my_inventory', HELM_SLOT_CENTRE.x, HELM_SLOT_CENTRE.y));
  await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, free!.slot, free!));
  await expect.poll(() => bagSlots(page)).toContain(free!.slot);
  await expect.poll(() => bagSlots(page)).not.toContain(2);
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.hero.group.uuid)).not.toBe(heroBefore);

  await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, free!.slot));
  await clickAt(page, await panelPoint(page, 'my_inventory', HELM_SLOT_CENTRE.x, HELM_SLOT_CENTRE.y));
  await expect.poll(() => bagSlots(page)).toContain(2);
});

test('the vault keeper opens the vault; an item goes into the vault and comes back', async ({ page }) => {
  await enterWorld(page, 'test300');
  await dismissOnboarding(page);
  // Wait for /move lorencia to complete (ClientReadyAfterMapChange -> EnteredWorld) rather than a blind timeout,
  // so mapChanged() never wipes talkTarget/goal or leaves the server rejecting TalkToNpcRequest in ChangingMap.
  await moveAndLand(page, 'lorencia');

  await page.evaluate(() => {
    const w = window as unknown as {
      __game: GameView & {
        connection: { send(g: string, n: string, f?: Record<string, unknown>): void; dispatch(b: Uint8Array): void };
      };
      __vaultStages: { t0: number; talkCalledAt?: number; talkSentAt?: number; storageRespAt?: number; uiMountedAt?: number; talkAttempts: number };
    };
    const stages: typeof w.__vaultStages = (w.__vaultStages = { t0: performance.now(), talkAttempts: 0 });
    const origSend = w.__game.connection.send.bind(w.__game.connection);
    w.__game.connection.send = (group, name, fields) => {
      if (name === 'TalkToNpcRequest') stages.talkSentAt ??= Math.round(performance.now() - stages.t0);
      return origSend(group, name, fields);
    };
    const origDispatch = w.__game.connection.dispatch.bind(w.__game.connection);
    w.__game.connection.dispatch = (bytes) => {
      if (bytes.length >= 4 && ((bytes[0] === 0xc3 && bytes[2] === 0x30 && bytes[3] === 2) || (bytes[0] === 0xc2 && bytes[3] === 0x31))) {
        stages.storageRespAt ??= Math.round(performance.now() - stages.t0);
      }
      return origDispatch(bytes);
    };
    const mo = new MutationObserver(() => {
      if (document.querySelector('.rml-storage')) {
        stages.uiMountedAt ??= Math.round(performance.now() - stages.t0);
        mo.disconnect();
      }
    });
    mo.observe(document.body, { childList: true, subtree: true });
    if (document.querySelector('.rml-storage')) stages.uiMountedAt ??= Math.round(performance.now() - stages.t0);
  });

  await page.evaluate(() => (window as unknown as Win & { __game: { online: { walkTo(cell: { x: number; y: number }): void } } }).__game.online.walkTo({ x: 144, y: 113 }));
  // Re-issue talkTo cleanly if a walk correction/rollback cleared talkTarget before openWindow === 2 (VAULT) arrived.
  await expect.poll(() => page.evaluate(() => {
    const w = window as unknown as {
      __game: GameView & { online: { hero: { isWalking: boolean }; goal?: unknown; talkTarget?: unknown } };
      __vaultStages: { t0: number; talkCalledAt?: number; talkAttempts: number };
    };
    const game = w.__game;
    if (game.inventory.openWindow === 2) return true;
    const keeper = [...game.online.characters.values()].find((c) => /Safety Guardian/.test(c.name));
    if (keeper && !game.online.hero.isWalking && !game.online.goal && !game.online.talkTarget) {
      w.__vaultStages.talkCalledAt ??= Math.round(performance.now() - w.__vaultStages.t0);
      w.__vaultStages.talkAttempts++;
      game.online.talkTo(keeper);
    }
    return game.inventory.openWindow === 2;
  }), { timeout: 90_000, intervals: [500, 1_000, 1_500] }).toBe(true);

  await page.waitForFunction(() => document.querySelector('.rml-storage'), null, { timeout: 90_000 });
  const stages = await page.evaluate(() => (window as unknown as { __vaultStages: unknown }).__vaultStages);
  console.log('[vault-stages]', JSON.stringify(stages));
  await expect(page.locator('.rml-my_inventory #panel')).toBeVisible();

  // Wait for the seeded vault items packet (c2 0x31) to arrive alongside openWindow === 2.
  await expect.poll(() => page.evaluate(() => (window as unknown as Win).__game.inventory.vault.size), { timeout: 30_000 }).toBeGreaterThan(0);

  const plan = await page.evaluate(([bag, vault]) => {
    const inventory = (window as unknown as Win).__game.inventory;
    const from = [...inventory.items.keys()].filter((s) => s >= bag.firstSlot).sort((a, b) => a - b)[0];
    if (from !== undefined) {
      const item = inventory.items.get(from)!;
      for (let s = 0; s < vault.columns * vault.rows; s++) {
        if (inventory.fits(inventory.vault, vault, s, item, null)) return { mode: 'bagToVault' as const, from, to: s, width: item.width, height: item.height };
      }
    }
    // Seeded vault fallback: move a seeded vault item to the bag and back so this test can never skip itself.
    for (const [vSlot, vItem] of inventory.vault) {
      for (let bSlot = bag.firstSlot; bSlot < bag.firstSlot + bag.columns * bag.rows; bSlot++) {
        if (inventory.fits(inventory.items, bag, bSlot, vItem, null)) return { mode: 'vaultToBag' as const, from: vSlot, to: bSlot, width: vItem.width, height: vItem.height };
      }
    }
    return null;
  }, [BAG, VAULT] as const);
  expect(plan, 'either bag->vault or seeded vault->bag must have an item and free slot').not.toBeNull();
  if (plan!.mode === 'bagToVault') {
    await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, plan!.from));
    await clickAt(page, await gridSlotPoint(page, 'storage', VAULT, VAULT_GRID_ORIGIN.left, VAULT_GRID_ORIGIN.top, plan!.to, plan!));
    await expect.poll(() => page.evaluate((slot) => (window as unknown as Win).__game.inventory.vault.has(slot), plan!.to)).toBe(true);

    // and back into the same bag place
    await clickAt(page, await gridSlotPoint(page, 'storage', VAULT, VAULT_GRID_ORIGIN.left, VAULT_GRID_ORIGIN.top, plan!.to));
    await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, plan!.from, plan!));
    await expect.poll(() => bagSlots(page)).toContain(plan!.from);
  } else {
    await clickAt(page, await gridSlotPoint(page, 'storage', VAULT, VAULT_GRID_ORIGIN.left, VAULT_GRID_ORIGIN.top, plan!.from));
    await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, plan!.to, plan!));
    await expect.poll(() => bagSlots(page)).toContain(plan!.to);

    // and back into the same vault place
    await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN.left, BAG_GRID_ORIGIN.top, plan!.to));
    await clickAt(page, await gridSlotPoint(page, 'storage', VAULT, VAULT_GRID_ORIGIN.left, VAULT_GRID_ORIGIN.top, plan!.from, plan!));
    await expect.poll(() => page.evaluate((slot) => (window as unknown as Win).__game.inventory.vault.has(slot), plan!.from)).toBe(true);
  }
});
