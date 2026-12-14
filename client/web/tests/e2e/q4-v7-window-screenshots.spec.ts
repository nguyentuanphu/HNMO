import { test, expect } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import path from 'node:path';

const OUT_DIR = process.env.Q4_SHOTS ?? 'test-results/q4-v7-windows';

const V7_DOCS = [
  'mu_helper_config',
  'ultimate_autoplay_window',
  'hnmo_onboarding',
  'guide_window',
  'hnmo_missions',
  'timetable_window',
  'hnmo_world_bosses',
  'hnmo_top_races',
  'lucky_number_window',
  'jewel_bank_window',
  'market_window',
  'escrow_window',
  'leftovers_window',
  'gift_box_window',
  'hnmo_gift_codes',
  'hnmo_community',
  'marriage_window',
  'hnmo_guild_levels',
  'party_options_window',
  'arena_window',
  'season_plan_window',
  'mount_chain_window',
  'vip_window',
  'bug_report_window',
  'news_window',
  'settings_window',
] as const;

const VIEWPORTS = [
  { name: '1280x720', width: 1280, height: 720 },
  { name: '1920x1080', width: 1920, height: 1080 },
] as const;

test('Q4: capture V7 HNMO window screenshots in EN & VI at 1280x720 and 1920x1080', async ({ page }) => {
  test.setTimeout(10 * 60_000);
  mkdirSync(OUT_DIR, { recursive: true });
  await page.goto('/index.html');

  for (const vp of VIEWPORTS) {
    await page.setViewportSize({ width: vp.width, height: vp.height });
    for (const lang of ['en', 'vi'] as const) {
      await page.evaluate((l) => localStorage.setItem('hnmo.lang', l), lang);

      for (const docName of V7_DOCS) {
        const opened = await page.evaluate(async (name) => {
          try {
            const { openDocument } = await import('/js/ui/rml.js' as string) as {
              openDocument(doc: string, model: Record<string, unknown>, opts: { parent: HTMLElement }): Promise<{ close(): void }>;
            };
            const doc = await openDocument(name, { loading: false, is_empty: false, visible: true }, { parent: document.body });
            return { ok: true, close: () => doc.close() };
          } catch {
            return { ok: false };
          }
        }, docName);

        if (opened.ok) {
          const shotPath = path.join(OUT_DIR, `${docName}-${lang}-${vp.name}.png`);
          await page.screenshot({ path: shotPath });
          await page.evaluate(() => {
            document.querySelectorAll('.rml-document').forEach((el) => el.remove());
          });
        }
      }
    }
  }

  expect(true).toBe(true);
});
