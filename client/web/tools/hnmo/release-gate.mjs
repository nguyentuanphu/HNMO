#!/usr/bin/env node
/**
 * HNMO Candidate Release Gate (i018)
 *
 * Unpacks a candidate HNMO zip (or inspects an unpacked folder) and verifies all 4 realms
 * (s6, s9, arena, classic):
 *   1. Clean unpack & required layout
 *   2. Boot + host account setup + auto-signin + save/api-key.txt
 *   3. Website registration/login + /portal/login-ticket + /website/data/{realm}
 *   4. World entry per realm (s6, s9, arena, classic) in Chromium
 *   5. Every AdminNavCatalog route visited with no 404, #blazor-error-ui, or [Error]
 *   6. Clean shutdown via /api/control/shutdown (allRealmsExited + databaseStopped)
 *   7. Log audit across save/logs/*.log for [Error], [Fatal], Unhandled exception
 *
 * Exit codes:
 *   0 = all gate checks passed
 *   1 = one or more gate checks failed
 *   2 = invalid CLI usage / missing required arguments
 */

import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import fsp from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const REALMS = Object.freeze(['s6', 's9', 'arena', 'classic']);

export const EMBEDDED_ONLY_ROUTES = Object.freeze([
  'discord',
  'host-settings',
  'server-plan',
  'logging-configuration',
]);

export const TEST_TOOL_ROUTES = Object.freeze(['stripe', 'test-tools']);

/** @type {Readonly<Record<string, { seasons: readonly string[], hidden: boolean }>>} */
export const DEFAULT_SEASON_ONLY = Object.freeze({
  arena: Object.freeze({ seasons: Object.freeze(['arena']), hidden: true }),
  's9-systems': Object.freeze({ seasons: Object.freeze(['s9']), hidden: true }),
  mounts: Object.freeze({ seasons: Object.freeze(['s6', 's9']), hidden: true }),
  's9-events': Object.freeze({ seasons: Object.freeze(['s9']), hidden: false }),
});

/** Canonical 112 AdminNavCatalog routes (kept tested synced with AdminNavCatalog.cs). */
export const ADMIN_NAV_ROUTES = Object.freeze([
  '',
  'logged-in',
  'economy-dashboard',
  'finish-setup',
  'download',
  'brand',
  'custom-branding',
  'host-profile',
  'website-appearance',
  'hub-brain',
  'email-settings',
  'party-voice-settings',
  'server-plan',
  'payments',
  'bank-topups',
  'stripe',
  'topup-milestones',
  'vip',
  'coins-currencies',
  'server-control',
  'seasons',
  'domain-https',
  'host-settings',
  'updates',
  'server-logs',
  'crash-watch',
  'smart-diagnostics',
  'db-log-retention',
  'team',
  'users',
  'account/security',
  'api-keys',
  'management-devices',
  'remote-support',
  'audit',
  'bug-reports',
  'accounts',
  'bans',
  'news',
  'discord',
  'character-tools',
  'guilds',
  'leaderboards',
  'chat-log',
  'banned-words',
  'activity-log',
  'account-safety',
  'anti-cheat',
  'duplicate-items',
  'item-trace',
  'gm',
  'bots',
  'cash-shop-catalog',
  'market',
  'escrow-contracts',
  'auction',
  'jewel-bank',
  'off-trade',
  'timetable',
  'event-alerts',
  'server-announcements',
  'castle-siege',
  's6-events',
  's9-events',
  'arena',
  'cross-host-arena',
  'world-bosses-rankings',
  'top-races',
  'missions-rewards',
  'engagement-settings',
  'onboarding-starter-kit',
  'live-view',
  'public-item-trail',
  'community',
  'guilds-levels-ladder',
  'lucky-number',
  'season-plan',
  'gift-codes',
  'gift-box',
  'holiday-gifts',
  'gremory-case',
  'servers',
  'difficulty',
  'rate-tuning',
  'gameplay-rules',
  'config-helper',
  'catchup',
  'resets-relife',
  'stat-reset',
  'party-options',
  'qol-settings',
  'inspect-events-status',
  'autoplay',
  'rankings-settings',
  'custom-ranks',
  'custom-modules-status',
  'chat-commands',
  'marriage',
  'mounts',
  'content-activation',
  'classic-quirks',
  'season-quirks',
  'fun-lucky-mode',
  'item-definitions',
  'edit-item-drops',
  'fixed-options',
  'talismans',
  'vault-chaos-rewards',
  'leftovers',
  's9-systems',
  'worlds',
  'world-editor',
  'map-studio',
  'map-editor',
  'terrain-editor',
  'merchants',
  'buffer-npc',
  'teleport-npc',
  'monster-strength',
  'maintenance-tools',
  'state-retention',
  'connection-limits',
  'login-limits',
  'test-tools',
  'import-server',
  'plugins',
  'setup',
  'logging-configuration',
  'network-analyzer',
  'config-captions',
  'create-game-server',
  'create-connect-server',
  'admin-guide',
  'online-guide',
  'upgrade-readiness',
  'help-hub',
  'video-guides',
]);

export class CliUsageError extends Error {
  constructor(message) {
    super(message);
    this.name = 'CliUsageError';
  }
}

export class GateFailureError extends Error {
  constructor(step, message, details = null) {
    super(`[${step}] ${message}`);
    this.name = 'GateFailureError';
    this.step = step;
    this.details = details;
  }
}

/**
 * Parse AdminNavCatalog.cs source text into route descriptors and SeasonOnly rules.
 * @param {string} sourceText
 */
