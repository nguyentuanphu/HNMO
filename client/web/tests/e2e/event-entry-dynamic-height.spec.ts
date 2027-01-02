// Event entry windows (Devil Square, Blood Castle) measure the real wrapped height of their intro text
// after fonts load and place the level button list directly below it, above the Exit button, with no clipping
// or overlap across sizes, languages, and seasons (s6, s9, classic).
import { test, expect } from '@playwright/test';

const SIZES = [
  { width: 800, height: 600 },
  { width: 1024, height: 768 },
  { width: 1920, height: 1080 },
  { width: 2560, height: 1440 },
  { width: 390, height: 844 },
] as const;

for (const season of ['s6', 'classic', 's9'] as const) {
  for (const docName of ['devil_square_enter', 'blood_castle_enter'] as const) {
    test(`${season} ${docName}: intro stays above buttons and above exit across all sizes (EN + VI)`, async ({ page }) => {
      for (const size of SIZES) {
        await page.setViewportSize(size);
        for (const lang of ['en', 'vi'] as const) {
          await page.goto('/index.html');
          const m = await page.evaluate(async ({ season, docName, lang }) => {
            const load = (f: string): Promise<any> => import(`/js/${f}.js` as string);
            await load('dataRoot').then((r) => r.setSeason(r.parseSeason(season)));
            await (await load('i18n')).setLanguage(lang);
            for (const el of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) {
              el.style.display = 'none';
            }
            const { EventEntryWindow } = await load('ui/eventWindows');
            const win = new EventEntryWindow({
              hero: () => ({ level: 400, masterLevel: 0, classIndex: 0 }),
              enter: () => undefined,
              click: () => undefined,
              onClose: () => undefined,
            });
            await win.open(docName === 'blood_castle_enter' ? 'bloodCastle' : 'devilSquare');
            await document.fonts.ready;
            await new Promise((r) => setTimeout(r, 80));
            const host = document.querySelector(`.rml-${docName}`);
            const sr = host?.shadowRoot;
            const desc = sr?.querySelector('#entry_description') as HTMLElement | null;
            const levels = sr?.querySelector('#entry_levels') as HTMLElement | null;
            const exit = sr?.querySelector('#btn_exit') as HTMLElement | null;
            const panel = sr?.querySelector('#panel') as HTMLElement | null;
            if (!desc || !levels) return null;
            const dr = desc.getBoundingClientRect();
            const lr = levels.getBoundingClientRect();
            const rawEr = exit?.getBoundingClientRect() ?? null;
            // Only compare against #btn_exit when it is a footer button below the intro (Season 9 puts #btn_exit in the title bar).
            const er = rawEr && rawEr.top > dr.top + 20 ? rawEr : null;
            const pr = panel?.getBoundingClientRect() ?? null;
            return {
              gap: lr.top - dr.bottom,
              descOverflow: desc.scrollHeight - desc.clientHeight,
              levelsBelowExit: er ? lr.bottom - er.top : (pr ? lr.bottom - pr.bottom : 0),
              btnCount: levels.querySelectorAll('.entry-btn').length,
              levelsScrollable: levels.scrollHeight <= levels.clientHeight + 1 || getComputedStyle(levels).overflowY === 'auto',
            };
          }, { season, docName, lang });

          expect(m, `${season} ${docName} ${lang} ${size.width}x${size.height}`).not.toBeNull();
          expect(m!.gap, `${season} ${docName} ${lang} ${size.width}x${size.height} gap`).toBeGreaterThanOrEqual(3);
          expect(m!.descOverflow, `${season} ${docName} ${lang} ${size.width}x${size.height} descOverflow`).toBeLessThanOrEqual(1);
          expect(m!.levelsBelowExit, `${season} ${docName} ${lang} ${size.width}x${size.height} above exit`).toBeLessThanOrEqual(2);
          expect(m!.btnCount).toBeGreaterThan(0);
          expect(m!.levelsScrollable).toBe(true);
        }
      }
    });
  }
}
