#!/usr/bin/env node
// Multi-engine, multi-viewport web game layout sweep built on web-player.mjs.
// Runs against a remote or local server address given as --url (or HNMO_TRIAL_URL).
// Engines: webkit (Safari's engine) and chromium (Chrome).
// Viewports: 844x390 (phone landscape), 390x844 (phone portrait), 1366x768 (desktop).
//
// Dry run (no server started, no browser opened):
//   node tools/local-checks/web-player-layout-sweep.mjs --dry-run --url http://127.0.0.1:18080
import fs from 'node:fs';
import path from 'node:path';
import { createRequire } from 'node:module';
import { pathToFileURL } from 'node:url';
import { SELECTORS } from './web-player.mjs';

const require = createRequire(new URL('../../client/web/package.json', import.meta.url));

export const DEFAULT_ENGINES = ['webkit', 'chromium'];

export const DEFAULT_VIEWPORTS = [
  { name: 'phone-landscape', width: 844, height: 390, isMobile: true, hasTouch: true },
  { name: 'phone-portrait', width: 390, height: 844, isMobile: true, hasTouch: true },
  { name: 'desktop-1366x768', width: 1366, height: 768, isMobile: false, hasTouch: false },
];

/** Windows to open, screenshot, and audit for off-screen overflow and overlaps. */
export const AUDIT_WINDOWS = [
  { id: 'character_info', hotkey: 'c', selector: SELECTORS.character_info.panel },
  { id: 'my_inventory', hotkey: 'i', selector: '#panel' },
  { id: 'command_window', hotkey: 'd', selector: SELECTORS.command_window.panel },
  { id: 'guild_info', hotkey: 'g', selector: SELECTORS.guild_info.panel },
  { id: 'party_info', hotkey: 'p', selector: SELECTORS.party_info.panel },
  { id: 'options', hotkey: 'o', selector: '#panel' },
  { id: 'mix_inventory', hotkey: null, selector: SELECTORS.mix_inventory.panel },
  { id: 'npc_shop', hotkey: null, selector: '#panel' },
  { id: 'storage', hotkey: null, selector: '#panel' },
  { id: 'trade', hotkey: null, selector: SELECTORS.trade.panel },
  { id: 'my_shop', hotkey: null, selector: SELECTORS.my_shop.panel },
  { id: 'purchase_shop', hotkey: null, selector: SELECTORS.purchase_shop.panel },
  { id: 'guild_make', hotkey: null, selector: SELECTORS.guild_make.panel },
  { id: 'npc_quest', hotkey: null, selector: SELECTORS.npc_quest.panel },
  { id: 'npc_dialogue', hotkey: null, selector: SELECTORS.npc_dialogue.panel },
  { id: 'blood_castle_enter', hotkey: null, selector: SELECTORS.blood_castle_enter.panel },
  { id: 'devil_square_enter', hotkey: null, selector: SELECTORS.devil_square_enter.panel },
];

export function parseViewport(raw) {
  const m = String(raw).trim().match(/^(\d+)x(\d+)$/i);
  if (!m) throw new Error(`Invalid viewport "${raw}". Expected WxH (e.g. 844x390).`);
  const width = Number(m[1]);
  const height = Number(m[2]);
  if (width < 200 || height < 200) throw new Error(`Viewport too small: ${raw}`);
  const isMobile = Math.min(width, height) <= 500;
  return { name: `${width}x${height}`, width, height, isMobile, hasTouch: isMobile };
}

export function parseArgs(argv, env = process.env) {
  const opts = {
    url: env.HNMO_TRIAL_URL || 'http://127.0.0.1:18080',
    realm: 's6',
    engines: [...DEFAULT_ENGINES],
    viewports: [...DEFAULT_VIEWPORTS],
    out: path.resolve('out/web-player-layout-sweep'),
    dryRun: false,
    account: env.HNMO_TEST_ACCOUNT_A || 'test3',
    headed: false,
  };

  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (arg === '--dry-run') opts.dryRun = true;
    else if (arg === '--headed') opts.headed = true;
    else if (arg === '--url' && argv[i + 1]) opts.url = argv[++i];
    else if (arg === '--realm' && argv[i + 1]) opts.realm = argv[++i];
    else if (arg === '--out' && argv[i + 1]) opts.out = path.resolve(argv[++i]);
    else if (arg === '--account' && argv[i + 1]) opts.account = argv[++i];
    else if (arg === '--engines' && argv[i + 1]) {
      opts.engines = argv[++i].split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
    } else if (arg === '--viewports' && argv[i + 1]) {
      opts.viewports = argv[++i].split(',').map(parseViewport);
    }
  }

  let parsed;
  try {
    parsed = new URL(opts.url);
  } catch {
    throw new Error(`Invalid --url "${opts.url}". Expected http(s)://host:port.`);
  }
  if (!['http:', 'https:'].includes(parsed.protocol)) {
    throw new Error(`Unsupported URL protocol "${parsed.protocol}" in --url.`);
  }
  for (const engine of opts.engines) {
    if (!['webkit', 'chromium'].includes(engine)) {
      throw new Error(`Unsupported engine "${engine}". Allowed: webkit, chromium.`);
    }
  }
  opts.url = opts.url.replace(/\/+$/, '');
  return opts;
}