export function parseAdminNavCatalog(sourceText) {
  const routes = [];
  const seen = new Set();
  const entryRegex = /new\(\s*"([^"]*)"\s*,\s*"([^"]+)"\s*,\s*"(oi-[^"]+)"/g;
  let match;
  while ((match = entryRegex.exec(sourceText)) !== null) {
    const route = match[1];
    if (!seen.has(route)) {
      seen.add(route);
      routes.push(route);
    }
  }

  /** @type {Record<string, { seasons: string[], hidden: boolean }>} */
  const seasonOnly = {};
  const seasonBlock = /SeasonOnly\s*=\s*new[^{]*\{([\s\S]*?)\};/.exec(sourceText);
  if (seasonBlock) {
    const lineRegex = /\["([^"]+)"\]\s*=\s*\(\[([^\]]+)\],\s*(true|false)\)/g;
    let sm;
    while ((sm = lineRegex.exec(seasonBlock[1])) !== null) {
      const route = sm[1];
      const expr = sm[2];
      const hidden = sm[3] === 'true';
      const seasons = [];
      if (expr.includes('SeasonSix')) seasons.push('s6');
      if (expr.includes('SeasonNine')) seasons.push('s9');
      if (expr.includes('Arena')) seasons.push('arena');
      if (expr.includes('Classic')) seasons.push('classic');
      seasonOnly[route] = { seasons, hidden };
    }
  }

  return { routes, seasonOnly };
}

/**
 * Return routes visible on a specific realm's AdminPanel.
 * @param {readonly string[]} routes
 * @param {string} season
 * @param {{ includeEmbedded?: boolean, includeTestTools?: boolean, seasonOnly?: Record<string, { seasons: readonly string[], hidden: boolean }> }} [options]
 */
export function visibleRoutesForSeason(routes, season, options = {}) {
  const includeEmbedded = options.includeEmbedded ?? true;
  const includeTestTools = options.includeTestTools ?? true;
  const seasonOnly = options.seasonOnly ?? DEFAULT_SEASON_ONLY;

  return routes.filter((route) => {
    if (!includeEmbedded && EMBEDDED_ONLY_ROUTES.includes(route)) {
      return false;
    }
    if (!includeTestTools && TEST_TOOL_ROUTES.includes(route)) {
      return false;
    }
    const rule = seasonOnly[route];
    if (rule && rule.hidden && !rule.seasons.includes(season)) {
      return false;
    }
    return true;
  });
}

/**
 * Resolve catalog entries either from explicit --catalog path, repo tree, or built-in list.
 * @param {string | null | undefined} explicitPath
 */
export function loadAdminNavCatalog(explicitPath) {
  const candidates = [];
  if (explicitPath) {
    candidates.push(path.resolve(explicitPath));
  } else {
    const here = path.dirname(fileURLToPath(import.meta.url));
    candidates.push(
      path.resolve(here, '../../../../server/src/Web/AdminPanel/Services/AdminNavCatalog.cs'),
      path.resolve(process.cwd(), 'server/src/Web/AdminPanel/Services/AdminNavCatalog.cs'),
    );
  }

  for (const candidate of candidates) {
    if (fs.existsSync(candidate)) {
      const parsed = parseAdminNavCatalog(fs.readFileSync(candidate, 'utf8'));
      if (parsed.routes.length > 0) {
        return { source: candidate, ...parsed };
      }
    }
  }

  if (explicitPath) {
    throw new CliUsageError(`Catalog file not found or empty: ${explicitPath}`);
  }

  return {
    source: 'built-in',
    routes: [...ADMIN_NAV_ROUTES],
    seasonOnly: DEFAULT_SEASON_ONLY,
  };
}

/**
 * Parse CLI arguments for release-gate.
 * @param {readonly string[]} argv
 */
export function parseArgs(argv) {
  const args = {
    zipPath: null,
    dirPath: null,
    outJson: null,
    catalogPath: null,
    hubStatePath: null,
    baseUrl: null,
    timeoutMs: 180_000,
    port: 0,
    keep: false,
    sequential: false,
    includeTestTools: true,
    allowLogPatterns: [],
    realms: [...REALMS],
    headless: true,
    help: false,
  };

  for (let i = 0; i < argv.length; i += 1) {
    const token = argv[i];
    const nextVal = () => {
      if (i + 1 >= argv.length) {
        throw new CliUsageError(`Missing value for ${token}`);
      }
      i += 1;
      return argv[i];
    };

    switch (token) {
      case '-h':
      case '--help':
        args.help = true;
        break;
      case '--zip':
        args.zipPath = nextVal();
        break;
      case '--dir':
        args.dirPath = nextVal();
        break;
      case '--out-json':
        args.outJson = nextVal();
        break;
      case '--catalog':
        args.catalogPath = nextVal();
        break;
      case '--hub-state':
        args.hubStatePath = nextVal();
        break;
      case '--base-url':
        args.baseUrl = nextVal().replace(/\/+$/, '');
        break;
      case '--timeout-ms': {
        const parsed = Number.parseInt(nextVal(), 10);
        if (!Number.isFinite(parsed) || parsed < 1000) {
          throw new CliUsageError('--timeout-ms must be an integer >= 1000');
        }
        args.timeoutMs = parsed;
        break;
      }
      case '--port': {
        const parsed = Number.parseInt(nextVal(), 10);
        if (!Number.isFinite(parsed) || parsed < 0 || parsed > 65535) {
          throw new CliUsageError('--port must be between 0 and 65535');
        }
        args.port = parsed;
        break;
      }
      case '--realms': {
        const list = nextVal()
          .split(',')
          .map((s) => s.trim().toLowerCase())
          .filter(Boolean);
        if (list.length === 0 || list.some((r) => !REALMS.includes(r))) {
          throw new CliUsageError(`--realms must be a comma-separated subset of: ${REALMS.join(', ')}`);
        }
        args.realms = list;
        break;
      }
      case '--allow-log':
        args.allowLogPatterns.push(nextVal());
        break;
      case '--keep':
        args.keep = true;
        break;
      case '--sequential':
        args.sequential = true;
        break;
      case '--include-test-tools':
        args.includeTestTools = true;
        break;
      case '--exclude-test-tools':
        args.includeTestTools = false;
        break;
      case '--headed':
        args.headless = false;
        break;
      default:
        throw new CliUsageError(`Unknown option: ${token}`);
    }
  }

  if (!args.help && !args.zipPath && !args.dirPath) {
    throw new CliUsageError('Provide --zip <candidate.zip> or --dir <unpacked-folder>');
  }
  if (args.zipPath && args.dirPath) {
    throw new CliUsageError('Use either --zip or --dir, not both');
  }

  return args;
}

