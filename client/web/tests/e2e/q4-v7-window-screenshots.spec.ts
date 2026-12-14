import { test, expect } from '@playwright/test';
import { mkdirSync } from 'node:fs';
import path from 'node:path';

const OUT_DIR = process.env.Q4_SHOTS ?? 'test-results/q4-v7-windows';

const STRICT = process.env.HNMO_Q4_STRICT === '1';

const V7_DOCS: readonly { doc: string; suffix?: string; model?: Record<string, unknown> }[] = [
  { doc: 'mu_helper_config', suffix: 'tab-extras', model: { active_tab: 3 } },
  { doc: 'mu_helper_config', suffix: 'tab-ultimate', model: { active_tab: 4 } },
  { doc: 'ultimate_autoplay_window' },
  { doc: 'hnmo_onboarding' },
  { doc: 'guide_window' },
  { doc: 'hnmo_missions' },
  { doc: 'timetable_window' },
  { doc: 'hnmo_world_bosses' },
  { doc: 'hnmo_top_races' },
  { doc: 'lucky_number_window' },
  { doc: 'jewel_bank_window' },
  { doc: 'market_window' },
  { doc: 'escrow_window' },
  { doc: 'leftovers_window' },
  { doc: 'gift_box_window' },
  { doc: 'hnmo_gift_codes' },
  { doc: 'hnmo_community' },
  { doc: 'marriage_window' },
  { doc: 'hnmo_guild_levels' },
  { doc: 'party_options_window' },
  { doc: 'arena_window' },
  { doc: 'season_plan_window' },
  { doc: 'mount_chain_window' },
  { doc: 'vip_window' },
  { doc: 'bug_report_window' },
  { doc: 'news_window' },
  { doc: 'settings_window' },
];

const VIEWPORTS = [
  { name: '1280x720', width: 1280, height: 720 },
  { name: '1920x1080', width: 1920, height: 1080 },
] as const;

test('Q4: capture V7 HNMO window screenshots in EN & VI at 1280x720 and 1920x1080', async ({ page }) => {
  test.setTimeout(10 * 60_000);
  mkdirSync(OUT_DIR, { recursive: true });
  await page.goto('/index.html');

  let captured = 0;
  for (const vp of VIEWPORTS) {
    await page.setViewportSize({ width: vp.width, height: vp.height });
    for (const lang of ['en', 'vi'] as const) {
      await page.evaluate((l) => localStorage.setItem('hnmo.lang', l), lang);

      for (const entry of V7_DOCS) {
        const opened = await page.evaluate(async ({ docName, extraModel }) => {
          try {
            const { openDocument } = await import('/js/ui/rml.js' as string) as {
              openDocument(doc: string, model: Record<string, unknown>, opts: { parent: HTMLElement }): Promise<{ close(): void }>;
            };
            await openDocument(docName, { loading: false, is_empty: false, visible: true, ...(extraModel ?? {}) }, { parent: document.body });
            return { ok: true };
          } catch {
            return { ok: false };
          }
        }, { docName: entry.doc, extraModel: entry.model });

        if (STRICT) {
          expect(opened.ok, `Expected ${entry.doc} to open`).toBe(true);
        }
        if (opened.ok) {
          const base = entry.suffix ? `${entry.doc}-${entry.suffix}` : entry.doc;
          const shotPath = path.join(OUT_DIR, `${base}-${lang}-${vp.name}.png`);
          await page.screenshot({ path: shotPath });
          captured += 1;
          await page.evaluate(() => {
            document.querySelectorAll('.rml-document').forEach((el) => el.remove());
          });
        }
      }
    }
  }

  if (STRICT) {
    expect(captured).toBe(V7_DOCS.length * VIEWPORTS.length * 2);
  }
});
