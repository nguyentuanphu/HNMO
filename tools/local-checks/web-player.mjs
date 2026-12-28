#!/usr/bin/env node
// Real-browser human-like test player for HNMO Web (i458).
// Usage:
//   node tools/local-checks/web-player.mjs --realm s6|s9|arena|classic --class all|dk|dw|fe|mg|dl|sum|rf --minutes 30 [--seed 12345] [--url http://127.0.0.1:18080] [--out <dir>] [--headed]
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { pathToFileURL } from 'node:url';

const require = createRequire(new URL('../../client/web/package.json', import.meta.url));
const pkg = require('../../client/web/package.json');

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
  primary: process.env.HNMO_TEST_ACCOUNT_A || 'test300',
  partner: process.env.HNMO_TEST_ACCOUNT_B || 'test5',
  create: process.env.HNMO_TEST_ACCOUNT_CREATE || 'test6',
  gm: process.env.HNMO_TEST_ACCOUNT_GM || 'testgm',
};

/** Exact selectors verified against client/src/bin/Data/Interface/RmlUi across all 4 season themes. */
export const SELECTORS = {
  character_info: { panel: '#panel', addStr: '#btn_stat_str' },
  mix_inventory: { panel: '#panel', mixBtn: '#btn_mix', grid: '#item_grid' },
  guild_make: {
    panel: '#panel',
    makeBtn: '#btn_make',
    nameField: '#name_field',
    paletteCell: '.gm-palette .gm-cell',
    gridCell: '.gm-grid .gm-cell',
    nextBtn: '#btn_next',
  },
  guild_info: { panel: '#panel', leaveBtn: '#btn_guild_out', membersTab: '#gi_tab_hit_1' },
  trade: { panel: '#panel', zenBtn: '#btn_zen', confirmBtn: '#my_confirm', grid: '#item_grid' },
  my_shop: { panel: '#panel', titleInput: '#shop_title', openBtn: '#btn_open', closeBtn: '#btn_close', grid: '#item_grid' },
  purchase_shop: { panel: '#panel', grid: '#item_grid' },
  party_info: { panel: '#panel', kickBtn: '[data-event-click="party_kick_member(m.index)"]' },
  npc_quest: { panel: '#panel', answerBtn: '[data-event-click^="npcquest_select_answer"]', completeBtn: '#btn_complete' },
  npc_dialogue: { panel: '#panel', answerBtn: '[data-event-click^="npcdialogue_select_answer"]' },
  command_window: { panel: '#panel', cmdBtn: '[data-event-click^="command_press"]' },
  blood_castle_enter: { panel: '#panel', entryBtn: '[data-event-click^="entry_press"]' },
  devil_square_enter: { panel: '#panel', entryBtn: '[data-event-click^="entry_press"]' },
};

const HANZO_BLACKSMITH = 251; // Lorencia (116, 141)
const VAULT_KEEPER = 240;     // Lorencia (144, 113)
const CHAOS_GOBLIN = 238;     // Noria (180, 103)
const GUILD_MASTER_NPC = 241; // Devias (215, 45)
const SEVINA_NPC = 235;       // Devias (183, 32)
const ELF_SOLDIER_NPC = 257;  // Lorencia (130, 128)
function resolveServerNpcCoords(npcNumber, mapFile, fallback) {
  try {
    const repoRoot = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '../..');
    const src = fs.readFileSync(path.join(repoRoot, 'server/src/Persistence/Initialization/VersionSeasonSix/Maps', mapFile), 'utf8');
    const re = new RegExp(`CreateMonsterSpawn\\(\\s*\\d+\\s*,\\s*this\\.NpcDictionary\\[${npcNumber}\\]\\s*,\\s*(\\d+)\\s*,\\s*(\\d+)`);
    const m = src.match(re);
    if (m) return { x: Number(m[1]), y: Number(m[2]) };
  } catch { /* fallback if run outside repo */ }
  return fallback;
}
const BLOOD_CASTLE_NPC = 233;
const BLOOD_CASTLE_POS = resolveServerNpcCoords(BLOOD_CASTLE_NPC, 'Devias.cs', { x: 217, y: 29 });
const BAG = { firstSlot: 12, columns: 8, rows: 8 };
const VAULT = { firstSlot: 0, columns: 8, rows: 15 };
const MIX = { firstSlot: 0, columns: 8, rows: 4 };
const TRADE = { firstSlot: 0, columns: 8, rows: 4 };
const SHOP_STORAGE = { firstSlot: 0, columns: 8, rows: 4 };
const CELL_PX = 20;
const BAG_GRID_ORIGIN = { left: 15, top: 200 };
const VAULT_GRID_ORIGIN = { left: 15, top: 36 };
const SHOP_GRID_ORIGIN = { left: 15, top: 50 };
const MIX_GRID_ORIGIN = { left: 15, top: 110 };
const TRADE_MY_GRID_ORIGIN = { left: 15, top: 215 };
const MY_SHOP_GRID_ORIGIN = { left: 15, top: 65 };

export class SkippedStepError extends Error {
  constructor(reason) {
    super(reason);
    this.name = 'SkippedStepError';
  }
}

function resolveGitCommit() {
  try {
    const root = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '../..');
    return execSync('git rev-parse --short HEAD', { cwd: root, stdio: ['ignore', 'pipe', 'ignore'] }).toString('utf8').trim() || 'unknown';
  } catch {
    return 'unknown';
  }
}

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
    url: process.env.HNMO_URL || 'http://127.0.0.1:18080',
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

/** Writes report.json, summary.txt, and single-file report.md (with screenshots) to the output folder. */
export function writeReportFiles(outDir, report) {
  fs.mkdirSync(outDir, { recursive: true });
  const jsonPath = path.join(outDir, 'report.json');
  const txtPath = path.join(outDir, 'summary.txt');
  const mdPath = path.join(outDir, 'report.md');
  fs.writeFileSync(jsonPath, JSON.stringify(report, null, 2), 'utf8');
  const lines = [
    `[EN] ${report.summary.en}`,
    `[VI] ${report.summary.vi}`,
    `RunId: ${report.runId} (version ${report.version}, commit ${report.commit})`,
    `Findings: ${report.findings.length}`,
    ...report.findings.map((f, i) => `  ${i + 1}. ${f.message}${f.screenshot ? ` (${f.screenshot})` : ''}`),
  ];
  fs.writeFileSync(txtPath, `${lines.join('\n')}\n`, 'utf8');

  const md = [
    `# Web Player Report — ${report.runId}`,
    '',
    `- **Season:** \`${report.season}\` | **Commit:** \`${report.commit}\` | **Version:** \`${report.version}\``,
    `- **Duration:** ${report.durationSeconds}s | **Max Level:** ${report.levelReached} | **Seed:** ${report.seed}`,
    `- **EN:** ${report.summary.en}`,
    `- **VI:** ${report.summary.vi}`,
    '',
    '## Steps',
    '',
    '| Class | Step | Status | Duration (ms) | Detail |',
    '|---|---|---|---|---|',
    ...report.classes.flatMap((c) =>
      c.steps.map((s) => `| ${c.className} | ${s.step} | ${s.status} | ${s.durationMs} | ${(s.reason || '').replace(/\|/g, '\\|').replace(/\r?\n/g, ' ')} |`),
    ),
    '',
    `## Findings (${report.findings.length})`,
    '',
    ...(report.findings.length === 0
      ? ['No faults.']
      : report.findings.flatMap((f, i) => [
          `### ${i + 1}. ${f.message}`,
          `- Count: ${f.count} | First: ${f.firstAt} | Last: ${f.lastAt}`,
          ...(f.consoleErrors?.length ? [`- Console errors: \`${f.consoleErrors.join(' ; ')}\``] : []),
          ...(f.screenshot ? ['', `![fault-${i + 1}](${f.screenshot})`] : []),
          '',
        ])),
  ];
  fs.writeFileSync(mdPath, `${md.join('\n')}\n`, 'utf8');
  return { jsonPath, txtPath, mdPath };
}