function escapePowerShellLiteral(value) {
  return `'${String(value).replace(/'/g, "''")}'`;
}

/**
 * Resolve root folder inside unpacked archive (handles single nested HNMO/ folder or direct root).
 * @param {string} containerDir
 */
export async function resolvePackageRoot(containerDir) {
  const entries = await fsp.readdir(containerDir, { withFileTypes: true });
  const visible = entries.filter((e) => !e.name.startsWith('__MACOSX') && e.name !== '.DS_Store');
  if (fs.existsSync(path.join(containerDir, 'web'))) {
    return containerDir;
  }
  if (visible.length === 1 && visible[0].isDirectory()) {
    const nested = path.join(containerDir, visible[0].name);
    if (fs.existsSync(path.join(nested, 'web'))) {
      return nested;
    }
  }
  const hnmoDir = path.join(containerDir, 'HNMO');
  if (fs.existsSync(path.join(hnmoDir, 'web'))) {
    return hnmoDir;
  }
  return containerDir;
}

/**
 * Unpack a candidate zip cleanly into destDir without Mark-of-the-Web blocks on Windows.
 * @param {string} zipPath
 * @param {string} destDir
 */
export async function extractZip(zipPath, destDir) {
  const resolvedZip = path.resolve(zipPath);
  if (!fs.existsSync(resolvedZip)) {
    throw new GateFailureError('unpack', `Candidate zip does not exist: ${resolvedZip}`);
  }
  await fsp.mkdir(destDir, { recursive: true });

  if (process.platform === 'win32') {
    const cmd = [
      `Expand-Archive -LiteralPath ${escapePowerShellLiteral(resolvedZip)} -DestinationPath ${escapePowerShellLiteral(destDir)} -Force`,
      `Get-ChildItem -LiteralPath ${escapePowerShellLiteral(destDir)} -Recurse -File -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue`,
    ].join('; ');
    const res = spawnSync('powershell', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', cmd], {
      encoding: 'utf8',
    });
    if (res.status !== 0) {
      throw new GateFailureError('unpack', `Expand-Archive failed: ${res.stderr || res.stdout}`);
    }
  } else {
    let res = spawnSync('unzip', ['-q', '-o', resolvedZip, '-d', destDir], { encoding: 'utf8' });
    if (res.error && res.error.code === 'ENOENT') {
      res = spawnSync('python3', ['-m', 'zipfile', '-e', resolvedZip, destDir], { encoding: 'utf8' });
    }
    if (res.status !== 0) {
      throw new GateFailureError('unpack', `Zip extraction failed: ${res.stderr || res.stdout || res.error?.message}`);
    }
  }

  return resolvePackageRoot(destDir);
}

/**
 * Check unpacked candidate package layout and identify runtime launch target.
 * @param {string} pkgRoot
 */
export function checkCandidateLayout(pkgRoot) {
  const missing = [];
  const webDir = path.join(pkgRoot, 'web');
  const serverDir = path.join(pkgRoot, 'server');
  const dataDir = path.join(pkgRoot, 'Data');

  if (!fs.existsSync(webDir)) missing.push('web/');
  if (!fs.existsSync(serverDir)) missing.push('server/');
  if (!fs.existsSync(dataDir)) missing.push('Data/');

  const hasLauncher =
    fs.existsSync(path.join(pkgRoot, 'Start HNMO.bat')) ||
    fs.existsSync(path.join(pkgRoot, 'start-hnmo.sh'));
  if (!hasLauncher) {
    missing.push('Start HNMO.bat or start-hnmo.sh');
  }

  const webExeWin = path.join(webDir, 'HNMO.exe');
  const webExeUnix = path.join(webDir, 'HNMO');
  const webDll = path.join(webDir, 'HNMO.dll');
  let entrypoint = null;

  if (process.platform === 'win32' && fs.existsSync(webExeWin)) {
    entrypoint = { kind: 'exe', command: webExeWin, args: [] };
  } else if (process.platform !== 'win32' && fs.existsSync(webExeUnix)) {
    entrypoint = { kind: 'exe', command: webExeUnix, args: [] };
  } else if (fs.existsSync(webDll)) {
    const bundledDotnet = findBundledDotnet(pkgRoot);
    entrypoint = {
      kind: 'dll',
      command: bundledDotnet || 'dotnet',
      args: [webDll],
    };
  } else {
    missing.push('web/HNMO.dll or web/HNMO(.exe)');
  }

  return { ok: missing.length === 0, missing, entrypoint };
}

function findBundledDotnet(pkgRoot) {
  const runtimeDir = path.join(pkgRoot, 'runtime');
  if (!fs.existsSync(runtimeDir)) return null;
  const ridOrder =
    process.platform === 'win32'
      ? ['win-x64', 'win-arm64']
      : process.platform === 'darwin'
        ? ['osx-arm64', 'osx-x64']
        : ['linux-x64', 'linux-arm64'];
  const exeName = process.platform === 'win32' ? 'dotnet.exe' : 'dotnet';
  for (const rid of ridOrder) {
    const candidate = path.join(runtimeDir, rid, exeName);
    if (fs.existsSync(candidate)) return candidate;
  }
  return null;
}

/**
 * Start candidate HNMO host process headlessly (--no-browser).
 * @param {string} pkgRoot
 * @param {{ command: string, args: string[] }} entrypoint
 * @param {number} port
 */
export function startCandidateProcess(pkgRoot, entrypoint, port = 0) {
  const effectivePort = port > 0 ? port : 8080;
  const childArgs = [...entrypoint.args, '--no-browser', '--urls', `http://127.0.0.1:${effectivePort}`];
  const env = {
    ...process.env,
    HNMO_DEVELOPER_HUB: 'off',
    HNMO_NO_BROWSER: '1',
    DOTNET_CLI_TELEMETRY_OPTOUT: '1',
  };

  const stdoutTail = [];
  const stderrTail = [];
  const child = spawn(entrypoint.command, childArgs, {
    cwd: pkgRoot,
    env,
    stdio: ['ignore', 'pipe', 'pipe'],
  });

  const pushTail = (arr, chunk) => {
    const text = chunk.toString('utf8');
    for (const line of text.split(/\r?\n/)) {
      if (line.trim()) {
        arr.push(line);
        if (arr.length > 80) arr.shift();
      }
    }
  };
  child.stdout?.on('data', (d) => pushTail(stdoutTail, d));
  child.stderr?.on('data', (d) => pushTail(stderrTail, d));

  return {
    child,
    baseUrl: `http://127.0.0.1:${effectivePort}`,
    getOutputTail: () => ({ stdout: [...stdoutTail], stderr: [...stderrTail] }),
  };
}

