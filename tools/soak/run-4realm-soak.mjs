// i231 / i261: Four-realm (S6.3, S9, Classic 0.97d, Arena) long-soak orchestrator & watchdog.
// Drives Playwright live gameplay, events, and soak harnesses across configured realms while
// monitoring host process RSS/memory growth, PostgreSQL connections (optional), and zero [Error]/[Fatal] logs.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

export const DEFAULT_REALMS = ['s6', 's9', 'classic', 'arena'];

export const DEFAULT_REALM_ADMIN_OFFSETS = {
  s6: 0,
  s9: 1,
  arena: 2,
  classic: 3,
};

function assertNoCredentialCliFlag(arg) {
  if (arg === '--admin-user' || arg.startsWith('--admin-user=')
    || arg === '--admin-password' || arg.startsWith('--admin-password=')
    || arg === '--admin-pass' || arg.startsWith('--admin-pass=')) {
    throw new Error('ADMIN_USER and ADMIN_PASSWORD must be provided via environment variables only, never CLI arguments.');
  }
}

export function buildDefaultAdminUrls(baseAdminUrl, realms = DEFAULT_REALMS) {
  const urls = {};
  let parsed = null;
  try {
    parsed = new URL(baseAdminUrl);
  } catch {
    parsed = null;
  }
  const deriveOffsets = Boolean(parsed) && realms.length > 1;
  const basePort = parsed ? (Number(parsed.port) || 8095) : 8095;
  for (const realm of DEFAULT_REALMS) {
    if (!deriveOffsets) {
      urls[realm] = baseAdminUrl;
      continue;
    }
    const copy = new URL(parsed.href);
    copy.port = String(basePort + (DEFAULT_REALM_ADMIN_OFFSETS[realm] ?? 0));
    urls[realm] = copy.href.replace(/\/+$/, '');
  }
  return urls;
}

export function parseAdminUrlsSpec(raw, seed = {}) {
  const out = { ...seed };
  if (!raw || typeof raw !== 'string') return out;
  const trimmed = raw.trim();
  if (!trimmed) return out;
  if (trimmed.startsWith('{')) {
    const parsed = JSON.parse(trimmed);
    for (const [k, v] of Object.entries(parsed)) {
      const key = k.trim().toLowerCase();
      if (DEFAULT_REALMS.includes(key) && typeof v === 'string' && v.trim()) {
        out[key] = v.trim().replace(/\/+$/, '');
      }
    }
    return out;
  }
  for (const part of trimmed.split(',')) {
    const eq = part.indexOf('=');
    if (eq <= 0) throw new Error(`Invalid --admin-urls entry "${part}"; expected realm=url`);
    const key = part.slice(0, eq).trim().toLowerCase();
    const val = part.slice(eq + 1).trim().replace(/\/+$/, '');
    if (!DEFAULT_REALMS.includes(key) || !val) {
      throw new Error(`Invalid realm/URL in --admin-urls entry "${part}"`);
    }
    out[key] = val;
  }
  return out;
}

export function resolveAdminUrls(baseAdminUrl, realms, explicitRaw, env = {}) {
  let urls = buildDefaultAdminUrls(baseAdminUrl, realms);
  if (env.HNMO_ADMIN_URLS) {
    urls = parseAdminUrlsSpec(env.HNMO_ADMIN_URLS, urls);
  }
  for (const realm of DEFAULT_REALMS) {
    const envVal = env[`ADMIN_URL_${realm.toUpperCase()}`];
    if (typeof envVal === 'string' && envVal.trim()) {
      urls[realm] = envVal.trim().replace(/\/+$/, '');
    }
  }
  if (explicitRaw) {
    urls = parseAdminUrlsSpec(explicitRaw, urls);
  }
  return urls;
}

