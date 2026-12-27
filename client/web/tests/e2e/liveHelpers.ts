// Strict TypeScript helpers for real-server Playwright E2E QA suites.
// Uses only genuine client/server interactions — zero synthetic packet byte injection.

import { expect, type Browser, type Page } from '@playwright/test';
import { BAG, dismissOnboarding, moveAndLand, openInventory } from './helpers.js';
import { openAdmin, saveAdmin, withAdminPage } from './server-config-fixture.js';

export type SeasonColumn = 's6' | 's9' | 'arena' | 'classic';
export type LiveEventKey = 'bloodCastle' | 'devilSquare' | 'chaosCastle' | 'illusionTemple';

export interface LiveCell {
  x: number;
  y: number;
}

export interface LiveItem {
  group: number;
  number: number;
  level: number;
  durability: number;
  width: number;
  height: number;
}

export interface LiveCharacter {
  id: number;
  name: string;
  kind: string;
  monsterNumber: number | null;
  dead: boolean;
  isWalking: boolean;
  isPlayingOnce: boolean;
  healthStatus: number;
  oneShot: { action: number } | null;
  cell: LiveCell;
  position: { x: number; y: number; distanceTo(other: unknown): number };
  group: { uuid: string };
}

export interface LiveDrop {
  id: number;
  cell: LiveCell;
  item: LiveItem | null;
  zen: number;
  label: { textContent: string | null };
}

export interface LiveStats {
  level: number;
  experience: number;
  nextExperience: number;
  levelUpPoints: number;
  strength: number;
  agility: number;
  vitality: number;
  energy: number;
  leadership: number;
  life: number;
  maxLife: number;
  mana: number;
  maxMana: number;
  money?: number;
}

export interface LiveTradeState {
  isOpen: boolean;
  requestTrade(playerId: number): void;
  setGold(amount: number): void;
  pressOk(): void;
  cancel(): void;
  view: {
    myGold: number;
    partnerGold: number;
    myConfirmed: boolean;
    partnerConfirmed: boolean;
    partnerName: string;
    waitUntil: number;
    partner: Map<number, LiveItem>;
  };
}

export interface LiveCashPackage {
  seq: number;
  displaySeq: number;
  name: string;
  price: number;
  salesFlag: number;
  priceCount: number;
  productSeqs: readonly number[];
  itemCode: number;
}

export interface LiveCashStorageItem {
  storageSeq: number;
  storageItemSeq: number;
  itemCode: number;
}

export interface LiveTempleState {
  shown: boolean;
  state: number;
  time: number;
  carrier: number;
  allied: number;
  illusion: number;
  myTeam: number;
  skillPoints: number;
  skill: number;
  result: {
    allied: number;
    illusion: number;
    winState: number;
    players: readonly { name: string; team: number; experience: number }[];
  } | null;
}

export interface LiveMatchResultLine {
  role: string;
  cells: readonly { text: string }[];
}

export interface LiveMatchResult {
  kind: 'blood-castle-result' | 'chaos-castle-result' | 'devil-square-rank';
  lines: readonly LiveMatchResultLine[];
}

export interface LiveGameState {
  mapNumber: number | null;
  hero: LiveCharacter | null;
  world: { flags: Uint8Array; terrain?: unknown } | null;
  online: {
    playerId?: number;
    hero: LiveCharacter;
    characters: Map<number, LiveCharacter>;
    changingMap?: boolean;
    goal?: unknown;
    walkTo(cell: LiveCell, opts?: { keepTalk?: boolean; keepAttack?: boolean }): boolean;
    cellNextTo(cell: LiveCell): LiveCell | null;
    say(text: string): void;
    talkTo(target: LiveCharacter): void;
  };
  stats?: LiveStats & { masterLevel?: number; masterExperience?: number };
  combat?: {
    target: LiveCharacter | null;
    busy: boolean;
    casting: boolean;
    attack(target: LiveCharacter): void;
    cast(target: LiveCharacter | null, cell: LiveCell | null, skillNumber?: number): boolean;
    castable(skill: number): boolean;
    cancel(): void;
    events?: {
      onDamage?: (target: LiveCharacter, texts: readonly { text: string }[]) => void;
      onKilled?: (character: LiveCharacter) => void;
      onSkill?: (caster: LiveCharacter, skill: number, target: LiveCharacter | null, cell: LiveCell | null) => void;
      onSwing?: (actor: LiveCharacter, target: LiveCharacter | null, look: unknown) => void;
    };
  };
  effects?: {
    ready?: Promise<void>;
    tasks: ((tick: number) => boolean)[];
    createEffect?: (kind: string, ...args: unknown[]) => unknown;
    createParticle?: (kind: string, ...args: unknown[]) => unknown;
    createSprite?: (kind: string, ...args: unknown[]) => unknown;
    createJoint?: (kind: string, ...args: unknown[]) => unknown;
  };
  projectiles?: {
    shoot?: (from: unknown, to: unknown, kind: string, ...args: unknown[]) => unknown;
  };
  ground?: {
    drops: Map<number, LiveDrop>;
    pickUp(drop: LiveDrop): void;
  };
  inventory: {
    items: Map<number, LiveItem>;
    shop: Map<number, LiveItem>;
    mix: Map<number, LiveItem>;
    trade: Map<number, LiveItem>;
    vault: Map<number, LiveItem>;
    money: number;
    openWindow: number | null;
    firstEmptySlot(storage: Map<number, LiveItem>, grid: { firstSlot: number; columns: number; rows: number }, item: LiveItem): number | null;
    move(fromStorage: number, fromSlot: number, toStorage: number, toSlot: number): void;
    dropToGround(slot: number, cell: LiveCell): void;
    buy(shopSlot: number): void;
    sell(slot: number): boolean;
    closeShop(): void;
  };
  skills?: {
    skills: Map<number, number>;
    current: number;
  };
  trade?: LiveTradeState;
  chat: {
    entries: { kind: string; text: string }[];
    submitText?(rawText: string, channel?: number, whisperTo?: string): boolean;
    setWhisperTarget?(name: string): void;
  };
  social?: {
    whisperTo(name: string): void;
    guild: {
      status: number;
      heroMark: { name: string } | null;
      members: readonly { name: string }[];
      requestJoin(master: LiveCharacter): void;
      kick(name: string, password: string): void;
    };
  };
  escrow?: {
    isOpen: boolean;
    open(tab?: 'open' | 'create' | 'history'): void;
    close(): void;
  };
  vip?: {
    isOpen(): boolean;
    open(): void;
    close(): void;
  };
  quests?: {
    questAvailable?: boolean;
  };
  accountSafety?: {
    vaultNeedsPin?: boolean;
  };
  party?: {
    members: { name: string; number: number }[];
    count: number;
    invite(target: LiveCharacter): void;
    leave(index: number): void;
  };
  cashShop?: {
    available?: boolean;
    coins: { wCoinC: number; wCoinP: number; goblinPoints: number };
    script?: {
      zones(): readonly unknown[];
      categoriesOf(zone: unknown): readonly unknown[];
      packagesOf(category: unknown): readonly LiveCashPackage[];
    } | null;
    storageItems: readonly LiveCashStorageItem[];
    displayPackages: readonly LiveCashPackage[];
    selectedRow: number;
    open(): void;
    close(): void;
  };
  chaosMachine?: {
    isOpen: boolean;
    mix(): Promise<void>;
    window: {
      isOpen: boolean;
      state: number;
      mixType: number;
      storageKind: number;
      recipes: {
        readyToMix: boolean;
        current: { id: number; names: number[] } | null;
        successRate: number;
        requiredZen: number;
      } | null;
    };
  };
  events?: {
    matches: {
      match: { kind: string; type: number; time: number; maxKill: number; kill: number } | null;
      lastResult: LiveMatchResult | null;
    };
    result: { isOpen: boolean; close(): void };
    dialogs: { isOpen: boolean; lines: readonly string[] };
  };
  instanceEvents?: {
    events: {
      temple: LiveTempleState;
      useTempleSkill(target: { id: number; cell: LiveCell } | null, from: LiveCell, killCount: number, distance: number): boolean;
    };
    templeResult?: { isOpen: boolean };
  };
  onboarding?: { close(): void };
}