export async function killProcessTree(child) {
  if (!child || child.exitCode !== null || child.signalCode !== null) return;
  if (process.platform === 'win32' && child.pid) {
    spawnSync('taskkill', ['/PID', String(child.pid), '/T', '/F'], { stdio: 'ignore' });
  } else {
    try {
      child.kill('SIGTERM');
    } catch {
      // ignore if already dead
    }
  }
  await new Promise((resolve) => {
    const timer = setTimeout(resolve, 5000);
    child.once('exit', () => {
      clearTimeout(timer);
      resolve();
    });
  });
}

async function fetchJson(url, init = {}) {
  const res = await fetch(url, init);
  const raw = await res.text();
  let json = null;
  if (raw) {
    try {
      json = JSON.parse(raw);
    } catch {
      json = null;
    }
  }
  return { status: res.status, ok: res.ok, headers: res.headers, text: raw, json };
}

function readHostToken(pkgRoot) {
  const tokenPath = path.join(pkgRoot, 'save', 'host-setup.token');
  if (!fs.existsSync(tokenPath)) return null;
  const val = fs.readFileSync(tokenPath, 'utf8').trim();
  return val || null;
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

/**
 * Wait until /api/control/host-window/summary reports startup ready/idle (and no failed stage) and host-setup token is available.
 * @param {string} baseUrl
 * @param {string} pkgRoot
 * @param {number} timeoutMs
 */
export async function waitForControlReady(baseUrl, pkgRoot, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  let lastProgress = null;

  while (Date.now() < deadline) {
    try {
      const token = readHostToken(pkgRoot);
      const headers = token ? { 'X-HNMO-Host-Token': token } : {};
      const summaryRes = await fetchJson(`${baseUrl}/api/control/host-window/summary`, { headers });
      const startup = summaryRes.ok && summaryRes.json ? summaryRes.json.startup : null;
      if (startup) {
        lastProgress = startup;
        if (startup.stage === 'failed') {
          throw new GateFailureError(
            'boot',
            `Startup progress failed: ${startup.error || JSON.stringify(startup)}`,
          );
        }
        const ready = startup.stage === 'ready' || startup.stage === 'idle';
        if (ready) {
          const statusRes = await fetchJson(`${baseUrl}/api/control/status`, { headers });
          if (statusRes.ok && statusRes.json) {
            const pgPath = path.join(pkgRoot, 'save', 'database', 'PG_VERSION');
            const pgVersion = fs.existsSync(pgPath) ? fs.readFileSync(pgPath, 'utf8').trim() : null;
            const seasonsRes = await fetchJson(`${baseUrl}/data/seasons.json`);
            if (!seasonsRes.ok || !seasonsRes.json) {
              throw new GateFailureError('boot', `/data/seasons.json returned HTTP ${seasonsRes.status}`);
            }
            return {
              hostToken: token,
              controlStatus: statusRes.json,
              seasonsData: seasonsRes.json,
              pgVersion,
              progress: lastProgress,
            };
          }
        }
      }
    } catch (err) {
      if (err instanceof GateFailureError) throw err;
    }
    await sleep(500);
  }

  throw new GateFailureError(
    'boot',
    `Timed out after ${timeoutMs}ms waiting for /api/control/summary startup ready`,
    { lastProgress },
  );
}

/** The version of the host agreement this source has; the server takes no other one. */
export function readHostAgreementVersion() {
  const source = fs.readFileSync(fileURLToPath(new URL('../../../../server/src/Interfaces/HostSettings.cs', import.meta.url)), 'utf8');
  const version = /CurrentHostDisclaimerVersion = "([^"]+)"/.exec(source)?.[1];
  if (!version) {
    throw new GateFailureError('host-account', 'the version of the host agreement was not found in HostSettings.cs');
  }
  return version;
}

/**
 * Ensure first host admin account is created and save/api-key.txt is written.
 */
export async function ensureHostAccount(baseUrl, pkgRoot, hostToken, creds) {
  const headers = hostToken ? { 'X-HNMO-Host-Token': hostToken } : {};
  const stateRes = await fetchJson(`${baseUrl}/api/control/host-account`, { headers });
  if (!stateRes.ok || !stateRes.json) {
    throw new GateFailureError('host-account', `GET /api/control/host-account failed: HTTP ${stateRes.status}`);
  }

  let resultJson = stateRes.json;
  if (stateRes.json.status !== 'Done' && stateRes.json.configured !== true) {
    const createRes = await fetchJson(`${baseUrl}/api/control/host-account`, {
      method: 'POST',
      headers: {
        ...headers,
        'Content-Type': 'application/json',
      },
      body: JSON.stringify({
        Name: creds.adminName,
        Email: creds.adminEmail,
        Password: creds.adminPassword,
        Confirmation: creds.adminPassword,
        DisclaimerAccepted: true,
        DisclaimerVersion: readHostAgreementVersion(),
        Language: 'en',
      }),
    });
    if (!createRes.ok || !createRes.json) {
      throw new GateFailureError(
        'host-account',
        `POST /api/control/host-account failed: HTTP ${createRes.status} ${createRes.text}`,
      );
    }
    resultJson = createRes.json;
  }

  const apiKeyFile = path.join(pkgRoot, 'save', 'api-key.txt');
  const readyFile = path.join(pkgRoot, 'save', 'host-account-ready.json');
  if (!fs.existsSync(apiKeyFile) || !fs.readFileSync(apiKeyFile, 'utf8').trim()) {
    throw new GateFailureError('host-account', 'save/api-key.txt missing or empty after host account setup');
  }
  if (!fs.existsSync(readyFile)) {
    throw new GateFailureError('host-account', 'save/host-account-ready.json missing after host account setup');
  }

  return {
    status: resultJson.status || 'Done',
    signInToken: resultJson.signInToken || null,
    websiteConnection: resultJson.websiteConnection || null,
  };
}

