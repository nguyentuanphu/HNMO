// Settings: a checkbox keeps the names of the items and the zen on the ground on or off, as the Alt key does (held, or tapped once to keep them on).
import { test, expect } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

type Win = Window & { __game: { ground: { namesShown: boolean; namesToggled: boolean } } };

test('Settings: the ground names checkbox switches the names of items and zen, is kept in the browser and is translated', async ({ page }) => {
  test.setTimeout(240_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'test6');
  const namesShown = () => page.evaluate(() => (window as unknown as Win).__game.ground.namesShown);
  const saved = () => page.evaluate(() => (JSON.parse(localStorage.getItem('hnmo.settings') || '{}') as { groundNames?: boolean }).groundNames);
  expect(await namesShown()).toBe(false);

  await page.evaluate(() => (document.activeElement as HTMLElement | null)?.blur());
  await page.keyboard.press('o');
  await page.waitForSelector('.rml-option_window #panel', { timeout: 90_000 });
  await page.locator('.rml-option_window .option-tab-btn').nth(1).click();
  const row = page.locator('#hnmo_ground_names');
  await expect(row.locator('.option-row-label')).toHaveText('Show item and zen names on the ground (Alt)');
  await expect(row.locator('.checkbox-box.checked')).toHaveCount(0);

  await row.click();
  await expect.poll(namesShown).toBe(true);
  await expect(row.locator('.checkbox-box.checked')).toHaveCount(1);
  expect(await saved()).toBe(true);

  await row.click();
  await expect.poll(namesShown).toBe(false);
  await expect(row.locator('.checkbox-box.checked')).toHaveCount(0);
  expect(await saved()).toBe(false);

  await page.evaluate(async () => {
    const i18n = await import('/js/i18n.js' as string) as { setLanguage(lang: string): Promise<void> };
    await i18n.setLanguage('vi');
  });
  await expect(row.locator('.option-row-label')).toHaveText('Hiện tên vật phẩm và Zen trên mặt đất (Alt)');
  await expectNoPageErrors(errors);
});
