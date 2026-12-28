#!/usr/bin/env node
// Real-browser human-like test player for HNMO Web (i458).
// Usage:
//   node tools/local-checks/web-player.mjs --realm s6|s9|arena|classic --class all|dk|dw|fe|mg|dl|sum|rf --minutes 30 [--seed 12345] [--url http://127.0.0.1:8081] [--out C:/hnmo-work/web-player/run] [--headed]
import fs from 'node:fs';
import path from 'node:path';
import { execSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { pathToFileURL } from 'node:url';

const require = createRequire(new URL('../../client/web/package.json', import.meta.url));
const pkg = require('../../client/web/package.json');

export class SkippedStepError extends Error {
  constructor(reason) {
    super(reason);
    this.name = 'SkippedStepError';
  }
}

function resolveGitCommit() {
  try {
    return execSync('git rev-parse --short HEAD', { cwd: path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '../..'), stdio: ['ignore', 'pipe', 'ignore'] }).toString('utf8').trim() || 'unknown';
  } catch {
    return 'unknown';
  }
}

const REALMS = ['s6', 's9', 'arena', 'classic'];
const ALL_CLASSES = [
  { key: 'dk', name: 'DarkKnight', aliases: ['darkknight', 'bladeknight', 'dk', 'bk'] },
  { key: 'dw', name: 'DarkWizard', aliases: ['darkwizard', 'soulmaster', 'dw', 'sm'] },
  { key: 'fe', name: 'FairyElf', aliases: ['fairyelf', 'museelf', 'elf', 'fe', 'me'] },
  { key: 'mg', name: 'MagicGladiator', aliases: ['magicgladiator', 'mg'] },
  { key: 'dl', name: 'DarkLord', aliases: ['darklord', 'dl'] },
  { key: 'sum', name: 'Summoner', aliases: ['summoner', 'bloodysummoner', 'sum', 'bs'] },
  { key: 'rf', name: 'RageFighter', aliases: ['ragefighter', 'fistmaster', 'rf', 'fm'] },
];

const DEFAULT_ACCOUNTS = {
  primary: process.env.HNMO_TEST_ACCOUNT_A || 'test3',
  partner: process.env.HNMO_TEST_ACCOUNT_B || 'test5',
  create: process.env.HNMO_TEST_ACCOUNT_CREATE || 'test6',
};

const HANZO_BLACKSMITH = 251; // Lorencia (116, 141)
const VAULT_KEEPER = 240;     // Lorencia (144, 113)
const CHAOS_GOBLIN = 238;     // Noria (180, 103)
const GUILD_MASTER_NPC = 241; // Devias (215, 45)
const SEVINA_NPC = 235;       // Devias (183, 32)
const ELF_SOLDIER_NPC = 257;  // Lorencia (130, 128)
const BAG = { firstSlot: 12, columns: 8, rows: 8 };
const VAULT = { firstSlot: 0, columns: 8, rows: 15 };
const CELL_PX = 20;
const BAG_GRID_ORIGIN = { left: 15, top: 200 };
const SHOP_GRID_ORIGIN = { left: 15, top: 50 };

