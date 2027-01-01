import { test, expect, type Browser, type Page } from '@playwright/test';
import { expectNoPageErrors, moveAndLand } from '../e2e/helpers.js';
import { computeHpRatio, validateQ1CombatAndShop, validateQ1S9Realm } from '../releaseCheckValidators.mjs';
import { pickServerInStage, STAGE_GROUPS } from '../e2e/serverChoice.js';

interface Fighter { id: number; name?: string; kind: string; monsterNumber?: number | null; dead: boolean; cell: { x: number; y: number } }
interface BagItem { group: number; number: number; width: number; height: number; durability?: number }
interface GameWin {
  __game: {
    online: {
      hero: { cell: { x: number; y: number }; isWalking: boolean };
      characters: Map<number, Fighter>;
      walkTo(cell: { x: number; y: number }): boolean;
      talkTo?(character: unknown): void;
    };
    world?: { flags: Uint8Array } | null;
    combat?: { attack(target: Fighter | undefined): void; cancel?(): void; target?: Fighter | null };
    ground?: {
      drops: Map<number, { id: number; item: unknown | null; cell: { x: number; y: number } }>;
      pickUp(drop: unknown): void;
      pickingUp?: boolean;
    };
    stats?: { life?: number; maxLife?: number; experience?: number };
    inventory?: {
      items?: Map<number, BagItem> | unknown[];
      shop?: Map<number, unknown>;
      sellingSlot?: number | null;
      sell?(slot: number): boolean;
      firstEmptySlot?(
        storage: Map<number, BagItem>,
        grid: { firstSlot: number; columns: number; rows: number },
        item: { width: number; height: number },
      ): number | null;
    };
    cashShop?: {
      coins?: { wCoinC?: number; wCoinP?: number; goblinPoints?: number };
      storageItems?: { name?: string; itemCode?: number }[];
      selectedRow?: number;
      displayPackages?: { seq: number }[];
      script?: {
        zones(): unknown[];
        categoriesOf(zone: unknown): unknown[];
        packagesOf(category: unknown): { seq: number; price: number; salesFlag: number; priceCount: number; productSeqs: unknown[]; itemCode: number; name: string }[];
      };
    };
  };
}

// Seeded S9 test0 starts with 0 WCoinC and 0 GoblinPoints. When an Admin URL is configured, grant
// 500 WCoinC before entering the world so the S9 Cash Shop buy + use flow has an affordable package.
async function grantS9WCoinC(
  browser: Browser,
  adminBase: string,
  adminUser: string,
  adminPass: string,
  account: string,
  amount: number,
): Promise<void> {
  const ctx = await browser.newContext();
  const adminPage = await ctx.newPage();
  try {
    const url = `${adminBase}/accounts/${encodeURIComponent(account)}/cash-shop`;
    await adminPage.goto(url, { waitUntil: 'networkidle' });
    if (new URL(adminPage.url()).pathname.toLowerCase().includes('/login')) {
      if (!adminUser || !adminPass) {
        throw new Error('AdminPanel requires login to grant Q1 WCoinC; set HNMO_Q1_ADMIN_USER/HNMO_ADMIN_USER and PASS.');
      }
      await adminPage.locator('input[autocomplete="username"], input[type="text"]').first().fill(adminUser);
      await adminPage.locator('input[type="password"]').first().fill(adminPass);
      await adminPage.locator('button[type="submit"]').first().click();
      await adminPage.waitForURL((u) => !u.pathname.toLowerCase().includes('/login'), { timeout: 20_000 });
      if (!new URL(adminPage.url()).pathname.toLowerCase().includes('/cash-shop')) {
        await adminPage.goto(url, { waitUntil: 'networkidle' });
      }
    }

    if (new URL(adminPage.url()).pathname.toLowerCase().includes('/login')) {
      throw new Error('AdminPanel login failed when preparing Q1 Cash Shop coins.');
    }

    await adminPage.locator('#coinType').selectOption('WCoinC');
    await adminPage.locator('#amount').fill(String(amount));
    await adminPage.locator('#reason').fill('Q1 S9 Cash Shop check');
    await adminPage.locator('button[type="submit"]').first().click();
    await expect(adminPage.locator('#cash-shop-result.alert-success')).toBeVisible({ timeout: 20_000 });
  } finally {
    await ctx.close();
  }
}

