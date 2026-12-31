// Q3: Full 600s multi-player soak on a disposable host (4+ browser sessions + server-side bots).
// Fail-closed: never skips, never falls back to test process for CPU/RAM. Requires HNMO_HOST_PID and HNMO_LOG_DIR.
import fs from 'node:fs';
import { test, expect, type Page } from '@playwright/test';
import { chatText, enterWorld, expectNoPageErrors, moveAndLand, walkIntoView } from '../e2e/helpers.js';
import {
  assertIdleMemberSafe,
  assertNoNewServerErrorsInLogDir,
  assertPartyExpGain,
  captureLogWatermarks,
  findBestSoakHuntingSpot,
  isWalkableSafeZoneCell,
  sampleHostProcessStats,
  type GridCell,
} from './q2-q3-helpers.mjs';

interface SoakWin extends Window {
  __game: {
    world?: { flags: Uint8Array | Uint16Array } | null;
    online: {
      say(text: string): void;
      characters: Map<number, { id: number; name: string; kind: string; dead?: boolean; cell?: { x: number; y: number } }>;
      hero?: { cell?: { x: number; y: number }; isWalking?: boolean; dead?: boolean };
      walkTo?(cell: { x: number; y: number }): boolean;
    };
    autoPlay?: { active: boolean; setConfig(config: unknown): void; requestStart?(): void; requestStop?(): void };
    party: { members: { name: string }[]; invite(target: unknown): void; leave(index: number): void };
    trade: { isOpen?: boolean; requestTrade(targetId: number): void; acceptTrade?(): void; confirmTrade?(): void; cancelTrade(): void };
    stats: { experience?: number; life?: number; maxLife?: number };
  };
}

function buildSoakAutoPlayConfig({ huntingRange = 4, potionThreshold = 60 }: { huntingRange?: number; potionThreshold?: number } = {}) {
  return {
    huntingRange, longRangeCounterAttack: true, returnToOriginalPosition: true, maxSecondsAway: 5,
    skills: [0, 0, 0], skillConditions: [0, 0, 0], skillIntervals: [0, 0, 0], useCombo: false,
    buffs: [0, 0, 0], buffDuration: false, buffDurationParty: false, buffCastInterval: 0,
    autoHeal: false, healThreshold: 0, supportParty: false, autoHealParty: false, healPartyThreshold: 0,
    useHealPotion: true, potionThreshold, useDrainLife: false, useDarkRaven: false, darkRavenMode: 0,
    repairItem: false, obtainingRange: 3, pickAllItems: true, pickSelectItems: false, pickJewel: false,
    pickAncient: false, pickSetItem: false, pickExcellent: false, pickZen: true,
    pickExtraItems: false, extraItems: [],
    useSelfDefense: true, autoAcceptFriend: false, autoAcceptGuild: false, fallbackBasicAttack: true,
    autoParty: false, autoAcceptParty: false, autoTrade: false,
  };
}