export interface CombatQaMetrics {
  damageTexts: string[];
  damageCount: number;
  overlayNumbers: string[];
  skillIds: number[];
  swingCount: number;
  effectCounts: Record<string, number>;
  killedIds: number[];
}

export interface LiveGameWindow extends Window {
  __game: LiveGameState;
  __viewerReady?: boolean;
  __qaMetrics?: CombatQaMetrics;
  __qaInTask?: boolean;
}

export interface BagSnapshotItem {
  slot: number;
  group: number;
  number: number;
  level: number;
}

export interface CompatibilityReport {
  seasonColumn: SeasonColumn;
  maximumLevel: number | null;
  supportsThirdClass: boolean;
  seasonsJson: { s9?: unknown; arena?: unknown; classic?: unknown } | null;
}

/** Evaluates whether a mini-game event is supported on the selected server flavour. */
export function evaluateEventCompatibility(
  seasonColumn: SeasonColumn,
  eventKey: LiveEventKey,
): { supported: boolean; reason?: string } {
  if (seasonColumn === 'arena') {
    return {
      supported: false,
      reason: 'Arena realm focuses on cross-server duels/royale and disables normal S6/S9 Blood Castle / Devil Square / Chaos Castle / Illusion Temple events.',
    };
  }
  if (seasonColumn === 'classic' && (eventKey === 'chaosCastle' || eventKey === 'illusionTemple')) {
    return {
      supported: false,
      reason: `Classic (0.97d) does not include ${eventKey}.`,
    };
  }
  return { supported: true };
}

export interface LiveEventPlan {
  account: string;
  miniGameName: string;
  ticketGroup: number;
  ticketNumber: number;
  ticketLevel: number;
  expectedMaps: readonly number[];
  useClassicVaultFlow: boolean;
}

/**
 * Resolves the realm-compatible account, mini-game tier, ticket item, and map numbers for Blood Castle
 * and Devil Square so Classic (0.97d) targets BC 6 / DS 4 instead of post-0.97d tiers (BC 8 / DS 7).
 */
export function resolveLiveEventPlan(
  seasonColumn: SeasonColumn,
  eventKey: 'bloodCastle' | 'devilSquare',
): LiveEventPlan {
  if (seasonColumn === 'classic') {
    if (eventKey === 'bloodCastle') {
      return {
        account: 'ancient',
        miniGameName: 'Blood Castle 6',
        ticketGroup: 13,
        ticketNumber: 18,
        ticketLevel: 6,
        expectedMaps: [16],
        useClassicVaultFlow: true,
      };
    }
    return {
      account: 'quest2',
      miniGameName: 'Devil Square 4',
      ticketGroup: 14,
      ticketNumber: 19,
      ticketLevel: 4,
      expectedMaps: [9],
      useClassicVaultFlow: true,
    };
  }

  if (eventKey === 'bloodCastle') {
    return {
      account: 'testgm',
      miniGameName: 'Blood Castle 8',
      ticketGroup: 13,
      ticketNumber: 18,
      ticketLevel: 8,
      expectedMaps: [11, 12, 13, 14, 15, 16, 17, 52],
      useClassicVaultFlow: false,
    };
  }

  return {
    account: 'testgm',
    miniGameName: 'Devil Square 7',
    ticketGroup: 14,
    ticketNumber: 19,
    ticketLevel: 7,
    expectedMaps: [9, 32],
    useClassicVaultFlow: false,
  };
}

/** Resolves the target server column from explicit environment flags, website metadata, or server level cap. */
export function resolveSeasonColumn(
  envColumn?: string,
  serverVersion?: string,
  serverTitle?: string,
  maximumLevel?: number | null,
): SeasonColumn {
  const norm = (envColumn ?? '').trim().toLowerCase();
  if (norm === 's9') return 's9';
  if (norm === 'arena') return 'arena';
  if (norm === 'classic' || norm === '097d' || norm === 'v097d') return 'classic';
  const ver = (serverVersion ?? '').trim().toLowerCase();
  if (ver === 'classic' || ver === '0.97d' || ver === '097d') return 'classic';
  if (serverTitle && /\b(classic|0\.97d|v097d)\b/i.test(serverTitle)) return 'classic';
  if (maximumLevel === 350) return 'classic';
  return 's6';
}

/** Logs in with devlogin, picks server column and character slot, waits for viewer ready, and closes onboarding. */
export async function enterSeasonAccount(
  page: Page,
  account: string,
  slot = 0,
  seasonOverride?: SeasonColumn,
): Promise<void> {
  await page.goto('/index.html?devlogin=1');
  await page.fill('#username', account);
  await page.fill('#password', account);
  await page.click('button.primary');
  await page.waitForSelector('.season-column .choice, #servers .choice, #characters .choice', { timeout: 120_000 });

  const requested = (seasonOverride ?? process.env.HNMO_SEASON_COLUMN)?.trim().toLowerCase();
  if (requested === 's9' || requested === 'arena' || requested === 'classic') {
    const colBtn = page.locator(`.season-${requested} .choice`).first();
    if (requested === 'classic') {
      const hasClassicCol = await colBtn.isVisible({ timeout: 5_000 }).catch(() => false);
      if (hasClassicCol) {
        await colBtn.click();
      } else {
        const hasClassicSection = await page.locator('.season-classic').count();
        expect(hasClassicSection, 'Classic column mounted without any open Classic server choice').toBe(0);
        const s6Btn = page.locator('.season-s6 .choice').first();
        const fallback = (await s6Btn.isVisible().catch(() => false))
          ? s6Btn
          : page.locator('#servers .choice').first();
        await expect(fallback, 'Classic server choice must be visible').toBeVisible({ timeout: 90_000 });
        await fallback.click();
      }
    } else {
      await expect(colBtn, `server column .season-${requested} must have an open server`).toBeVisible({ timeout: 90_000 });
      await colBtn.click();
    }
  } else if (await page.locator('.season-s6 .choice').first().isVisible().catch(() => false)) {
    await page.locator('.season-s6 .choice').first().click();
  } else if (await page.locator('#servers .choice').first().isVisible().catch(() => false)) {
    await page.locator('#servers .choice').first().click();
  }

  await page.waitForSelector('#characters .choice', { timeout: 120_000 });
  const charBtn = page.locator('#characters .choice').nth(slot);
  await expect(charBtn, `character slot ${slot} on account ${account} must exist`).toBeVisible({ timeout: 30_000 });
  await charBtn.click();

  await page.waitForFunction(() => (window as unknown as LiveGameWindow).__viewerReady === true, null, { timeout: 240_000 });
  await page.evaluate(() => {
    const g = (window as unknown as LiveGameWindow).__game;
    g.onboarding?.close();
    return g.effects?.ready;
  });
  await dismissOnboarding(page);
}

