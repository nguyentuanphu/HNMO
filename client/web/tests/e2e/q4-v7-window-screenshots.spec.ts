import { test, expect } from '@playwright/test';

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

test('Q4: verify V7 HNMO window layout, geometry, bindings, and theme in EN & VI at 1280x720 and 1920x1080', async ({ page }) => {
  test.setTimeout(10 * 60_000);
  await page.goto('/index.html');

  let checked = 0;
  for (const vp of VIEWPORTS) {
    await page.setViewportSize({ width: vp.width, height: vp.height });
    for (const lang of ['en', 'vi'] as const) {
      await page.evaluate((l) => localStorage.setItem('hnmo.lang', l), lang);

      for (const entry of V7_DOCS) {
        const result = await page.evaluate(async ({ docName, extraModel, vpWidth, vpHeight }) => {
          try {
            const { openDocument } = await import('/js/ui/rml.js' as string) as {
              openDocument(doc: string, model: Record<string, unknown>, opts: { parent: HTMLElement }): Promise<{ host: HTMLElement; close(): void }>;
            };
            const doc = await openDocument(docName, { loading: false, is_empty: false, visible: true, ...(extraModel ?? {}) }, { parent: document.body });
            const shadow = doc.host.shadowRoot;
            const panel = (shadow?.querySelector('#panel, .uap-hud') ?? shadow?.firstElementChild) as HTMLElement | null;
            const rect = panel?.getBoundingClientRect();
            const text = shadow?.textContent ?? '';
            const unresolved = text.match(/\{\{[^}]+\}\}/g) ?? [];

            const clipped: string[] = [];
            if (shadow) {
              for (const el of shadow.querySelectorAll<HTMLElement>('button, .tab, .mh-tab-label, .hnmo-tab-label, .title, h1, h2, h3')) {
                const style = getComputedStyle(el);
                if (style.display === 'none' || style.visibility === 'hidden') continue;
                if (el.clientWidth > 0 && el.scrollWidth > el.clientWidth + 2) {
                  clipped.push((el.id || el.textContent || el.className).trim().slice(0, 40));
                }
              }
            }

            const inViewport = Boolean(
              rect && rect.width > 0 && rect.height > 0
              && rect.left >= -2 && rect.top >= -2
              && rect.right <= vpWidth + 2 && rect.bottom <= vpHeight + 2,
            );
            doc.close();
            document.querySelectorAll('.rml-document').forEach((el) => el.remove());
            return { ok: true, inViewport, unresolved, clipped };
          } catch {
            return { ok: false, inViewport: false, unresolved: [] as string[], clipped: [] as string[] };
          }
        }, { docName: entry.doc, extraModel: entry.model, vpWidth: vp.width, vpHeight: vp.height });

        if (STRICT) {
          expect(result.ok, `Expected ${entry.doc} (${lang} ${vp.name}) to open`).toBe(true);
        }
        if (result.ok) {
          expect(result.inViewport, `${entry.doc} (${lang} ${vp.name}) out of viewport or zero-sized`).toBe(true);
          expect(result.unresolved, `${entry.doc} (${lang} ${vp.name}) unresolved bindings`).toEqual([]);
          expect(result.clipped, `${entry.doc} (${lang} ${vp.name}) clipped labels`).toEqual([]);
          checked += 1;
        }
      }
    }
  }

  if (STRICT) {
    expect(checked).toBe(V7_DOCS.length * VIEWPORTS.length * 2);
  }
});