/**
 * Verify website registration, session login, login-ticket issuance, and per-realm data endpoints.
 */
export async function checkWebsiteAuth(baseUrl, creds, realms) {
  const jar = new Map();
  const absorbCookies = (headers) => {
    const setCookies =
      typeof headers.getSetCookie === 'function'
        ? headers.getSetCookie()
        : headers.get('set-cookie')
          ? [headers.get('set-cookie')]
          : [];
    for (const raw of setCookies) {
      if (!raw) continue;
      const pair = raw.split(';')[0];
      const eq = pair.indexOf('=');
      if (eq > 0) {
        jar.set(pair.slice(0, eq).trim(), pair.slice(eq + 1).trim());
      }
    }
  };
  const cookieHeader = () =>
    Array.from(jar.entries())
      .map(([k, v]) => `${k}=${v}`)
      .join('; ');

  const regRes = await fetchJson(`${baseUrl}/portal/register`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ LoginName: creds.playerName, Password: creds.playerPassword }),
  });
  absorbCookies(regRes.headers);
  if (!regRes.ok && regRes.status !== 409) {
    throw new GateFailureError('website-auth', `POST /portal/register failed: HTTP ${regRes.status} ${regRes.text}`);
  }

  const loginRes = await fetchJson(`${baseUrl}/portal/session`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...(cookieHeader() ? { Cookie: cookieHeader() } : {}),
    },
    body: JSON.stringify({ LoginName: creds.playerName, Password: creds.playerPassword }),
  });
  absorbCookies(loginRes.headers);
  if (!loginRes.ok) {
    throw new GateFailureError('website-auth', `POST /portal/session failed: HTTP ${loginRes.status} ${loginRes.text}`);
  }

  const sessRes = await fetchJson(`${baseUrl}/portal/session`, {
    headers: cookieHeader() ? { Cookie: cookieHeader() } : {},
  });
  if (!sessRes.ok || !sessRes.json) {
    throw new GateFailureError('website-auth', `GET /portal/session failed: HTTP ${sessRes.status}`);
  }

  const ticketRes = await fetchJson(`${baseUrl}/portal/login-ticket`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      ...(cookieHeader() ? { Cookie: cookieHeader() } : {}),
    },
    body: JSON.stringify({}),
  });
  if (!ticketRes.ok || !ticketRes.json?.ticket) {
    throw new GateFailureError(
      'website-auth',
      `POST /portal/login-ticket failed: HTTP ${ticketRes.status} ${ticketRes.text}`,
    );
  }

  const launcherRes = await fetchJson(`${baseUrl}/api/website/launcher-info`);
  if (!launcherRes.ok || !launcherRes.json) {
    throw new GateFailureError('website-auth', `GET /api/website/launcher-info failed: HTTP ${launcherRes.status}`);
  }

  const realmDataStatuses = {};
  for (const realm of realms) {
    const dataRes = await fetchJson(`${baseUrl}/website/data/${realm}`);
    if (!dataRes.ok || !dataRes.json) {
      throw new GateFailureError('website-auth', `GET /website/data/${realm} failed: HTTP ${dataRes.status}`);
    }
    realmDataStatuses[realm] = dataRes.status;
  }

  return {
    account: creds.playerName,
    ticket: ticketRes.json.ticket,
    cookieHeader: cookieHeader(),
    realmDataStatuses,
  };
}

/**
 * Default Playwright Chromium runner for world entry + AdminNavCatalog sweep.
 */