/** Reads `/data/seasons.json` and `/website/data` to detect S6.3 / S9 / Arena / Classic target capabilities. */
export async function detectTargetCompatibility(page: Page, seasonOverride?: SeasonColumn): Promise<CompatibilityReport> {
  const requested = (seasonOverride ?? process.env.HNMO_SEASON_COLUMN)?.trim().toLowerCase();
  const dataPath = requested === 's9' || requested === 'arena' || requested === 'classic'
    ? `/website/data/${requested}`
    : '/website/data';

  const metadata = await page.evaluate(async (websitePath) => {
    const readJson = async <T>(url: string): Promise<T | null> => {
      try {
        const res = await fetch(url, { cache: 'no-store' });
        if (!res.ok) return null;
        return (await res.json()) as T;
      } catch {
        return null;
      }
    };

    const seasonsJson = await readJson<{ s9?: unknown; arena?: unknown; classic?: unknown }>('/data/seasons.json');
    const siteData = (await readJson<{ servers?: { maximumLevel?: number; season?: string }[] }>(websitePath))
      ?? (websitePath !== '/website/data'
        ? await readJson<{ servers?: { maximumLevel?: number; season?: string }[] }>('/website/data')
        : null);
    const firstServer = siteData?.servers?.[0];
    return {
      seasonsJson,
      maximumLevel: typeof firstServer?.maximumLevel === 'number' ? firstServer.maximumLevel : null,
      siteSeason: typeof firstServer?.season === 'string' ? firstServer.season : null,
    };
  }, dataPath);

  const primaryChoice = requested === 's9' || requested === 'arena' || requested === 'classic'
    ? `.season-${requested} .choice`
    : '.season-s6 .choice';
  const serverTitle = (
    await page.locator(primaryChoice).first().textContent().catch(() => null)
    ?? await page.locator('.season-s6 .choice, #servers .choice').first().textContent().catch(() => '')
  ) ?? '';

  const seasonColumn = resolveSeasonColumn(
    seasonOverride ?? process.env.HNMO_SEASON_COLUMN,
    process.env.HNMO_SERVER_VERSION ?? metadata.siteSeason ?? undefined,
    serverTitle,
    metadata.maximumLevel,
  );

  return {
    seasonColumn,
    maximumLevel: metadata.maximumLevel,
    supportsThirdClass: seasonColumn !== 'classic',
    seasonsJson: metadata.seasonsJson,
  };
}

/** Checks whether the hero is currently standing on a safe-zone terrain tile. */
export async function isHeroInSafeZone(page: Page): Promise<boolean> {
  return page.evaluate(() => {
    const g = (window as unknown as LiveGameWindow).__game;
    const cell = g.online.hero.cell;
    if (!g.world) return false;
    return (g.world.flags[cell.y * 256 + cell.x] & 0x01) !== 0;
  });
}

/** Drinks a hotbar healing potion ('q') when HP drops below threshold so long 3-5fps event/combat walks don't die. */
export async function healHeroIfLow(page: Page, minRatio = 0.75): Promise<void> {
  const needsHeal = await page.evaluate((ratio) => {
    const g = (window as unknown as LiveGameWindow).__game;
    const hp = g.stats?.life ?? 0;
    const maxHp = g.stats?.maxLife ?? 0;
    return maxHp > 0 && hp > 0 && hp < maxHp * ratio;
  }, minRatio).catch(() => false);
  if (needsHeal) {
    await page.keyboard.press('q').catch(() => undefined);
  }
}

/** Walks in short hops toward target coordinates until within maxDist cells or idle. */
export async function walkTowardCell(page: Page, target: LiveCell, maxDist = 2, timeoutMs = 90_000): Promise<void> {
  await expect(async () => {
    await healHeroIfLow(page, 0.75);
    const status = await page.evaluate(({ dest, maxD }) => {
      const g = (window as unknown as LiveGameWindow).__game;
      const cur = g.online.hero.cell;
      const dist = Math.hypot(cur.x - dest.x, cur.y - dest.y);
      if (dist <= maxD && !g.online.hero.isWalking) return true;
      if (!g.online.hero.isWalking) {
        const direct = g.online.walkTo(dest);
        if (!direct) {
          const fallback = g.online.cellNextTo(dest);
          if (fallback) g.online.walkTo(fallback);
        }
      }
      return false;
    }, { dest: target, maxD: maxDist });
    expect(status).toBe(true);
  }).toPass({ timeout: timeoutMs, intervals: [400, 800, 1200] });
}

/** Walks low-level or gated heroes out of Lorencia East Gate (past safezone x >= 184) to find live monsters. */
export async function walkOutLorenciaEastGate(page: Page): Promise<void> {
  const waypoints: LiveCell[] = [{ x: 168, y: 127 }, { x: 178, y: 127 }, { x: 189, y: 128 }];
  for (const wp of waypoints) {
    await walkTowardCell(page, wp, 3, 60_000);
    if (!(await isHeroInSafeZone(page))) {
      await walkTowardCell(page, { x: 192, y: 129 }, 4, 45_000);
      break;
    }
  }
  await expect.poll(() => isHeroInSafeZone(page), { timeout: 30_000 }).toBe(false);
}

/** Walks near fallbackCell until NPC monsterNumber enters view, talks to it, and waits for readySelector. */
export async function walkAndTalkNpc(
  page: Page,
  fallbackCell: LiveCell,
  npcNumber: number,
  readySelector: string,
  timeoutMs = 90_000,
): Promise<void> {
  await expect(async () => {
    const visible = await page.locator(readySelector).first().isVisible().catch(() => false);
    if (visible) return;
    await page.evaluate(({ dest, number }) => {
      const g = (window as unknown as LiveGameWindow).__game;
      const npc = [...g.online.characters.values()].find((c) => c.kind === 'npc' && c.monsterNumber === number)
        ?? [...g.online.characters.values()].find((c) => c.monsterNumber === number);
      if (npc) {
        g.online.talkTo(npc);
      } else if (!g.online.hero.isWalking) {
        const next = g.online.cellNextTo(dest) ?? dest;
        g.online.walkTo(next);
      }
    }, { dest: fallbackCell, number: npcNumber });
    await expect(page.locator(readySelector).first()).toBeVisible({ timeout: 6_000 });
  }).toPass({ timeout: timeoutMs, intervals: [800, 1500] });
}

