#!/usr/bin/env node
/**
 * Repeatable Playwright Auto-Recorder for Admin Panel Embedded Video Guides (30 x EN/VI = 60 clips).
 *
 * Safety invariants:
 * - Enforces HNMO_DEVELOPER_HUB=off and HNMO_PORT_OFFSET=3000.
 * - Accepts loopback --base-url only (localhost / 127.0.0.1 / [::1]).
 * - Fails loudly on emails, IPv4 literals, API/Stripe/token secrets, or GitHub/GitLab links.
 * - Emits schemaVersion: 2 manifest fragments pointing strictly to https://download.hnmo.au/guides/.
 * - Never commits recorded .mp4/.webm binaries into the HNMO repository.
 */

import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, isAbsolute, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  GUIDE_CATEGORIES,
  GUIDE_SCENARIOS,
  resolveScenarioSelection,
  validateScenarioRegistry,
} from './guides-scenarios.mjs';

export const CDN_BASE_URL = 'https://download.hnmo.au/guides/';
export const VIEWPORT = Object.freeze({ width: 1920, height: 1080 });
export const MIN_DURATION_SEC = 20;
export const MAX_DURATION_SEC = 75;
export const REQUIRED_ENV = Object.freeze({
  HNMO_DEVELOPER_HUB: 'off',
  HNMO_PORT_OFFSET: '3000',
});

const LOOPBACK_HOSTS = new Set(['127.0.0.1', 'localhost', '::1', '[::1]']);

const LEAK_PATTERNS = Object.freeze([
  { id: 'email', re: /\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b/ },
  { id: 'ipv4', re: /\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b/ },
  { id: 'stripe-key', re: /\b(?:sk|pk|rk)_(?:live|test)_[A-Za-z0-9]{12,}\b/ },
  { id: 'github-token', re: /\b(?:ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}\b/ },
  { id: 'bearer-token', re: /\bBearer\s+[A-Za-z0-9._-]{16,}\b/i },
  { id: 'repo-link', re: /\b(?:github|gitlab)\.com\b/i },
]);

export function parseArgs(argv) {
  const opts = {
    guide: 'all',
    lang: 'both',
    out: resolve(process.cwd(), 'artifacts/admin-guides'),
    baseUrl: 'http://127.0.0.1:8080',
    audioDir: null,
    dryRun: false,
  };

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === '--dry-run') {
      opts.dryRun = true;
    } else if (arg === '--guide' && i + 1 < argv.length) {
      opts.guide = argv[++i];
    } else if (arg === '--lang' && i + 1 < argv.length) {
      opts.lang = argv[++i].toLowerCase();
    } else if (arg === '--out' && i + 1 < argv.length) {
      opts.out = isAbsolute(argv[i + 1]) ? argv[++i] : resolve(process.cwd(), argv[++i]);
    } else if (arg === '--audio-dir' && i + 1 < argv.length) {
      opts.audioDir = isAbsolute(argv[i + 1]) ? argv[++i] : resolve(process.cwd(), argv[++i]);
    } else if (arg === '--base-url' && i + 1 < argv.length) {
      opts.baseUrl = argv[++i];
    } else {
      throw new Error(`Unknown or incomplete argument: ${arg}`);
    }
  }

  if (!['en', 'vi', 'both'].includes(opts.lang)) {
    throw new Error(`Invalid --lang '${opts.lang}' (expected en, vi, or both).`);
  }
  return opts;
}

export function assertLoopbackBaseUrl(rawUrl) {
  let parsed;
  try {
    parsed = new URL(rawUrl);
  } catch {
    throw new Error(`Invalid --base-url: ${rawUrl}`);
  }
  if (!['http:', 'https:'].includes(parsed.protocol)) {
    throw new Error(`--base-url must be http or https (got ${parsed.protocol}).`);
  }
  if (!LOOPBACK_HOSTS.has(parsed.hostname.toLowerCase())) {
    throw new Error(`--base-url must target loopback only (got ${parsed.hostname}).`);
  }
  return parsed.toString().replace(/\/+$/, '');
}