async function readHero(page: Page): Promise<{ hp?: number; maxHp?: number } | null> {
  return page.evaluate(() => {
    const s = (window as unknown as GameWin).__game?.stats;
    return s && typeof s.life === 'number' && typeof s.maxLife === 'number' ? { hp: s.life, maxHp: s.maxLife } : null;
  });
}

async function readInventoryCount(page: Page): Promise<number> {
  return page.evaluate(() => {
    const items = (window as unknown as GameWin).__game?.inventory?.items;
    if (items instanceof Map) return items.size;
    if (Array.isArray(items)) return items.length;
    return 0;
  });
}

async function readBagSpace(page: Page): Promise<{ freeCells: number; has2x2: boolean; hasThinPotion: boolean }> {
  return page.evaluate(() => {
    const inv = (window as unknown as GameWin).__game?.inventory;
    const items = inv?.items;
    if (!(items instanceof Map)) return { freeCells: 0, has2x2: false, hasThinPotion: false };
    const bag = new Array<boolean>(64).fill(false);
    let thickHealing = 0;
    let thinHealing = 0;
    for (const [slot, item] of items.entries()) {
      if (slot < 12 || slot >= 76) continue;
      if (item.group === 14 && [0, 1, 2, 3, 70, 71, 72].includes(item.number)) {
        if ((item.durability ?? 0) >= 10) thickHealing += 1;
        else if ((item.durability ?? 0) <= 3) thinHealing += 1;
      }
      const idx = slot - 12;
      const r0 = Math.floor(idx / 8);
      const c0 = idx % 8;
      const w = item.width ?? 1;
      const h = item.height ?? 1;
      for (let dy = 0; dy < h; dy += 1) {
        for (let dx = 0; dx < w; dx += 1) {
          const r = r0 + dy;
          const c = c0 + dx;
          if (r < 8 && c < 8) bag[r * 8 + c] = true;
        }
      }
    }
    const freeCells = bag.filter((occupied) => !occupied).length;
    const has2x2 = inv?.firstEmptySlot
      ? inv.firstEmptySlot(items, { firstSlot: 12, columns: 8, rows: 8 }, { width: 2, height: 2 }) !== null
      : freeCells >= 12;
    return { freeCells, has2x2, hasThinPotion: thinHealing > 0 && thickHealing >= 1 };
  });
}

async function isHeroInSafeZone(page: Page): Promise<boolean> {
  return page.evaluate(() => {
    const g = (window as unknown as GameWin).__game;
    const cell = g.online.hero.cell;
    const flags = g.world?.flags;
    return Boolean(flags && (flags[cell.y * 256 + cell.x] & 0x01) !== 0 && !g.online.hero.isWalking);
  });
}

