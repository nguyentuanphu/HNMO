// The quest windows cut their texts into lines themselves. The text is translated before it is cut: a line alone has no
// translation, so a long dialog stayed English in Vietnamese.
import { expect, test } from '@playwright/test';

test('the class change dialogs are cut into lines in Vietnamese, and fit their windows', async ({ page }) => {
  await page.goto('/index.html');
  const result = await page.evaluate(async () => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own modules, without their types
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    const i18n = await load('i18n');
    const { LEGACY_DIALOGS } = await load('game/legacyQuestDialog.generated');
    const { divideStringByPixel } = await load('game/questData');
    const texts = [...new Set((Object.values(LEGACY_DIALOGS) as { text: string }[]).map((dialog) => dialog.text).filter(Boolean))];
    await i18n.setLanguage('en');
    const english = divideStringByPixel(texts[0], 140, 15, false).join(' ');
    await i18n.setLanguage('vi');
    const same: string[] = [], long: string[] = [];
    for (const text of texts) {
      const lines: string[] = divideStringByPixel(text, 140, 99, false);
      if (/[A-Za-z]{3}/.test(text) && lines.join(' ') === text) same.push(text);
      if (lines.length > 15) long.push(`${lines.length}: ${text}`); // the windows show 15 lines
    }
    return { english: english === texts[0], same, long, count: texts.length };
  });
  expect(result.english).toBe(true);
  expect(result.count).toBeGreaterThan(100);
  expect(result.same).toEqual([]);
  expect(result.long).toEqual([]);
});