export function validateDurationSeconds(seconds) {
  if (!Number.isFinite(seconds) || seconds < MIN_DURATION_SEC || seconds > MAX_DURATION_SEC) {
    throw new Error(
      `Clip duration ${seconds}s is outside allowed bounds (${MIN_DURATION_SEC}..${MAX_DURATION_SEC}s).`,
    );
  }
  return true;
}

export function scanTextForLeaks(text) {
  const value = String(text ?? '');
  const hits = [];
  for (const { id, re } of LEAK_PATTERNS) {
    if (re.test(value)) {
      hits.push(id);
    }
  }
  return hits;
}

export function scrubScenarioContent(scenario) {
  const strings = [
    scenario.guideId,
    scenario.title.en,
    scenario.title.vi,
    scenario.summary.en,
    scenario.summary.vi,
    ...scenario.keywords.en,
    ...scenario.keywords.vi,
    ...scenario.fallbackSteps.en,
    ...scenario.fallbackSteps.vi,
    ...scenario.steps.en.map((s) => s.label),
    ...scenario.steps.vi.map((s) => s.label),
  ];
  const findings = [];
  for (const text of strings) {
    const hits = scanTextForLeaks(text);
    if (hits.length > 0) {
      findings.push({ guideId: scenario.guideId, hits });
    }
  }
  return findings;
}

export function computeSha256Hex(bufferOrString) {
  return createHash('sha256').update(bufferOrString).digest('hex');
}

export function computeFileSha256(filePath) {
  return computeSha256Hex(readFileSync(filePath));
}

export function buildManifestFragment(scenarios, digestsByKey = new Map(), nowIso = new Date().toISOString()) {
  const guides = scenarios.map((s) => {
    const makeSource = (lang) => {
      const mp4Name = `${s.guideId}-${lang}.mp4`;
      const webmName = `${s.guideId}-${lang}.webm`;
      const posterName = `${s.guideId}-${lang}.webp`;
      const key = `${s.guideId}:${lang}`;
      return {
        kind: 'cdn-mp4',
        url: `${CDN_BASE_URL}${mp4Name}`,
        webmFallbackUrl: `${CDN_BASE_URL}${webmName}`,
        posterUrl: `${CDN_BASE_URL}${posterName}`,
        sha256: digestsByKey.get(key) ?? null,
      };
    };

    return {
      guideId: s.guideId,
      categoryId: s.categoryId,
      order: s.order,
      enabled: true,
      durationSeconds: s.durationSeconds,
      routes: s.routes,
      title: s.title,
      summary: s.summary,
      keywords: s.keywords,
      videoSources: {
        en: makeSource('en'),
        vi: makeSource('vi'),
      },
      captions: { en: null, vi: null },
      fallbackSteps: s.fallbackSteps,
    };
  });

  return {
    schemaVersion: 2,
    updatedAtUtc: nowIso,
    cdnBaseUrl: CDN_BASE_URL,
    categories: GUIDE_CATEGORIES,
    guides,
  };
}

export function enforceSafetyEnv(env = process.env) {
  env.HNMO_DEVELOPER_HUB = REQUIRED_ENV.HNMO_DEVELOPER_HUB;
  env.HNMO_PORT_OFFSET = REQUIRED_ENV.HNMO_PORT_OFFSET;
  return env;
}

export function buildFfmpegMuxArgs({ videoPath, audioPath, outputPath }) {
  const args = ['-y', '-i', videoPath];
  if (audioPath) {
    args.push('-i', audioPath);
  }
  args.push('-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-movflags', '+faststart');
  if (audioPath) {
    args.push('-c:a', 'aac', '-b:a', '128k', '-shortest');
  } else {
    args.push('-an');
  }
  args.push(outputPath);
  return args;
}

export function resolveFfmpegBinary(env = process.env) {
  const localAppData = env.LOCALAPPDATA;
  if (localAppData) {
    const wingetCandidate = join(localAppData, 'Microsoft', 'WinGet', 'Links', 'ffmpeg.exe');
    if (existsSync(wingetCandidate)) return wingetCandidate;
  }
  return 'ffmpeg';
}

export function resolveOptionalAudioFile(audioDir, guideId, lang) {
  if (!audioDir) return null;
  for (const ext of ['.mp3', '.wav', '.m4a', '.ogg']) {
    const candidate = join(audioDir, `${guideId}-${lang}${ext}`);
    if (existsSync(candidate)) return candidate;
  }
  return null;
}

