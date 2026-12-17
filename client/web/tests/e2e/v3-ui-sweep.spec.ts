import { test, expect, type Page } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import path from 'node:path';
import { enterWorld, expectNoPageErrors, moveAndLand, pickHudLanguage } from './helpers.js';
// @ts-expect-error ESM helper without d.ts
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

test('V3 UI/UX sweep across EN & VI and 1024x768, 1920x1080, phone', async ({ page }) => {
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
          await page.keyboard.press(key);
          await page.waitForTimeout(1_000);
          const shotPath = path.join(SHOTS_DIR, `${doc}-${vp.name}-${lang}.png`);
          await page.screenshot({ path: shotPath });
          tiles.push({ path: shotPath, label: `${doc}-${vp.name}-${lang}` });
          for (const issue of await auditCurrentUi(page)) {
            failures.push(`${vp.name}/${lang}/${doc}: ${issue}`);
          }
          await page.keyboard.press(key === 'x' ? 'Escape' : key);
          await page.waitForTimeout(400);
        }
      }

      await buildContactSheet(tiles, path.join(SHEETS_DIR, `ui-${vp.name}-${lang}.png`), { cols: 3 });
    }
  }

  await expectNoPageErrors(errors);
  expect(failures, `V3 UI sweep failures:\n${failures.join('\n')}`).toEqual([]);
});