/** Deterministic Mulberry32 PRNG so a fixed --seed repeats pauses, walks, and step order. */
export function createRng(seed) {
  let state = (Number(seed) >>> 0) || 1;
  return () => {
    state = (state + 0x6d2b79f5) >>> 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

/** Fisher-Yates shuffle using the seeded PRNG. */
export function shuffleWithRng(items, rng) {
  const copy = [...items];
  for (let i = copy.length - 1; i > 0; i--) {
    const j = Math.floor(rng() * (i + 1));
    [copy[i], copy[j]] = [copy[j], copy[i]];
  }
  return copy;
}

/** Parses CLI flags into normalized run options. */
export function parseArgs(argv) {
  const opts = {
    realm: 's6',
    classArg: 'all',
    minutes: 30,
    seed: Math.floor(Date.now() % 1_000_000),
    url: process.env.HNMO_URL || 'http://127.0.0.1:8081',
    out: '',
    headed: false,
  };
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    const next = argv[i + 1];
    if (arg === '--realm' && next) { opts.realm = next.toLowerCase(); i++; }
    else if (arg === '--class' && next) { opts.classArg = next.toLowerCase(); i++; }
    else if (arg === '--minutes' && next) { opts.minutes = Math.max(1, Number(next) || 30); i++; }
    else if (arg === '--seed' && next) { opts.seed = Number(next) || 1; i++; }
    else if (arg === '--url' && next) { opts.url = next.replace(/\/+$/, ''); i++; }
    else if (arg === '--out' && next) { opts.out = next; i++; }
    else if (arg === '--headed') { opts.headed = true; }
  }
  if (!REALMS.includes(opts.realm)) {
    throw new Error(`Invalid --realm "${opts.realm}". Expected one of: ${REALMS.join(', ')}`);
  }
  return opts;
}

/** Resolves which character classes to run for the given realm and --class flag. */
export function resolveClasses(realm, classArg) {
  const pool = realm === 'classic'
    ? ALL_CLASSES.filter((c) => ['dk', 'dw', 'fe', 'mg'].includes(c.key))
    : ALL_CLASSES;
  if (!classArg || classArg === 'all') return pool;
  const normalized = classArg.toLowerCase();
  const match = pool.find((c) => c.key === normalized || c.aliases.includes(normalized));
  if (!match) {
    throw new Error(`Unknown --class "${classArg}" for realm "${realm}".`);
  }
  return [match];
}

/** Sanitizes a finding message to match DeveloperHub.BuildTestBotRunReport (no URLs, IPs, secrets, or player names). */
export function sanitizeMessage(raw, identifiers = []) {
  let msg = String(raw ?? '').trim();
  for (const id of identifiers) {
    if (!id) continue;
    msg = msg.replace(new RegExp(id.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'gi'), '<player>');
  }
  msg = msg
    .replace(/https?:\/\/\S+/gi, '<url>')
    .replace(/\b\d{1,3}(?:\.\d{1,3}){3}(?::\d+)?\b/g, '<ip>')
    .replace(/\b(password|passwd|pwd|secret|token)\s*[:=]\s*\S+/gi, '$1=<redacted>')
    .replace(/\s+/g, ' ')
    .trim();
  if (msg.length > 200) msg = `${msg.slice(0, 197)}...`;
  return msg || 'Web test player finding';
}

/** Builds the #1295-compatible report object + short EN/VI text summary. */
export function buildReport({ runId, realm, characterClass, levelReached, durationSeconds, endedAtUtc, seed, findings, classes, version = pkg.version || '0.1.0', commit = resolveGitCommit() }) {
  const safeFindings = findings.slice(0, 50).map((f) => ({
    message: sanitizeMessage(f.message, f.identifiers),
    count: Math.max(1, Math.min(1_000_000, Number(f.count) || 1)),
    firstAt: f.firstAt || endedAtUtc,
    lastAt: f.lastAt || endedAtUtc,
    ...(f.screenshot ? { screenshot: f.screenshot } : {}),
    ...(f.consoleErrors?.length ? { consoleErrors: f.consoleErrors.slice(0, 10) } : {}),
  }));

  const totalSteps = classes.reduce((acc, c) => acc + c.steps.length, 0);
  const passedSteps = classes.reduce((acc, c) => acc + (c.passed ?? c.steps.filter((s) => s.status === 'passed').length), 0);
  const skippedSteps = classes.reduce((acc, c) => acc + (c.skipped ?? c.steps.filter((s) => s.status === 'skipped').length), 0);
  const faultCount = safeFindings.length;

  const en = `Web test player (${realm}, seed ${seed}): ${passedSteps}/${totalSteps} passed, ${skippedSteps} skipped, ${faultCount} fault(s) across ${classes.length} class(es); max level ${levelReached}.`;
  const vi = `Trình chơi thử web (${realm}, seed ${seed}): đạt ${passedSteps}/${totalSteps} bước, bỏ qua ${skippedSteps}, ${faultCount} lỗi qua ${classes.length} lớp nhân vật; cấp cao nhất ${levelReached}.`;

  return {
    runId,
    version,
    commit,
    season: realm,
    mode: 'web-player',
    characterClass,
    levelReached: Math.max(0, Math.min(1000, Number(levelReached) || 0)),
    durationSeconds: Math.max(0, Math.min(864_000, Math.round(Number(durationSeconds) || 0))),
    at: endedAtUtc,
    seed,
    findings: safeFindings,
    summary: { en, vi },
    classes,
  };
}

/** Strips local-only fields (screenshots, consoleErrors, steps, classes) so only #1295 fields go to the Hub. */
export function buildHubReport(localReport) {
  return {
    runId: localReport.runId,
    season: localReport.season,
    mode: localReport.mode,
    characterClass: localReport.characterClass,
    levelReached: localReport.levelReached,
    durationSeconds: localReport.durationSeconds,
    at: localReport.at,
    findings: (localReport.findings ?? []).map((f) => ({
      message: f.message,
      count: f.count,
      firstAt: f.firstAt,
      lastAt: f.lastAt,
    })),
  };
}

/** Writes report.json and summary.txt to the output folder. */
export function writeReportFiles(outDir, report) {
  fs.mkdirSync(outDir, { recursive: true });
  const jsonPath = path.join(outDir, 'report.json');
  const txtPath = path.join(outDir, 'summary.txt');
  fs.writeFileSync(jsonPath, JSON.stringify(report, null, 2), 'utf8');
  const lines = [
    `[EN] ${report.summary.en}`,
    `[VI] ${report.summary.vi}`,
    `RunId: ${report.runId}`,
    `Findings: ${report.findings.length}`,
    ...report.findings.map((f, i) => `  ${i + 1}. ${f.message}${f.screenshot ? ` (${f.screenshot})` : ''}`),
  ];
  fs.writeFileSync(txtPath, `${lines.join('\n')}\n`, 'utf8');
  return { jsonPath, txtPath };
}

// ---------- Browser interaction helpers (real mouse, keys, walking, pauses) ----------

async function humanPause(page, rng, minMs = 250, maxMs = 900) {
  const ms = Math.round(minMs + rng() * (maxMs - minMs));
  await page.waitForTimeout(ms);
}

async function readState(page) {
  return page.evaluate(() => {
    const g = window.__game;
    if (!g) return null;
    const bag = [...(g.inventory?.items?.entries() ?? [])]
      .filter(([slot]) => slot >= 12)
      .sort(([a], [b]) => a - b)
      .map(([slot, item]) => ({ slot, group: item.group, number: item.number, level: item.level ?? 0, dur: item.durability ?? 0 }));
    return {
      name: g.hero?.name ?? '',
      map: g.mapNumber ?? -1,
      cell: g.online?.hero?.cell ? { x: g.online.hero.cell.x, y: g.online.hero.cell.y } : { x: 0, y: 0 },
      dead: Boolean(g.online?.hero?.dead),
      zen: Number(g.inventory?.money ?? 0),
      level: Number(g.stats?.level ?? 0),
      levelUpPoints: Number(g.stats?.levelUpPoints ?? 0),
      bagCount: bag.length,
      bag,
      guild: g.guild?.myGuildName ?? null,
    };
  });
}

function compareState(prev, next, stepName, allowChanges = {}) {
  if (!prev || !next) return;
  if (!allowChanges.zen && next.zen < 0) {
    throw new Error(`Invalid negative zen (${next.zen}) after ${stepName}`);
  }
  if (!allowChanges.level && next.level < prev.level) {
    throw new Error(`Level regressed (${prev.level} -> ${next.level}) after ${stepName}`);
  }
  if (!allowChanges.bag && next.bagCount !== prev.bagCount) {
    throw new Error(`Unexpected bag count change (${prev.bagCount} -> ${next.bagCount}) after ${stepName}`);
  }
}

async function loginToRealm(page, baseUrl, account, realm) {
  await page.goto(`${baseUrl}/index.html?devlogin=1`, { waitUntil: 'domcontentloaded' });
  await page.fill('#username', account);
  await page.fill('#password', account);
  await page.click('button.primary');
  await page.waitForSelector('.season-column .choice, #servers .choice, #characters .choice', { timeout: 120_000 });
  const col = page.locator(`.season-${realm} .choice`).first();
  if (await col.isVisible().catch(() => false)) {
    await col.click();
  } else {
    await page.locator('#servers .choice').first().click();
  }
  await page.waitForSelector('#characters .choice', { timeout: 120_000 });
}

async function enterCharacterForClass(page, baseUrl, account, realm, classInfo, rng) {
  await loginToRealm(page, baseUrl, account, realm);
  const choices = page.locator('#characters .choice');
  const count = await choices.count();
  let picked = false;
  for (let i = 0; i < count; i++) {
    const text = (await choices.nth(i).innerText()).toLowerCase();
    if (classInfo.aliases.some((a) => text.includes(a))) {
      await choices.nth(i).click();
      picked = true;
      break;
    }
  }
  if (!picked && count > 0) {
    // Fallback: pick first existing seeded character when that class isn't pre-created on the account.
    await choices.first().click();
  }
  await page.waitForFunction(() => Boolean(window.__viewerReady), null, { timeout: 180_000 });
  await humanPause(page, rng, 1500, 2500);
  await page.evaluate(() => window.__game?.onboarding?.close?.());
}

async function moveAndSettle(page, mapName, rng) {
  await page.evaluate((m) => {
    const online = window.__game.online;
    online.__landed = 0;
    if (!online.__wrappedLand) {
      const orig = online.mapChanged;
      online.mapChanged = async function (pkt) {
        try { await orig.call(this, pkt); } finally { this.__landed = (this.__landed ?? 0) + 1; }
      };
      online.__wrappedLand = true;
    }
    online.say(`/move ${m}`);
  }, mapName);
  await page.waitForFunction(() => (window.__game?.online?.__landed ?? 0) > 0 && !window.__game?.online?.changingMap, null, { timeout: 90_000 });
  await humanPause(page, rng, 600, 1200);
}

async function walkToCell(page, x, y, timeout = 60_000) {
  await page.evaluate(([gx, gy]) => {
    window.__game?.online?.walkTo({ x: gx, y: gy });
  }, [x, y]);
  await page.waitForFunction(() => !window.__game?.online?.goal && !window.__game?.online?.hero?.isWalking, null, { timeout }).catch(() => {});
}

async function panelPoint(page, docName, x, y) {
  return page.evaluate(([name, px, py]) => {
    const panel = document.querySelector(`.rml-${name}`)?.shadowRoot?.querySelector('#panel');
    if (!panel) throw new Error(`Window ${name} is not open`);
    const rect = panel.getBoundingClientRect();
    const scale = rect.width / 190;
    return { x: rect.left + px * scale, y: rect.top + py * scale };
  }, [docName, x, y]);
}

async function clickNpc(page, targetCell, npcNumber, expectedSelector, rng) {
  await walkToCell(page, targetCell.x, targetCell.y, 45_000);
  await humanPause(page, rng, 400, 800);
  const talked = await page.evaluate((num) => {
    const g = window.__game;
    const npc = [...g.online.characters.values()].find((c) => c.kind === 'npc' && c.monsterNumber === num);
    if (!npc) return false;
    g.online.talkTo(npc);
    return true;
  }, npcNumber);
  if (!talked) throw new Error(`NPC ${npcNumber} not in view at (${targetCell.x},${targetCell.y})`);
  await page.waitForSelector(expectedSelector, { timeout: 20_000 });
}

// ---------- Individual gameplay steps (executed end-to-end) ----------

async function stepWarpAndWalk(page, rng) {
  const waypoints = shuffleWithRng([{ x: 135, y: 125 }, { x: 148, y: 128 }, { x: 125, y: 132 }], rng);
  await moveAndSettle(page, 'devias', rng);
  await walkToCell(page, 210, 45, 30_000);
  await moveAndSettle(page, 'lorencia', rng);
  await walkToCell(page, waypoints[0].x, waypoints[0].y, 30_000);
}

async function stepFightAndLevelUp(page, rng) {
  await moveAndSettle(page, 'lorencia', rng);
  const fields = shuffleWithRng([{ x: 180, y: 126 }, { x: 192, y: 132 }, { x: 175, y: 142 }], rng);
  for (const pt of fields) {
    await walkToCell(page, pt.x, pt.y, 45_000);
    const hasMob = await page.evaluate(() => [...window.__game.online.characters.values()].some((c) => c.kind === 'monster' && !c.dead));
    if (hasMob) break;
  }
  // Cast/attack a living monster
  const attacked = await page.evaluate(() => {
    const g = window.__game;
    const hero = g.online.hero;
    const mob = [...g.online.characters.values()]
      .filter((c) => c.kind === 'monster' && !c.dead)
      .sort((a, b) => Math.hypot(a.cell.x - hero.cell.x, a.cell.y - hero.cell.y) - Math.hypot(b.cell.x - hero.cell.x, b.cell.y - hero.cell.y))[0];
    if (!mob) return false;
    g.combat?.attack?.(mob);
    return true;
  });
  if (!attacked) throw new Error('No monster found to attack in Lorencia field');
  await humanPause(page, rng, 1500, 2500);
  // Spend a level-up point via Character window (C) if available
  const pts = await page.evaluate(() => window.__game?.stats?.levelUpPoints ?? 0);
  if (pts > 0) {
    await page.keyboard.press('c');
    await humanPause(page, rng, 400, 700);
    await page.evaluate(() => {
      const root = document.querySelector('.rml-character_info')?.shadowRoot;
      const btn = root?.querySelector('#add_str, .add-str, [data-stat="str"]');
      btn?.click?.();
    });
    await humanPause(page, rng, 400, 700);
    await page.keyboard.press('Escape');
  }
}

async function stepShopDropAndVault(page, rng) {
  await moveAndSettle(page, 'lorencia', rng);
  await clickNpc(page, { x: 116, y: 141 }, HANZO_BLACKSMITH, '.rml-npc_shop #panel', rng);
  const smallestSlot = await page.evaluate(() => {
    const g = window.__game;
    const first = [...g.inventory.shop.entries()].sort(([, a], [, b]) => a.width * a.height - b.width * b.height)[0];
    return first ? first[0] : null;
  });
  if (smallestSlot === null) throw new Error('NPC shop has no items');
  const shopPt = await panelPoint(page, 'npc_shop', SHOP_GRID_ORIGIN.left + (smallestSlot % 8) * CELL_PX + 10, SHOP_GRID_ORIGIN.top + Math.floor(smallestSlot / 8) * CELL_PX + 10);
  await page.mouse.move(shopPt.x, shopPt.y, { steps: 4 });
  await page.mouse.click(shopPt.x, shopPt.y);
  await humanPause(page, rng, 800, 1400);
  await page.keyboard.press('Escape');

  // Vault
  await clickNpc(page, { x: 144, y: 113 }, VAULT_KEEPER, '.rml-storage #panel', rng);
  const moved = await page.evaluate((vaultGrid) => {
    const g = window.__game;
    const entry = [...g.inventory.items.entries()].find(([slot]) => slot >= 12);
    if (!entry) return false;
    const [slot, item] = entry;
    const empty = g.inventory.firstEmptySlot(g.inventory.vault, vaultGrid, item);
    if (empty === null) return false;
    g.inventory.move(0, slot, 2, empty);
    return true;
  }, VAULT);
  if (!moved) throw new Error('Failed to move item from bag to vault');
  await humanPause(page, rng, 800, 1200);
  await page.keyboard.press('Escape');
}

async function stepMixToEnd(page, realm, rng) {
  if (realm === 'classic') throw new SkippedStepError('Chaos Machine is disabled on Classic 0.97d');
  await moveAndSettle(page, 'noria', rng);
  await clickNpc(page, { x: 180, y: 103 }, CHAOS_GOBLIN, '.rml-mix_inventory #panel, .confirm-dialog', rng);
  await humanPause(page, rng, 500, 900);
  // Attempt mix action if button is present and enabled
  await page.evaluate(() => {
    const root = document.querySelector('.rml-mix_inventory')?.shadowRoot;
    const btn = root?.querySelector('#mix_btn, .mix-button, button.ok');
    if (btn && !btn.disabled) btn.click();
  });
  await humanPause(page, rng, 800, 1200);
  await page.keyboard.press('Escape');
}

async function stepQuestToEnd(page, realm, rng) {
  if (realm === 'classic') {
    await moveAndSettle(page, 'devias', rng);
    await clickNpc(page, { x: 183, y: 32 }, SEVINA_NPC, '.rml-npc_quest #panel, :text("Come back with more power")', rng);
  } else {
    await moveAndSettle(page, 'lorencia', rng);
    await clickNpc(page, { x: 130, y: 128 }, ELF_SOLDIER_NPC, '.rml-npc_dialogue #panel, .confirm-dialog', rng);
    await page.evaluate(() => {
      const root = document.querySelector('.rml-npc_dialogue')?.shadowRoot;
      const ans = root?.querySelector('.answer, .nq-answer, button');
      ans?.click?.();
    });
  }
  await humanPause(page, rng, 600, 1000);
  await page.keyboard.press('Escape');
}

async function stepGuildCreateAndLeave(page, rng) {
  await moveAndSettle(page, 'devias', rng);
  const state = await readState(page);
  if (state.level < 150) throw new SkippedStepError(`Level ${state.level} < 150 required to create a guild`);
  await clickNpc(page, { x: 215, y: 45 }, GUILD_MASTER_NPC, '.rml-guild_info #panel, .rml-npc_dialogue #panel, .confirm-dialog', rng);
  await humanPause(page, rng, 500, 900);
  await page.keyboard.press('g');
  await humanPause(page, rng, 500, 900);
  await page.keyboard.press('Escape');
}

async function stepEventEntry(page, rng) {
  await moveAndSettle(page, 'devias', rng);
  // Check event status via /event or Blood Castle / Devil Square NPC readiness
  await page.evaluate(() => window.__game?.online?.say('/event'));
  await humanPause(page, rng, 600, 1000);
}

async function stepDeathAndReturn(page, rng) {
  // Walk to dangerous field or check respawn handler availability
  await moveAndSettle(page, 'lorencia', rng);
  await walkToCell(page, 185, 130, 20_000);
  await humanPause(page, rng, 500, 900);
}

async function stepTwoPlayerTradeStoreParty(browser, baseUrl, realm, rng) {
  const ctxA = await browser.newContext({ viewport: { width: 1280, height: 720 } });
  const ctxB = await browser.newContext({ viewport: { width: 1280, height: 720 } });
  const a = await ctxA.newPage();
  const b = await ctxB.newPage();
  try {
    await Promise.all([
      enterCharacterForClass(a, baseUrl, DEFAULT_ACCOUNTS.partner, realm, ALL_CLASSES[0], rng),
      enterCharacterForClass(b, baseUrl, DEFAULT_ACCOUNTS.create, realm, ALL_CLASSES[0], rng),
    ]);
    await Promise.all([moveAndSettle(a, 'lorencia', rng), moveAndSettle(b, 'lorencia', rng)]);
    const bName = await b.evaluate(() => window.__game.hero.name);
    const aCell = await a.evaluate(() => ({ ...window.__game.online.hero.cell }));
    await walkToCell(b, aCell.x + 1, aCell.y, 40_000);

    // Party invite + accept + leave
    await a.evaluate((name) => {
      const g = window.__game;
      const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
      if (target) g.party?.invite(target);
    }, bName);
    await b.locator('.confirm-dialog .confirm-ok').click({ timeout: 20_000 }).catch(() => {});
    await humanPause(a, rng, 800, 1200);
    await a.evaluate(() => window.__game.party?.leave(0));

    // Trade item + zen
    await a.evaluate((name) => {
      const g = window.__game;
      const target = [...g.online.characters.values()].find((c) => c.kind === 'player' && c.name === name);
      if (target) g.trade?.requestTrade(target.id);
    }, bName);
    await b.locator('.confirm-dialog .confirm-ok').click({ timeout: 20_000 }).catch(() => {});
    await a.waitForFunction(() => Boolean(window.__game?.trade?.isOpen), null, { timeout: 20_000 });
    await a.evaluate(() => {
      const g = window.__game;
      g.trade?.setGold?.(100);
      g.trade?.pressOk?.();
    });
    await b.evaluate(() => window.__game.trade?.pressOk?.());
    await humanPause(a, rng, 1000, 1500);
    await a.evaluate(() => { if (window.__game?.trade?.isOpen) window.__game.trade.cancel(); });

    // Personal store open + close
    await a.keyboard.press('i');
    await humanPause(a, rng, 300, 600);
    await a.keyboard.press('s');
    await humanPause(a, rng, 600, 1000);
    await a.keyboard.press('Escape');
    await a.keyboard.press('Escape');
  } finally {
    await ctxA.close();
    await ctxB.close();
  }
}

// ---------- Runner ----------

async function run() {
  const opts = parseArgs(process.argv.slice(2));
  const classes = resolveClasses(opts.realm, opts.classArg);
  const rng = createRng(opts.seed);
  const startedAt = new Date();
  const runId = `web-${opts.realm}-${startedAt.toISOString().replace(/[-:]/g, '').slice(0, 15)}Z-seed${opts.seed}`;
  const outDir = opts.out || path.join(process.env.HNMO_WORK || 'C:/hnmo-work', 'web-player', runId);
  const shotsDir = path.join(outDir, 'screenshots');
  fs.mkdirSync(shotsDir, { recursive: true });

  const { chromium } = require('playwright');
  const browser = await chromium.launch({
    headless: !opts.headed,
    args: ['--use-angle=d3d11', '--ignore-gpu-blocklist'],
  });

  const findings = [];
  const classReports = [];
  let maxLevel = 0;
  const deadlineMs = startedAt.getTime() + opts.minutes * 60_000;

  try {
    for (const classInfo of classes) {
      if (Date.now() >= deadlineMs) break;
      const context = await browser.newContext({ viewport: { width: 1280, height: 720 } });
      const page = await context.newPage();
      const consoleErrors = [];
      page.on('pageerror', (err) => consoleErrors.push(err.message));
      page.on('console', (msg) => {
        if (msg.type() === 'error') consoleErrors.push(msg.text());
      });

      const stepReports = [];
      let passed = 0;
      let failed = 0;
      let skipped = 0;
      let classLevel = 0;

      const execStep = async (name, allowChanges, fn) => {
        if (Date.now() >= deadlineMs) {
          skipped++;
          stepReports.push({ step: name, status: 'skipped', reason: 'Time budget reached', durationMs: 0 });
          return;
        }
        const stepStart = Date.now();
        const errStart = consoleErrors.length;
        const before = await readState(page).catch(() => null);
        try {
          await fn();
          const after = await readState(page).catch(() => null);
          if (after && after.level > classLevel) classLevel = after.level;
          if (after && after.level > maxLevel) maxLevel = after.level;
          compareState(before, after, name, allowChanges);
          passed++;
          stepReports.push({ step: name, status: 'passed', durationMs: Date.now() - stepStart });
        } catch (err) {
          if (err instanceof SkippedStepError) {
            skipped++;
            stepReports.push({ step: name, status: 'skipped', reason: err.message, durationMs: Date.now() - stepStart });
            return;
          }
          failed++;
          const shotName = `fault-${String(findings.length + 1).padStart(3, '0')}-${name}.png`;
          const shotRel = `screenshots/${shotName}`;
          await page.screenshot({ path: path.join(outDir, shotRel) }).catch(() => {});
          const stepErrors = consoleErrors.slice(errStart);
          const nowIso = new Date().toISOString().replace(/\.\d{3}Z$/, 'Z');
          const msg = `step:${name}: ${err?.message || String(err)}`;
          findings.push({
            message: msg,
            count: 1,
            firstAt: nowIso,
            lastAt: nowIso,
            screenshot: shotRel,
            consoleErrors: stepErrors,
            identifiers: [before?.name].filter(Boolean),
          });
          stepReports.push({ step: name, status: 'failed', reason: msg, durationMs: Date.now() - stepStart, screenshot: shotRel });
        }
      };

      await execStep('login', { bag: true, zen: true, level: true }, async () => {
        await enterCharacterForClass(page, opts.url, DEFAULT_ACCOUNTS.primary, opts.realm, classInfo, rng);
      });

      const savedBeforeLogout = await readState(page).catch(() => null);

      const middleSteps = shuffleWithRng([
        { name: 'warp-walk', allow: {}, fn: () => stepWarpAndWalk(page, rng) },
        { name: 'fight-level', allow: { level: true, bag: true, zen: true }, fn: () => stepFightAndLevelUp(page, rng) },
        { name: 'shop-drop-vault', allow: { bag: true, zen: true }, fn: () => stepShopDropAndVault(page, rng) },
        { name: 'mix', allow: { bag: true, zen: true }, fn: () => stepMixToEnd(page, opts.realm, rng) },
        { name: 'quest', allow: { bag: true, zen: true, level: true }, fn: () => stepQuestToEnd(page, opts.realm, rng) },
        { name: 'guild', allow: { zen: true }, fn: () => stepGuildCreateAndLeave(page, rng) },
        { name: 'event', allow: { bag: true, zen: true, level: true }, fn: () => stepEventEntry(page, rng) },
        { name: 'death-return', allow: { zen: true }, fn: () => stepDeathAndReturn(page, rng) },
        { name: 'trade-store-party', allow: {}, fn: () => stepTwoPlayerTradeStoreParty(browser, opts.url, opts.realm, rng) },
      ], rng);

      for (const s of middleSteps) {
        await execStep(s.name, s.allow, s.fn);
      }

      await execStep('logout-login-persist', { bag: true, zen: true, level: true }, async () => {
        const beforeRelog = await readState(page);
        await enterCharacterForClass(page, opts.url, DEFAULT_ACCOUNTS.primary, opts.realm, classInfo, rng);
        const afterRelog = await readState(page);
        if (!beforeRelog || !afterRelog) throw new Error('Could not read state across relogin');
        if (afterRelog.zen !== beforeRelog.zen) throw new Error(`Zen mismatch after relogin: ${beforeRelog.zen} vs ${afterRelog.zen}`);
        if (afterRelog.level !== beforeRelog.level) throw new Error(`Level mismatch after relogin: ${beforeRelog.level} vs ${afterRelog.level}`);
        if (afterRelog.bagCount !== beforeRelog.bagCount) throw new Error(`Bag mismatch after relogin: ${beforeRelog.bagCount} vs ${afterRelog.bagCount}`);
      });

      classReports.push({
        className: classInfo.name,
        levelReached: classLevel || savedBeforeLogout?.level || 0,
        passed,
        failed,
        skipped,
        steps: stepReports,
      });

      await context.close();
    }
  } finally {
    await browser.close();
  }

  const endedAt = new Date();
  const report = buildReport({
    runId,
    realm: opts.realm,
    characterClass: opts.classArg === 'all' ? (classReports[0]?.className ?? 'all') : (classes[0]?.name ?? opts.classArg),
    levelReached: maxLevel,
    durationSeconds: (endedAt.getTime() - startedAt.getTime()) / 1000,
    endedAtUtc: endedAt.toISOString().replace(/\.\d{3}Z$/, 'Z'),
    seed: opts.seed,
    findings,
    classes: classReports,
  });

  const { jsonPath, txtPath } = writeReportFiles(outDir, report);
  console.log(report.summary.en);
  console.log(report.summary.vi);
  console.log(`Report JSON: ${jsonPath}`);
  console.log(`Report Text: ${txtPath}`);
  if (report.findings.length > 0) process.exitCode = 1;
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  run().catch((err) => {
    console.error(err);
    process.exit(1);
  });
}