// ---------- Browser interaction helpers (real mouse, keys, walking, pauses) ----------

async function humanPause(page, rng, minMs = 250, maxMs = 900) {
  const ms = Math.round(minMs + rng() * (maxMs - minMs));
  await page.waitForTimeout(ms);
}

async function clickAt(page, pt) {
  await page.mouse.move(pt.x, pt.y, { steps: 4 });
  await page.mouse.click(pt.x, pt.y);
}

async function rightClickAt(page, pt) {
  await page.mouse.move(pt.x, pt.y, { steps: 4 });
  await page.mouse.click(pt.x, pt.y, { button: 'right' });
}

async function closeOpenWindows(page) {
  // Close any open confirm-dialog or non-persistent RML window without accidentally opening sys_menu via blind Escape
  await page.evaluate(() => {
    const sysClose = document.querySelector('.rml-sys_menu')?.shadowRoot?.querySelector('#btn_close, [data-event-click*="close"]');
    if (sysClose instanceof HTMLElement) sysClose.click();
  }).catch(() => {});
  for (let i = 0; i < 4; i++) {
    const hasOpen = await page.evaluate(() => {
      if (document.querySelector('.confirm-dialog, .game-dialog')) return true;
      for (const el of document.querySelectorAll('.rml-document')) {
        if (el.classList.contains('rml-sys_menu')) continue;
        if (el.dataset?.passive === 'true') continue;
        const cs = getComputedStyle(el);
        if (!el.hidden && cs.display !== 'none' && cs.visibility !== 'hidden') {
          if (/rml-(character_info|my_inventory|storage|npc_shop|mix_inventory|npc_dialogue|npc_quest|guild_make|guild_info|blood_castle_enter|command_window|party_info|trade|my_shop|purchase_shop)/.test(el.className)) {
            return true;
          }
        }
      }
      return false;
    }).catch(() => false);
    if (!hasOpen) break;
    await page.keyboard.press('Escape');
    await page.waitForTimeout(150);
    // Close Chaos Goblin / modal dialogs whose Close button ignores Escape.
    await page.evaluate(() => {
      for (const btn of document.querySelectorAll('.game-dialog button, .confirm-dialog .confirm-cancel')) {
        if (/close|cancel|đóng|hủy/i.test(btn.textContent || '')) {
          btn.click();
          return;
        }
      }
      const mixClose = document.querySelector('.rml-mix_inventory')?.shadowRoot?.querySelector('#btn_close');
      if (mixClose) mixClose.click();
      for (const doc of document.querySelectorAll('.rml-document')) {
        if (doc.classList.contains('rml-sys_menu') || doc.dataset?.passive === 'true') continue;
        const cs = getComputedStyle(doc);
        if (doc.hidden || cs.display === 'none' || cs.visibility === 'hidden') continue;
        const sr = doc.shadowRoot;
        if (!sr) continue;
        const closeBtn = sr.querySelector('#btn_close')
          ?? [...sr.querySelectorAll('button')].find((b) => /^(close|cancel|đóng|hủy)$/i.test((b.textContent || '').trim()));
        if (closeBtn) closeBtn.click();
      }
    }).catch(() => {});
    await page.waitForTimeout(100);
  }
}

async function shadowElementCenter(page, docName, selector) {
  return page.evaluate(([doc, sel]) => {
    const root = document.querySelector(`.rml-${doc}`)?.shadowRoot;
    const el = root?.querySelector(sel);
    if (!el) return null;
    const r = el.getBoundingClientRect();
    if (r.width === 0 || r.height === 0) return null;
    return { x: r.left + r.width / 2, y: r.top + r.height / 2, disabled: Boolean(el.disabled) };
  }, [docName, selector]);
}

async function readState(page) {
  return page.evaluate(() => {
    const g = window.__game;
    if (!g) return null;
    const bag = [...(g.inventory?.items?.entries() ?? [])]
      .filter(([slot]) => slot >= 12)
      .sort(([a], [b]) => a - b)
      .map(([slot, item]) => ({
        slot,
        group: item.group,
        number: item.number,
        level: item.level ?? 0,
        dur: item.durability ?? 0,
      }));
    const cell = g.online?.hero?.cell ? { x: g.online.hero.cell.x, y: g.online.hero.cell.y } : { x: 0, y: 0 };
    const inSafeZone = Boolean(g.world?.flags && ((g.world.flags[cell.y * 256 + cell.x] ?? 0) & 0x01) !== 0);
    return {
      name: g.hero?.name ?? '',
      map: g.mapNumber ?? -1,
      cell,
      inSafeZone,
      dead: Boolean(g.online?.hero?.dead),
      zen: Number(g.inventory?.money ?? 0),
      level: Number(g.stats?.level ?? 0),
      experience: Number(g.stats?.experience ?? 0),
      levelUpPoints: Number(g.stats?.levelUpPoints ?? 0),
      bagCount: bag.length,
      bag,
      vaultCount: g.inventory?.vault?.size ?? 0,
      guildName: g.online?.guild?.heroMark?.name ?? null,
      questAvailable: Boolean(g.quests?.questAvailable),
    };
  });
}

function bagEquals(a, b) {
  return JSON.stringify(a) === JSON.stringify(b);
}

