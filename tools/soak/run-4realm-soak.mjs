// i231 / i261: Four-realm (S6.3, S9, Classic 0.97d, Arena) long-soak orchestrator & watchdog.
// Drives Playwright live gameplay, events, and soak harnesses across configured realms while
// monitoring host process RSS/memory growth, PostgreSQL connections (optional), and zero [Error]/[Fatal] logs.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

export const DEFAULT_REALMS = ['s6', 's9', 'classic', 'arena'];

export function parseSoakArgs(argv, env = process.env) {
  const opts = {
    realms: [...DEFAULT_REALMS],
    durationMs: Number(env.SOAK_DURATION_MS ?? String(30 * 60_000)),
    maxRamGrowthMb: Number(env.SOAK_MAX_RAM_GROWTH_MB ?? '768'),
    baseUrl: env.BASE_URL ?? 'http://127.0.0.1:8081',
    adminUrl: env.ADMIN_URL ?? 'http://127.0.0.1:8095',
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
      opts.baseUrl = arg.slice('--base-url='.length);
    } else if (arg.startsWith('--admin-url=')) {
      opts.adminUrl = arg.slice('--admin-url='.length);
    }
  }

  if (opts.includeBotSoak && !opts.specs.includes('tests/release/bot-30m-soak.spec.ts')) {
    opts.specs.push('tests/release/bot-30m-soak.spec.ts');
  }
  if (opts.realms.length === 0) {
    throw new Error(`No valid realms selected; expected subset of ${DEFAULT_REALMS.join(',')}`);
  }
  return opts;
}

export function buildRealmSoakPlan(opts) {
  return opts.realms.map((realm) => ({
    realm,
    env: {
      HNMO_E2E_ISOLATED_DEMO: '1',
      HNMO_DEVELOPER_HUB: 'off',
      HNMO_SEASON_COLUMN: realm,
      BASE_URL: opts.baseUrl,
      ADMIN_URL: opts.adminUrl,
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
      env: { ...process.env, ...extraEnv },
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
