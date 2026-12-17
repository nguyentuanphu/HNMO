import { test, expect, type Page } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import path from 'node:path';
import { enterWorld, expectNoPageErrors, moveAndLand, pickHudLanguage } from './helpers.js';
import { inspectWindowState, sweepWindowStep } from './v3-sweep-helpers.js';
import { buildContactSheet } from '../../tools/v3-pixel-audit.mjs';

const SHOTS_DIR = process.env.V3_UI_SHOTS ?? 'test-results/v3/ui';
const SHEETS_DIR = process.env.V3_SHEETS ?? 'test-results/v3-contact-sheets';
mkdirSync(SHOTS_DIR, { recursive: true });
mkdirSync(SHEETS_DIR, { recursive: true });

const VIEWPORTS = [
  { name: '1024x768', width: 1024, height: 768 },
  { name: '1920x1080', width: 1920, height: 1080 },
  { name: 'phone', width: 375, height: 812 },
];

const WINDOWS: [string, string][] = [
  ['i', 'my_inventory'],
  ['c', 'character_info'],
  ['p', 'party_info'],
  ['g', 'guild_info'],
  ['f', 'friend_shell'],
  ['z', 'mu_helper_config'],
  ['Tab', 'mini_map'],
  ['x', 'in_game_shop'],
];

const ALL_WINDOW_DOCS = WINDOWS.map(([, doc]) => doc);

async function auditCurrentUi(page: Page): Promise<string[]> {
  return page.evaluate(() => {
    const issues: string[] = [];
    const vw = window.innerWidth;
    const vh = window.innerHeight;

    for (const el of document.querySelectorAll<HTMLElement>('.hud button, .hud-group, [class^="rml-"] button, [class^="rml-"] .btn')) {
      const rect = el.getBoundingClientRect();
      if (rect.width === 0 || rect.height === 0) continue;
      if (rect.right > vw + 2 || rect.bottom > vh + 2 || rect.left < -2 || rect.top < -2) {
        issues.push(`off-screen element: ${el.className || el.id}`);
      }
      if (el.scrollWidth > el.clientWidth + 4) {
        issues.push(`clipped text (${el.scrollWidth}>${el.clientWidth}): ${el.textContent?.trim().slice(0, 24)}`);
      }
    }

    const tooltip = document.querySelector<HTMLElement>('.item-tooltip, #tooltip');
    if (tooltip && tooltip.offsetParent !== null) {
      const tr = tooltip.getBoundingClientRect();
      if (tr.right > vw + 1 || tr.bottom > vh + 1 || tr.left < 0 || tr.top < 0) {
        issues.push('tooltip off-screen');
      }
    }

    return issues;
  });
}