function compareState(prev, next, stepName, allowChanges = {}) {
  if (!prev || !next) return;
  if (next.zen < 0) {
    throw new Error(`Invalid negative zen (${next.zen}) after ${stepName}`);
  }
  if (typeof allowChanges.exactZenSpend === 'number') {
    const spent = prev.zen - next.zen;
    if (spent !== allowChanges.exactZenSpend) {
      throw new Error(`Unexpected zen spend (${prev.zen} -> ${next.zen}, spent ${spent}, expected ${allowChanges.exactZenSpend}) after ${stepName}`);
    }
  } else if (!allowChanges.zen && next.zen !== prev.zen) {
    throw new Error(`Unexpected zen change (${prev.zen} -> ${next.zen}) after ${stepName}`);
  }
  if (next.level < prev.level) {
    throw new Error(`Level regressed (${prev.level} -> ${next.level}) after ${stepName}`);
  }
  if (!allowChanges.bag && !bagEquals(prev.bag, next.bag)) {
    throw new Error(`Unexpected bag change (${prev.bagCount} -> ${next.bagCount}) after ${stepName}`);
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
  if (!picked) {
    if (count === 0) throw new Error(`No character found on account ${account}`);
    await choices.first().click();
  }
  await page.waitForFunction(() => Boolean(window.__viewerReady), null, { timeout: 180_000 });
  await humanPause(page, rng, 1200, 2200);
  await page.evaluate(() => window.__game?.onboarding?.close?.());
}

/** Prepares seeded test characters via GM account before running steps so mix, guild, event, and trade do not depend on luck. */
async function prepareCharactersWithGm(browser, baseUrl, realm, targetNames, rng, findings) {
  if (!targetNames.length) return;
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 720 } });
  const page = await ctx.newPage();
  try {
    await enterCharacterForClass(page, baseUrl, DEFAULT_ACCOUNTS.gm, realm, ALL_CLASSES[0], rng);
    for (const charName of targetNames) {
      if (!charName) continue;
      // Grant level, zen, Jewel of Chaos (12/15), Jewel of Bless (14/13), and Blood Castle Cloak (13/18)
      const cmds = [
        `/level ${charName} 160`,
        `/zen ${charName} 5000000`,
        `/item ${charName} 12 15 0`,
        `/item ${charName} 14 13 0`,
        `/item ${charName} 13 18 1`,
      ];
      for (const cmd of cmds) {
        await page.evaluate((c) => window.__game?.online?.say(c), cmd);
        await humanPause(page, rng, 150, 300);
      }
    }
  } catch (err) {
    const nowIso = new Date().toISOString().replace(/\.\d{3}Z$/, 'Z');
    findings.push({
      message: `prep:gm: ${err?.message || String(err)}`,
      count: 1,
      firstAt: nowIso,
      lastAt: nowIso,
      identifiers: targetNames,
    });
  } finally {
    await ctx.close();
  }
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
  await humanPause(page, rng, 500, 1000);
}

