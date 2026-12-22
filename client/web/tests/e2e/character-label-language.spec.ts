import { expect, test } from '@playwright/test';

interface LanguageModule { setLanguage(language: string): Promise<void>; }
interface LabelModule {
  levelAndClass(level: number, className: string): string;
  stageInfo(level: number | undefined, className: string | undefined): Text[];
}

// i393: the character list and the stage showed "Cấp độ 1 Dark Wizard" in Vietnamese.
test('level and class of a character follow the language', async ({ page }) => {
  await page.route('**/character-label-check', route => route.fulfill({
    contentType: 'text/html',
    body: '<!doctype html><html><body><p></p><p></p><p></p><p></p></body></html>',
  }));
  await page.goto('/character-label-check');
  await page.evaluate(async () => {
    const labelPath = '/js/ui/characterLabel.js';
    const label = await import(labelPath) as LabelModule;
    const [wizard, summoner, stage, preview] = [...document.querySelectorAll('p')] as [HTMLElement, HTMLElement, HTMLElement, HTMLElement];
    wizard.innerHTML = label.levelAndClass(1, 'Dark Wizard');
    summoner.innerHTML = label.levelAndClass(400, 'Summoner');
    stage.append(...label.stageInfo(1, 'Dark Wizard'));
    preview.append(...label.stageInfo(undefined, 'Rage Fighter'));
  });
  const english = ['Level 1 Dark Wizard', 'Level 400 Summoner', 'Lv 1 · Dark Wizard', 'Rage Fighter'];
  await expect(page.locator('p')).toHaveText(english);

  const language = (code: string) => page.evaluate(async lang => {
    const modulePath = '/js/i18n.js';
    await (await import(modulePath) as LanguageModule).setLanguage(lang);
  }, code);
  await language('vi');
  await expect(page.locator('p')).toHaveText(['Cấp 1 Phù Thủy', 'Cấp 400 Thuật Sĩ', 'Lv 1 · Phù Thủy', 'Thiết Binh']);
  await language('en');
  await expect(page.locator('p')).toHaveText(english);
});