// Walk long distances in <=10-cell BFS hops over world.flags so software-WebGL (~4 fps) runs
// never accumulate >5-cell walk packet drift, and works at any level without /move lorencia.
async function walkToCellInShortHops(
  page: Page,
  dest: { x: number; y: number },
  { stopInSafeZone = false, maxHops = 24 }: { stopInSafeZone?: boolean; maxHops?: number } = {},
): Promise<void> {
  await page.evaluate(() => (window as unknown as GameWin).__game.combat?.cancel?.());
  for (let hop = 0; hop < maxHops; hop++) {
    if (stopInSafeZone && await isHeroInSafeZone(page)) return;
    const doneOrMoved = await page.evaluate(({ target, wantSafeZone }) => {
      const g = (window as unknown as GameWin).__game;
      const flags = g.world?.flags;
      const { x: sx, y: sy } = g.online.hero.cell;
      if (!flags) return 'stalled';
      if (!wantSafeZone && Math.hypot(sx - target.x, sy - target.y) <= 2) return 'arrived';
      const SIZE = 256;
      const BLOCKING = 0x04 | 0x08;
      const SAFEZONE = 0x01;
      const destIdx = target.y * SIZE + target.x;
      const startIdx = sy * SIZE + sx;
      const visited = new Uint8Array(SIZE * SIZE);
      const parent = new Int32Array(SIZE * SIZE);
      parent.fill(-1);
      const queue = new Int32Array(SIZE * SIZE);
      let head = 0;
      let tail = 0;
      queue[tail++] = startIdx;
      visited[startIdx] = 1;
      let targetIdx = -1;
      let bestSafeIdx = -1;
      const dirs: readonly [number, number][] = [[-1, -1], [0, -1], [1, -1], [1, 0], [1, 1], [0, 1], [-1, 1], [-1, 0]];
      while (head < tail) {
        const cur = queue[head++];
        if (cur === destIdx) {
          targetIdx = cur;
          break;
        }
        const cx = cur % SIZE;
        const cy = (cur / SIZE) | 0;
        if (wantSafeZone && bestSafeIdx === -1 && cur !== startIdx
          && (flags[cur] & SAFEZONE) !== 0 && (flags[cur] & BLOCKING) === 0) {
          bestSafeIdx = cur;
        }
        for (const [dx, dy] of dirs) {
          const nx = cx + dx;
          const ny = cy + dy;
          if (nx < 0 || ny < 0 || nx >= SIZE || ny >= SIZE) continue;
          const next = ny * SIZE + nx;
          if (visited[next] || (flags[next] & BLOCKING) !== 0) continue;
          visited[next] = 1;
          parent[next] = cur;
          queue[tail++] = next;
        }
      }
      const goalIdx = targetIdx !== -1 ? targetIdx : bestSafeIdx;
      if (goalIdx === -1 || goalIdx === startIdx) return 'stalled';
      const path: { x: number; y: number }[] = [];
      for (let p = goalIdx; p !== -1 && p !== startIdx; p = parent[p]) {
        path.push({ x: p % SIZE, y: (p / SIZE) | 0 });
      }
      path.reverse();
      if (!path.length) return 'stalled';
      const stepGoal = path[Math.min(10, path.length - 1)];
      return g.online.walkTo(stepGoal) ? 'moved' : 'stalled';
    }, { target: dest, wantSafeZone: stopInSafeZone });

    if (doneOrMoved === 'arrived') return;
    if (doneOrMoved === 'moved') {
      await expect.poll(
        () => page.evaluate(() => (window as unknown as GameWin).__game.online.hero.isWalking),
        { timeout: 30_000 },
      ).toBe(false);
    }
  }
}

// Seeded test0 starts with 35 bag cells occupied (slots 12..46) plus 4 fragmented pets (59, 60, 62, 70),
// and repeated runs leave dropped gear in rows 5..7. If contiguous 2x2 drop room runs low or a nearly-empty
// healing stack (durability <= 2) would vanish when pressing Q, sell surplus items / thin stacks to Hanzo
// the Blacksmith (Lorencia safe zone) so drops fit and Q recovery keeps inventory slot count monotonic.
async function ensureBagSpaceViaTownMerchant(page: Page): Promise<void> {
  const initial = await readBagSpace(page);
  if (initial.freeCells >= 16 && initial.has2x2 && !initial.hasThinPotion) return;

  const HANZO_NUMBER = 251;
  await walkToCellInShortHops(page, { x: 118, y: 140 });

  const findHanzoId = () => page.evaluate(
    (num) => [...(window as unknown as GameWin).__game.online.characters.values()].find((c) => c.monsterNumber === num)?.id ?? null,
    HANZO_NUMBER,
  );
  await expect.poll(findHanzoId, { timeout: 60_000 }).not.toBeNull();
  const hanzoId = (await findHanzoId())!;
  await page.evaluate((id) => {
    const g = (window as unknown as GameWin).__game;
    g.online.talkTo?.(g.online.characters.get(id));
  }, hanzoId);

  const npcShop = page.locator('.rml-npc_shop #panel');
  await expect(npcShop).toBeVisible({ timeout: 60_000 });
  await expect.poll(
    () => page.evaluate(() => (window as unknown as GameWin).__game?.inventory?.shop?.size ?? 0),
    { timeout: 30_000 },
  ).toBeGreaterThan(0);

  const sellCandidates = await page.evaluate(() => {
    const items = (window as unknown as GameWin).__game?.inventory?.items;
    if (!(items instanceof Map)) return [] as number[];
    const isHealing = (it: BagItem) => it.group === 14 && [0, 1, 2, 3, 70, 71, 72].includes(it.number);
    const isMana = (it: BagItem) => it.group === 14 && [4, 5, 6].includes(it.number);
    const thickHealingCount = [...items.entries()]
      .filter(([slot, it]) => slot >= 12 && isHealing(it) && (it.durability ?? 0) >= 10)
      .length;
    const tier0ThinPotions: number[] = [];
    const tier1: number[] = [];
    const tier2: number[] = [];
    const tier3: number[] = [];
    for (const [slot, item] of items.entries()) {
      if (slot < 12) continue;
      if (isHealing(item)) {
        if (thickHealingCount >= 1 && (item.durability ?? 0) <= 3) {
          tier0ThinPotions.push(slot);
        }
        continue;
      }
      if (isMana(item)) continue;
      if (item.group >= 0 && item.group <= 11) {
        tier1.push(slot);
      } else if (slot >= 47) {
        tier2.push(slot);
      } else if ((item.group === 14 && [13, 14, 16, 22].includes(item.number)) || (item.group === 12 && item.number === 15)) {
        tier3.push(slot);
      }
    }
    return [...tier0ThinPotions, ...tier1, ...tier2, ...tier3];
  });

  for (const slot of sellCandidates) {
    const space = await readBagSpace(page);
    if (space.freeCells >= 16 && space.has2x2 && !space.hasThinPotion) break;
    const sent = await page.evaluate((s) => (window as unknown as GameWin).__game?.inventory?.sell?.(s) ?? false, slot);
    if (!sent) continue;
    await expect.poll(
      () => page.evaluate(() => (window as unknown as GameWin).__game?.inventory?.sellingSlot ?? null),
      { timeout: 10_000 },
    ).toBeNull();
  }

  await page.keyboard.press('Escape');
  await expect(npcShop).toHaveCount(0, { timeout: 15_000 });
  if (await page.locator('.rml-my_inventory #panel').isVisible().catch(() => false)) {
    await page.keyboard.press('Escape');
    await expect(page.locator('.rml-my_inventory #panel')).toHaveCount(0, { timeout: 15_000 });
  }
}