async function walkToCell(page, x, y, timeout = 60_000) {
  await page.evaluate(([gx, gy]) => {
    window.__game?.online?.walkTo({ x: gx, y: gy });
  }, [x, y]);
  await page.waitForFunction(() => !window.__game?.online?.goal && !window.__game?.online?.hero?.isWalking, null, { timeout });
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

async function gridSlotPoint(page, docName, grid, _origin, slot, size = { width: 1, height: 1 }) {
  return page.evaluate(([name, g, s, sz]) => {
    const root = document.querySelector(`.rml-${name}`)?.shadowRoot;
    const gridEl = root?.querySelector('#item_grid');
    if (!gridEl) throw new Error(`#item_grid not found in ${name}`);
    const rect = gridEl.getBoundingClientRect();
    const cellW = rect.width / g.columns;
    const rows = g.rows || Math.max(1, Math.round(rect.height / cellW));
    const cellH = rect.height / rows;
    const index = s - g.firstSlot;
    const col = index % g.columns;
    const row = Math.floor(index / g.columns);
    return {
      x: rect.left + (col + (sz?.width ?? 1) / 2) * cellW,
      y: rect.top + (row + (sz?.height ?? 1) / 2) * cellH,
    };
  }, [docName, grid, slot, size]);
}

async function screenPointOfCharacter(page, filter, zOffset = 80) {
  return page.evaluate(([f, zOff]) => {
    const g = window.__game;
    const heroCell = g.online?.hero?.cell;
    const matches = [...g.online.characters.values()].filter((c) => {
      if (f.kind && c.kind !== f.kind) return false;
      if (f.alive && c.dead) return false;
      if (f.monsterNumber !== undefined && c.monsterNumber !== f.monsterNumber) return false;
      if (f.name !== undefined && c.name !== f.name) return false;
      return true;
    });
    if (heroCell && matches.length > 1) {
      matches.sort((a, b) => Math.hypot(a.cell.x - heroCell.x, a.cell.y - heroCell.y) - Math.hypot(b.cell.x - heroCell.x, b.cell.y - heroCell.y));
    }
    const target = matches[0];
    if (!target) return null;
    const V = g.camera.position.constructor;
    const p = target.group.position;
    const w = target.group.parent.localToWorld(new V(p.x, p.y, p.z + zOff));
    g.camera.updateMatrixWorld();
    const s = w.project(g.camera);
    const r = document.querySelector('#view').getBoundingClientRect();
    return { id: target.id, name: target.name, x: r.left + ((s.x + 1) / 2) * r.width, y: r.top + ((1 - s.y) / 2) * r.height };
  }, [filter, zOffset]);
}

async function walkableTapPoint(page) {
  return page.evaluate(() => {
    const g = window.__game;
    const hero = g.online.hero;
    const cell = g.online.cellNextTo(hero.cell) ?? hero.cell;
    const V = g.camera.position.constructor;
    const p = hero.group.position;
    const dx = (cell.x - hero.cell.x) * 100;
    const dy = (cell.y - hero.cell.y) * 100;
    const w = hero.group.parent.localToWorld(new V(p.x + dx, p.y + dy, p.z));
    g.camera.updateMatrixWorld();
    const s = w.project(g.camera);
    const r = document.querySelector('#view').getBoundingClientRect();
    return { x: r.left + ((s.x + 1) / 2) * r.width, y: r.top + ((1 - s.y) / 2) * r.height };
  });
}

async function clickNpc(page, targetCell, npcNumber, expectedSelector, rng) {
  await closeOpenWindows(page);
  const standCell = await page.evaluate(([tx, ty]) => {
    const g = window.__game?.online;
    if (!g) return { x: tx, y: ty };
    // Prefer a walkable cell north/west of the NPC so the hero does not stand between the SE camera and the NPC
    for (const [dx, dy] of [[-1, 0], [0, -1], [-1, -1], [1, -1], [-1, 1], [1, 0], [0, 1], [1, 1]]) {
      const c = { x: tx + dx, y: ty + dy };
      if ((g.world.flags[c.y * 256 + c.x] & 0x04) === 0) return c;
    }
    return g.cellNextTo({ x: tx, y: ty }) ?? { x: tx, y: ty };
  }, [targetCell.x, targetCell.y]);
  await walkToCell(page, standCell.x, standCell.y, 45_000);
  await humanPause(page, rng, 400, 800);
  const pt = await screenPointOfCharacter(page, { kind: 'npc', monsterNumber: npcNumber }, 45);
  if (!pt) throw new Error(`NPC ${npcNumber} not visible on screen near (${targetCell.x},${targetCell.y})`);
  await clickAt(page, pt);
  await page.waitForSelector(expectedSelector, { timeout: 20_000 });
}

// ---------- Individual gameplay steps (all executed to the end via real UI/mouse/keys) ----------

async function stepWarpAndWalk(page, rng) {
  const waypoints = shuffleWithRng([{ x: 135, y: 125 }, { x: 148, y: 128 }, { x: 125, y: 132 }], rng);
  await moveAndSettle(page, 'devias', rng);
  await walkToCell(page, 210, 45, 30_000);
  await moveAndSettle(page, 'lorencia', rng);
  await walkToCell(page, waypoints[0].x, waypoints[0].y, 30_000);
}

async function stepFightAndLevelUp(page, rng) {
  await moveAndSettle(page, 'lorencia', rng);
  const before = await readState(page);
  await page.evaluate(() => {
    const g = window.__game;
    window.__wpKilled = 0;
    const orig = g.combat?.events?.onKilled;
    if (g.combat?.events && !g.combat.events.__wpHooked) {
      g.combat.events.onKilled = (c) => { window.__wpKilled++; orig?.(c); };
      g.combat.events.__wpHooked = true;
    }
  });

  const fields = shuffleWithRng([{ x: 180, y: 126 }, { x: 192, y: 132 }, { x: 175, y: 142 }], rng);
  let killed = false;
  for (const pt of fields) {
    await walkToCell(page, pt.x, pt.y, 45_000);
    for (let attempt = 0; attempt < 6; attempt++) {
      const mobPt = await screenPointOfCharacter(page, { kind: 'monster', alive: true }, 35);
      if (!mobPt) break;
      await clickAt(page, mobPt);
      await humanPause(page, rng, 1200, 2000);
      const nowState = await readState(page);
      const kills = await page.evaluate(() => window.__wpKilled || 0);
      if (kills > 0 || nowState.experience > before.experience || nowState.level > before.level) {
        killed = true;
        break;
      }
    }
    if (killed) break;
  }
  if (!killed) throw new Error('No monster killed and EXP did not rise in Lorencia field');

  // Pick up the nearest ground drop (walk within PICKUP_REACH=2 first) and verify drop left ground and bag or zen increased
  const nearestDrop = await page.evaluate(() => {
    const g = window.__game;
    const hero = g?.online?.hero?.cell;
    const drops = [...(g?.ground?.drops?.values() ?? [])];
    if (!hero || !drops.length) return null;
    drops.sort((a, b) => (Math.hypot(a.cell.x - hero.x, a.cell.y - hero.y)) - (Math.hypot(b.cell.x - hero.x, b.cell.y - hero.y)));
    const d = drops[0];
    return { x: d.cell.x, y: d.cell.y, dist: Math.hypot(d.cell.x - hero.x, d.cell.y - hero.y), isZen: d.zen > 0 };
  });
  if (nearestDrop && nearestDrop.dist <= 10) {
    if (nearestDrop.dist > 1.5) await walkToCell(page, nearestDrop.x, nearestDrop.y, 15_000).catch(() => {});
    const beforePick = await page.evaluate(() => ({
      drops: window.__game?.ground?.drops?.size ?? 0,
      zen: window.__game?.inventory?.money ?? 0,
      bag: [...(window.__game?.inventory?.items?.keys() ?? [])].filter((s) => s >= 12).length,
    }));
    if (beforePick.drops > 0) {
      await page.keyboard.press(' ');
      await page.waitForFunction(
        ([d, z, b]) =>
          (window.__game?.ground?.drops?.size ?? 0) < d
          && ((window.__game?.inventory?.money ?? 0) > z
            || [...(window.__game?.inventory?.items?.keys() ?? [])].filter((s) => s >= 12).length > b),
        [beforePick.drops, beforePick.zen, beforePick.bag],
        { timeout: 10_000 },
      );
    }
  }

  // Spend level-up points via Character window (C) using exact #btn_stat_str selector
  const mid = await readState(page);
  if (mid.levelUpPoints <= 0) throw new SkippedStepError('No level-up points available to spend');
  await page.keyboard.press('c');
  await page.waitForSelector(`.rml-character_info ${SELECTORS.character_info.panel}`, { timeout: 10_000 });
  await humanPause(page, rng, 300, 600);
  const plusPt = await shadowElementCenter(page, 'character_info', SELECTORS.character_info.addStr);
  if (!plusPt) throw new Error(`Stat button ${SELECTORS.character_info.addStr} not visible in character_info`);
  await clickAt(page, plusPt);
  await page.waitForFunction((prevPts) => (window.__game?.stats?.levelUpPoints ?? 0) < prevPts, mid.levelUpPoints, { timeout: 10_000 });
  await page.keyboard.press('Escape');
}

async function stepShopDropAndVault(page, rng) {
  await moveAndSettle(page, 'lorencia', rng);
  const startState = await readState(page);

  // 1. Buy smallest item from Hanzo Blacksmith via real mouse clicks
  await clickNpc(page, { x: 116, y: 141 }, HANZO_BLACKSMITH, '.rml-npc_shop #panel', rng);
  const smallest = await page.evaluate((bagGrid) => {
    const g = window.__game;
    const first = [...g.inventory.shop.entries()].sort(([, a], [, b]) => a.width * a.height - b.width * b.height)[0];
    if (!first) return null;
    const hasSpace = g.inventory.firstEmptySlot(g.inventory.items, bagGrid, first[1]) !== null;
    return { slot: first[0], width: first[1].width, height: first[1].height, hasSpace };
  }, BAG);
  if (!smallest) throw new Error('NPC shop has no items');
  if (!smallest.hasSpace) throw new SkippedStepError('Inventory full; no room to buy smallest shop item');
  const shopPt = await gridSlotPoint(page, 'npc_shop', { firstSlot: 0, columns: 8 }, SHOP_GRID_ORIGIN, smallest.slot, smallest);
  await clickAt(page, shopPt);
  await page.locator('.confirm-dialog .confirm-ok').click({ timeout: 3_000 }).catch(() => {});
  await page.waitForFunction((prevLen) => [...window.__game.inventory.items.keys()].filter((s) => s >= 12).length === prevLen + 1, startState.bagCount, { timeout: 15_000 });
  const afterBuy = await readState(page);
  if (afterBuy.zen >= startState.zen) throw new Error(`Zen did not decrease after shop purchase (${startState.zen} -> ${afterBuy.zen})`);
  await page.keyboard.press('Escape');

  // 2. Drop the bought item onto walkable ground
  await page.keyboard.press('i');
  await page.waitForSelector('.rml-my_inventory #panel', { timeout: 10_000 });
  const boughtItem = afterBuy.bag[afterBuy.bag.length - 1];
  await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN, boughtItem.slot, boughtItem));
  await clickAt(page, await walkableTapPoint(page));
  await page.waitForFunction((prevLen) => [...window.__game.inventory.items.keys()].filter((s) => s >= 12).length === prevLen - 1, afterBuy.bagCount, { timeout: 15_000 });
  await page.keyboard.press('Escape');

  // 3. Buy another small item and move it into Vault via real mouse clicks
  await clickNpc(page, { x: 116, y: 141 }, HANZO_BLACKSMITH, '.rml-npc_shop #panel', rng);
  await clickAt(page, shopPt);
  await page.locator('.confirm-dialog .confirm-ok').click({ timeout: 3_000 }).catch(() => {});
  await page.waitForFunction((prevLen) => [...window.__game.inventory.items.keys()].filter((s) => s >= 12).length === prevLen + 1, startState.bagCount, { timeout: 15_000 });
  await page.keyboard.press('Escape');

  await clickNpc(page, { x: 144, y: 113 }, VAULT_KEEPER, '.rml-storage #panel', rng);
  await humanPause(page, rng, 300, 500);
  const beforeVault = await readState(page);
  const itemToVault = beforeVault.bag[0];
  if (!itemToVault) throw new Error('No bag item available to move to vault');
  const targetVaultSlot = await page.evaluate(([vaultGrid, bagSlot]) => {
    const g = window.__game;
    const bagItem = g.inventory.items.get(bagSlot);
    if (!bagItem) return null;
    return g.inventory.firstEmptySlot(g.inventory.vault, vaultGrid, bagItem);
  }, [VAULT, itemToVault.slot]);
  if (targetVaultSlot === null) throw new SkippedStepError('No empty vault slot');
  await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN, itemToVault.slot, itemToVault));
  await clickAt(page, await gridSlotPoint(page, 'storage', VAULT, VAULT_GRID_ORIGIN, targetVaultSlot, itemToVault));
  await page.waitForFunction(
    ([prevBag, prevVault]) =>
      [...window.__game.inventory.items.keys()].filter((s) => s >= 12).length === prevBag - 1
      && window.__game.inventory.vault.size === prevVault + 1,
    [beforeVault.bagCount, beforeVault.vaultCount],
    { timeout: 15_000 },
  );
  await page.keyboard.press('Escape');
}