/** Detects elements that extend beyond the viewport rectangle. */
export function detectOffscreen(boxes, viewport, tolerancePx = 2) {
  const issues = [];
  for (const box of boxes) {
    if (!box || box.width <= 0 || box.height <= 0) continue;
    const sides = [];
    if (box.left < -tolerancePx) sides.push(`left(${Math.round(box.left)}px)`);
    if (box.top < -tolerancePx) sides.push(`top(${Math.round(box.top)}px)`);
    if (box.right > viewport.width + tolerancePx) sides.push(`right(+${Math.round(box.right - viewport.width)}px)`);
    if (box.bottom > viewport.height + tolerancePx) sides.push(`bottom(+${Math.round(box.bottom - viewport.height)}px)`);
    if (sides.length) {
      issues.push({
        kind: 'offscreen',
        target: box.id,
        sides,
        rect: {
          left: Math.round(box.left),
          top: Math.round(box.top),
          right: Math.round(box.right),
          bottom: Math.round(box.bottom),
        },
        message: `${box.id} leaves screen on ${sides.join(', ')} at ${viewport.width}x${viewport.height}`,
      });
    }
  }
  return issues;
}

/** Detects visible windows/HUD overlays that cover each other beyond minAreaPx2. */
export function detectOverlaps(boxes, minAreaPx2 = 64) {
  const issues = [];
  for (let i = 0; i < boxes.length; i++) {
    const a = boxes[i];
    if (!a || a.width <= 0 || a.height <= 0) continue;
    for (let j = i + 1; j < boxes.length; j++) {
      const b = boxes[j];
      if (!b || b.width <= 0 || b.height <= 0) continue;
      if (a.group && b.group && a.group === b.group) continue;
      const overlapW = Math.min(a.right, b.right) - Math.max(a.left, b.left);
      const overlapH = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
      if (overlapW <= 0 || overlapH <= 0) continue;
      const area = Math.round(overlapW * overlapH);
      if (area >= minAreaPx2) {
        issues.push({
          kind: 'overlap',
          target: a.id,
          other: b.id,
          overlapPx: { width: Math.round(overlapW), height: Math.round(overlapH), area },
          message: `${a.id} overlaps ${b.id} by ${Math.round(overlapW)}x${Math.round(overlapH)}px (${area}px2)`,
        });
      }
    }
  }
  return issues;
}

export function buildSweepPlan(opts) {
  const matrix = [];
  for (const engine of opts.engines) {
    for (const viewport of opts.viewports) {
      matrix.push({
        engine,
        viewport: { width: viewport.width, height: viewport.height, name: viewport.name, isMobile: viewport.isMobile },
        windows: AUDIT_WINDOWS.map((w) => ({
          id: w.id,
          hotkey: w.hotkey,
          screenshot: `screenshots/${engine}-${viewport.width}x${viewport.height}-${w.id}.png`,
        })),
      });
    }
  }
  return {
    mode: opts.dryRun ? 'dry-run' : 'live',
    url: opts.url,
    realm: opts.realm,
    account: opts.account,
    outDir: opts.out,
    engineCount: opts.engines.length,
    viewportCount: opts.viewports.length,
    windowCount: AUDIT_WINDOWS.length,
    totalCaptures: opts.engines.length * opts.viewports.length * AUDIT_WINDOWS.length,
    matrix,
  };
}

export function writeLayoutReport(outDir, report) {
  fs.mkdirSync(outDir, { recursive: true });
  const jsonPath = path.join(outDir, 'layout-report.json');
  const txtPath = path.join(outDir, 'layout-summary.txt');
  fs.writeFileSync(jsonPath, JSON.stringify(report, null, 2), 'utf8');
  const lines = [
    `HNMO Web Layout Sweep (${report.mode}) — URL: ${report.url}, Realm: ${report.realm}`,
    `Engines: ${report.engines.join(', ')} | Viewports: ${report.viewports.map((v) => `${v.width}x${v.height}`).join(', ')}`,
    `Findings: ${report.findings.length}`,
    ...report.findings.map((f, idx) => `  ${idx + 1}. [${f.engine} ${f.viewport}] ${f.kind}: ${f.message}${f.screenshot ? ` (${f.screenshot})` : ''}`),
  ];
  fs.writeFileSync(txtPath, `${lines.join('\n')}\n`, 'utf8');
  return { jsonPath, txtPath };
}