/** Wraps combat events and effect builders + observes CombatOverlay DOM damage nodes. */
export async function installCombatObserver(page: Page): Promise<void> {
  await page.evaluate(() => {
    const w = window as unknown as LiveGameWindow;
    const g = w.__game;
    const metrics: CombatQaMetrics = {
      damageTexts: [],
      damageCount: 0,
      overlayNumbers: [],
      skillIds: [],
      swingCount: 0,
      effectCounts: {},
      killedIds: [],
    };
    w.__qaMetrics = metrics;
    w.__qaInTask = false;

    if (g.combat?.events) {
      const prevDamage = g.combat.events.onDamage;
      g.combat.events.onDamage = (target, texts) => {
        if (target !== g.online.hero) {
          for (const t of texts) {
            metrics.damageTexts.push(t.text);
            if (/^\d+$/.test(t.text)) metrics.damageCount++;
          }
        }
        prevDamage?.(target, texts);
      };
      const prevSkill = g.combat.events.onSkill;
      g.combat.events.onSkill = (caster, skill, target, cell) => {
        if (caster === g.online.hero) metrics.skillIds.push(skill);
        prevSkill?.(caster, skill, target, cell);
      };
      const prevSwing = g.combat.events.onSwing;
      g.combat.events.onSwing = (actor, target, look) => {
        if (actor === g.online.hero) metrics.swingCount++;
        prevSwing?.(actor, target, look);
      };
      const prevKilled = g.combat.events.onKilled;
      g.combat.events.onKilled = (character) => {
        metrics.killedIds.push(character.id);
        prevKilled?.(character);
      };
    }

    if (g.effects) {
      g.effects.tasks = g.effects.tasks.map((task) => (tick: number) => {
        w.__qaInTask = true;
        try {
          return task(tick);
        } finally {
          w.__qaInTask = false;
        }
      });

      const wrapFactory = (name: 'createEffect' | 'createParticle' | 'createSprite' | 'createJoint', prefix: string) => {
        const orig = g.effects?.[name];
        if (!orig || !g.effects) return;
        const bound = orig.bind(g.effects);
        g.effects[name] = (kind: string, ...args: unknown[]) => {
          if (!w.__qaInTask) {
            const key = `${prefix}:${kind}`;
            metrics.effectCounts[key] = (metrics.effectCounts[key] ?? 0) + 1;
          }
          return bound(kind, ...args);
        };
      };
      wrapFactory('createEffect', 'effect');
      wrapFactory('createParticle', 'particle');
      wrapFactory('createSprite', 'sprite');
      wrapFactory('createJoint', 'joint');
    }

    // Observe CombatOverlay DOM layer (z-index 15 fixed overlay appended to body).
    const overlayRoot = [...document.body.children].find((el) => {
      const style = (el as HTMLElement).style;
      return style?.position === 'fixed' && style?.zIndex === '15';
    });
    if (overlayRoot) {
      const observer = new MutationObserver((records) => {
        for (const rec of records) {
          for (const node of rec.addedNodes) {
            const txt = node.textContent?.trim() ?? '';
            if (txt && /^\d+$/.test(txt)) metrics.overlayNumbers.push(txt);
          }
        }
      });
      observer.observe(overlayRoot, { childList: true });
    }
  });
}

export async function readCombatMetrics(page: Page): Promise<CombatQaMetrics> {
  return page.evaluate(() => {
    const m = (window as unknown as LiveGameWindow).__qaMetrics;
    return m ?? {
      damageTexts: [],
      damageCount: 0,
      overlayNumbers: [],
      skillIds: [],
      swingCount: 0,
      effectCounts: {},
      killedIds: [],
    };
  });
}

export async function pickPreferredAttackSkill(
  page: Page,
  preferred: readonly number[] = [43, 41, 42, 703, 701],
): Promise<number | undefined> {
  return page.evaluate((ids) => {
    const g = (window as unknown as LiveGameWindow).__game;
    const learned = [...(g.skills?.skills.values() ?? [])].filter((id) => id > 0);
    return ids.find((id) => learned.includes(id) && g.combat?.castable(id));
  }, [...preferred]);
}

/** Finds and attacks a living monster (or specific monster numbers), searching patrol waypoints if needed. */
export async function findAndAttackMonster(
  page: Page,
  options: {
    waypoints?: readonly LiveCell[];
    monsterNumbers?: readonly number[];
    excludeMonsterNumbers?: readonly number[];
    skillNumber?: number;
    killTimeoutMs?: number;
    spawnWaitMs?: number;
    excludeMonsters?: boolean;
  } = {},
): Promise<{ id: number; killed: boolean; sawHpDrop: boolean }> {
  const waypoints = options.waypoints ?? [
    { x: 194, y: 129 },
    { x: 205, y: 140 },
    { x: 196, y: 160 },
    { x: 210, y: 112 },
    { x: 185, y: 100 },
  ];
  let wayIdx = 0;

  let chosen: { id: number; initialHealth: number } | null = null;
  const pickNearest = () => page.evaluate(({ nums, excludes }) => {
    const g = (window as unknown as LiveGameWindow).__game;
    const hero = g.online.hero.cell;
    const candidates = [...g.online.characters.values()]
      .filter((c) => {
        if (c.dead || c.kind === 'player') return false;
        if (excludes && c.monsterNumber !== null && excludes.includes(c.monsterNumber)) return false;
        return nums ? (c.monsterNumber !== null && nums.includes(c.monsterNumber)) : c.kind === 'monster';
      })
      .sort((a, b) => Math.hypot(a.cell.x - hero.x, a.cell.y - hero.y) - Math.hypot(b.cell.x - hero.x, b.cell.y - hero.y));
    const pick = candidates[0];
    if (!pick) return null;
    return { id: pick.id, initialHealth: pick.healthStatus };
  }, { nums: options.monsterNumbers ?? null, excludes: options.excludeMonsterNumbers ?? null });

  for (let attempt = 0; attempt < waypoints.length * 2 && !chosen; attempt++) {
    chosen = await pickNearest();
    if (!chosen && wayIdx < waypoints.length) {
      await walkTowardCell(page, waypoints[wayIdx++], 4, 25_000);
    }
  }

  // GM /spawn or newly entering waves resolve AddNpcs asynchronously while the GLB model loads.
  if (!chosen) {
    const waitMs = options.spawnWaitMs ?? (options.monsterNumbers?.length ? 35_000 : 18_000);
    await expect.poll(async () => {
      chosen = await pickNearest();
      return chosen !== null;
    }, { timeout: waitMs, intervals: [300, 600, 1_000] }).toBe(true).catch(() => undefined);
  }

  expect(chosen, 'expected a live monster target within patrol range').not.toBeNull();
  const targetId = chosen!.id;
  // Undamaged monsters report healthStatus === -1 (0xff); track drops relative to observed initial health.
  const baselineHealth = chosen!.initialHealth >= 0 ? chosen!.initialHealth : 1;
  let sawHpDrop = false;
  let killed = false;

  const deadline = Date.now() + (options.killTimeoutMs ?? 45_000);
  while (Date.now() < deadline) {
    await healHeroIfLow(page, 0.75);
    const state = await page.evaluate(({ id, skill }) => {
      const g = (window as unknown as LiveGameWindow).__game;
      const target = g.online.characters.get(id);
      if (!target || target.dead) return { exists: Boolean(target), dead: true, hp: 0 };
      if (!g.combat?.busy) {
        if (skill !== undefined && g.combat?.castable(skill)) {
          g.combat.cast(target, target.cell, skill);
        } else {
          g.combat?.attack(target);
        }
      }
      return { exists: true, dead: target.dead, hp: target.healthStatus };
    }, { id: targetId, skill: options.skillNumber });

    if ((state.hp >= 0 && state.hp < baselineHealth) || state.dead || !state.exists) sawHpDrop = true;
    if (state.dead || !state.exists) {
      killed = true;
      break;
    }
    await page.waitForTimeout(350);
  }

  return { id: targetId, killed, sawHpDrop };
}