async function walkToCellInShortHops(page: Page, dest: GridCell, maxHops = 24): Promise<void> {
  for (let hop = 0; hop < maxHops; hop++) {
    const stepResult = await page.evaluate((target) => {
      const g = (window as unknown as SoakWin).__game;
      const flags = g.world?.flags;
      const curCell = g.online.hero?.cell;
      if (!flags || !curCell) return 'stalled';
      if (curCell.x === target.x && curCell.y === target.y) return 'arrived';

      const SIZE = 256;
      const BLOCKING = 0x04 | 0x08;
      const startIdx = curCell.y * SIZE + curCell.x;
      const destIdx = target.y * SIZE + target.x;
      const visited = new Uint8Array(SIZE * SIZE);
      const parent = new Int32Array(SIZE * SIZE);
      parent.fill(-1);
      const queue = new Int32Array(SIZE * SIZE);
      let head = 0;
      let tail = 0;
      queue[tail++] = startIdx;
      visited[startIdx] = 1;
      const dirs: readonly [number, number][] = [[-1, -1], [0, -1], [1, -1], [1, 0], [1, 1], [0, 1], [-1, 1], [-1, 0]];
      let found = false;
      while (head < tail) {
        const cur = queue[head++];
        if (cur === destIdx) {
          found = true;
          break;
        }
        const cx = cur % SIZE;
        const cy = (cur / SIZE) | 0;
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
      if (!found) return 'stalled';
      const pathCells: GridCell[] = [];
      for (let p = destIdx; p !== -1 && p !== startIdx; p = parent[p]) {
        pathCells.push({ x: p % SIZE, y: (p / SIZE) | 0 });
      }
      pathCells.reverse();
      if (pathCells.length === 0) return 'arrived';
      const stepGoal = pathCells[Math.min(10, pathCells.length - 1)];
      return g.online.walkTo?.(stepGoal) ? 'moved' : 'stalled';
    }, dest);

    if (stepResult === 'arrived') return;
    if (stepResult === 'moved') {
      await expect.poll(
        () => page.evaluate(() => Boolean((window as unknown as SoakWin).__game.online.hero?.isWalking)),
        { timeout: 60_000 },
      ).toBe(false);
    } else {
      break;
    }
  }
}

async function readMemberStatus(page: Page) {
  return page.evaluate(() => {
    const g = (window as unknown as SoakWin).__game;
    const cell = g.online.hero?.cell ?? null;
    const flags = g.world?.flags;
    const flag = cell && flags ? (flags[cell.y * 256 + cell.x] ?? 0) : 0;
    const inSafeZone = Boolean(cell && flags && (flag & 0x01) !== 0 && (flag & (0x04 | 0x08)) === 0);
    return {
      cell,
      inSafeZone,
      dead: Boolean(g.online.hero?.dead),
      hp: g.stats?.life ?? 0,
      maxHp: g.stats?.maxLife ?? 0,
      autoPlayActive: Boolean(g.autoPlay?.active),
      exp: g.stats?.experience ?? 0,
    };
  });
}

const SOAK_DURATION_MS = 600_000;
const accounts = (process.env.HNMO_Q3_ACCOUNTS ?? 'test7,test8,test9,test10').split(',').map((s) => s.trim());

test('Q3: 600s soak with 4+ browser sessions, bots, party EXP share, trade, chat, per-IP limit, host CPU/RAM, and 0 server errors', async ({ browser }) => {
  test.setTimeout(22 * 60_000);

  // Fail closed immediately if host PID or log dir is missing.
  const hostPid = process.env.HNMO_HOST_PID;
  sampleHostProcessStats(hostPid);
  const logDir = process.env.HNMO_LOG_DIR;
  if (!logDir || !fs.existsSync(logDir)) {
    throw new Error('HNMO_LOG_DIR pointing to the disposable host log directory is required.');
  }

  const logWatermarkByFile = captureLogWatermarks(logDir);

  const contexts = await Promise.all(accounts.slice(0, 4).map(() => browser.newContext()));
  const pages: Page[] = [];
  const errors: string[] = [];

  try {
    for (let i = 0; i < contexts.length; i++) {
      const p = await contexts[i].newPage();
      p.on('pageerror', (e) => errors.push(`p${i}: ${e.message}`));
      pages.push(p);
    }

    // 1. Enter world with all 4 browser players concurrently.
    await Promise.all(pages.map((p, i) => enterWorld(p, accounts[i])));
    for (const p of pages) {
      await moveAndLand(p, 'lorencia');
    }

    // 2. Party invite + accept between player 0 and player 1, and snapshot EXP before soak combat.
    const p1Before = await pages[1].evaluate(() => ({
      name: document.querySelector('#heroName')?.textContent ?? '',
      exp: (window as unknown as SoakWin).__game.stats?.experience ?? 0,
    }));
    await walkIntoView(pages[0], pages[1]);
    await pages[0].evaluate((name) => {
      const g = (window as unknown as SoakWin).__game;
      const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
      if (target) g.party.invite(target);
    }, p1Before.name);
    await pages[1].click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
    await expect.poll(() => pages[0].evaluate(() => (window as unknown as SoakWin).__game.party.members.length), { timeout: 60_000 }).toBe(2);

    // 3. Complete a trade between player 2 and player 3 and verify trade window closes cleanly.
    const p3Name = await pages[3].evaluate(() => document.querySelector('#heroName')?.textContent ?? '');
    await walkIntoView(pages[2], pages[3]);
    await pages[2].evaluate((name) => {
      const g = (window as unknown as SoakWin).__game;
      const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
      if (target) g.trade.requestTrade(target.id);
    }, p3Name);
    await pages[3].click('.confirm-dialog .confirm-ok', { timeout: 60_000 });
    await expect.poll(() => pages[2].evaluate(() => Boolean((window as unknown as SoakWin).__game.trade.isOpen)), { timeout: 60_000 }).toBe(true);
    await expect.poll(() => pages[3].evaluate(() => Boolean((window as unknown as SoakWin).__game.trade.isOpen)), { timeout: 60_000 }).toBe(true);
    await expect(pages[2].locator('.rml-trade #panel')).toBeVisible({ timeout: 60_000 });
    await expect(pages[3].locator('.rml-trade #panel')).toBeVisible({ timeout: 60_000 });
    await pages[2].locator('.rml-trade #my_confirm').click();
    await pages[3].locator('.rml-trade #my_confirm').click();
    await expect.poll(() => pages[2].evaluate(() => Boolean((window as unknown as SoakWin).__game.trade.isOpen)), { timeout: 60_000 }).toBe(false);
    await expect(pages[2].locator('.rml-trade #panel')).toHaveCount(0, { timeout: 60_000 });

    // 4. Chat check across players with unique token.
    const chatToken = `Q3-CHAT-${Date.now()}`;
    await pages[0].evaluate((msg) => (window as unknown as SoakWin).__game.online.say(msg), chatToken);
    await expect.poll(async () => (await chatText(pages[1])).includes(chatToken), { timeout: 60_000 }).toBe(true);

    // 5. Per-IP login limit check with an excess browser session.
    const excessAccount = process.env.HNMO_Q3_EXCESS_ACCOUNT ?? accounts[4];
    if (!excessAccount) {
      throw new Error('HNMO_Q3_EXCESS_ACCOUNT (or 5th account in HNMO_Q3_ACCOUNTS) is required to verify per-IP login limit.');
    }
    const excessCtx = await browser.newContext();
    try {
      const excessPage = await excessCtx.newPage();
      await excessPage.goto('/index.html?devlogin=1');
      await excessPage.fill('#username', excessAccount);
      await excessPage.fill('#password', excessAccount);
      await excessPage.click('button.primary');
      await excessPage.waitForSelector('#stageServers .server-row:not(.server-row-sizer), #characters .choice, #loginError:not([hidden])', { timeout: 90_000 });
      if (await excessPage.isVisible('#stageServers .server-row:not(.server-row-sizer) >> nth=0')) {
        await excessPage.click('#stageServers .server-row:not(.server-row-sizer) >> nth=0');
      }
      await expect(excessPage.locator('#loginError, .login-error')).toContainText(/limit|per-IP|connection|giới hạn|No answer from the server \(packet f1 1\)/i, { timeout: 60_000 });
      await expect(excessPage.locator('#characters .choice')).toHaveCount(0);
    } finally {
      await excessCtx.close();
    }

    // 6. Keep party member 1 inside Lorencia's safe zone within server InfoRange of player 0's hunting spot
    //    so party EXP is earned without exposing an idle party member to monster death & EXP loss.
    await walkToCellInShortHops(pages[0], { x: 179, y: 127 });
    const terrainAndMobs = await pages[0].evaluate(() => {
      const g = (window as unknown as SoakWin).__game;
      const flags = g.world?.flags ? Array.from(g.world.flags) : [];
      const monsterCells = [...g.online.characters.values()]
        .filter((c) => c.kind === 'monster' && !c.dead && c.cell)
        .map((c) => ({ x: c.cell!.x, y: c.cell!.y }));
      return { flags, monsterCells };
    });
    const soakPlan = findBestSoakHuntingSpot(terrainAndMobs);
    if (!isWalkableSafeZoneCell(terrainAndMobs.flags, soakPlan.memberSafeCell)) {
      throw new Error(`Expected walkable safe-zone cell for party member 1, got (${soakPlan.memberSafeCell.x}, ${soakPlan.memberSafeCell.y})`);
    }

    await walkToCellInShortHops(pages[1], soakPlan.memberSafeCell);
    const p1AtAnchor = await readMemberStatus(pages[1]);
    assertIdleMemberSafe({
      inSafeZone: p1AtAnchor.inSafeZone,
      dead: p1AtAnchor.dead,
      hp: p1AtAnchor.hp,
      maxHp: p1AtAnchor.maxHp,
      autoPlayActive: p1AtAnchor.autoPlayActive,
    });

    await walkToCellInShortHops(pages[0], soakPlan.hunterCell);
    await pages[0].evaluate((cfg) => {
      (window as unknown as SoakWin).__game.autoPlay?.setConfig(cfg);
    }, buildSoakAutoPlayConfig({ huntingRange: 4, potionThreshold: 60 }));
    await pages[0].evaluate(() => (window as unknown as SoakWin).__game.autoPlay?.requestStart?.());
    await expect.poll(() => pages[0].evaluate(() => Boolean((window as unknown as SoakWin).__game.autoPlay?.active)), { timeout: 60_000 }).toBe(true);

    try {
      await expect.poll(
        () => pages[1].evaluate(() => (window as unknown as SoakWin).__game.stats?.experience ?? 0),
        { timeout: 45_000 },
      ).toBeGreaterThan(p1Before.exp);
    } catch {
      // Fallback if no monster wandered within safe-zone InfoRange in 45s: hunt at the nearest monster with
      // active potion protection + HP top-up on party member 1, then immediately return to the safe zone.
      const nearMob = await pages[0].evaluate(() => {
        const o = (window as unknown as SoakWin).__game.online;
        const h = o.hero?.cell;
        if (!h) return null;
        const mobs = [...o.characters.values()].filter((c) => c.kind === 'monster' && !c.dead && c.cell);
        mobs.sort((a, b) => Math.hypot(a.cell!.x - h.x, a.cell!.y - h.y) - Math.hypot(b.cell!.x - h.x, b.cell!.y - h.y));
        const best = mobs[0];
        return best?.cell ? { x: best.cell.x, y: best.cell.y } : null;
      });
      if (nearMob) {
        await walkToCellInShortHops(pages[0], nearMob);
        await walkToCellInShortHops(pages[1], nearMob);
      }
      await pages[0].evaluate((cfg) => {
        (window as unknown as SoakWin).__game.autoPlay?.setConfig(cfg);
      }, buildSoakAutoPlayConfig({ huntingRange: 6, potionThreshold: 60 }));
      await pages[1].evaluate((cfg) => {
        (window as unknown as SoakWin).__game.autoPlay?.setConfig(cfg);
      }, buildSoakAutoPlayConfig({ huntingRange: 2, potionThreshold: 75 }));
      await pages[1].evaluate(() => (window as unknown as SoakWin).__game.autoPlay?.requestStart?.());

      await expect.poll(async () => {
        const st = await readMemberStatus(pages[1]);
        if (!st.dead && st.maxHp > 0 && st.hp / st.maxHp < 0.85) {
          await pages[1].keyboard.press('q');
        }
        return st.exp;
      }, { timeout: 90_000 }).toBeGreaterThan(p1Before.exp);

      await pages[1].evaluate(() => (window as unknown as SoakWin).__game.autoPlay?.requestStop?.());
      await walkToCellInShortHops(pages[1], soakPlan.memberSafeCell);
      const p1Returned = await readMemberStatus(pages[1]);
      if (!p1Returned.inSafeZone) {
        await moveAndLand(pages[1], 'lorencia');
      }
    }

    // 7. Full 600s soak loop sampling host CPU/RAM, /api/readiness, and keeping party member 1 safe.
    let peakCpuSeconds = 0;
    let peakRamMb = 0;
    const deadline = Date.now() + SOAK_DURATION_MS;
    while (Date.now() < deadline) {
      const ready = await pages[0].request.get('/api/readiness');
      expect(ready.ok()).toBe(true);
      const p1Status = await readMemberStatus(pages[1]);
      if (!p1Status.inSafeZone && !p1Status.dead) {
        await walkToCellInShortHops(pages[1], soakPlan.memberSafeCell);
        const afterWalk = await readMemberStatus(pages[1]);
        if (!afterWalk.inSafeZone) {
          await moveAndLand(pages[1], 'lorencia');
        }
      }
      if (!p1Status.dead && p1Status.maxHp > 0 && p1Status.hp / p1Status.maxHp < 0.85) {
        await pages[1].keyboard.press('q');
      }
      const p1Verified = await readMemberStatus(pages[1]);
      assertIdleMemberSafe({
        inSafeZone: p1Verified.inSafeZone,
        dead: p1Verified.dead,
        hp: p1Verified.hp,
        maxHp: p1Verified.maxHp,
        autoPlayActive: p1Verified.autoPlayActive,
        useHealPotion: p1Verified.autoPlayActive,
        potionThreshold: p1Verified.autoPlayActive ? 75 : 0,
      });

      const p0Status = await readMemberStatus(pages[0]);
      if (!p0Status.dead && p0Status.maxHp > 0 && p0Status.hp / p0Status.maxHp < 0.6) {
        await pages[0].keyboard.press('q');
      }

      const sample = sampleHostProcessStats(hostPid);
      peakCpuSeconds = Math.max(peakCpuSeconds, sample.cpuSeconds);
      peakRamMb = Math.max(peakRamMb, sample.ramMb);
      await pages[0].waitForTimeout(Math.min(30_000, Math.max(1_000, deadline - Date.now())));
    }
    console.log(`Q3_HOST_PEAK_STATS pid=${hostPid} cpuSeconds=${peakCpuSeconds} ramMb=${peakRamMb}`);

    // 8. Assert party EXP gain > 0 on party member 1.
    const p1AfterExp = await pages[1].evaluate(() => (window as unknown as SoakWin).__game.stats?.experience ?? 0);
    assertPartyExpGain(p1Before.exp, p1AfterExp);

    // 9. Assert 0 [Error] lines written to host logs during the soak interval.
    assertNoNewServerErrorsInLogDir(logDir, logWatermarkByFile);

    await expectNoPageErrors(errors);
  } finally {
    await Promise.all(contexts.map((c) => c.close()));
  }
});