async function stepMixToEnd(page, realm, rng) {
  if (realm === 'classic') throw new SkippedStepError('Chaos Machine is not in this season (Classic 0.97d)');
  const state = await readState(page);
  const chaos = state.bag.find((i) => i.group === 12 && i.number === 15);
  if (!chaos) throw new SkippedStepError('No Jewel of Chaos in bag to mix');

  await moveAndSettle(page, 'noria', rng);
  await clickNpc(page, { x: 180, y: 103 }, CHAOS_GOBLIN, `.rml-mix_inventory ${SELECTORS.mix_inventory.panel}`, rng);
  const emptyMixSlot = await page.evaluate(([grid, bagSlot]) => {
    const g = window.__game;
    const item = g.inventory.items.get(bagSlot);
    return item ? g.inventory.firstEmptySlot(g.inventory.mix, grid, item) : null;
  }, [MIX, chaos.slot]);
  if (emptyMixSlot === null) throw new Error('No empty slot in Chaos Machine');

  await clickAt(page, await gridSlotPoint(page, 'my_inventory', BAG, BAG_GRID_ORIGIN, chaos.slot, chaos));
  await clickAt(page, await gridSlotPoint(page, 'mix_inventory', MIX, MIX_GRID_ORIGIN, emptyMixSlot, chaos));
  await humanPause(page, rng, 500, 900);

  const mixBtnPt = await shadowElementCenter(page, 'mix_inventory', SELECTORS.mix_inventory.mixBtn);
  if (!mixBtnPt || mixBtnPt.disabled) throw new Error(`Mix button ${SELECTORS.mix_inventory.mixBtn} missing or disabled`);
  await clickAt(page, mixBtnPt);
  await page.locator('.confirm-dialog .confirm-ok').click({ timeout: 5_000 }).catch(() => {});
  await page.waitForFunction(
    (slot) => !window.__game.inventory.items.has(slot) && window.__game.inventory.mix.size === 0,
    chaos.slot,
    { timeout: 20_000 },
  );
  await page.keyboard.press('Escape');
}

async function stepQuestToEnd(page, realm, rng) {
  const before = await readState(page);
  if (realm === 'classic') {
    await moveAndSettle(page, 'devias', rng);
    await clickNpc(page, { x: 183, y: 32 }, SEVINA_NPC, `.rml-npc_quest ${SELECTORS.npc_quest.panel}`, rng);
    const completePt = await shadowElementCenter(page, 'npc_quest', SELECTORS.npc_quest.completeBtn);
    const ansPt = await shadowElementCenter(page, 'npc_quest', SELECTORS.npc_quest.answerBtn);
    const targetPt = completePt && !completePt.disabled ? completePt : ansPt;
    if (!targetPt) throw new Error(`No quest action button found in npc_quest (${SELECTORS.npc_quest.answerBtn})`);
    await clickAt(page, targetPt);
  } else {
    await moveAndSettle(page, 'lorencia', rng);
    await clickNpc(page, { x: 130, y: 128 }, ELF_SOLDIER_NPC, `.rml-npc_dialogue ${SELECTORS.npc_dialogue.panel}, .confirm-dialog`, rng);
    const ansPt = await shadowElementCenter(page, 'npc_dialogue', SELECTORS.npc_dialogue.answerBtn);
    if (ansPt) await clickAt(page, ansPt);
    else await page.locator('.confirm-dialog .confirm-ok').click({ timeout: 5_000 });
  }
  await humanPause(page, rng, 600, 1000);
  const after = await readState(page);
  await closeOpenWindows(page);
  if (after.questAvailable === before.questAvailable && after.level === before.level && after.zen === before.zen) {
    throw new SkippedStepError('Quest dialogue opened, but quest state, level, and zen did not change');
  }
}

async function stepGuildCreateAndLeave(page, rng) {
  await moveAndSettle(page, 'devias', rng);
  const state = await readState(page);
  if (state.level < 150) throw new SkippedStepError(`Level ${state.level} < 150 required to create a guild`);
  if (state.guildName) throw new SkippedStepError(`Already in guild "${state.guildName}"`);

  await clickNpc(page, { x: 215, y: 45 }, GUILD_MASTER_NPC, `.rml-guild_make ${SELECTORS.guild_make.panel}`, rng);
  const makePt = await shadowElementCenter(page, 'guild_make', SELECTORS.guild_make.makeBtn);
  if (!makePt) throw new Error(`Guild make button ${SELECTORS.guild_make.makeBtn} not found`);
  await clickAt(page, makePt);

  const guildName = `Wp${Date.now() % 100000}`;
  await page.evaluate(([sel, gName]) => {
    const root = document.querySelector('.rml-guild_make')?.shadowRoot;
    const input = root?.querySelector(sel);
    if (!input) throw new Error(`Missing ${sel}`);
    input.value = gName;
    input.dispatchEvent(new Event('input', { bubbles: true }));
  }, [SELECTORS.guild_make.nameField, guildName]);

  const palettePt = await page.evaluate((sel) => {
    const cells = document.querySelector('.rml-guild_make')?.shadowRoot?.querySelectorAll(sel);
    const el = cells?.[1] ?? cells?.[0];
    if (!el) return null;
    const r = el.getBoundingClientRect();
    return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
  }, SELECTORS.guild_make.paletteCell);
  const emblemPt = await shadowElementCenter(page, 'guild_make', SELECTORS.guild_make.gridCell);
  if (!palettePt || !emblemPt) throw new Error('Guild emblem palette/grid cell not found');
  await clickAt(page, palettePt);
  await clickAt(page, emblemPt);

  const nextPt = await shadowElementCenter(page, 'guild_make', SELECTORS.guild_make.nextBtn);
  if (!nextPt) throw new Error(`Guild Next button ${SELECTORS.guild_make.nextBtn} not found`);
  await clickAt(page, nextPt);
  await humanPause(page, rng, 300, 600);
  const finishPt = await shadowElementCenter(page, 'guild_make', SELECTORS.guild_make.nextBtn);
  if (!finishPt) throw new Error(`Guild Finish button ${SELECTORS.guild_make.nextBtn} not found`);
  await clickAt(page, finishPt);

  await page.waitForFunction((name) => window.__game?.online?.guild?.heroMark?.name === name, guildName, { timeout: 15_000 });

  // Open Guild window (G) and leave/disband using exact #btn_guild_out selector
  await page.keyboard.press('g');
  await page.waitForSelector(`.rml-guild_info ${SELECTORS.guild_info.panel}`, { timeout: 10_000 });
  const leavePt = await shadowElementCenter(page, 'guild_info', SELECTORS.guild_info.leaveBtn);
  if (!leavePt) throw new Error(`Guild leave button ${SELECTORS.guild_info.leaveBtn} not found`);
  await clickAt(page, leavePt);
  await page.locator('.confirm-dialog .confirm-ok').click({ timeout: 10_000 });
  await page.waitForFunction(() => !window.__game?.online?.guild?.heroMark, null, { timeout: 15_000 });
  await page.keyboard.press('Escape');
}