test('V3 UI/UX sweep across EN & VI and 1024x768, 1920x1080, phone', { tag: '@visual-sweep-long' }, async ({ page }) => {
  test.setTimeout(25 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  await enterWorld(page, process.env.ACCOUNT ?? 'test400');
  await moveAndLand(page, 'lorencia');

  const failures: string[] = [];
  for (const vp of VIEWPORTS) {
    await page.setViewportSize({ width: vp.width, height: vp.height });
    for (const lang of ['en', 'vi'] as const) {
      await pickHudLanguage(page, lang);
      const toggle = page.locator('#hudToolsToggle');
      if ((await toggle.getAttribute('aria-expanded')) === 'true') {
        await toggle.click();
      }
      await page.evaluate((l) => {
        localStorage.setItem('hnmo.language', l);
        localStorage.setItem('hnmo.lang', l);
      }, lang);
      const tiles: { path: string; label: string }[] = [];

      const hudShot = path.join(SHOTS_DIR, `hud-${vp.name}-${lang}.png`);
      await page.screenshot({ path: hudShot });
      tiles.push({ path: hudShot, label: `hud-${vp.name}-${lang}` });
      for (const issue of await auditCurrentUi(page)) {
        failures.push(`${vp.name}/${lang}/hud: ${issue}`);
      }

      if (vp.name !== 'phone') {
        for (const [key, doc] of WINDOWS) {
          await sweepWindowStep(
            page,
            {
              key,
              doc,
              closeKey: key === 'x' ? 'Escape' : key,
              requireDetached: doc !== 'friend_shell',
            },
            async () => {
              const shotPath = path.join(SHOTS_DIR, `${doc}-${vp.name}-${lang}.png`);
              await page.screenshot({ path: shotPath });
              tiles.push({ path: shotPath, label: `${doc}-${vp.name}-${lang}` });
              for (const issue of await auditCurrentUi(page)) {
                failures.push(`${vp.name}/${lang}/${doc}: ${issue}`);
              }
            },
            {
              openTimeoutMs: 60_000,
              closeTimeoutMs: 15_000,
              docsToEnsureClosed: ALL_WINDOW_DOCS,
            },
          );
        }
      }

      await buildContactSheet(tiles, path.join(SHEETS_DIR, `ui-${vp.name}-${lang}.png`), { cols: 3 });
    }
  }

  await expectNoPageErrors(errors);
  expect(failures, `V3 UI sweep failures:\n${failures.join('\n')}`).toEqual([]);
});

const TINY_PNG_DATA_URL = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO7+1f8AAAAASUVORK5CYII=';

async function installShadowRmlHarness(
  page: Page,
  options: { stuckCloseDocs?: string[]; ignoreOpenDocs?: string[]; hiddenOpenDocs?: string[] } = {},
): Promise<void> {
  await page.setContent(`<!doctype html><html><body style="margin:0;width:100vw;height:100vh;"><div id="hud">HUD</div></body></html>`);
  await page.evaluate(({ stuckCloseDocs, ignoreOpenDocs, hiddenOpenDocs, miniMapSrc }) => {
    const stuckSet = new Set(stuckCloseDocs);
    const ignoreSet = new Set(ignoreOpenDocs);
    const hiddenSet = new Set(hiddenOpenDocs);
    const keyMap: Record<string, string> = {
      i: 'my_inventory',
      c: 'character_info',
      p: 'party_info',
      g: 'guild_info',
      f: 'friend_shell',
      z: 'mu_helper_config',
      Tab: 'mini_map',
      x: 'in_game_shop',
    };

    const mountWindow = (doc: string): void => {
      if (ignoreSet.has(doc)) return;
      const existing = document.querySelector<HTMLElement>(`.rml-${doc}`);
      if (existing) {
        if (doc === 'friend_shell') {
          existing.style.display = existing.style.display === 'none' ? '' : 'none';
        }
        return;
      }
      const host = document.createElement('div');
      host.className = `rml-document rml-${doc}`;
      if (hiddenSet.has(doc)) host.style.display = 'none';
      const shadow = host.attachShadow({ mode: 'open' });
      const body = document.createElement('div');
      body.className = 'rml-body';
      if (doc === 'mini_map') {
        const clip = document.createElement('div');
        clip.className = 'clip';
        clip.style.cssText = 'position:fixed;left:0;top:0;width:800px;height:540px;';
        const img = document.createElement('img');
        img.className = 'map';
        img.src = miniMapSrc;
        img.style.cssText = 'width:100px;height:100px;display:block;';
        clip.append(img);
        body.append(clip);
      } else {
        const panel = document.createElement('div');
        panel.id = 'panel';
        panel.style.cssText = 'position:fixed;left:40px;top:40px;width:220px;height:300px;background:#223;';
        panel.textContent = doc;
        body.append(panel);
      }
      shadow.append(body);
      document.body.append(host);
    };

    const closeWindow = (doc: string): void => {
      if (stuckSet.has(doc)) return;
      const existing = document.querySelector<HTMLElement>(`.rml-${doc}`);
      if (!existing) return;
      if (doc === 'friend_shell') existing.style.display = 'none';
      else existing.remove();
    };

    window.addEventListener('keydown', (event) => {
      if (event.key === 'Escape') {
        closeWindow('in_game_shop');
        return;
      }
      const doc = keyMap[event.key];
      if (!doc) return;
      event.preventDefault();
      const existing = document.querySelector<HTMLElement>(`.rml-${doc}`);
      const isCurrentlyOpen = Boolean(existing && existing.style.display !== 'none');
      if (isCurrentlyOpen) closeWindow(doc);
      else mountWindow(doc);
    });
  }, {
    stuckCloseDocs: options.stuckCloseDocs ?? [],
    ignoreOpenDocs: options.ignoreOpenDocs ?? [],
    hiddenOpenDocs: options.hiddenOpenDocs ?? [],
    miniMapSrc: TINY_PNG_DATA_URL,
  });
}

test.describe('V3 UI sweep window open/close controls', () => {
  test('sweepWindowStep verifies open visibility before capture and close before next window across shadow RML hosts', async ({ page }) => {
    await installShadowRmlHarness(page);

    const sequence: [string, string][] = [
      ['i', 'my_inventory'],
      ['f', 'friend_shell'],
      ['Tab', 'mini_map'],
      ['x', 'in_game_shop'],
      ['f', 'friend_shell'],
    ];

    const captured: string[] = [];
    for (const [key, doc] of sequence) {
      await sweepWindowStep(
        page,
        {
          key,
          doc,
          closeKey: key === 'x' ? 'Escape' : key,
          requireDetached: doc !== 'friend_shell',
        },
        async () => {
          const state = await inspectWindowState(page, doc);
          expect(state.visible).toBe(true);
          captured.push(doc);
        },
        {
          openTimeoutMs: 2_000,
          closeTimeoutMs: 2_000,
          pollIntervalMs: 25,
          docsToEnsureClosed: ALL_WINDOW_DOCS,
        },
      );
    }

    expect(captured).toEqual(['my_inventory', 'friend_shell', 'mini_map', 'in_game_shop', 'friend_shell']);
    const hiddenFriendState = await inspectWindowState(page, 'friend_shell');
    expect(hiddenFriendState.exists).toBe(true);
    expect(hiddenFriendState.visible).toBe(false);
  });

  test('negative: sweepWindowStep FAILS before capture when window never opens or stays hidden', async ({ page }) => {
    await installShadowRmlHarness(page, {
      ignoreOpenDocs: ['my_inventory'],
      hiddenOpenDocs: ['character_info'],
    });

    let captures = 0;
    await expect(
      sweepWindowStep(
        page,
        { key: 'i', doc: 'my_inventory', requireDetached: true },
        async () => {
          captures += 1;
        },
        { openTimeoutMs: 250, closeTimeoutMs: 250, pollIntervalMs: 25 },
      ),
    ).rejects.toThrow(/Window "my_inventory" did not become visible after pressing "i"/);
    expect(captures).toBe(0);

    await expect(
      sweepWindowStep(
        page,
        { key: 'c', doc: 'character_info', requireDetached: true },
        async () => {
          captures += 1;
        },
        { openTimeoutMs: 250, closeTimeoutMs: 250, pollIntervalMs: 25 },
      ),
    ).rejects.toThrow(/Window "character_info" did not become visible.*host hidden/);
    expect(captures).toBe(0);
  });

  test('negative: sweepWindowStep FAILS when window stays stuck open and blocks opening the next window', async ({ page }) => {
    await installShadowRmlHarness(page, { stuckCloseDocs: ['my_inventory'] });

    let invCaptures = 0;
    await expect(
      sweepWindowStep(
        page,
        { key: 'i', doc: 'my_inventory', requireDetached: true },
        async () => {
          invCaptures += 1;
        },
        { openTimeoutMs: 1_000, closeTimeoutMs: 250, pollIntervalMs: 25, docsToEnsureClosed: ALL_WINDOW_DOCS },
      ),
    ).rejects.toThrow(/Window "my_inventory" stayed visible after pressing "i"/);
    expect(invCaptures).toBe(1);

    // Attempting the next window while my_inventory remained visible MUST fail before pressing 'c' or capturing.
    let charCaptures = 0;
    await expect(
      sweepWindowStep(
        page,
        { key: 'c', doc: 'character_info', requireDetached: true },
        async () => {
          charCaptures += 1;
        },
        { openTimeoutMs: 1_000, closeTimeoutMs: 250, pollIntervalMs: 25, docsToEnsureClosed: ALL_WINDOW_DOCS },
      ),
    ).rejects.toThrow(/Cannot open "character_info": window "my_inventory" is still open/);
    expect(charCaptures).toBe(0);
    expect((await inspectWindowState(page, 'character_info')).exists).toBe(false);
  });
});