/** Collects matching ground drops near the hero via GroundItems.pickUp(). */
export async function collectMatchingDrops(
  page: Page,
  kind: 'zen' | 'item' | 'any',
  timeoutMs = 20_000,
  emptyGraceMs = 2_000,
): Promise<{ pickedZen: number; pickedItems: number }> {
  let pickedZen = 0;
  let pickedItems = 0;
  const failedIds = new Set<number>();
  const deadline = Date.now() + timeoutMs;
  let emptySince: number | null = null;

  while (Date.now() < deadline) {
    const next = await page.evaluate(({ wanted, excluded }) => {
      const g = (window as unknown as LiveGameWindow).__game;
      const hero = g.online.hero.cell;
      const drops = [...(g.ground?.drops.values() ?? [])]
        .filter((d) => {
          if (excluded.includes(d.id)) return false;
          if (wanted === 'zen') return d.item === null && d.zen > 0;
          if (wanted === 'item') return d.item !== null;
          return true;
        })
        .sort((a, b) => Math.hypot(a.cell.x - hero.x, a.cell.y - hero.y) - Math.hypot(b.cell.x - hero.x, b.cell.y - hero.y));
      const match = drops[0];
      if (!match || !g.ground) return null;
      const isZen = match.item === null && match.zen > 0;
      const beforeMoney = g.inventory.money;
      const beforeItems = [...g.inventory.items.keys()].filter((s) => s >= 12).length;
      g.ground.pickUp(match);
      return { id: match.id, isZen, zenAmount: match.zen, beforeMoney, beforeItems };
    }, { wanted: kind, excluded: [...failedIds] });

    if (!next) {
      const now = Date.now();
      if (emptySince === null) emptySince = now;
      if (now - emptySince >= emptyGraceMs) break;
      await page.waitForTimeout(300);
      continue;
    }
    emptySince = null;

    const pickedUp = await expect.poll(() => page.evaluate((n) => {
      const g = (window as unknown as LiveGameWindow).__game;
      const stillOnGround = g.ground?.drops.has(n.id) ?? false;
      const nowMoney = g.inventory.money;
      const nowItems = [...g.inventory.items.keys()].filter((s) => s >= 12).length;
      if (n.isZen && nowMoney > n.beforeMoney) return true;
      if (!n.isZen && nowItems > n.beforeItems) return true;
      return !stillOnGround && (nowMoney > n.beforeMoney || nowItems > n.beforeItems);
    }, next), { timeout: 12_000 }).toBe(true).then(() => true).catch(() => false);

    if (!pickedUp) {
      failedIds.add(next.id);
      continue;
    }
    if (next.isZen) pickedZen += 1;
    else pickedItems += 1;
    if (kind !== 'any') break;
  }

  return { pickedZen, pickedItems };
}

/** Captures all bag items (slots >= 12) for state diff / afterEach restore. */
export async function bagSnapshot(page: Page): Promise<BagSnapshotItem[]> {
  return page.evaluate(() => {
    const g = (window as unknown as LiveGameWindow).__game;
    return [...g.inventory.items.entries()]
      .filter(([slot]) => slot >= 12)
      .map(([slot, item]) => ({ slot, group: item.group, number: item.number, level: item.level }))
      .sort((a, b) => a.slot - b.slot);
  });
}

/** Drops newly added items not present in `before` (except un-droppable free tickets). */
export async function restoreBagExtras(
  page: Page,
  before: readonly BagSnapshotItem[],
  isUndroppable: (item: BagSnapshotItem) => boolean = (item) => item.group === 13 && item.number === 61,
): Promise<void> {
  const beforeSet = new Set(before.map((b) => `${b.slot}:${b.group}:${b.number}:${b.level}`));
  let pass = 0;
  await expect(async () => {
    const attempt = pass++;
    const extras = (await bagSnapshot(page)).filter(
      (i) => !beforeSet.has(`${i.slot}:${i.group}:${i.number}:${i.level}`) && !isUndroppable(i),
    );
    for (const item of extras) {
      await page.evaluate(({ s, a }) => {
        const g = (window as unknown as LiveGameWindow).__game;
        const c = g.online.hero.cell;
        const flags = g.world?.flags;
        const candidates = [
          { x: c.x, y: c.y },
          { x: c.x + 1, y: c.y },
          { x: c.x - 1, y: c.y },
          { x: c.x, y: c.y + 1 },
          { x: c.x, y: c.y - 1 },
          { x: c.x + 1, y: c.y + 1 },
          { x: c.x - 1, y: c.y - 1 },
          { x: c.x + 1, y: c.y - 1 },
          { x: c.x - 1, y: c.y + 1 },
        ].filter((pt) => pt.x >= 0 && pt.x < 256 && pt.y >= 0 && pt.y < 256 && (!flags || (flags[pt.y * 256 + pt.x] & ~0x01) === 0));
        const target = candidates.length > 0 ? candidates[a % candidates.length] : { x: c.x, y: c.y };
        g.inventory.dropToGround(s, target);
      }, { s: item.slot, a: attempt });
    }
    const left = (await bagSnapshot(page)).filter(
      (i) => !beforeSet.has(`${i.slot}:${i.group}:${i.number}:${i.level}`) && !isUndroppable(i),
    );
    expect(left).toEqual([]);
  }).toPass({ timeout: 45_000 });
}

/** Clicks OK on generic_confirm_dialog when visible. */
export async function confirmPrimaryDialog(page: Page, timeoutMs = 30_000): Promise<void> {
  const okBtn = page.locator('.rml-generic_confirm_dialog #gcd_btn_primary');
  await expect(okBtn).toBeVisible({ timeout: timeoutMs });
  await okBtn.click({ force: true });
}

/**
 * Presses the own OK of the open trade as soon as it may be pressed. Every change of an offer makes the OK of BOTH
 * traders wait (TRADE_WAIT_MS), each from the moment their own page got the news: a click before that does nothing,
 * so each page waits for its own button, and the click counts only when the page shows it (or the trade is done).
 */
export async function pressTradeOk(page: Page): Promise<void> {
  const state = () => page.evaluate(() => {
    const trade = (window as unknown as LiveGameWindow).__game.trade;
    return { open: trade?.isOpen ?? false, confirmed: trade?.view.myConfirmed ?? false, waits: performance.now() < (trade?.view.waitUntil ?? Infinity) };
  });
  const button = page.locator('.rml-trade #my_confirm');
  await expect(button).toBeVisible({ timeout: 90_000 });
  await expect(async () => {
    const before = await state();
    expect(before.open, 'the trade is still open').toBe(true);
    if (before.confirmed) return;
    expect(before.waits, 'the OK button still waits after a change of the offer').toBe(false);
    await button.click({ timeout: 10_000 });
    const after = await state();
    expect(after.confirmed || !after.open, 'the click on OK counted').toBe(true);
  }).toPass({ timeout: 60_000 });
}