export async function applyStepOverlay(page, { caption, selector }) {
  await page.evaluate(
    ({ text, targetSelector }) => {
      let bar = document.getElementById('hnmo-guide-caption-bar');
      if (!bar) {
        bar = document.createElement('div');
        bar.id = 'hnmo-guide-caption-bar';
        bar.style.cssText =
          'position:fixed;left:50%;bottom:36px;transform:translateX(-50%);max-width:88%;padding:14px 28px;' +
          'border-radius:14px;background:rgba(15,23,42,0.94);border:2px solid rgba(56,189,248,0.8);' +
          'color:#f8fafc;font:700 30px/1.35 system-ui,-apple-system,Segoe UI,sans-serif;' +
          'z-index:2147483647;pointer-events:none;box-shadow:0 12px 32px rgba(0,0,0,0.52);text-align:center;';
        document.body.appendChild(bar);
      }
      bar.textContent = text || '';
      bar.style.display = text ? 'block' : 'none';

      let ring = document.getElementById('hnmo-guide-ring');
      if (!ring) {
        ring = document.createElement('div');
        ring.id = 'hnmo-guide-ring';
        ring.style.cssText =
          'position:fixed;border:5px solid #38bdf8;border-radius:12px;' +
          'box-shadow:0 0 0 7px rgba(56,189,248,0.34);pointer-events:none;z-index:2147483646;' +
          'transition:all 200ms ease;';
        document.body.appendChild(ring);
      }
      const el = targetSelector ? document.querySelector(targetSelector) : null;
      if (el instanceof HTMLElement) {
        const rect = el.getBoundingClientRect();
        ring.style.left = `${Math.max(0, rect.left - 8)}px`;
        ring.style.top = `${Math.max(0, rect.top - 8)}px`;
        ring.style.width = `${rect.width + 16}px`;
        ring.style.height = `${rect.height + 16}px`;
        ring.style.display = 'block';
      } else {
        ring.style.display = 'none';
      }
    },
    { text: String(caption ?? ''), targetSelector: selector ?? null },
  );
}

export async function performGuideStep(page, baseUrl, step, currentRoute) {
  let nextRoute = currentRoute;
  if (step.route && (step.action === 'navigate' || step.route !== currentRoute)) {
    await page.goto(`${baseUrl}${step.route}`, { waitUntil: 'domcontentloaded' });
    nextRoute = step.route;
  }

  const target = step.selector ? page.locator(step.selector).first() : null;
  if (target && step.action !== 'navigate') {
    await target.scrollIntoViewIfNeeded().catch(() => {});
  }

  await applyStepOverlay(page, { caption: step.label, selector: step.selector ?? null });

  if (target) {
    if (step.action === 'click') {
      await target.click({ timeout: 5000 });
    } else if (step.action === 'fill') {
      await target.fill(String(step.value ?? ''), { timeout: 5000 });
    } else if (step.action === 'select') {
      await target.selectOption(String(step.value ?? ''), { timeout: 5000 });
    } else if (step.action === 'hover') {
      await target.hover({ timeout: 5000 });
    }
  }
  if (step.action === 'press' && step.key) {
    await page.keyboard.press(String(step.key));
  }

  const visibleText = await page.textContent('body');
  const domHits = scanTextForLeaks(visibleText);
  if (domHits.length > 0) {
    throw new Error(`DOM PII/GitHub leak: ${domHits.join(', ')}`);
  }

  await page.waitForTimeout(step.durationMs);
  return nextRoute;
}