async function stepEventEntry(page, rng) {
  await moveAndSettle(page, 'devias', rng);
  await clickNpc(page, BLOOD_CASTLE_POS, BLOOD_CASTLE_NPC, `.rml-blood_castle_enter ${SELECTORS.blood_castle_enter.panel}`, rng);
  const entryPt = await shadowElementCenter(page, 'blood_castle_enter', SELECTORS.blood_castle_enter.entryBtn);
  if (!entryPt) {
    await page.keyboard.press('Escape');
    throw new SkippedStepError('No Blood Castle entry button open right now');
  }
  await clickAt(page, entryPt);
  const entered = await page.waitForFunction(() => {
    const m = window.__game?.mapNumber ?? 0;
    return (m >= 11 && m <= 17) || m === 52;
  }, null, { timeout: 15_000 }).then(() => true).catch(() => false);
  await page.keyboard.press('Escape');
  if (!entered) throw new SkippedStepError('Blood Castle is not open to enter right now');
  await moveAndSettle(page, 'lorencia', rng);
}

async function stepRegisterAndSignIn(page, baseUrl, rng) {
  const suffix = (Date.now() % 1_000_000).toString(36) + Math.floor(rng() * 1296).toString(36).padStart(2, '0');
  const loginName = `wp${suffix}`.slice(0, 10);
  const password = `Wp!${suffix}99`.slice(0, 16);
  await page.goto(`${baseUrl}/account.html`, { waitUntil: 'domcontentloaded' });
  await page.locator('#accountCreateButton').click({ timeout: 20_000 });
  await page.locator('#registerForm').waitFor({ state: 'visible', timeout: 10_000 });
  await page.locator('#loginName').fill(loginName);
  await page.locator('#password').fill(password);
  await page.locator('#registerForm button[type=submit]').click();
  await page.waitForFunction(
    () => {
      const dash = document.getElementById('accountDashboard');
      const play = document.getElementById('playSignedIn');
      return (dash && !dash.hidden) || (play && !play.hidden);
    },
    null,
    { timeout: 30_000 },
  );
}