test('Q1: S9 character enters world, kills monster, picks up drop, buys from S9 shop, and HP orb drops and recovers', async ({ browser, page }) => {
  test.setTimeout(7 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));
  let killedCount = 0;
  page.on('websocket', (socket) => socket.on('framereceived', (frame) => {
    if (typeof frame.payload !== 'string' && frame.payload[0] === 0xc1 && frame.payload[2] === 0x17 && frame.payload[7] === 0x02 && frame.payload[8] === 0x00) {
      killedCount += 1;
    }
  }));

  const seasonsRes = await page.request.get('/data/seasons.json');
  expect(seasonsRes.ok()).toBe(true);
  const seasons = (await seasonsRes.json()) as { realms?: { s9?: { state?: string } } };
  validateQ1S9Realm(seasons, 's9');

  // Login via devlogin and select the Season 9 server group explicitly.
  const account = process.env.HNMO_Q1_ACCOUNT ?? process.env.ACCOUNT ?? 'test0';
  const adminBase = (process.env.HNMO_Q1_ADMIN_URL ?? process.env.HNMO_ADMIN_URL ?? '').trim().replace(/\/+$/, '');
  if (adminBase) {
    const adminUser = (process.env.HNMO_Q1_ADMIN_USER ?? process.env.HNMO_ADMIN_USER ?? '').trim();
    const adminPass = (process.env.HNMO_Q1_ADMIN_PASS ?? process.env.HNMO_ADMIN_PASS ?? '').trim();
    await grantS9WCoinC(browser, adminBase, adminUser, adminPass, account, 500);
  }
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', account);
  await page.fill('#password', account);
  await page.click('button.primary');

  await page.waitForSelector(`${STAGE_GROUPS}, #characters .choice`, { timeout: 120_000 });
  // A Season 9 server on its own says no season: its only world is the one to open.
  const only = (await page.locator(STAGE_GROUPS).count()) <= 1;
  await pickServerInStage(page, { season: only ? undefined : 's9' });
  await page.waitForSelector('#characters .choice', { timeout: 60_000 });

  const cards = page.locator('#characters .choice[data-slot]');
  if ((await cards.count()) === 0) {
    await page.locator('#characters .choice', { hasText: 'Create a character' }).click();
    await page.fill('#newName', `Q1S9${Date.now().toString().slice(-5)}`);
    await page.selectOption('#newClass', '1').catch(() => undefined);
    await page.click('#createIt');
    await expect(cards.first()).toBeVisible({ timeout: 30_000 });
  }
  await cards.first().click();
  const connectBtn = page.getByRole('button', { name: 'Connect' });
  if (await connectBtn.isVisible().catch(() => false) && await connectBtn.isEnabled().catch(() => false)) {
    await connectBtn.click();
  }
  await page.waitForFunction(() => Boolean((window as unknown as { __viewerReady?: boolean }).__viewerReady), null, { timeout: 180_000 });

  const alreadyInLorencia = await page.locator('text=/Lorencia \\(/').first().isVisible().catch(() => false);
  if (!alreadyInLorencia) {
    await moveAndLand(page, 'lorencia');
  }
  await expect.poll(async () => (await readHero(page))?.hp ?? 0, { timeout: 30_000 }).toBeGreaterThan(0);
  const initialHpRatio = computeHpRatio(await readHero(page));
  expect(initialHpRatio).toBeGreaterThan(0);

  await ensureBagSpaceViaTownMerchant(page);
  const inventoryBeforeDrop = await readInventoryCount(page);

  const expBefore = await page.evaluate(() => (window as unknown as GameWin).__game?.stats?.experience ?? 0);

  // Walk just outside Lorencia north gate to the spiders' hunting area (level-1 safe).
  const walkToSpiders = async () => {
    for (const goal of [{ x: 140, y: 108 }, { x: 145, y: 98 }, { x: 155, y: 88 }]) {
      await page.evaluate((cell) => (window as unknown as GameWin).__game.online.walkTo(cell), goal);
      await expect.poll(
        () => page.evaluate(() => (window as unknown as GameWin).__game.online.hero.isWalking),
        { timeout: 60_000 },
      ).toBe(false);
      const hasSpider = await page.evaluate(() => [...(window as unknown as GameWin).__game.online.characters.values()].some((c) => c.kind === 'monster' && !c.dead && /spider/i.test(c.name ?? '')));
      if (hasSpider) break;
    }
  };
  await walkToSpiders();

  const MAX_COMBAT_SWINGS = 90;
  const attemptedDrops = new Set<number>();
  let minHpRatio = initialHpRatio;
  let swings = 0;
  let emergencyHeals = 0;
  let escalatedToStrongerMobs = false;
  const strongerMobSpot = [{ x: 162, y: 78 }, { x: 175, y: 68 }, { x: 185, y: 85 }, { x: 165, y: 55 }];
  const deadline = Date.now() + 180_000;
  while (Date.now() < deadline && swings < MAX_COMBAT_SWINGS) {
    const ratio = computeHpRatio(await readHero(page));
    if (ratio < minHpRatio) minHpRatio = ratio;
    if (ratio > 0 && ratio < 0.45 && emergencyHeals < 1) {
      emergencyHeals += 1;
      await page.keyboard.press('q');
    }

    // If the hero died and respawned in town safe zone, walk back north to spiders.
    const inTown = await page.evaluate(() => {
      const c = (window as unknown as GameWin).__game.online.hero.cell;
      return c.x >= 115 && c.x <= 148 && c.y >= 110 && c.y <= 150;
    });
    if (inTown) {
      escalatedToStrongerMobs = false;
      await walkToSpiders();
    }

    // Pick up the closest un-attempted non-Zen drop, waiting for walk + server ack before fighting again.
    const dropId = await page.evaluate((tried) => {
      const g = (window as unknown as GameWin).__game;
      const h = g.online.hero.cell;
      const triedSet = new Set(tried);
      const candidates = [...(g.ground?.drops.values() ?? [])]
        .filter((d) => d.item !== null && !triedSet.has(d.id))
        .sort((a, b) => Math.hypot(a.cell.x - h.x, a.cell.y - h.y) - Math.hypot(b.cell.x - h.x, b.cell.y - h.y));
      const drop = candidates[0];
      if (!drop) return null;
      g.combat?.cancel?.();
      g.ground!.pickUp(drop);
      return drop.id;
    }, [...attemptedDrops]);
    if (dropId !== null) {
      attemptedDrops.add(dropId);
      const countBeforePick = await readInventoryCount(page);
      await expect.poll(
        () => page.evaluate(() => {
          const g = (window as unknown as GameWin).__game;
          return !g.online.hero.isWalking && !(g.ground?.pickingUp ?? false);
        }),
        { timeout: 10_000 },
      ).toBe(true);
      await expect.poll(
        async () => (await readInventoryCount(page)) > countBeforePick
          || (await page.evaluate((id) => !(window as unknown as GameWin).__game.ground?.drops.has(id), dropId)),
        { timeout: 5_000 },
      ).toBe(true).catch(() => undefined);
    }

    const expNow = await page.evaluate(() => (window as unknown as GameWin).__game?.stats?.experience ?? 0);
    const effectiveKills = Math.max(killedCount, expNow > expBefore ? 1 : 0);
    const invNow = await readInventoryCount(page);
    if (effectiveKills >= 1 && invNow > inventoryBeforeDrop && minHpRatio < initialHpRatio) {
      break;
    }

    // Once a kill and drop are recorded, if weak spiders keep missing (0 damage), move deeper
    // north/east in Lorencia toward stronger monsters (Hound/Bull Fighter/Lich/Giant) and stand
    // within melee range across swings so at least one hit lands before HP recovery.
    if (effectiveKills >= 1 && invNow > inventoryBeforeDrop && minHpRatio >= initialHpRatio && !escalatedToStrongerMobs) {
      escalatedToStrongerMobs = true;
      for (const goal of strongerMobSpot) {
        await page.evaluate((cell) => (window as unknown as GameWin).__game.online.walkTo(cell), goal);
        await expect.poll(
          () => page.evaluate(() => (window as unknown as GameWin).__game.online.hero.isWalking),
          { timeout: 60_000 },
        ).toBe(false);
        const hasStronger = await page.evaluate(() =>
          [...(window as unknown as GameWin).__game.online.characters.values()].some(
            (c) => c.kind === 'monster' && !c.dead && /giant|lich|skeleton|hound|bull/i.test(c.name ?? ''),
          ),
        );
        if (hasStronger) break;
      }
    }

    swings += 1;
    const preferStronger = effectiveKills >= 1 && invNow > inventoryBeforeDrop && minHpRatio >= initialHpRatio;
    await page.evaluate(({ preferStronger, allowSwing }) => {
      const g = (window as unknown as GameWin).__game;
      if (g.ground?.pickingUp) return;
      const o = g.online;
      const current = g.combat?.target;
      const h = o.hero.cell;
      const allMobs = [...o.characters.values()].filter((c) => c.kind === 'monster' && !c.dead);
      if (preferStronger) {
        const strong = allMobs
          .filter((c) => /giant|lich|skeleton|hound|bull/i.test(c.name ?? ''))
          .sort((a, b) => Math.hypot(a.cell.x - h.x, a.cell.y - h.y) - Math.hypot(b.cell.x - h.x, b.cell.y - h.y));
        const target = strong[0] ?? allMobs[0];
        if (target) {
          // Walk into aggro/melee range and let stronger monsters swing between strikes.
          const dist = Math.hypot(target.cell.x - h.x, target.cell.y - h.y);
          if (dist > 2) {
            o.walkTo(target.cell);
          } else if (allowSwing) {
            g.combat?.attack(target);
          }
        }
        return;
      }
      if (current && !current.dead && o.characters.has(current.id)) return;
      const starterMobs = allMobs.filter((c) => /spider|budge/i.test(c.name ?? ''));
      starterMobs.sort((a, b) => {
        const aSpider = /spider/i.test(a.name ?? '') ? 0 : 1;
        const bSpider = /spider/i.test(b.name ?? '') ? 0 : 1;
        if (aSpider !== bSpider) return aSpider - bSpider;
        return Math.hypot(a.cell.x - h.x, a.cell.y - h.y) - Math.hypot(b.cell.x - h.x, b.cell.y - h.y);
      });
      allMobs.sort((a, b) => Math.hypot(a.cell.x - h.x, a.cell.y - h.y) - Math.hypot(b.cell.x - h.x, b.cell.y - h.y));
      const fallbackTarget = starterMobs[0] ?? allMobs[0];
      if (fallbackTarget) {
        g.combat?.attack(fallbackTarget);
      }
    }, { preferStronger, allowSwing: swings % 3 === 0 });
    await page.waitForTimeout(1_000);
  }

  const finalRatio = computeHpRatio(await readHero(page));
  if (finalRatio < minHpRatio) minHpRatio = finalRatio;
  if (minHpRatio >= initialHpRatio) {
    throw new Error(
      `Expected combat damage before HP recovery after ${swings} swings on ${account}, ` +
      `but monsters dealt 0 damage (minHpRatio=${minHpRatio}, initialHpRatio=${initialHpRatio}).`,
    );
  }
  const invAfterCombat = await readInventoryCount(page);
  if (invAfterCombat <= inventoryBeforeDrop) {
    throw new Error(
      `Expected drop pickup to increase inventory after ${swings} swings (${attemptedDrops.size} drop(s) tried, ` +
      `inventoryBeforeDrop=${inventoryBeforeDrop}, invAfterCombat=${invAfterCombat}).`,
    );
  }

  const expAfter = await page.evaluate(() => (window as unknown as GameWin).__game?.stats?.experience ?? 0);
  if (expAfter > expBefore && killedCount === 0) {
    killedCount = 1;
  }

  const inventoryAfterDrop = await readInventoryCount(page);
  // Recover HP using starter Small Healing Potion (Q) or natural regeneration.
  await page.keyboard.press('q');
  await expect.poll(async () => computeHpRatio(await readHero(page)), { timeout: 20_000 }).toBeGreaterThan(minHpRatio);
  const recoveredHpRatio = computeHpRatio(await readHero(page));

  // Return to Lorencia safe zone in short hops before opening Cash Shop (X).
  // Avoid /move lorencia because starter characters under level 10 cannot warp.
  await walkToCellInShortHops(page, { x: 140, y: 125 }, { stopInSafeZone: true });
  await expect.poll(() => isHeroInSafeZone(page), { timeout: 15_000 }).toBe(true);
  const guide = page.locator('.rml-hnmo_onboarding .ob-close');
  if (await guide.isVisible().catch(() => false)) {
    await guide.click();
  }

  // Open Cash Shop (X), wait for wallet points, and buy one affordable inventory-transferable item.
  await page.keyboard.press('x');
  const shop = page.locator('.rml-in_game_shop #panel').first();
  await expect(shop).toBeVisible({ timeout: 30_000 });
  await expect.poll(async () => {
    return page.evaluate(() => {
      const c = (window as unknown as GameWin).__game?.cashShop?.coins;
      return (c?.wCoinC ?? 0) + (c?.wCoinP ?? 0) + (c?.goblinPoints ?? 0);
    });
  }, { timeout: 15_000 }).toBeGreaterThan(0);
  const currencyBeforeShop = await page.evaluate(() => {
    const c = (window as unknown as GameWin).__game?.cashShop?.coins;
    return (c?.wCoinC ?? 0) + (c?.wCoinP ?? 0) + (c?.goblinPoints ?? 0);
  });
  type ShopTarget = { zone: number; category: number; index: number; seq: number; price: number; itemCode: number };
  const target = await page.evaluate((): ShopTarget | null => {
    const cs = (window as unknown as GameWin).__game?.cashShop;
    const script = cs?.script;
    const coins = cs?.coins;
    if (!script || !coins) return null;
    const zoneBudgets = [coins.wCoinC ?? 0, coins.wCoinP ?? 0, coins.goblinPoints ?? 0];
    let affordableInv: ShopTarget | null = null;
    let affordableAny: ShopTarget | null = null;
    script.zones().forEach((zoneObj, z) => {
      const budget = zoneBudgets[z] ?? 0;
      script.categoriesOf(zoneObj).forEach((cat, c) => {
        script.packagesOf(cat).forEach((pack, index) => {
          if (pack.price <= 0 || pack.salesFlag !== 182 || pack.priceCount !== 1 || pack.productSeqs.length !== 1) return;
          if (pack.price > budget) return;
          const itemGroup = pack.itemCode >> 9;
          const toInventory = (itemGroup === 13 || itemGroup === 14)
            && !/seal|scroll|aura|charm|horseshoe|statue|card|ticket|back|certificate|fruit/i.test(pack.name);
          const candidate: ShopTarget = { zone: z, category: c, index, seq: pack.seq, price: pack.price, itemCode: pack.itemCode };
          if (toInventory && (!affordableInv || pack.price < affordableInv.price)) {
            affordableInv = candidate;
          }
          if (!affordableAny || pack.price < affordableAny.price) {
            affordableAny = candidate;
          }
        });
      });
    });
    return affordableInv ?? affordableAny;
  });
  expect(
    target,
    `Account ${account} has no affordable Cash Shop package (configure HNMO_Q1_ADMIN_URL/USER/PASS or seed WCoinC).`,
  ).not.toBeNull();

  if (target!.zone > 0) {
    await shop.locator('.igs-zone').nth(target!.zone).click();
  }
  await shop.locator('.igs-category').nth(target!.category).click();
  for (let i = 0; i < Math.floor(target!.index / 9); i += 1) {
    await shop.locator('#igs_page_next').click();
  }
  const storageBeforeBuy = await page.evaluate(() => (window as unknown as GameWin).__game?.cashShop?.storageItems?.length ?? 0);
  await shop.locator('.igs-buy').nth(target!.index % 9).click();
  const buyDlg = page.locator('.rml-igs_buy_package #panel');
  await expect(buyDlg).toBeVisible({ timeout: 30_000 });
  await buyDlg.locator('.igs-btn').first().click();
  await expect(page.locator('.igs-confirm .confirm-ok')).toBeVisible({ timeout: 15_000 });
  await page.locator('.igs-confirm .confirm-ok').click();

  await expect(page.locator('.message-dialog .confirm-ok')).toBeVisible({ timeout: 30_000 });
  expect(await page.locator('.message-dialog .message-title').textContent()).toBe('Purchase Completed');
  await page.locator('.message-dialog .confirm-ok').click();

  await expect.poll(async () => {
    return page.evaluate(() => (window as unknown as GameWin).__game?.cashShop?.storageItems?.length ?? 0);
  }, { timeout: 30_000 }).toBeGreaterThan(storageBeforeBuy);

  const currencyAfterShop = await page.evaluate(() => {
    const c = (window as unknown as GameWin).__game?.cashShop?.coins;
    return (c?.wCoinC ?? 0) + (c?.wCoinP ?? 0) + (c?.goblinPoints ?? 0);
  });

  // Use the purchased storage item: 1:1 desktop MU parity shows two sequential confirmation dialogs
  // (ShowIGSStorageItemInfoDialog -> ShowIGSUseItemConfirmDialog) before sending CashShopStorageItemConsumeRequest.
  const storageIndex = await page.evaluate((code) => {
    const items = (window as unknown as GameWin).__game?.cashShop?.storageItems ?? [];
    const matched = items.findIndex((i) => i.itemCode === code);
    return matched >= 0 ? matched : 0;
  }, target!.itemCode);
  await shop.locator('.igs-row').nth(storageIndex).click();
  await expect.poll(() => page.evaluate(() => (window as unknown as GameWin).__game?.cashShop?.selectedRow ?? -1)).toBe(storageIndex);
  await shop.locator('#igs_use').click();

  await expect(page.locator('.igs-confirm .confirm-ok')).toBeVisible({ timeout: 15_000 });
  await page.locator('.igs-confirm .confirm-ok').click();
  await expect(page.locator('.igs-confirm .confirm-ok')).toBeVisible({ timeout: 15_000 });
  await page.locator('.igs-confirm .confirm-ok').click();
  await expect(page.locator('.message-dialog .confirm-ok')).toBeVisible({ timeout: 30_000 });
  expect(await page.locator('.message-dialog .message-title').textContent()).toBe('Item Used');
  await page.locator('.message-dialog .confirm-ok').click();

  await expect.poll(() => readInventoryCount(page), { timeout: 30_000 }).toBeGreaterThan(inventoryAfterDrop);
  const inventoryAfterShop = await readInventoryCount(page);
  await page.keyboard.press('Escape');

  const q1Metrics = {
    killedCount,
    inventoryBeforeDrop,
    inventoryAfterDrop,
    currencyBeforeShop,
    currencyAfterShop,
    inventoryAfterShop,
    initialHpRatio,
    minHpRatio,
    recoveredHpRatio,
  };
  console.log('Q1 metrics:', JSON.stringify(q1Metrics));
  validateQ1CombatAndShop(q1Metrics);

  await expectNoPageErrors(errors);
});
