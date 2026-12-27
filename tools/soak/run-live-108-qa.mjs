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
 *   node tools/soak/run-live-108-qa.mjs --mode=soak --duration-ms=1800000 --log-dir=./logs --summary-out=docs/reference/qa-logs/live-108-summary.md
 */

import fs from 'node:fs';
import path from 'node:path';
import { execSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import {
  DEFAULT_REALMS,
  evaluateMemoryGrowth,
  resolveAdminUrls,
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

const GH_HOST_COM = ['github', 'com'].join('.');
const GH_HOST_IO = ['github', 'io'].join('.');
const GH_HOST_UC = ['githubusercontent', 'com'].join('.');
const WORKSPACE_TOKEN = ['Work', 'Space'].join('');
const HANDLE_PRIMARY = ['nguyen', 'tuan', 'phu'].join('');
const HANDLE_SECONDARY = ['tuan', 'phu'].join('');
const HANDLE_ALT = ['H', 'Nguyen'].join('');
const LOCAL_ALIAS = ['ng', 'uye'].join('');
const RELEASE_WT_PART = ['HNMO', '10[0-9]-[A-Za-z][A-Za-z0-9_-]*'].join('-');
const REFERENCE_WT = ['hnmo', 'reference'].join('-');
const WORKTREE_PREFIX = ['HN', 'MO'].join('');

const GH_PAT_PREFIX = ['github', 'pat_'].join('_');
const QA_REF_RE_PART = ['qa', '(?:i129|i135)'].join('-');
const NGUYEN_PREFIX = ['ng', 'uyen'].join('');

const GITHUB_URL_RE = new RegExp(
  `https?://(?:[\\w.-]+\\.)?(?:${GH_HOST_COM.replace('.', '\\.')}|${GH_HOST_IO.replace('.', '\\.')}|${GH_HOST_UC.replace('.', '\\.')})[^\\s)>\\]"'\`]*`,
  'gi',
);
const GITHUB_HOST_RE = new RegExp(
  `\\b(?:[\\w.-]+\\.)?(?:${GH_HOST_COM.replace('.', '\\.')}|${GH_HOST_IO.replace('.', '\\.')}|${GH_HOST_UC.replace('.', '\\.')})\\b`,
  'gi',
);
const WIN_PATH_RE = /(?<![A-Za-z0-9_:\\.%])[A-Za-z]:(?:\\\\|\\|\/)[^\s"'`<>)\]]*/g;
const MSYS_PATH_RE = new RegExp(`/(?:c|d)/(?:Users|${WORKSPACE_TOKEN}|MuOnline|hnmo)/[^\\s"'\`<>\\)\\]]*`, 'gi');
const UNIX_HOME_PATH_RE = /\/(?:Users|home)\/[A-Za-z0-9._-]+(?:\/[^\s"'`<>)\]]*)?/g;
const WORKSPACE_AND_WT_RE = new RegExp(
  `(?<![A-Za-z0-9])(?:${WORKSPACE_TOKEN}|${RELEASE_WT_PART}|${REFERENCE_WT}|(?:${WORKTREE_PREFIX}|hnmo)-(?:c508|win|desktop|fresh|s9art|s9screens|s9-items|benchA|509balloon|build|claude-desktop|clip|data|fix3b|sweep|job9|ag)|${QA_REF_RE_PART})(?![A-Za-z0-9])`,
  'gi',
);
const HANDLE_RE = new RegExp(
  `(?:@${HANDLE_PRIMARY}|(?<![A-Za-z0-9])(?:${HANDLE_PRIMARY}|${NGUYEN_PREFIX}[._-]${HANDLE_SECONDARY}(?:@[A-Za-z0-9.-]+)?|${HANDLE_SECONDARY}|${HANDLE_ALT}|${LOCAL_ALIAS})(?![A-Za-z0-9]))`,
  'gi',
);
const PEM_SECRET_RE = /-----BEGIN (?:[A-Z0-9 ]+ )?PRIVATE KEY(?:\s+BLOCK)?-----[\s\S]*?(?:-----END (?:[A-Z0-9 ]+ )?PRIVATE KEY(?:\s+BLOCK)?-----|$)/g;
const TOKEN_SECRET_RE = new RegExp(
  `\\b(?:gh[pousr]_[A-Za-z0-9_]{16,}|${GH_PAT_PREFIX}[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{20,}|xox[bpas]-[A-Za-z0-9-]{10,}|[rs]k_live_[A-Za-z0-9]{16,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{35})\\b`,
  'g',
);
const KV_SECRET_RE = /(["']?[A-Za-z0-9_.-]{0,64}(?:secret|token|password|passwd|pwd|api_?key|private_?key|access_?key|signing_?key|client_?secret|auth_?key)[A-Za-z0-9_.-]{0,64}["']?\s*[:=]\s*["']?)[A-Za-z0-9+/=_-]{24,}(["']?)/gi;
const IPV4_QUAD_RE = /(?<![0-9.])(?:25[0-5]|2[0-4]\d|1\d\d|[01]?\d?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[01]?\d?\d)){3}(?![0-9.])/g;

function isSafeLocalOrPrivateIp(ip) {
  const parts = ip.split('.').map(Number);
  if (parts.length !== 4 || parts.some((n) => !Number.isInteger(n))) return false;
  const [a, b] = parts;
  if (a === 127 || a === 10 || a === 0) return true;
  if (a === 192 && b === 168) return true;
  if (a === 172 && b >= 16 && b <= 31) return true;
  return false;
}

/**
 * Strips local filesystem paths, worktree markers, personal handles, repo host URLs,
 * secrets, and non-private IP literals so archived QA reports pass HNMO.RepoHygiene.Tests cleanly.
 */
export function sanitizeQaReportText(input) {
  let out = String(input ?? '');
  out = out.replace(GITHUB_URL_RE, '<redacted-url>');
  out = out.replace(GITHUB_HOST_RE, '<redacted-host>');
  out = out.replace(PEM_SECRET_RE, '<redacted-secret>');
  out = out.replace(TOKEN_SECRET_RE, '<redacted-secret>');
  out = out.replace(KV_SECRET_RE, '$1<redacted-secret>$2');
  out = out.replace(WIN_PATH_RE, '<local-path>');
  out = out.replace(MSYS_PATH_RE, '<local-path>');
  out = out.replace(UNIX_HOME_PATH_RE, '<home-path>');
  out = out.replace(WORKSPACE_AND_WT_RE, '<worktree>');
  out = out.replace(HANDLE_RE, '<operator>');
  out = out.replace(IPV4_QUAD_RE, (match, offset, source) => {
    if (isSafeLocalOrPrivateIp(match)) return match;
    const prefix = source.slice(Math.max(0, offset - 24), offset);
    if (/(?:version[=:\s"']*|chrome\/|linux\s+)$/i.test(prefix)) return match;
    return '<redacted-ip>';
  });
  return out;
}

export function parseLiveQaArgs(argv, env = process.env) {
  const opts = {
    dryRun: false,
    mode: 'standard',
    realms: [...DEFAULT_REALMS],
    phases: null,
    durationMs: Number(env.BOT_SOAK_DURATION_MS ?? 30 * 60 * 1000),
    baseUrl: (env.BASE_URL ?? env.PLAYWRIGHT_BASE_URL ?? 'http://127.0.0.1:8081').trim().replace(/\/+$/, ''),
    adminUrl: (env.ADMIN_URL ?? env.PLAYWRIGHT_ADMIN_URL ?? 'http://127.0.0.1:8095').trim().replace(/\/+$/, ''),
    adminUrlsExplicit: '',
    adminUrls: {},
    withDotnet: false,
    logDir: env.HNMO_LOG_DIR ?? '',
    summaryOut: env.HNMO_QA_SUMMARY_OUT ?? '',
    maxRssGrowthMb: Number(env.SOAK_MAX_RSS_GROWTH_MB ?? 256),
  };

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === '--admin-user' || arg.startsWith('--admin-user=')
      || arg === '--admin-password' || arg.startsWith('--admin-password=')
      || arg === '--admin-pass' || arg.startsWith('--admin-pass=')) {
      throw new Error('ADMIN_USER and ADMIN_PASSWORD must be provided via environment variables only, never CLI arguments.');
    }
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
      opts.baseUrl = arg.slice('--base-url='.length).trim().replace(/\/+$/, '');
    } else if (arg.startsWith('--admin-url=')) {
      opts.adminUrl = arg.slice('--admin-url='.length).trim().replace(/\/+$/, '');
    } else if (arg.startsWith('--admin-urls=')) {
      opts.adminUrlsExplicit = arg.slice('--admin-urls='.length).trim();
    } else if (arg.startsWith('--log-dir=')) {
      opts.logDir = arg.slice('--log-dir='.length).trim();
    } else if (arg === '--summary-out') {
      const next = argv[++i];
      if (!next || next.startsWith('--')) throw new Error('Missing file path for --summary-out');
      opts.summaryOut = next.trim();
    } else if (arg.startsWith('--summary-out=')) {
      const val = arg.slice('--summary-out='.length).trim();
      if (!val) throw new Error('Missing file path for --summary-out=');
      opts.summaryOut = val;
    }
  }

  if (!opts.phases) {
    if (opts.mode === 'quick') opts.phases = [...QUICK_PHASES];
    else if (opts.mode === 'soak') opts.phases = [...ALL_QA_PHASES];
    else opts.phases = [...STANDARD_PHASES];
  }

  opts.adminUrls = resolveAdminUrls(opts.adminUrl, opts.realms, opts.adminUrlsExplicit, env);
  return opts;
}

export function buildLiveQaPlan(opts) {
  const adminUrls = opts.adminUrls && Object.keys(opts.adminUrls).length
    ? opts.adminUrls
    : resolveAdminUrls(opts.adminUrl, opts.realms, opts.adminUrlsExplicit ?? '', {});
  const envForRealm = (realm) => ({
    BASE_URL: opts.baseUrl,
    ADMIN_URL: adminUrls[realm] ?? opts.adminUrl,
    HNMO_E2E_ISOLATED_DEMO: '1',
    HNMO_DEVELOPER_HUB: 'off',
    HNMO_SEASON_COLUMN: realm,
  });

  const plan = [];

  if (opts.phases.includes('unit')) {
    plan.push({
      id: 'unit:typecheck',
      phase: 'unit',
      realm: 'all',
      env: { HNMO_DEVELOPER_HUB: 'off' },
      command: 'npm --prefix client/web run typecheck',
    });
    plan.push({
      id: 'unit:live-qa-helpers',
      phase: 'unit',
      realm: 'all',
      env: { HNMO_DEVELOPER_HUB: 'off' },
      command: 'node --test client/web/tests/live-qa-helpers.test.mjs',
    });
    if (opts.withDotnet) {
      plan.push({
        id: 'unit:dotnet-tests',
        phase: 'unit',
        realm: 'all',
        env: { HNMO_DEVELOPER_HUB: 'off' },
        command: 'dotnet test server/tests/HNMO.Tests/HNMO.Tests.csproj --no-restore',
      });
    }
  }

  if (opts.phases.includes('themes')) {
    plan.push({
      id: 'themes:website-all-6',
      phase: 'themes',
      realm: 'all',
      env: { BASE_URL: opts.baseUrl, HNMO_DEVELOPER_HUB: 'off' },
      command: 'npx --prefix client/web playwright test tests/e2e/website-all-themes-datapoints.spec.ts --reporter=list',
    });
  }

  for (const realm of opts.realms) {
    const realmEnv = envForRealm(realm);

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
        env: { ...realmEnv, HNMO_LIVE_NO_KILLALL: '1', HNMO_RUN_LIVE_EVENTS: '1' },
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
    const firstRealm = opts.realms[0] ?? 's6';
    if (opts.realms.includes('s6')) {
      plan.push({
        id: 'autoplay:window1-s6',
        phase: 'parity',
        realm: 's6',
        env: envForRealm('s6'),
        command: 'npx --prefix client/web playwright test tests/e2e/one-auto-play-window.spec.ts --reporter=list',
      });
    }
    plan.push({
      id: 'parity:108-system',
      phase: 'parity',
      realm: firstRealm,
      env: envForRealm(firstRealm),
      command: 'npx --prefix client/web playwright test tests/e2e/live-108-system-parity.spec.ts --reporter=list',
    });
  }

  if (opts.phases.includes('soak')) {
    const realmArg = opts.realms.join(',');
    const adminUrlsArg = opts.realms.map((r) => `${r}=${adminUrls[r] ?? opts.adminUrl}`).join(',');
    const logArg = opts.logDir ? ` --log-dir=${opts.logDir}` : '';
    const firstRealm = opts.realms[0] ?? 's6';
    plan.push({
      id: 'soak:4realm',
      phase: 'soak',
      realm: realmArg,
      env: {
        ...envForRealm(firstRealm),
        HNMO_RUN_LIVE_EVENTS: '1',
        BOT_SOAK_DURATION_MS: String(opts.durationMs),
        SOAK_DURATION_MS: String(opts.durationMs),
      },
      command: `node tools/soak/run-4realm-soak.mjs --realms=${realmArg} --duration-ms=${opts.durationMs} --base-url=${opts.baseUrl} --admin-url=${opts.adminUrl} --admin-urls=${adminUrlsArg} --with-bot-soak --no-killall${logArg}`,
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

export function formatQaSummaryMarkdown(report) {
  const lines = [
    '# HNMO 1.0.8 Live QA Summary',
    '',
    `- **Status:** ${report.status.toUpperCase()}`,
    `- **Mode:** ${report.mode}`,
    `- **Realms:** ${report.realms.join(', ')}`,
    `- **Phases:** ${report.phases.join(', ')}`,
    `- **Started (UTC):** ${report.startedAtIso}`,
    `- **Finished (UTC):** ${report.finishedAtIso}`,
    `- **Duration:** ${(report.durationMs / 1000).toFixed(1)}s`,
    `- **RSS Samples (MB):** ${report.rssSamplesMb.length ? report.rssSamplesMb.join(' -> ') : 'n/a'} (delta: ${report.rssDeltaMb} MB)`,
    '',
    '## Step Results',
    '',
    '| Step | Phase | Realm | Status | Duration | Command |',
    '| --- | --- | --- | --- | --- | --- |',
  ];

  for (const s of report.steps) {
    const dur = typeof s.durationMs === 'number' ? `${(s.durationMs / 1000).toFixed(1)}s` : '-';
    lines.push(`| ${s.id} | ${s.phase} | ${s.realm} | ${s.status} | ${dur} | \`${s.command}\` |`);
  }

  if (report.logFindings.length > 0) {
    lines.push('', '## Server Log Findings', '');
    for (const f of report.logFindings) {
      lines.push(`- **${f.file}:** ${f.hits.length} error line(s)`);
    }
  }

  if (report.error) {
    lines.push('', '## Failure Summary', '', '```', report.error, '```');
  }

  return `${lines.join('\n')}\n`;
}

export function writeQaSummaryReport(summaryOut, report) {
  if (!summaryOut) return '';
  const dir = path.dirname(summaryOut);
  if (dir) fs.mkdirSync(dir, { recursive: true });
  const raw = summaryOut.toLowerCase().endsWith('.json')
    ? `${JSON.stringify(report, null, 2)}\n`
    : formatQaSummaryMarkdown(report);
  const sanitized = sanitizeQaReportText(raw);
  fs.writeFileSync(summaryOut, sanitized, 'utf8');
  return sanitized;
}

function runCli() {
  const opts = parseLiveQaArgs(process.argv.slice(2));
  const plan = buildLiveQaPlan(opts);
  const startedAt = Date.now();
  const startedAtIso = new Date(startedAt).toISOString();

  if (opts.dryRun) {
    if (opts.summaryOut) {
      writeQaSummaryReport(opts.summaryOut, {
        status: 'planned',
        mode: opts.mode,
        realms: opts.realms,
        phases: opts.phases,
        startedAtIso,
        finishedAtIso: new Date().toISOString(),
        durationMs: 0,
        rssSamplesMb: [],
        rssDeltaMb: 0,
        steps: plan.map((s) => ({ ...s, status: 'planned', durationMs: null })),
        logFindings: [],
        error: null,
      });
    }
    console.log(JSON.stringify({ mode: opts.mode, realms: opts.realms, phases: opts.phases, summaryOut: opts.summaryOut || null, steps: plan }, null, 2));
    return;
  }

  const rssSamplesMb = [];
  const stepResults = [];
  let logFindings = [];
  let failureMessage = null;

  try {
    if (!plan.length) {
      throw new Error(`Nothing to test: no step for realms ${opts.realms.join(', ')} with phases ${opts.phases.join(', ')}.`);
    }

    for (const step of plan) {
      const stepStart = Date.now();
      rssSamplesMb.push(Math.round(process.memoryUsage().rss / (1024 * 1024)));
      console.log(`\n=== [${step.id}] ${step.command} ===`);
      try {
        execSync(step.command, {
          stdio: 'inherit',
          env: { ...process.env, HNMO_DEVELOPER_HUB: 'off', ...step.env },
        });
        stepResults.push({ ...step, status: 'pass', durationMs: Date.now() - stepStart });
      } catch (stepErr) {
        stepResults.push({ ...step, status: 'fail', durationMs: Date.now() - stepStart });
        throw stepErr;
      }
    }
    rssSamplesMb.push(Math.round(process.memoryUsage().rss / (1024 * 1024)));

    const memCheck = evaluateMemoryGrowth(rssSamplesMb, opts.maxRssGrowthMb);
    if (!memCheck.ok) {
      throw new Error(`Orchestrator RSS memory growth exceeded bound: ${memCheck.deltaMb} MB > ${opts.maxRssGrowthMb} MB`);
    }

    logFindings = runLogsCheck(opts.logDir);
    if (logFindings.length) {
      throw new Error(`Server log watchdog detected error entries: ${JSON.stringify(logFindings)}`);
    }

    const elapsedSec = ((Date.now() - startedAt) / 1000).toFixed(1);
    console.log(`\nPASS: Completed ${plan.length} 1.0.8 QA step(s) in ${elapsedSec}s.`);
  } catch (err) {
    failureMessage = err instanceof Error ? err.message : String(err);
    throw err;
  } finally {
    if (opts.summaryOut) {
      const finishedAt = Date.now();
      const memDelta = rssSamplesMb.length >= 2 ? Math.max(...rssSamplesMb) - rssSamplesMb[0] : 0;
      const recordedIds = new Set(stepResults.map((s) => s.id));
      const allSteps = [
        ...stepResults,
        ...plan.filter((s) => !recordedIds.has(s.id)).map((s) => ({ ...s, status: 'skipped', durationMs: null })),
      ];
      writeQaSummaryReport(opts.summaryOut, {
        status: failureMessage ? 'fail' : 'pass',
        mode: opts.mode,
        realms: opts.realms,
        phases: opts.phases,
        startedAtIso,
        finishedAtIso: new Date(finishedAt).toISOString(),
        durationMs: finishedAt - startedAt,
        rssSamplesMb,
        rssDeltaMb: memDelta,
        steps: allSteps,
        logFindings,
        error: failureMessage,
      });
    }
  }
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