async function createPlaywrightRunner(headless = true) {
  let playwright;
  try {
    playwright = await import('playwright');
  } catch (err) {
    throw new GateFailureError(
      'browser',
      `Playwright is not installed (${err.message}). Run from client/web or ensure playwright is resolvable.`,
    );
  }
  const browser = await playwright.chromium.launch({ headless });
  return {
    async verifyWorldEntry({ baseUrl, season, ticket, account, timeoutMs }) {
      const context = await browser.newContext();
      const page = await context.newPage();
      const pageErrors = [];
      const consoleErrors = [];
      page.on('pageerror', (e) => pageErrors.push(e.message));
      page.on('console', (msg) => {
        if (msg.type() === 'error') consoleErrors.push(msg.text());
      });

      try {
        const entryUrl = `${baseUrl}/index.html#ticket=${encodeURIComponent(ticket)}&account=${encodeURIComponent(account)}`;
        await page.goto(entryUrl, { waitUntil: 'domcontentloaded', timeout: timeoutMs });

        // The server window of the 3D stage: the season's world, then its first server.
        const seasonText = {
          s6: /^\s*Season 6\.3\s*$|\(S6\.3\)\s*$/,
          s9: /^\s*Season 9\s*$|\(S9\)\s*$/,
          classic: /^\s*Classic 0\.97d\s*$|\(Classic 0\.97d\)\s*$/,
          arena: /^\s*(Arena|Đấu trường)\s*$|\(Arena\)\s*$/,
        }[season];
        await page.locator('#stageServers .server-group-btn', { hasText: seasonText }).first().click({ timeout: timeoutMs });
        await page.locator('#stageServers .server-row:not(.server-row-sizer)').first().click({ timeout: timeoutMs });

        const playBtn = page.locator('#playBtn, #enterServer, button.play-server').first();
        if (await playBtn.count()) {
          await playBtn.click();
        }

        await page.waitForSelector('#characters', { timeout: timeoutMs });
        const existingChoices = page.locator('#characters .choice');
        if ((await existingChoices.count()) === 0) {
          const createBtn = page.locator('#create').first();
          if (await createBtn.count()) {
            await createBtn.click();
          }
          const nameInput = page.locator('#newName').first();
          await nameInput.waitFor({ state: 'visible', timeout: 15_000 });
          const charName = `Gt${season.slice(0, 2)}${Date.now().toString(36).slice(-4)}`.slice(0, 10);
          await nameInput.fill(charName);
          await page.locator('#createIt').first().click();
          await existingChoices.first().waitFor({ state: 'visible', timeout: 20_000 });
        }

        await existingChoices.first().click();
        const enterCharBtn = page.locator('#enterWorld, #playChar, #characters button.primary').first();
        if (await enterCharBtn.count()) {
          await enterCharBtn.click();
        }

        await page.waitForFunction(() => window.__viewerReady === true, null, { timeout: timeoutMs });

        if (pageErrors.length > 0 || consoleErrors.length > 0) {
          throw new GateFailureError(
            `world-entry:${season}`,
            `Browser errors during world entry: ${[...pageErrors, ...consoleErrors].join(' | ')}`,
          );
        }
        return { season, viewerReady: true };
      } finally {
        await context.close();
      }
    },

    async verifyAdminRoutes({ adminUrl, season, routes, signInToken, creds, timeoutMs }) {
      const context = await browser.newContext();
      const page = await context.newPage();
      const pageErrors = [];
      const consoleErrors = [];
      page.on('pageerror', (e) => pageErrors.push(e.message));
      page.on('console', (msg) => {
        if (msg.type() === 'error') consoleErrors.push(msg.text());
      });

      try {
        if (signInToken) {
          await page.goto(`${adminUrl}/api/host-setup/auto-signin?token=${encodeURIComponent(signInToken)}`, {
            waitUntil: 'domcontentloaded',
            timeout: timeoutMs,
          });
        }
        const pathNow = new URL(page.url()).pathname;
        if (!signInToken || pathNow.startsWith('/login')) {
          await page.goto(`${adminUrl}/login`, { waitUntil: 'domcontentloaded', timeout: timeoutMs });
          await page.locator('#login-name').fill(creds.adminName);
          await page.locator('#login-password').fill(creds.adminPassword);
          await page.locator('button[type="submit"]').first().click();
          await page.waitForURL((u) => !new URL(u).pathname.startsWith('/login'), { timeout: 20_000 });
        }

        // Verify /relay is rejected on AdminPanel port (RelayPorts isolation check).
        const relayRes = await page.request.get(`${adminUrl}/relay`);
        if (relayRes.status() === 200) {
          throw new GateFailureError(`admin-routes:${season}`, `AdminPanel port served /relay with HTTP 200`);
        }

        const checked = [];
        for (const route of routes) {
          pageErrors.length = 0;
          consoleErrors.length = 0;
          const targetUrl = route ? `${adminUrl}/${route}` : `${adminUrl}/`;
          const response = await page.goto(targetUrl, { waitUntil: 'domcontentloaded', timeout: 30_000 });
          const status = response ? response.status() : 0;
          if (status === 0 || status >= 400) {
            throw new GateFailureError(`admin-routes:${season}`, `Route /${route} returned HTTP ${status}`);
          }

          const inspection = await page.evaluate(() => {
            const bodyText = document.body ? document.body.innerText : '';
            const blazorErr = document.querySelector('#blazor-error-ui');
            const blazorVisible =
              blazorErr !== null && window.getComputedStyle(blazorErr).display !== 'none';
            return {
              hasNotFound:
                /Sorry, there's nothing at this address|Page Not Found|\b404 Not Found\b/i.test(bodyText),
              hasBracketError: /\[Error\]/i.test(bodyText),
              blazorVisible,
            };
          });

          if (inspection.hasNotFound) {
            throw new GateFailureError(`admin-routes:${season}`, `Route /${route} rendered a Not Found body`);
          }
          if (inspection.blazorVisible) {
            throw new GateFailureError(`admin-routes:${season}`, `Route /${route} triggered #blazor-error-ui`);
          }
          if (inspection.hasBracketError) {
            throw new GateFailureError(`admin-routes:${season}`, `Route /${route} contains [Error] in rendered text`);
          }
          if (pageErrors.length > 0 || consoleErrors.length > 0) {
            throw new GateFailureError(
              `admin-routes:${season}`,
              `Route /${route} emitted console/page error: ${[...pageErrors, ...consoleErrors].join(' | ')}`,
            );
          }

          checked.push({ route: `/${route}`, status });
        }
        return checked;
      } finally {
        await context.close();
      }
    },

    async close() {
      await browser.close();
    },
  };
}

/**
 * Trigger clean shutdown through /api/control/shutdown and verify exited child + fields.
 */
export async function shutdownCandidate(baseUrl, hostToken, childProc, timeoutMs) {
  const headers = hostToken ? { 'X-HNMO-Host-Token': hostToken } : {};
  const res = await fetchJson(`${baseUrl}/api/control/shutdown`, {
    method: 'POST',
    headers,
  });
  if (!res.ok || !res.json) {
    throw new GateFailureError('shutdown', `POST /api/control/shutdown failed: HTTP ${res.status} ${res.text}`);
  }
  const body = res.json;
  const forceKilled = body.forceKilledRealms ?? body.ForceKilledRealms ?? [];
  const ok = body.ok === true && body.realmsSaved === true && body.allRealmsExited === true && body.databaseStopped === true;
  if (!ok || (Array.isArray(forceKilled) && forceKilled.length > 0)) {
    throw new GateFailureError('shutdown', `Shutdown response was not clean: ${JSON.stringify(body)}`);
  }

  if (childProc && childProc.exitCode === null && childProc.signalCode === null) {
    const exited = await new Promise((resolve) => {
      const timer = setTimeout(() => resolve(false), Math.min(timeoutMs, 30_000));
      childProc.once('exit', () => {
        clearTimeout(timer);
        resolve(true);
      });
    });
    if (!exited) {
      throw new GateFailureError('shutdown', 'Host process did not exit after clean /api/control/shutdown');
    }
  }

  return body;
}

/**
 * Scan save/logs/** for [Error], [Fatal], or Unhandled exception.
 */