/** Ensures inventory window is open (pressing 'i' only if closed). */
export async function ensureInventoryOpen(page: Page): Promise<void> {
  if (await page.locator('.rml-my_inventory #panel').isVisible().catch(() => false)) return;
  await openInventory(page);
}

/** Counts chat log entries matching pattern and returns the latest matching index. */
export async function countChatMatches(page: Page, pattern: RegExp): Promise<{ count: number; lastText: string }> {
  return page.evaluate(([source, flags]) => {
    const re = new RegExp(source, flags);
    const entries = (window as unknown as LiveGameWindow).__game.chat.entries;
    const hits = entries.filter((e) => re.test(e.text));
    return { count: hits.length, lastText: hits.at(-1)?.text ?? '' };
  }, [pattern.source, pattern.flags] as const);
}

/** True when Playwright has authenticated host admin credentials (required by K3 host-only CashShop coin grants). */
export function hasAuthenticatedHostAdmin(): boolean {
  return Boolean(process.env.ADMIN_USER?.trim() && process.env.ADMIN_PASSWORD?.trim());
}

/** Grants CashShop WCoinC to a demo account via the Admin Panel when its balance is too low. */
export async function ensureDemoWCoinBalance(browser: Browser, loginName: string, minimumWCoinC: number): Promise<void> {
  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, `/accounts/${encodeURIComponent(loginName)}/cash-shop`, '#amount');
    await admin.selectOption('#mode', 'false');
    await admin.selectOption('#coinType', 'WCoinC');
    await admin.fill('#amount', String(minimumWCoinC));
    await admin.fill('#reason', 'Live E2E CashShop QA grant');
    await saveAdmin(admin, 'button[type="submit"]', /added to |balance of .* is set to |balance of .* already is |Đã cộng .* cho |Đã đặt số dư |Số dư .* đã là /i);
  });
}

/**
 * Temporarily adjusts a MiniGameDefinition GameDuration (and optionally EnterDuration) via Admin Panel
 * so an end-to-end match starts, spawns mobs, scores real kills, and finishes cleanly within Playwright timeouts,
 * then restores the exact original durations via `serverConfig.register`.
 */
export async function setMiniGameDurationForTest(
  browser: Browser,
  serverConfig: { register(rollback: () => Promise<void>): void; write(op: () => Promise<void>): Promise<void> },
  gameSearchText: string,
  durationSeconds: number,
  enterDurationSeconds?: number,
  enablePlugInIds: readonly string[] = [],
): Promise<void> {
  const targetUrl = await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/edit-config-grid/HNMO.DataModel.Configuration.MiniGameDefinition/', '.col-search input[type="search"]');
    await admin.locator('.col-search input[type="search"]').fill(gameSearchText);
    const row = admin.locator('tr', { hasText: gameSearchText }).first();
    await expect(row).toBeVisible({ timeout: 20_000 });
    const href = await row.locator('a', { hasText: /Edit/i }).first().getAttribute('href');
    if (!href) throw new Error(`Missing edit link for ${gameSearchText}`);
    return href.startsWith('/') ? href : `/${href}`;
  });

  let origAmount = '20';
  let origUnit = 'min';
  let origEnterAmount = '5';
  let origEnterUnit = 'min';
  const origPlugInStates: Array<{ id: string; wasActive: boolean }> = [];

  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, `${targetUrl}/hide-collections`, '#GameDuration');
    origAmount = await admin.locator('#GameDuration').inputValue();
    origUnit = await admin.locator('#GameDuration-unit').inputValue();
    if (enterDurationSeconds !== undefined) {
      origEnterAmount = await admin.locator('#EnterDuration').inputValue();
      origEnterUnit = await admin.locator('#EnterDuration-unit').inputValue();
    }
    for (const pluginId of enablePlugInIds) {
      await openAdmin(admin, `/plugins?${new URLSearchParams({ id: pluginId })}`, 'article.content table');
      const row = admin.locator('tr').filter({ has: admin.locator(`td[data-plugin-id="${pluginId}" i]`) }).first();
      await expect(row).toBeVisible({ timeout: 20_000 });
      const wasActive = await row.getByRole('switch').isChecked();
      origPlugInStates.push({ id: pluginId, wasActive });
    }
  });

  serverConfig.register(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, `${targetUrl}/hide-collections`, '#GameDuration');
      await admin.locator('#GameDuration-unit').selectOption(origUnit);
      await admin.locator('#GameDuration').fill(origAmount);
      await admin.locator('#GameDuration').dispatchEvent('change');
      if (enterDurationSeconds !== undefined) {
        await admin.locator('#EnterDuration-unit').selectOption(origEnterUnit);
        await admin.locator('#EnterDuration').fill(origEnterAmount);
        await admin.locator('#EnterDuration').dispatchEvent('change');
      }
      await saveAdmin(admin, 'button[type="submit"]', /saved/i);
      for (const state of origPlugInStates) {
        await openAdmin(admin, `/plugins?${new URLSearchParams({ id: state.id })}`, 'article.content table');
        const row = admin.locator('tr').filter({ has: admin.locator(`td[data-plugin-id="${state.id}" i]`) }).first();
        await expect(row).toBeVisible({ timeout: 20_000 });
        if (!state.wasActive && await row.getByRole('switch').isChecked()) {
          await row.getByRole('switch').click();
          const confirmYes = admin.locator('.modal button.btn-primary, .blazored-modal button.btn-primary').first();
          await confirmYes.waitFor({ state: 'visible', timeout: 5_000 }).then(() => confirmYes.click()).catch(() => undefined);
          await expect(row.getByRole('switch')).not.toBeChecked({ timeout: 15_000 });
        }
      }
    });
  });

  await serverConfig.write(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, `${targetUrl}/hide-collections`, '#GameDuration');
      await admin.locator('#GameDuration-unit').selectOption('s');
      await admin.locator('#GameDuration').fill(String(durationSeconds));
      await admin.locator('#GameDuration').dispatchEvent('change');
      if (enterDurationSeconds !== undefined) {
        await admin.locator('#EnterDuration-unit').selectOption('s');
        await admin.locator('#EnterDuration').fill(String(enterDurationSeconds));
        await admin.locator('#EnterDuration').dispatchEvent('change');
      }
      await saveAdmin(admin, 'button[type="submit"]', /saved/i);
      for (const state of origPlugInStates) {
        if (state.wasActive) continue;
        await openAdmin(admin, `/plugins?${new URLSearchParams({ id: state.id })}`, 'article.content table');
        const row = admin.locator('tr').filter({ has: admin.locator(`td[data-plugin-id="${state.id}" i]`) }).first();
        await expect(row).toBeVisible({ timeout: 20_000 });
        if (!await row.getByRole('switch').isChecked()) {
          await row.getByRole('switch').click();
          const confirmYes = admin.locator('.modal button.btn-primary, .blazored-modal button.btn-primary').first();
          await confirmYes.waitFor({ state: 'visible', timeout: 5_000 }).then(() => confirmYes.click()).catch(() => undefined);
          await expect(row.getByRole('switch')).toBeChecked({ timeout: 15_000 });
        }
      }
    });
  });
}