async function collectVisibleBoxes(page) {
  return page.evaluate(() => {
    const out = [];
    const pushBox = (id, el, group = null) => {
      if (!el) return;
      const r = el.getBoundingClientRect();
      if (r.width <= 0 || r.height <= 0) return;
      out.push({ id, group, left: r.left, top: r.top, right: r.right, bottom: r.bottom, width: r.width, height: r.height });
    };
    for (const host of document.querySelectorAll('[class*="rml-"]')) {
      const cls = [...host.classList].find((c) => c.startsWith('rml-')) || host.className;
      const panel = host.shadowRoot?.querySelector('#panel') || host;
      pushBox(cls, panel, cls);
    }
    for (const hud of document.querySelectorAll('#hud, .hud-bar, .mobile-controls, .action-bar')) {
      pushBox(hud.id || hud.className, hud, 'hud');
    }
    return out;
  });
}

/** Returns Playwright launch options for the chosen engine (uses installed Chrome for chromium). */
export function launchOptionsForEngine(engine, headed = false) {
  return engine === 'chromium'
    ? { headless: !headed, channel: 'chrome' }
    : { headless: !headed };
}

async function runLive(opts) {
  let playwright;
  try {
    playwright = require('@playwright/test');
  } catch {
    throw new Error('@playwright/test is required for live browser runs. Run `npm ci` in client/web or use --dry-run.');
  }

  const findings = [];
  const shotsDir = path.join(opts.out, 'screenshots');
  fs.mkdirSync(shotsDir, { recursive: true });

  for (const engine of opts.engines) {
    const browserType = playwright[engine];
    if (!browserType) throw new Error(`Playwright engine "${engine}" is not available.`);
    const browser = await browserType.launch(launchOptionsForEngine(engine, opts.headed));
    try {
      for (const viewport of opts.viewports) {
        const context = await browser.newContext({
          viewport: { width: viewport.width, height: viewport.height },
          isMobile: viewport.isMobile,
          hasTouch: viewport.hasTouch,
        });
        const page = await context.newPage();
        try {
          await page.goto(`${opts.url}/index.html?devlogin=1`, { waitUntil: 'domcontentloaded' });
          await page.fill('#username', opts.account);
          await page.fill('#password', opts.account);
          await page.click('button.primary');
          await page.waitForSelector(`.season-${opts.realm} .choice, #servers .choice, #characters .choice`, { timeout: 120_000 });
          const col = page.locator(`.season-${opts.realm} .choice`).first();
          if (await col.isVisible().catch(() => false)) await col.click();
          else await page.locator('#servers .choice').first().click();
          await page.waitForSelector('#characters .choice', { timeout: 120_000 });
          await page.locator('#characters .choice').first().click();
          await page.waitForFunction(() => Boolean(window.__viewerReady), null, { timeout: 180_000 });

          for (const win of AUDIT_WINDOWS) {
            if (win.hotkey) {
              await page.keyboard.press(win.hotkey);
              await page.waitForTimeout(350);
            } else {
              // Windows without a direct hotkey are captured only if already opened by the game or skipped cleanly.
              const present = await page.locator(`.rml-${win.id}`).count().catch(() => 0);
              if (!present) continue;
            }
            const shotRel = `screenshots/${engine}-${viewport.width}x${viewport.height}-${win.id}.png`;
            await page.screenshot({ path: path.join(opts.out, shotRel) });
            const boxes = await collectVisibleBoxes(page);
            for (const issue of [...detectOffscreen(boxes, viewport), ...detectOverlaps(boxes)]) {
              findings.push({
                ...issue,
                engine,
                viewport: `${viewport.width}x${viewport.height}`,
                window: win.id,
                screenshot: shotRel,
              });
            }
            if (win.hotkey) {
              await page.keyboard.press('Escape');
              await page.waitForTimeout(150);
            }
          }
        } finally {
          await context.close().catch(() => {});
        }
      }
    } finally {
      await browser.close().catch(() => {});
    }
  }

  const report = {
    mode: 'live',
    url: opts.url,
    realm: opts.realm,
    engines: opts.engines,
    viewports: opts.viewports.map((v) => ({ width: v.width, height: v.height, name: v.name })),
    findings,
  };
  const { jsonPath, txtPath } = writeLayoutReport(opts.out, report);
  console.log(`Layout sweep complete: ${findings.length} finding(s). Report: ${jsonPath}, ${txtPath}`);
}

async function main() {
  const opts = parseArgs(process.argv.slice(2));
  if (opts.dryRun) {
    const plan = buildSweepPlan(opts);
    console.log(JSON.stringify(plan, null, 2));
    return;
  }
  await runLive(opts);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main().catch((err) => {
    console.error(err);
    process.exit(1);
  });
}