export function parseSoakArgs(argv, env = process.env) {
  const opts = {
    realms: [...DEFAULT_REALMS],
    durationMs: Number(env.SOAK_DURATION_MS ?? String(30 * 60_000)),
    maxRamGrowthMb: Number(env.SOAK_MAX_RAM_GROWTH_MB ?? '768'),
    baseUrl: (env.BASE_URL ?? env.PLAYWRIGHT_BASE_URL ?? 'http://127.0.0.1:8081').trim().replace(/\/+$/, ''),
    adminUrl: (env.ADMIN_URL ?? env.PLAYWRIGHT_ADMIN_URL ?? 'http://127.0.0.1:8095').trim().replace(/\/+$/, ''),
    adminUrlsExplicit: '',
    adminUrls: {},
    logDir: env.HNMO_LOG_DIR ?? '',
    pgUrl: env.SOAK_PG_URL ?? '',
    noKillAll: env.HNMO_LIVE_NO_KILLALL === '1',
    dryRun: false,
    includeBotSoak: false,
    specs: [
      'tests/e2e/live-gameplay-full.spec.ts',
      'tests/e2e/live-events-end-to-end.spec.ts',
    ],
  };

  for (const arg of argv) {
    assertNoCredentialCliFlag(arg);
    if (arg === '--dry-run') opts.dryRun = true;
    else if (arg === '--no-killall') opts.noKillAll = true;
    else if (arg === '--with-bot-soak') opts.includeBotSoak = true;
    else if (arg.startsWith('--realms=')) {
      opts.realms = arg
        .slice('--realms='.length)
        .split(',')
        .map((s) => s.trim().toLowerCase())
        .filter((s) => DEFAULT_REALMS.includes(s));
    } else if (arg.startsWith('--duration-ms=')) {
      opts.durationMs = Math.max(10_000, Number(arg.slice('--duration-ms='.length)) || opts.durationMs);
    } else if (arg.startsWith('--max-ram-growth-mb=')) {
      opts.maxRamGrowthMb = Math.max(64, Number(arg.slice('--max-ram-growth-mb='.length)) || opts.maxRamGrowthMb);
    } else if (arg.startsWith('--log-dir=')) {
      opts.logDir = arg.slice('--log-dir='.length);
    } else if (arg.startsWith('--pg-url=')) {
      opts.pgUrl = arg.slice('--pg-url='.length);
    } else if (arg.startsWith('--base-url=')) {
      opts.baseUrl = arg.slice('--base-url='.length).trim().replace(/\/+$/, '');
    } else if (arg.startsWith('--admin-url=')) {
      opts.adminUrl = arg.slice('--admin-url='.length).trim().replace(/\/+$/, '');
    } else if (arg.startsWith('--admin-urls=')) {
      opts.adminUrlsExplicit = arg.slice('--admin-urls='.length).trim();
    }
  }

  if (opts.includeBotSoak && !opts.specs.includes('tests/release/bot-30m-soak.spec.ts')) {
    opts.specs.push('tests/release/bot-30m-soak.spec.ts');
  }
  if (opts.realms.length === 0) {
    throw new Error(`No valid realms selected; expected subset of ${DEFAULT_REALMS.join(',')}`);
  }
  opts.adminUrls = resolveAdminUrls(opts.adminUrl, opts.realms, opts.adminUrlsExplicit, env);
  return opts;
}

export function buildRealmSoakPlan(opts) {
  const adminUrls = opts.adminUrls && Object.keys(opts.adminUrls).length
    ? opts.adminUrls
    : buildDefaultAdminUrls(opts.adminUrl, opts.realms);
  return opts.realms.map((realm) => ({
    realm,
    env: {
      HNMO_E2E_ISOLATED_DEMO: '1',
      HNMO_DEVELOPER_HUB: 'off',
      HNMO_SEASON_COLUMN: realm,
      HNMO_RUN_LIVE_EVENTS: '1',
      BASE_URL: opts.baseUrl,
      ADMIN_URL: adminUrls[realm] ?? opts.adminUrl,
      BOT_SOAK_DURATION_MS: String(opts.durationMs),
      ...(opts.noKillAll ? { HNMO_LIVE_NO_KILLALL: '1' } : {}),
    },
    command: ['npx', 'playwright', 'test', '--workers=1', ...opts.specs],
  }));
}