export async function runRecorder(argv = process.argv.slice(2)) {
  const opts = parseArgs(argv);
  enforceSafetyEnv(process.env);
  const baseUrl = assertLoopbackBaseUrl(opts.baseUrl);

  const registryErrors = validateScenarioRegistry(GUIDE_SCENARIOS, GUIDE_CATEGORIES);
  if (registryErrors.length > 0) {
    throw new Error(`Scenario registry validation failed:\n- ${registryErrors.join('\n- ')}`);
  }

  const selected = resolveScenarioSelection(opts.guide, GUIDE_SCENARIOS);
  const langs = opts.lang === 'both' ? ['en', 'vi'] : [opts.lang];

  const leakFindings = [];
  for (const scenario of selected) {
    validateDurationSeconds(scenario.durationSeconds);
    leakFindings.push(...scrubScenarioContent(scenario));
  }
  if (leakFindings.length > 0) {
    throw new Error(`PII/GitHub scrub gate failed: ${JSON.stringify(leakFindings)}`);
  }

  const runs = [];
  for (const scenario of selected) {
    for (const lang of langs) {
      runs.push({ guideId: scenario.guideId, lang, durationSeconds: scenario.durationSeconds });
    }
  }

  if (opts.dryRun) {
    const manifest = buildManifestFragment(selected);
    mkdirSync(opts.out, { recursive: true });
    const manifestPath = resolve(opts.out, 'guides-manifest.dry-run.json');
    writeFileSync(manifestPath, JSON.stringify(manifest, null, 2) + '\n', 'utf8');
    console.log(
      `[dry-run] Validated ${selected.length} scenarios (${runs.length} EN/VI runs), ` +
        `viewport ${VIEWPORT.width}x${VIEWPORT.height}, ` +
        `HNMO_DEVELOPER_HUB=${process.env.HNMO_DEVELOPER_HUB}, ` +
        `HNMO_PORT_OFFSET=${process.env.HNMO_PORT_OFFSET}, ` +
        `baseUrl=${baseUrl}, manifest=${manifestPath}`,
    );
    return { mode: 'dry-run', scenarios: selected.length, runs: runs.length, manifestPath };
  }

  let playwright;
  try {
    playwright = await import('playwright');
  } catch {
    throw new Error(
      'Playwright is not installed in this environment. Use --dry-run to validate scenarios or install Playwright on the recording host.',
    );
  }

  mkdirSync(opts.out, { recursive: true });
  const browser = await playwright.chromium.launch({ headless: true });
  const digests = new Map();

  try {
    for (const scenario of selected) {
      for (const lang of langs) {
        const context = await browser.newContext({
          viewport: VIEWPORT,
          locale: lang === 'vi' ? 'vi-VN' : 'en-US',
          recordVideo: { dir: opts.out, size: VIEWPORT },
        });
        const page = await context.newPage();
        let currentRoute = null;
        const startedAt = Date.now();
        for (const step of scenario.steps[lang]) {
          currentRoute = await performGuideStep(page, baseUrl, step, currentRoute);
        }
        const elapsedSec = (Date.now() - startedAt) / 1000;
        validateDurationSeconds(elapsedSec);
        const video = page.video();
        await context.close();
        if (video) {
          const videoPath = await video.path();
          if (existsSync(videoPath)) {
            const mp4Out = resolve(opts.out, `${scenario.guideId}-${lang}.mp4`);
            const audioPath = resolveOptionalAudioFile(opts.audioDir, scenario.guideId, lang);
            let finalPath = videoPath;
            const ffmpegBin = resolveFfmpegBinary(process.env);
            try {
              execFileSync(ffmpegBin, buildFfmpegMuxArgs({ videoPath, audioPath, outputPath: mp4Out }), {
                stdio: 'pipe',
              });
              finalPath = mp4Out;
            } catch (err) {
              const reason = err instanceof Error ? err.message : String(err);
              console.warn(
                `[record-admin-guides] WARNING: no MP4 was made for ${scenario.guideId} (${lang}) — keeping raw WebM (${videoPath}). Reason: ${reason}`,
              );
            }
            digests.set(`${scenario.guideId}:${lang}`, computeFileSha256(finalPath));
          }
        }
      }
    }
  } finally {
    await browser.close();
  }

  const manifest = buildManifestFragment(selected, digests);
  const manifestPath = resolve(opts.out, 'guides-manifest.json');
  mkdirSync(dirname(manifestPath), { recursive: true });
  writeFileSync(manifestPath, JSON.stringify(manifest, null, 2) + '\n', 'utf8');
  return { mode: 'live', scenarios: selected.length, runs: runs.length, manifestPath };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  runRecorder().catch((err) => {
    console.error(`[record-admin-guides] ERROR: ${err.message}`);
    process.exit(1);
  });
}