export async function auditLogs(pkgRoot, allowPatterns = []) {
  const logsRoot = path.join(pkgRoot, 'save', 'logs');
  const allowRegexes = allowPatterns.map((p) => new RegExp(p, 'i'));
  const findings = [];
  let filesChecked = 0;

  if (!fs.existsSync(logsRoot)) {
    return { filesChecked: 0, findings: [] };
  }

  async function walk(dir) {
    const entries = await fsp.readdir(dir, { withFileTypes: true });
    for (const entry of entries) {
      const fullPath = path.join(dir, entry.name);
      if (entry.isDirectory()) {
        await walk(fullPath);
      } else if (entry.isFile()) {
        filesChecked += 1;
        const content = await fsp.readFile(fullPath, 'utf8');
        const lines = content.split(/\r?\n/);
        lines.forEach((line, idx) => {
          if (/\[(Error|Fatal)\]|Unhandled exception/i.test(line)) {
            if (!allowRegexes.some((rx) => rx.test(line))) {
              findings.push({
                file: path.relative(pkgRoot, fullPath),
                line: idx + 1,
                text: line.slice(0, 240),
              });
            }
          }
        });
      }
    }
  }

  await walk(logsRoot);
  if (findings.length > 0) {
    throw new GateFailureError(
      'logs',
      `Found ${findings.length} error line(s) in save/logs`,
      findings,
    );
  }
  return { filesChecked, findings };
}

/**
 * Determine AdminPanel URL and active running state for each target realm.
 */
function resolveRealmAdminUrl(baseUrl, controlStatus, seasonsData, season) {
  const base = new URL(baseUrl);
  const seasonInfo =
    (Array.isArray(seasonsData?.seasons)
      ? seasonsData.seasons.find((s) => (s.id || s.season) === season)
      : seasonsData?.[season]) || {};
  const adminPort =
    seasonInfo.adminPort ||
    controlStatus?.realmStatuses?.[season]?.adminPort ||
    (season === 's6' ? 8095 : season === 's9' ? 8096 : season === 'arena' ? 8097 : 8098);

  if (typeof seasonInfo.adminUrl === 'string' && seasonInfo.adminUrl.startsWith('http')) {
    return seasonInfo.adminUrl.replace(/\/+$/, '');
  }
  return `${base.protocol}//${base.hostname}:${adminPort}`;
}

async function ensureRealmActive(baseUrl, hostToken, controlStatus, season, activeRealms, sequentialFallback) {
  const headers = hostToken ? { 'X-HNMO-Host-Token': hostToken } : {};
  const statusMap = controlStatus?.realmStatuses || {};
  const state = statusMap[season]?.state || statusMap[season]?.status;
  if (state === 'running') {
    return;
  }

  let startRes = await fetchJson(`${baseUrl}/api/control/realms/${season}/start`, {
    method: 'POST',
    headers,
  });

  if (startRes.status === 409 && sequentialFallback) {
    for (const prev of activeRealms) {
      if (prev !== season) {
        await fetchJson(`${baseUrl}/api/control/realms/${prev}/stop`, { method: 'POST', headers });
      }
    }
    startRes = await fetchJson(`${baseUrl}/api/control/realms/${season}/start`, {
      method: 'POST',
      headers,
    });
  }

  if (!startRes.ok) {
    throw new GateFailureError(
      `realm-start:${season}`,
      `Could not start realm ${season}: HTTP ${startRes.status} ${startRes.text}`,
    );
  }
}

/**
 * Run the complete i018 release gate.
 */
