import { test, expect } from '@playwright/test';
import { mkdir } from 'node:fs/promises';

const OUT_DIR = 'C:/Users/henry/.gemini/antigravity/brain/5936ae3c-237f-4f5b-a3ba-5af180a52864/scratch/timetable-mobile';

test.describe('Event reminder row on 375px phone', () => {
  test('reminder minute buttons do not overflow in EN and VI across S6.3, S9, and Classic', async ({ page }) => {
    await mkdir(OUT_DIR, { recursive: true });
    await page.setViewportSize({ width: 375, height: 844 });
    await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
    await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));

    for (const season of ['s6', 's9', 'classic'] as const) {
      for (const lang of ['en', 'vi'] as const) {
        await page.goto(`/index.html?season=${season}`);
        const result = await page.evaluate(async ({ lang }) => {
          const i18nPath = '/js/i18n.js';
          const ttPath = '/js/ui/timetableWindow.js';
          const i18n = await import(i18nPath);
          const { TimetableWindow } = await import(ttPath);
          await i18n.setLanguage(lang);

          const w = new TimetableWindow({
            send: () => {},
          });
          await w.toggle();
          const now = Date.now();
          const payload = {
            v: 1,
            off: false,
            now,
            timeZone: 'Australia/Sydney',
            entries: [
              {
                id: 'bc',
                nameEn: 'Blood Castle',
                nameVi: 'Huyết Lâu',
                kind: 'Event',
                kindVi: 'Sự kiện',
                active: false,
                secondsUntil: 3600,
                nextStart: now + 3600_000,
                endsAt: null,
                schedule: '00:00, 02:00, 04:00',
              },
            ],
            findGmWinners: [],
          };
          (w as unknown as { state: unknown; render: () => void }).state = payload;
          (w as unknown as { render: () => void }).render();

          const card = document.querySelector('.hnmo-card') as HTMLElement | null;
          const row = card?.querySelector('div:has(button[aria-pressed])') as HTMLElement | null;
          const btns = [...(row?.querySelectorAll('button') ?? [])] as HTMLElement[];
          const cardRect = card?.getBoundingClientRect();
          const overflowBtns = btns.filter((b) => {
            const r = b.getBoundingClientRect();
            return !cardRect || r.right > cardRect.right + 1 || r.right > window.innerWidth;
          });
          return {
            hasCard: !!card,
            hasRow: !!row,
            btnCount: btns.length,
            rowScrollOverflow: row ? row.scrollWidth > row.clientWidth + 1 : true,
            overflowCount: overflowBtns.length,
          };
        }, { lang });

        expect(result.hasCard, `${season} ${lang} card`).toBe(true);
        expect(result.hasRow, `${season} ${lang} row`).toBe(true);
        expect(result.btnCount, `${season} ${lang} buttons`).toBe(4);
        expect(result.rowScrollOverflow, `${season} ${lang} row scrollWidth`).toBe(false);
        expect(result.overflowCount, `${season} ${lang} button overflow`).toBe(0);
        await page.screenshot({ path: `${OUT_DIR}/timetable-${season}-${lang}-375.png` });
      }
    }
  });
});