/**
 * Configures Classic Devil Square 4 (EnterDuration=15s, GameDuration=40s) and sets offline `quest2Dk` to level 250
 * (inside the 231-280 DS 4 bracket) under a single combined `serverConfig.register` rollback.
 */
export async function configureClassicDevilSquareForTest(
  browser: Browser,
  serverConfig: { register(rollback: () => Promise<void>): void; write(op: () => Promise<void>): Promise<void> },
): Promise<void> {
  const dsUrl = await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/edit-config-grid/HNMO.DataModel.Configuration.MiniGameDefinition/', '.col-search input[type="search"]');
    await admin.locator('.col-search input[type="search"]').fill('Devil Square 4');
    const row = admin.locator('tr', { hasText: 'Devil Square 4' }).first();
    await expect(row).toBeVisible({ timeout: 20_000 });
    const href = await row.locator('a', { hasText: /Edit/i }).first().getAttribute('href');
    if (!href) throw new Error('Missing edit link for Devil Square 4');
    return href.startsWith('/') ? href : `/${href}`;
  });

  let origGameAmount = '20';
  let origGameUnit = 'min';
  let origEnterAmount = '5';
  let origEnterUnit = 'min';
  let origQuest2Level = '220';

  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, `${dsUrl}/hide-collections`, '#GameDuration');
    origGameAmount = await admin.locator('#GameDuration').inputValue();
    origGameUnit = await admin.locator('#GameDuration-unit').inputValue();
    origEnterAmount = await admin.locator('#EnterDuration').inputValue();
    origEnterUnit = await admin.locator('#EnterDuration-unit').inputValue();

    await openAdmin(admin, '/character-tools', '#charToolsLookupName');
    await admin.locator('#charToolsLookupName').fill('quest2Dk');
    await admin.locator('button', { hasText: /Load character|Tải nhân vật/i }).first().click();
    await expect(admin.locator('#editLevel')).toBeVisible({ timeout: 20_000 });
    origQuest2Level = await admin.locator('#editLevel').inputValue();
  });

  serverConfig.register(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, `${dsUrl}/hide-collections`, '#GameDuration');
      await admin.locator('#GameDuration-unit').selectOption(origGameUnit);
      await admin.locator('#GameDuration').fill(origGameAmount);
      await admin.locator('#GameDuration').dispatchEvent('change');
      await admin.locator('#EnterDuration-unit').selectOption(origEnterUnit);
      await admin.locator('#EnterDuration').fill(origEnterAmount);
      await admin.locator('#EnterDuration').dispatchEvent('change');
      await saveAdmin(admin, 'button[type="submit"]', /saved/i);

      await openAdmin(admin, '/character-tools', '#charToolsLookupName');
      await admin.locator('#charToolsLookupName').fill('quest2Dk');
      await admin.locator('button', { hasText: /Load character|Tải nhân vật/i }).first().click();
      await expect(admin.locator('#editLevel')).toBeEnabled({ timeout: 30_000 });
      await admin.locator('#editLevel').fill(origQuest2Level);
      await admin.locator('#editReason').fill('Restore live E2E Classic Devil Square 4 character level');
      await admin.locator('button', { hasText: /Save offline changes|Lưu thay đổi ngoại tuyến/i }).first().click();
      await expect(admin.locator('.alert-success')).toBeVisible({ timeout: 20_000 });
    });
  });

  await serverConfig.write(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, `${dsUrl}/hide-collections`, '#GameDuration');
      await admin.locator('#GameDuration-unit').selectOption('s');
      await admin.locator('#GameDuration').fill('40');
      await admin.locator('#GameDuration').dispatchEvent('change');
      await admin.locator('#EnterDuration-unit').selectOption('s');
      await admin.locator('#EnterDuration').fill('15');
      await admin.locator('#EnterDuration').dispatchEvent('change');
      await saveAdmin(admin, 'button[type="submit"]', /saved/i);

      await openAdmin(admin, '/character-tools', '#charToolsLookupName');
      await admin.locator('#charToolsLookupName').fill('quest2Dk');
      await admin.locator('button', { hasText: /Load character|Tải nhân vật/i }).first().click();
      await expect(admin.locator('#editLevel')).toBeEnabled({ timeout: 30_000 });
      await admin.locator('#editLevel').fill('250');
      await admin.locator('#editReason').fill('Live E2E Classic Devil Square 4 tier alignment');
      await admin.locator('button', { hasText: /Save offline changes|Lưu thay đổi ngoại tuyến/i }).first().click();
      await expect(admin.locator('.alert-success')).toBeVisible({ timeout: 20_000 });
    });
  });
}

/** Sends a player or GM chat line safely respecting the 1s server/client cooldown. */
export async function sayLine(page: Page, text: string): Promise<void> {
  await page.evaluate((msg) => (window as unknown as LiveGameWindow).__game.online.say(msg), text);
  await page.waitForTimeout(1_150);
}

/** Guarantees hero stands on safezone and is not changing maps. */
export async function moveAndSettle(page: Page, mapName: 'lorencia' | 'devias' | 'noria'): Promise<void> {
  if (mapName === 'lorencia') {
    const settlement = await page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      const cell = g.online.hero.cell;
      if (!g.world || g.online.changingMap || g.online.hero.isWalking) return 'warp';
      if (g.mapNumber === 0 && (g.world.flags[cell.y * 256 + cell.x] & 0x01) !== 0) return 'safe';
      if (g.mapNumber === 0 && (g.stats?.level ?? 0) < 10) return cell.x >= 176 ? 'walk-east' : 'walk-center';
      return 'warp';
    });
    if (settlement === 'safe') return;
    if (settlement === 'walk-east' || settlement === 'walk-center') {
      if (settlement === 'walk-east') {
        await walkTowardCell(page, { x: 185, y: 128 }, 3, 25_000).catch(() => undefined);
      }
      await walkTowardCell(page, { x: 175, y: 127 }, 2, 25_000).catch(() => undefined);
      if (!(await isHeroInSafeZone(page))) {
        await walkTowardCell(page, { x: 146, y: 127 }, 4, 30_000);
      }
      await expect.poll(() => isHeroInSafeZone(page), { timeout: 20_000 }).toBe(true);
      return;
    }
  }
  await moveAndLand(page, mapName);
  await expect.poll(() => page.evaluate(() => {
    const g = (window as unknown as LiveGameWindow).__game;
    return !g.online.changingMap && !g.online.hero.isWalking && Boolean(g.world);
  }), { timeout: 30_000 }).toBe(true);
}