export async function runReleaseGate(rawArgs, deps = {}) {
  const args = typeof rawArgs.zipPath !== 'undefined' || typeof rawArgs.dirPath !== 'undefined'
    ? rawArgs
    : parseArgs(rawArgs);

  const catalog = loadAdminNavCatalog(args.catalogPath);
  const doExtract = deps.extractZip || extractZip;
  const doStart = deps.startCandidateProcess || startCandidateProcess;
  const makeBrowser = deps.createBrowserRunner || (() => createPlaywrightRunner(args.headless));

  const creds = {
    adminName: 'gateadmin',
    adminEmail: 'gateadmin@localhost',
    adminPassword: 'GatePass!123',
    playerName: `gt_${Date.now().toString(36).slice(-5)}`,
    playerPassword: 'GateUser!123',
  };

  let tempDir = null;
  let started = null;
  let browserRunner = null;
  let pkgRoot = null;
  const report = {
    ok: false,
    catalogSource: catalog.source,
    totalCatalogRoutes: catalog.routes.length,
    realmsTested: [],
    routesCovered: [],
    steps: {},
  };

  try {
    // 1. Unpack / locate folder
    if (args.zipPath) {
      tempDir = await fsp.mkdtemp(path.join(os.tmpdir(), 'hnmo-release-gate-'));
      pkgRoot = await doExtract(args.zipPath, tempDir);
      report.steps.unpack = { ok: true, pkgRoot };
    } else {
      pkgRoot = path.resolve(args.dirPath);
      if (!fs.existsSync(pkgRoot)) {
        throw new GateFailureError('unpack', `Package directory not found: ${pkgRoot}`);
      }
      report.steps.unpack = { ok: true, pkgRoot, reusedDir: true };
    }

    if (args.hubStatePath) {
      const saveDir = path.join(pkgRoot, 'save');
      await fsp.mkdir(saveDir, { recursive: true });
      await fsp.copyFile(path.resolve(args.hubStatePath), path.join(saveDir, 'developer-hub.json'));
    }

    const layout = checkCandidateLayout(pkgRoot);
    if (!layout.ok) {
      throw new GateFailureError('layout', `Missing required files: ${layout.missing.join(', ')}`);
    }
    report.steps.layout = { ok: true, entrypoint: layout.entrypoint.kind };

    // 2. Start candidate unless --base-url targets an already running instance
    let baseUrl = args.baseUrl;
    if (!baseUrl) {
      started = await doStart(pkgRoot, layout.entrypoint, args.port);
      baseUrl = started.baseUrl;
    }

    const boot = await waitForControlReady(baseUrl, pkgRoot, args.timeoutMs);
    report.steps.boot = {
      ok: true,
      baseUrl,
      pgVersion: boot.pgVersion,
      hubLinked: Boolean(boot.controlStatus?.hubLinked),
    };

    // 3. Host account setup
    const hostAccount = await ensureHostAccount(baseUrl, pkgRoot, boot.hostToken, creds);
    report.steps.hostAccount = { ok: true, status: hostAccount.status };

    // 4. Website login + /website/data/{realm}
    const webAuth = await checkWebsiteAuth(baseUrl, creds, args.realms);
    report.steps.websiteAuth = {
      ok: true,
      account: webAuth.account,
      realmDataStatuses: webAuth.realmDataStatuses,
    };

    // 5. World entry + AdminNavCatalog routes per realm
    browserRunner = await makeBrowser();
    const coveredRoutes = new Set();
    const sequentialFallback = args.sequential || boot.controlStatus?.hubLinked === false;
    const activeRealms = Object.entries(boot.controlStatus?.realmStatuses || {})
      .filter(([, s]) => (s?.state || s?.status) === 'running')
      .map(([name]) => name);

    for (const season of args.realms) {
      await ensureRealmActive(baseUrl, boot.hostToken, boot.controlStatus, season, activeRealms, sequentialFallback);
      if (!activeRealms.includes(season)) activeRealms.push(season);

      const ticketRes = await fetchJson(`${baseUrl}/portal/login-ticket`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          ...(webAuth.cookieHeader ? { Cookie: webAuth.cookieHeader } : {}),
        },
        body: JSON.stringify({}),
      });
      const realmTicket = ticketRes.ok && ticketRes.json?.ticket ? ticketRes.json.ticket : webAuth.ticket;

      const worldRes = await browserRunner.verifyWorldEntry({
        baseUrl,
        season,
        ticket: realmTicket,
        account: webAuth.account,
        timeoutMs: args.timeoutMs,
      });

      const seasonRoutes = visibleRoutesForSeason(catalog.routes, season, {
        includeEmbedded: true,
        includeTestTools: args.includeTestTools,
        seasonOnly: catalog.seasonOnly,
      });
      const adminUrl = resolveRealmAdminUrl(baseUrl, boot.controlStatus, boot.seasonsData, season);
      const adminChecked = await browserRunner.verifyAdminRoutes({
        adminUrl,
        season,
        routes: seasonRoutes,
        signInToken: hostAccount.signInToken,
        creds,
        timeoutMs: args.timeoutMs,
      });
      for (const item of adminChecked) {
        coveredRoutes.add(item.route.replace(/^\//, ''));
      }

      report.realmsTested.push({
        season,
        worldEntry: worldRes,
        adminUrl,
        routesChecked: adminChecked.length,
      });
    }

    const expectedUnion = new Set();
    for (const season of args.realms) {
      for (const r of visibleRoutesForSeason(catalog.routes, season, {
        includeEmbedded: true,
        includeTestTools: args.includeTestTools,
        seasonOnly: catalog.seasonOnly,
      })) {
        expectedUnion.add(r);
      }
    }
    const missed = [...expectedUnion].filter((r) => !coveredRoutes.has(r));
    if (missed.length > 0) {
      throw new GateFailureError('admin-routes', `Missed catalog routes: ${missed.join(', ')}`);
    }
    report.routesCovered = [...coveredRoutes];

    // 6. Clean shutdown
    const shutdownBody = await shutdownCandidate(baseUrl, boot.hostToken, started?.child || null, args.timeoutMs);
    started = null;
    report.steps.shutdown = { ok: true, response: shutdownBody };

    // 7. Log audit
    const logReport = await auditLogs(pkgRoot, args.allowLogPatterns);
    report.steps.logs = { ok: true, filesChecked: logReport.filesChecked };
    report.ok = true;
    return report;
  } finally {
    if (browserRunner) {
      await browserRunner.close().catch(() => {});
    }
    if (started?.child) {
      await killProcessTree(started.child).catch(() => {});
    }
    if (tempDir && !args.keep) {
      await fsp.rm(tempDir, { recursive: true, force: true }).catch(() => {});
    }
    if (args.outJson) {
      await fsp.mkdir(path.dirname(path.resolve(args.outJson)), { recursive: true });
      await fsp.writeFile(path.resolve(args.outJson), JSON.stringify(report, null, 2));
    }
  }
}

function printUsage() {
  console.log(
    [
      'Usage: node release-gate.mjs (--zip <candidate.zip> | --dir <unpacked-dir>) [options]',
      '',
      'Options:',
      '  --realms s6,s9,arena,classic   Realms to test (default: all 4)',
      '  --hub-state <file>             Pre-seed save/developer-hub.json before boot',
      '  --catalog <AdminNavCatalog.cs> Override catalog route source',
      '  --out-json <file>              Write machine-readable JSON report',
      '  --base-url <url>               Attach to an already running candidate URL',
      '  --port <num>                   Host web port when starting candidate (default: 8080)',
      '  --timeout-ms <ms>              Per-phase timeout in ms (default: 180000)',
      '  --sequential                   Allow stopping prior realms on 409 concurrency limits',
      '  --exclude-test-tools           Skip test-tool-only routes (stripe, test-tools)',
      '  --allow-log <regex>            Regex of log lines to exempt during audit',
      '  --keep                         Preserve unpacked temp directory',
      '  --headed                       Run Chromium headed',
    ].join('\n'),
  );
}

async function main() {
  let args;
  try {
    args = parseArgs(process.argv.slice(2));
  } catch (err) {
    console.error(`Usage error: ${err.message}`);
    printUsage();
    process.exitCode = 2;
    return;
  }

  if (args.help) {
    printUsage();
    return;
  }

  try {
    const report = await runReleaseGate(args);
    console.log(
      `PASS release-gate: ${report.realmsTested.length} realm(s), ${report.routesCovered.length} unique AdminNavCatalog route(s), ${report.steps.logs.filesChecked} log file(s).`,
    );
  } catch (err) {
    console.error(`FAIL ${err.message}`);
    if (err.details) {
      console.error(JSON.stringify(err.details, null, 2));
    }
    process.exitCode = 1;
  }
}

const isEntrypoint = process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url);
if (isEntrypoint) {
  main();
}
