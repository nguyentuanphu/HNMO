#!/usr/bin/env node
/**
 * Master 1.0.8 Live Full-Coverage & Multi-Realm Soak QA Orchestrator.
 *
 * Sequences non-live unit checks, all-6-themes website checks, genuine live-server
 * gameplay/event/mobile/system-parity Playwright specs, and the 4-realm 30m bot soak,
 * tracking RSS memory growth and scanning server logs for [Error]/[Fatal]/[Unhandled].
 *
 * Usage:
 *   node tools/soak/run-live-108-qa.mjs --dry-run
 *   node tools/soak/run-live-108-qa.mjs --mode=standard --realms=s6,s9,arena,classic
 *   node tools/soak/run-live-108-qa.mjs --mode=soak --duration-ms=1800000 --log-dir=./logs
 */

import fs from 'node:fs';
import path from 'node:path';
import { execSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import {
  DEFAULT_REALMS,
  evaluateMemoryGrowth,
  scanLogForErrors,
} from './run-4realm-soak.mjs';

export const ALL_QA_PHASES = [
  'unit',
  'themes',
  'gameplay',
  'events',
  'mobile',
  'parity',
  'soak',
];

const QUICK_PHASES = ['unit'];
const STANDARD_PHASES = ['unit', 'themes', 'gameplay', 'events', 'mobile', 'parity'];

export function parseLiveQaArgs(argv, env = process.env) {
  const opts = {
    dryRun: false,
    mode: 'standard',
    realms: [...DEFAULT_REALMS],
    phases: null,
    durationMs: Number(env.BOT_SOAK_DURATION_MS ?? 30 * 60 * 1000),
    baseUrl: env.PLAYWRIGHT_BASE_URL ?? 'http://127.0.0.1:8090',
    adminUrl: env.PLAYWRIGHT_ADMIN_URL ?? 'http://127.0.0.1:8095',
    withDotnet: false,
    logDir: env.HNMO_LOG_DIR ?? '',
    maxRssGrowthMb: Number(env.SOAK_MAX_RSS_GROWTH_MB ?? 256),
  };

  for (const arg of argv) {
    if (arg === '--dry-run') {
      opts.dryRun = true;
    } else if (arg === '--with-dotnet') {
      opts.withDotnet = true;
    } else if (arg.startsWith('--mode=')) {
      const m = arg.slice('--mode='.length).trim().toLowerCase();
      if (!['quick', 'standard', 'soak'].includes(m)) {
        throw new Error(`Unsupported mode "${m}". Expected quick, standard, or soak.`);
      }
      opts.mode = m;
    } else if (arg.startsWith('--realms=')) {
      const raw = arg.slice('--realms='.length).split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
      const valid = raw.filter((r) => DEFAULT_REALMS.includes(r));
      if (!valid.length) throw new Error('No valid realms passed to --realms=');
      opts.realms = valid;
    } else if (arg.startsWith('--phases=')) {
      const raw = arg.slice('--phases='.length).split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
      const valid = raw.filter((p) => ALL_QA_PHASES.includes(p));
      if (!valid.length) throw new Error('No valid phases passed to --phases=');
      opts.phases = valid;
    } else if (arg.startsWith('--duration-ms=')) {
      const ms = Number(arg.slice('--duration-ms='.length));
      if (!Number.isFinite(ms) || ms <= 0) throw new Error('Invalid --duration-ms value');
      opts.durationMs = ms;
    } else if (arg.startsWith('--base-url=')) {
      opts.baseUrl = arg.slice('--base-url='.length).trim();
    } else if (arg.startsWith('--admin-url=')) {
      opts.adminUrl = arg.slice('--admin-url='.length).trim();
    } else if (arg.startsWith('--log-dir=')) {
      opts.logDir = arg.slice('--log-dir='.length).trim();
    }
  }

  if (!opts.phases) {
    if (opts.mode === 'quick') opts.phases = [...QUICK_PHASES];
    else if (opts.mode === 'soak') opts.phases = [...ALL_QA_PHASES];
    else opts.phases = [...STANDARD_PHASES];
  }

  return opts;
}

export function buildLiveQaPlan(opts) {
  const baseEnv = {
    PLAYWRIGHT_BASE_URL: opts.baseUrl,
    PLAYWRIGHT_ADMIN_URL: opts.adminUrl,
    HNMO_ISOLATED_DEMO: '1',
  };

  const plan = [];

  if (opts.phases.includes('unit')) {
    plan.push({
      id: 'unit:typecheck',
      phase: 'unit',
      realm: 'all',
      env: {},
      command: 'npm --prefix client/web run typecheck',
    });
    plan.push({
      id: 'unit:live-qa-helpers',
      phase: 'unit',
      realm: 'all',
      env: {},
      command: 'node --test client/web/tests/live-qa-helpers.test.mjs',
    });
    if (opts.withDotnet) {
      plan.push({
        id: 'unit:dotnet-tests',
        phase: 'unit',
        realm: 'all',
        env: {},
        command: 'dotnet test server/tests/HNMO.Tests/HNMO.Tests.csproj --no-restore',
      });
    }
  }

  if (opts.phases.includes('themes')) {
    plan.push({
      id: 'themes:website-all-6',
      phase: 'themes',
      realm: 'all',
      env: { PLAYWRIGHT_BASE_URL: opts.baseUrl },
      command: 'npx --prefix client/web playwright test tests/e2e/website-all-themes-datapoints.spec.ts --reporter=list',
    });
  }

  for (const realm of opts.realms) {
    const realmEnv = {
      ...baseEnv,
      HNMO_SEASON_COLUMN: realm,
    };

    if (opts.phases.includes('gameplay') && realm !== 'arena') {
      plan.push({
        id: `gameplay:${realm}`,
        phase: 'gameplay',
        realm,
        env: realmEnv,
        command: 'npx --prefix client/web playwright test tests/e2e/live-gameplay-full.spec.ts --reporter=list',
      });
    }

    if (opts.phases.includes('events') && realm !== 'arena') {
      plan.push({
        id: `events:${realm}`,
        phase: 'events',
        realm,
        env: { ...realmEnv, HNMO_LIVE_NO_KILLALL: '1' },
        command: 'npx --prefix client/web playwright test tests/e2e/live-events-end-to-end.spec.ts --reporter=list',
      });
    }

    if (opts.phases.includes('mobile')) {
      plan.push({
        id: `mobile:${realm}`,
        phase: 'mobile',
        realm,
        env: realmEnv,
        command: 'npx --prefix client/web playwright test tests/e2e/mobile-hud-interactive.spec.ts --reporter=list',
      });
    }
  }

  if (opts.phases.includes('parity')) {
    if (opts.realms.includes('s6')) {
      plan.push({
        id: 'autoplay:window1-s6',
        phase: 'parity',
        realm: 's6',
        env: { ...baseEnv, HNMO_SEASON_COLUMN: 's6' },
        command: 'npx --prefix client/web playwright test tests/e2e/one-auto-play-window.spec.ts --reporter=list',
      });
    }
    plan.push({
      id: 'parity:108-system',
      phase: 'parity',
      realm: opts.realms[0] ?? 's6',
      env: { ...baseEnv, HNMO_SEASON_COLUMN: opts.realms[0] ?? 's6' },
      command: 'npx --prefix client/web playwright test tests/e2e/live-108-system-parity.spec.ts --reporter=list',
    });
  }

  if (opts.phases.includes('soak')) {
    const realmArg = opts.realms.join(',');
    const logArg = opts.logDir ? ` --log-dir=${opts.logDir}` : '';
    plan.push({
      id: 'soak:4realm',
      phase: 'soak',
      realm: realmArg,
      env: {
        ...baseEnv,
        BOT_SOAK_DURATION_MS: String(opts.durationMs),
        SOAK_DURATION_MS: String(opts.durationMs),
      },
      command: `node tools/soak/run-4realm-soak.mjs --realms=${realmArg} --duration-ms=${opts.durationMs} --with-bot-soak --no-killall${logArg}`,
    });
  }

  return plan;
}

function runLogsCheck(logDir) {
  if (!logDir || !fs.existsSync(logDir)) return [];
  const findings = [];
  for (const name of fs.readdirSync(logDir)) {
    if (!name.endsWith('.log') && !name.endsWith('.txt')) continue;
    const text = fs.readFileSync(path.join(logDir, name), 'utf8');
    const hits = scanLogForErrors(text);
    if (hits.length) findings.push({ file: name, hits });
  }
  return findings;
}

function runCli() {
  const opts = parseLiveQaArgs(process.argv.slice(2));
  const plan = buildLiveQaPlan(opts);

  if (opts.dryRun) {
    console.log(JSON.stringify({ mode: opts.mode, realms: opts.realms, phases: opts.phases, steps: plan }, null, 2));
    return;
  }

  const rssSamplesMb = [];
  const startedAt = Date.now();
  for (const step of plan) {
    rssSamplesMb.push(Math.round(process.memoryUsage().rss / (1024 * 1024)));
    console.log(`\n=== [${step.id}] ${step.command} ===`);
    execSync(step.command, {
      stdio: 'inherit',
      env: { ...process.env, ...step.env },
    });
  }
  rssSamplesMb.push(Math.round(process.memoryUsage().rss / (1024 * 1024)));

  const memCheck = evaluateMemoryGrowth(rssSamplesMb, opts.maxRssGrowthMb);
  if (!memCheck.ok) {
    throw new Error(`Orchestrator RSS memory growth exceeded bound: ${memCheck.deltaMb} MB > ${opts.maxRssGrowthMb} MB`);
  }

  const logFindings = runLogsCheck(opts.logDir);
  if (logFindings.length) {
    throw new Error(`Server log watchdog detected error entries: ${JSON.stringify(logFindings)}`);
  }

  const elapsedSec = ((Date.now() - startedAt) / 1000).toFixed(1);
  console.log(`\nPASS: Completed ${plan.length} 1.0.8 QA step(s) in ${elapsedSec}s.`);
}

const isEntrypoint = process.argv[1] && path.resolve(process.argv[1]) === path.resolve(fileURLToPath(import.meta.url));
if (isEntrypoint) {
  try {
    runCli();
  } catch (err) {
    console.error(err instanceof Error ? err.message : String(err));
    process.exit(1);
  }
}