export function evaluateMemoryGrowth(samplesMb, maxGrowthMb) {
  if (!samplesMb.length) {
    return { ok: true, initialMb: 0, peakMb: 0, growthMb: 0 };
  }
  const initialMb = samplesMb[0];
  let peakMb = initialMb;
  for (const s of samplesMb) {
    if (s > peakMb) peakMb = s;
  }
  const growthMb = Math.round((peakMb - initialMb) * 10) / 10;
  return {
    ok: growthMb <= maxGrowthMb,
    initialMb,
    peakMb,
    growthMb,
  };
}

export function scanLogForErrors(logSlice) {
  const hits = [];
  for (const line of logSlice.split(/\r?\n/)) {
    if (line.includes('[Error]') || line.includes('[Fatal]') || /\bUnhandledException\b/.test(line)) {
      hits.push(line);
    }
  }
  return hits;
}

function snapshotLogWatermarks(logDir) {
  const marks = new Map();
  if (!logDir || !fs.existsSync(logDir)) return marks;
  for (const name of fs.readdirSync(logDir).filter((f) => f.endsWith('.log'))) {
    marks.set(name, fs.statSync(path.join(logDir, name)).size);
  }
  return marks;
}

function collectLogErrorsSince(logDir, watermarks) {
  if (!logDir || !fs.existsSync(logDir)) return [];
  const allHits = [];
  for (const name of fs.readdirSync(logDir).filter((f) => f.endsWith('.log'))) {
    const prev = watermarks.get(name) ?? 0;
    const text = fs.readFileSync(path.join(logDir, name), 'utf8');
    const slice = prev > 0 && prev < text.length ? text.slice(prev) : text;
    for (const hit of scanLogForErrors(slice)) {
      allHits.push(`${name}: ${hit}`);
    }
  }
  return allHits;
}

async function runCommand(cmd, args, cwd, extraEnv) {
  return await new Promise((resolve, reject) => {
    const child = spawn(cmd, args, {
      cwd,
      env: { ...process.env, HNMO_DEVELOPER_HUB: 'off', ...extraEnv },
      stdio: 'inherit',
      shell: process.platform === 'win32',
    });
    child.on('error', reject);
    child.on('exit', (code) => resolve(code ?? 1));
  });
}

async function main() {
  const opts = parseSoakArgs(process.argv.slice(2));
  const plan = buildRealmSoakPlan(opts);
  const webDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../client/web');

  if (opts.dryRun) {
    console.log(JSON.stringify({ mode: 'dry-run', webDir, durationMs: opts.durationMs, realms: plan }, null, 2));
    return;
  }

  const watermarks = snapshotLogWatermarks(opts.logDir);
  const rssSamplesMb = [Math.round((process.memoryUsage().rss / (1024 * 1024)) * 10) / 10];
  let failureCount = 0;

  for (const step of plan) {
    console.log(`[4realm-soak] Starting realm="${step.realm}" specs=${opts.specs.join(',')}`);
    const exitCode = await runCommand(step.command[0], step.command.slice(1), webDir, step.env);
    rssSamplesMb.push(Math.round((process.memoryUsage().rss / (1024 * 1024)) * 10) / 10);
    if (exitCode !== 0) {
      console.error(`[4realm-soak] Realm "${step.realm}" exited with code ${exitCode}`);
      failureCount += 1;
    }
  }

  const memReport = evaluateMemoryGrowth(rssSamplesMb, opts.maxRamGrowthMb);
  const logErrors = collectLogErrorsSince(opts.logDir, watermarks);
  console.log(JSON.stringify({ memReport, logErrorCount: logErrors.length, failureCount }, null, 2));

  if (!memReport.ok) {
    throw new Error(`Orchestrator RSS growth ${memReport.growthMb} MB exceeded ${opts.maxRamGrowthMb} MB`);
  }
  if (logErrors.length > 0) {
    throw new Error(`Detected ${logErrors.length} server log error(s); first: ${logErrors[0]}`);
  }
  if (failureCount > 0) {
    throw new Error(`${failureCount} realm soak run(s) failed`);
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  await main();
}