/** Enables in-game Escrow Contracts cleanly (no 2nd-password block or account age wait) and restores original settings on cleanup. */
export async function configureEscrowForTest(
  browser: Browser,
  serverConfig: { register(rollback: () => Promise<void>): void; write(op: () => Promise<void>): Promise<void> },
): Promise<void> {
  let origEnabled = false;
  let origRequirePin = true;
  let origMinAgeDays = '3';

  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/escrow-contracts', '#escrow-settings-card-on');
    origEnabled = await admin.locator('#escrow-settings-card-on').isChecked();
    origRequirePin = await admin.locator('#escrow-require-pin').isChecked();
    origMinAgeDays = await admin.locator('#escrow-age-days').inputValue();
  });

  serverConfig.register(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, '/escrow-contracts', '#escrow-settings-card-on');
      await admin.locator('#escrow-settings-card-on').setChecked(origEnabled);
      await admin.locator('#escrow-require-pin').setChecked(origRequirePin);
      await admin.locator('#escrow-age-days').fill(origMinAgeDays);
      await saveAdmin(admin, '#escrow-save', /Saved escrow settings|Đã lưu cấu hình hợp đồng ký gửi/i);
    });
  });

  await serverConfig.write(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, '/escrow-contracts', '#escrow-settings-card-on');
      await admin.locator('#escrow-settings-card-on').setChecked(true);
      await admin.locator('#escrow-require-pin').setChecked(false);
      await admin.locator('#escrow-age-days').fill('0');
      await saveAdmin(admin, '#escrow-save', /Saved escrow settings|Đã lưu cấu hình hợp đồng ký gửi/i);
    });
  });
}

/** Temporarily adjusts a QuestMonsterKillRequirement MinimumNumber via AdminPanel and restores it cleanly via serverConfig. */
export async function setQuestMonsterKillRequirementForTest(
  browser: Browser,
  serverConfig: { register(rollback: () => Promise<void>): void; write(op: () => Promise<void>): Promise<void> },
  searchText: string,
  requiredKills: number,
): Promise<void> {
  const targetUrl = await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/edit-config-grid/HNMO.DataModel.Configuration.Quests.QuestMonsterKillRequirement/', '.col-search input[type="search"]');
    await admin.locator('.col-search input[type="search"]').fill(searchText);
    const row = admin.locator('tr', { hasText: searchText }).first();
    await expect(row).toBeVisible({ timeout: 20_000 });
    const href = await row.locator('a', { hasText: /Edit/i }).first().getAttribute('href');
    if (!href) throw new Error(`Missing edit link for QuestMonsterKillRequirement "${searchText}"`);
    return href.startsWith('/') ? href : `/${href}`;
  });

  let origKills = '200';
  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, targetUrl, '#MinimumNumber');
    origKills = await admin.locator('#MinimumNumber').inputValue();
  });

  serverConfig.register(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, targetUrl, '#MinimumNumber');
      await admin.locator('#MinimumNumber').fill(origKills);
      await admin.locator('#MinimumNumber').dispatchEvent('change');
      await saveAdmin(admin, 'button[type="submit"]', /saved/i);
    });
  });

  await serverConfig.write(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, targetUrl, '#MinimumNumber');
      await admin.locator('#MinimumNumber').fill(String(requiredKills));
      await admin.locator('#MinimumNumber').dispatchEvent('change');
      await saveAdmin(admin, 'button[type="submit"]', /saved/i);
    });
  });
}

export interface BotSoakSettings {
  accounts: number;
  charsPerAccount?: number;
  includeBotsInLoadIndicators: boolean;
}

/** Configures server-side BotFeaturePlugIn settings via AdminPanel `/bots` and registers clean rollback. */
export async function configureBotsForTest(
  browser: Browser,
  serverConfig: { register(rollback: () => Promise<void>): void; write(op: () => Promise<void>): Promise<void> },
  settings: BotSoakSettings,
): Promise<void> {
  let origActive = false;
  let origEnabled = false;
  let origAccounts = '10';
  let savedCharsPerAccount = '5';
  let origIncludeLoad = true;

  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/bots', '#bots-plugin-active');
    origActive = await admin.locator('#bots-plugin-active').isChecked();
    origEnabled = await admin.locator('#bots-enabled').isChecked();
    origAccounts = await admin.locator('#bots-accounts').inputValue();
    savedCharsPerAccount = await admin.locator('#bots-chars-per-account').inputValue();
    origIncludeLoad = await admin.locator('#bots-include-load').isChecked();
  });

  serverConfig.register(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, '/bots', '#bots-plugin-active');
      await admin.locator('#bots-plugin-active').setChecked(origActive);
      await admin.locator('#bots-enabled').setChecked(origEnabled);
      await admin.locator('#bots-accounts').fill(origAccounts);
      await admin.locator('#bots-chars-per-account').fill(savedCharsPerAccount);
      await admin.locator('#bots-include-load').setChecked(origIncludeLoad);
      await saveAdmin(admin, '#bots-save', /saved/i);
    });
  });

  await serverConfig.write(async () => {
    await withAdminPage(browser, async (admin) => {
      await openAdmin(admin, '/bots', '#bots-plugin-active');
      await admin.locator('#bots-plugin-active').setChecked(true);
      await admin.locator('#bots-enabled').setChecked(true);
      await admin.locator('#bots-accounts').fill(String(settings.accounts));
      if (settings.charsPerAccount !== undefined) {
        await admin.locator('#bots-chars-per-account').fill(String(settings.charsPerAccount));
      }
      await admin.locator('#bots-include-load').setChecked(settings.includeBotsInLoadIndicators);
      await saveAdmin(admin, '#bots-save', /saved/i);
    });
  });
}

/** Ensures a required ticket item exists in the hero bag by withdrawing from Lorencia Vault NPC (240) if needed. */
export async function withdrawVaultItem(page: Page, group: number, number: number, level: number): Promise<void> {
  const inBag = await page.evaluate(({ g, n, lv }) => {
    const items = (window as unknown as LiveGameWindow).__game.inventory.items;
    return [...items.entries()].some(([s, it]) => s >= 12 && it.group === g && it.number === n && it.level === lv && it.durability > 0);
  }, { g: group, n: number, lv: level });
  if (inBag) return;

  await moveAndSettle(page, 'lorencia');
  await walkAndTalkNpc(page, { x: 144, y: 113 }, 240, '.rml-storage #panel');
  await expect.poll(() => page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.vault.size), { timeout: 30_000 })
    .toBeGreaterThan(0);

  const moved = await page.evaluate(({ g, n, lv, bagGrid }) => {
    const game = (window as unknown as LiveGameWindow).__game;
    const found = [...game.inventory.vault.entries()].find(([, it]) => it.group === g && it.number === n && it.level === lv && it.durability > 0);
    if (!found) return { ok: false, reason: 'missing_in_vault' };
    const [vSlot, item] = found;
    const freeSlot = game.inventory.firstEmptySlot(game.inventory.items, bagGrid, item);
    if (freeSlot === null) return { ok: false, reason: 'bag_full' };
    game.inventory.move(2, vSlot, 0, freeSlot);
    return { ok: true, reason: '' };
  }, { g: group, n: number, lv: level, bagGrid: BAG });

  expect(moved.ok, `failed to withdraw vault ticket ${group}:${number}+${level}: ${moved.reason}`).toBe(true);
  await expect.poll(() => page.evaluate(({ g, n, lv }) => {
    const items = (window as unknown as LiveGameWindow).__game.inventory.items;
    return [...items.entries()].some(([s, it]) => s >= 12 && it.group === g && it.number === n && it.level === lv && it.durability > 0);
  }, { g: group, n: number, lv: level }), { timeout: 30_000 }).toBe(true);

  await page.keyboard.press('Escape');
  await expect(page.locator('.rml-storage')).toHaveCount(0, { timeout: 20_000 });
}