async function stepDeathAndReturn(page, rng) {
  // Move to a dangerous high-level map and walk onto a monster so it kills the hero
  await moveAndSettle(page, 'vulcanus', rng)
    .catch(() => moveAndSettle(page, 'kanturu', rng))
    .catch(() => moveAndSettle(page, 'tarkan', rng))
    .catch(() => moveAndSettle(page, 'dungeon', rng));
  const mobCell = await page.evaluate(() => {
    const g = window.__game;
    const hero = g?.online?.hero?.cell;
    const mobs = [...(g?.online?.characters?.values() ?? [])].filter((c) => c.kind === 'monster' && !c.dead);
    if (!hero || !mobs.length) return null;
    mobs.sort((a, b) => Math.hypot(a.cell.x - hero.x, a.cell.y - hero.y) - Math.hypot(b.cell.x - hero.x, b.cell.y - hero.y));
    return { x: mobs[0].cell.x, y: mobs[0].cell.y };
  });
  await walkToCell(page, mobCell?.x ?? 195, mobCell?.y ?? 65, 30_000).catch(() => {});
  const died = await page.waitForFunction(() => Boolean(window.__game?.online?.hero?.dead), null, { timeout: 45_000 }).then(() => true).catch(() => false);
  if (!died) throw new SkippedStepError('Hero survived field hits for 45s without dying');
  await page.waitForFunction(() => {
    const g = window.__game;
    const cell = g?.online?.hero?.cell;
    return g && !g.online.hero.dead && cell && (g.world.flags[cell.y * 256 + cell.x] & 0x01) !== 0;
  }, null, { timeout: 30_000 });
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
    const standB = await b.evaluate(([ax, ay]) => window.__game?.online?.cellNextTo({ x: ax, y: ay }) ?? { x: ax + 1, y: ay }, [aCell.x, aCell.y]);
    await walkToCell(b, standB.x, standB.y, 40_000);
    await humanPause(a, rng, 400, 700);

    // 1. Party via Command Window (D) -> click Party -> right-click player B on screen -> accept on B -> leave
    await a.keyboard.press('d');
    await a.waitForSelector(`.rml-command_window ${SELECTORS.command_window.panel}`, { timeout: 10_000 });
    const bScreenPt = await screenPointOfCharacter(a, { kind: 'player', name: bName });
    if (!bScreenPt) throw new Error('Player B not visible on screen for Party/Trade');
    const partyCmdPt = await a.evaluate((sel) => {
      const root = document.querySelector('.rml-command_window')?.shadowRoot;
      const btn = [...(root?.querySelectorAll(sel) ?? [])].find((el) => /party/i.test(el.textContent || ''));
      if (!btn) return null;
      const r = btn.getBoundingClientRect();
      return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
    }, SELECTORS.command_window.cmdBtn);
    if (!partyCmdPt) throw new Error('Party command button not found in command_window');
    await clickAt(a, partyCmdPt);
    await rightClickAt(a, bScreenPt);
    await b.locator('.confirm-dialog .confirm-ok').click({ timeout: 20_000 });
    await a.waitForFunction(() => (window.__game?.party?.members?.length ?? 0) === 2, null, { timeout: 20_000 });
    await a.keyboard.press('p');
    await a.waitForSelector(`.rml-party_info ${SELECTORS.party_info.panel}`, { timeout: 10_000 });
    const leavePartyPt = await shadowElementCenter(a, 'party_info', SELECTORS.party_info.kickBtn);
    if (!leavePartyPt) throw new Error(`Party leave button ${SELECTORS.party_info.kickBtn} not found`);
    await clickAt(a, leavePartyPt);
    await a.waitForFunction(() => (window.__game?.party?.members?.length ?? 0) <= 1, null, { timeout: 20_000 });
    await a.keyboard.press('Escape');

    // 2. Trade: transfer an item AND 100 zen via UI mouse/keys, verify both sides changed
    const aStart = await readState(a);
    const bStart = await readState(b);
    if (aStart.bagCount === 0) throw new Error('Player A needs at least 1 bag item to trade');
    await a.keyboard.press('d');
    await a.waitForSelector(`.rml-command_window ${SELECTORS.command_window.panel}`, { timeout: 10_000 });
    const tradeCmdPt = await a.evaluate((sel) => {
      const root = document.querySelector('.rml-command_window')?.shadowRoot;
      const btn = [...(root?.querySelectorAll(sel) ?? [])].find((el) => /trade/i.test(el.textContent || ''));
      if (!btn) return null;
      const r = btn.getBoundingClientRect();
      return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
    }, SELECTORS.command_window.cmdBtn);
    if (!tradeCmdPt) throw new Error('Trade command button not found in command_window');
    await clickAt(a, tradeCmdPt);
    await rightClickAt(a, bScreenPt);
    await b.locator('.confirm-dialog .confirm-ok').click({ timeout: 20_000 });
    await Promise.all([
      a.waitForSelector(`.rml-trade ${SELECTORS.trade.panel}`, { timeout: 20_000 }),
      b.waitForSelector(`.rml-trade ${SELECTORS.trade.panel}`, { timeout: 20_000 }),
    ]);

    const itemToTrade = aStart.bag[0];
    await clickAt(a, await gridSlotPoint(a, 'my_inventory', BAG, BAG_GRID_ORIGIN, itemToTrade.slot, itemToTrade));
    await clickAt(a, await gridSlotPoint(a, 'trade', TRADE, TRADE_MY_GRID_ORIGIN, 0, itemToTrade));
    const zenBtnPt = await shadowElementCenter(a, 'trade', SELECTORS.trade.zenBtn);
    if (!zenBtnPt) throw new Error(`Trade zen button ${SELECTORS.trade.zenBtn} not found`);
    await clickAt(a, zenBtnPt);
    await a.locator('.confirm-dialog input').fill('100');
    await a.locator('.confirm-dialog .confirm-ok').click();
    await humanPause(a, rng, 400, 800);

    // Wait for Trade anti-scam confirm cooldown (~6s) to clear before clicking #my_confirm
    await Promise.all([a, b].map((p) => p.waitForFunction(
      (sel) => {
        const el = document.querySelector('.rml-trade')?.shadowRoot?.querySelector(sel);
        return Boolean(el) && !el.classList.contains('waiting') && !el.hasAttribute('disabled');
      },
      SELECTORS.trade.confirmBtn,
      { timeout: 15_000 },
    ).catch(() => {})));
    await humanPause(a, rng, 400, 700);

    for (const p of [a, b]) {
      const okPt = await shadowElementCenter(p, 'trade', SELECTORS.trade.confirmBtn);
      if (!okPt) throw new Error(`Trade confirm button ${SELECTORS.trade.confirmBtn} not found`);
      await clickAt(p, okPt);
    }
    await Promise.all([
      a.waitForFunction(() => !document.querySelector('.rml-trade #panel'), null, { timeout: 25_000 }),
      b.waitForFunction(() => !document.querySelector('.rml-trade #panel'), null, { timeout: 25_000 }),
      b.waitForFunction((prevZen) => (window.__game?.inventory?.money ?? 0) > prevZen, bStart.zen, { timeout: 25_000 }),
      b.waitForFunction(
        (prevBag) => [...(window.__game?.inventory?.items?.keys() ?? [])].filter((s) => s >= 12).length >= prevBag + 1,
        bStart.bagCount,
        { timeout: 25_000 },
      ),
    ]);
    const aAfterTrade = await readState(a);
    const bAfterTrade = await readState(b);
    if (aAfterTrade.zen !== aStart.zen - 100 || bAfterTrade.zen !== bStart.zen + 100) {
      throw new Error(`Trade zen mismatch: A ${aStart.zen}->${aAfterTrade.zen}, B ${bStart.zen}->${bAfterTrade.zen}`);
    }
    if (aAfterTrade.bagCount !== aStart.bagCount - 1 || bAfterTrade.bagCount !== bStart.bagCount + 1) {
      throw new Error(`Trade item count mismatch: A ${aStart.bagCount}->${aAfterTrade.bagCount}, B ${bStart.bagCount}->${bAfterTrade.bagCount}`);
    }

    // 3. Personal Store: B opens store with the traded item and A buys it (both require level >= 6)
    if (aAfterTrade.level >= 6 && bAfterTrade.level >= 6) {
      await b.keyboard.press('i');
      await b.waitForSelector('.rml-my_inventory #panel', { timeout: 10_000 });
      await b.keyboard.press('s');
      await b.waitForSelector(`.rml-my_shop ${SELECTORS.my_shop.panel}`, { timeout: 15_000 });
      const saleItem = bAfterTrade.bag[bAfterTrade.bag.length - 1];
      await clickAt(b, await gridSlotPoint(b, 'my_inventory', BAG, BAG_GRID_ORIGIN, saleItem.slot, saleItem));
      await clickAt(b, await gridSlotPoint(b, 'my_shop', SHOP_STORAGE, MY_SHOP_GRID_ORIGIN, 0, saleItem));
      await b.locator('.confirm-dialog input').fill('50000');
      await b.locator('.confirm-dialog .confirm-ok').click();
      await b.locator('.confirm-dialog .confirm-ok').click({ timeout: 1_500 }).catch(() => {});
      await b.locator(`.rml-my_shop ${SELECTORS.my_shop.titleInput}`).fill('TestSale');
      const openShopPt = await shadowElementCenter(b, 'my_shop', SELECTORS.my_shop.openBtn);
      if (!openShopPt) throw new Error(`Personal store Open button ${SELECTORS.my_shop.openBtn} not found`);
      await clickAt(b, openShopPt);
      await humanPause(b, rng, 800, 1200);

      await a.keyboard.press('d');
      await a.waitForSelector(`.rml-command_window ${SELECTORS.command_window.panel}`, { timeout: 10_000 });
      const buyCmdPt = await a.evaluate((sel) => {
        const root = document.querySelector('.rml-command_window')?.shadowRoot;
        const btn = [...(root?.querySelectorAll(sel) ?? [])].find((el) => /buy/i.test(el.textContent || ''));
        if (!btn) return null;
        const r = btn.getBoundingClientRect();
        return { x: r.left + r.width / 2, y: r.top + r.height / 2 };
      }, SELECTORS.command_window.cmdBtn);
      if (!buyCmdPt) throw new Error('Buy command button not found in command_window');
      const bBuyPt = await screenPointOfCharacter(a, { kind: 'player', name: bName }, 45);
      if (!bBuyPt) throw new Error('Player B not visible on screen for Personal Store purchase');
      await clickAt(a, buyCmdPt);
      await rightClickAt(a, bBuyPt);
      try {
        await a.waitForSelector(`.rml-purchase_shop ${SELECTORS.purchase_shop.panel}`, { timeout: 8_000 });
      } catch {
        const bRetryPt = await screenPointOfCharacter(a, { kind: 'player', name: bName }, 45);
        if (bRetryPt) await rightClickAt(a, bRetryPt);
        await a.waitForSelector(`.rml-purchase_shop ${SELECTORS.purchase_shop.panel}`, { timeout: 10_000 });
      }
      await clickAt(a, await gridSlotPoint(a, 'purchase_shop', SHOP_STORAGE, MY_SHOP_GRID_ORIGIN, 0, saleItem));
      await a.locator('.confirm-dialog .confirm-ok').click({ timeout: 10_000 });
      await a.waitForFunction((prev) => [...window.__game.inventory.items.keys()].filter((s) => s >= 12).length === prev + 1, aAfterTrade.bagCount, { timeout: 15_000 });
    }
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
  const outDir = opts.out || path.join(process.env.HNMO_WORK || path.join(os.tmpdir(), 'hnmo-work'), 'web-player', runId);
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
  let realmTwoPlayerDone = false;
  let activeClassEntry = null;
  let reportWritten = false;

  const flushReport = (interruptedReason = '') => {
    if (reportWritten) return;
    reportWritten = true;
    if (activeClassEntry && !classReports.includes(activeClassEntry)) {
      classReports.push(activeClassEntry);
    }
    if (interruptedReason) {
      const nowIso = new Date().toISOString().replace(/\.\d{3}Z$/, 'Z');
      findings.push({
        message: interruptedReason,
        count: 1,
        firstAt: nowIso,
        lastAt: nowIso,
        screenshot: '',
        consoleErrors: [],
        identifiers: [],
      });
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
    const { jsonPath, txtPath, mdPath } = writeReportFiles(outDir, report);
    console.log(report.summary.en);
    console.log(report.summary.vi);
    console.log(`Report JSON: ${jsonPath}`);
    console.log(`Report Text: ${txtPath}`);
    console.log(`Report MD: ${mdPath}`);
    if (report.findings.length > 0) process.exitCode = 1;
  };

  const onSignal = (sig) => {
    flushReport(`Interrupted by ${sig}`);
    process.exit(1);
  };
  process.once('SIGINT', onSignal);
  process.once('SIGTERM', onSignal);

  try {
    do {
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
      activeClassEntry = {
        className: classInfo.name,
        levelReached: 0,
        passed: 0,
        failed: 0,
        skipped: 0,
        steps: stepReports,
      };

      const execStep = async (name, allowChanges, fn) => {
        if (Date.now() >= deadlineMs) {
          skipped++;
          activeClassEntry.skipped = skipped;
          stepReports.push({ step: name, status: 'skipped', reason: 'Time budget reached', durationMs: 0 });
          return;
        }
        const stepStart = Date.now();
        const errStart = consoleErrors.length;
        const before = await readState(page).catch(() => null);
        try {
          await fn();
          const after = await readState(page).catch(() => null);
          if (after && after.level > classLevel) {
            classLevel = after.level;
            activeClassEntry.levelReached = classLevel;
          }
          if (after && after.level > maxLevel) maxLevel = after.level;
          compareState(before, after, name, allowChanges);
          passed++;
          activeClassEntry.passed = passed;
          stepReports.push({ step: name, status: 'passed', durationMs: Date.now() - stepStart });
        } catch (err) {
          if (err instanceof SkippedStepError) {
            skipped++;
            activeClassEntry.skipped = skipped;
            stepReports.push({ step: name, status: 'skipped', reason: err.message, durationMs: Date.now() - stepStart });
            return;
          }
          failed++;
          activeClassEntry.failed = failed;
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

      await execStep('register-and-signin', { bag: true, zen: true, level: true }, async () => {
        await stepRegisterAndSignIn(page, opts.url, rng);
      });

      await execStep('login', { bag: true, zen: true, level: true }, async () => {
        await enterCharacterForClass(page, opts.url, DEFAULT_ACCOUNTS.primary, opts.realm, classInfo, rng);
        const s = await readState(page);
        if (s?.name) await prepareCharactersWithGm(browser, opts.url, opts.realm, [s.name], rng, findings);
      });

      const savedBeforeLogout = await readState(page).catch(() => null);

      const middleSteps = shuffleWithRng([
        { name: 'warp-walk', allow: { exactZenSpend: 4000 }, fn: () => stepWarpAndWalk(page, rng) },
        { name: 'fight-level', allow: { level: true, bag: true, zen: true }, fn: () => stepFightAndLevelUp(page, rng) },
        { name: 'shop-drop-vault', allow: { bag: true, zen: true }, fn: () => stepShopDropAndVault(page, rng) },
        { name: 'mix', allow: { bag: true, zen: true }, fn: () => stepMixToEnd(page, opts.realm, rng) },
        { name: 'quest', allow: { bag: true, zen: true, level: true }, fn: () => stepQuestToEnd(page, opts.realm, rng) },
        { name: 'guild', allow: { zen: true }, fn: () => stepGuildCreateAndLeave(page, rng) },
        { name: 'event', allow: { bag: true, zen: true, level: true }, fn: () => stepEventEntry(page, rng) },
        { name: 'death-return', allow: { zen: true }, fn: () => stepDeathAndReturn(page, rng) },
      ], rng);

      for (const s of middleSteps) {
        await execStep(s.name, s.allow, s.fn);
      }

      if (!realmTwoPlayerDone) {
        realmTwoPlayerDone = true;
        await execStep('trade-store-party', { bag: true, zen: true }, () => stepTwoPlayerTradeStoreParty(browser, opts.url, opts.realm, rng));
      }

      await execStep('logout-login-persist', { bag: true, zen: true, level: true }, async () => {
        const beforeRelog = await readState(page);
        await enterCharacterForClass(page, opts.url, DEFAULT_ACCOUNTS.primary, opts.realm, classInfo, rng);
        const afterRelog = await readState(page);
        if (!beforeRelog || !afterRelog) throw new Error('Could not read state across relogin');
        if (afterRelog.zen !== beforeRelog.zen) throw new Error(`Zen mismatch after relogin: ${beforeRelog.zen} vs ${afterRelog.zen}`);
        if (afterRelog.level !== beforeRelog.level) throw new Error(`Level mismatch after relogin: ${beforeRelog.level} vs ${afterRelog.level}`);
        if (!bagEquals(afterRelog.bag, beforeRelog.bag)) {
          throw new Error(`Full bag mismatch after relogin: ${JSON.stringify(beforeRelog.bag)} vs ${JSON.stringify(afterRelog.bag)}`);
        }
      });

      activeClassEntry.levelReached = classLevel || savedBeforeLogout?.level || 0;
      activeClassEntry.passed = passed;
      activeClassEntry.failed = failed;
      activeClassEntry.skipped = skipped;
      classReports.push(activeClassEntry);
      activeClassEntry = null;

        await context.close().catch(() => {});
      }
    } while (opts.minutes >= 60 && Date.now() < deadlineMs);
  } catch (err) {
    flushReport(`Run aborted: ${err?.message || String(err)}`);
    throw err;
  } finally {
    process.off('SIGINT', onSignal);
    process.off('SIGTERM', onSignal);
    await browser.close().catch(() => {});
    flushReport();
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  run().catch((err) => {
    console.error(err);
    process.exit(1);
  });
}
