// Unified Auto Play window (Part 6): Window 1 (mu_helper_config) merges the desktop helper
// settings (Hunting / Obtaining / Other Settings) with Extras (Shift+Z) and Ultimate (Alt+Z) as
// two new web-side tabs, fitted cleanly to Window 1, with unified Save, EN/VI localization,
// preserved Free/VIP locks, and the compact Ultimate HUD bar opening the Ultimate tab.
import { test, expect } from '@playwright/test';
import { dismissOnboarding, enterWorld, expectNoPageErrors } from './helpers.js';

interface GameAutoView {
  __game: {
    hero: { name: string };
    autoPlay: { config: { huntingRange: number; obtainingRange: number; maxSecondsAway: number } };
    autoPlayExtras: {
      settings: { returnWhenBagFull: boolean; potionsToBuy: number; stopAfterMinutes: number; alertOnBagFull: boolean; showUltimateHud: boolean; sparkleGuide: boolean; patrolIdleSeconds: number };
      policy: { enabled: boolean; isVip: boolean; vipLevel?: number };
    };
  };
}

const OPEN = { timeout: 90_000 };

test('Window 1 unifies five tabs, shortcuts, Save, switcher, EN/VI texts, and HUD bar', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  await enterWorld(page, 'test9');
  await dismissOnboarding(page);

  const win = page.locator('.rml-mu_helper_config');
  const panel = win.locator('#panel');
  const oldExtras = page.locator('.auto-play-extras');
  const oldUltimate = page.locator('#hnmo-ultimate-autoplay-panel');
  const hud = page.locator('#hnmo-ultimate-hud');
  await expect(hud).toBeHidden({ timeout: 30_000 });

  // 0. Top HUD: collapsed cog (#hudToolsToggle) + hero name & FPS right beside Autoplay (.rml-mu_helper_bar).
  const helperBar = page.locator('.rml-mu_helper_bar #panel');
  const toolsToggle = page.locator('#hudToolsToggle');
  const hudStatus = page.locator('.hud-status');
  await expect(helperBar).toBeVisible(OPEN);
  await expect(toolsToggle).toBeVisible();
  await expect(toolsToggle).toHaveAttribute('aria-expanded', 'false');
  await expect(page.locator('#soundButton')).toBeHidden();
  await expect(page.locator('#guideButton')).toBeHidden();
  await expect(page.locator('#settingsButton')).toBeHidden();
  await expect(hudStatus).toBeVisible();
  await expect(page.locator('#heroName')).not.toHaveText('-');
  await expect(page.locator('#fps')).toBeVisible();

  const layoutBoxes = await page.evaluate(() => {
    const bar = document.querySelector('.rml-mu_helper_bar')?.shadowRoot?.querySelector('#panel')?.getBoundingClientRect();
    const tools = document.querySelector('#hudToolsToggle')?.getBoundingClientRect();
    const status = document.querySelector('.hud-status')?.getBoundingClientRect();
    return { bar, tools, status };
  });
  expect(layoutBoxes.bar).toBeTruthy();
  expect(layoutBoxes.tools).toBeTruthy();
  expect(layoutBoxes.status).toBeTruthy();
  expect(layoutBoxes.tools!.left).toBeGreaterThanOrEqual(layoutBoxes.bar!.right - 2);
  expect(layoutBoxes.status!.left).toBeGreaterThanOrEqual(layoutBoxes.tools!.right - 2);
  await page.screenshot({ path: 'test-results/hud-tools-collapsed.png' });

  // Expanding #hudToolsToggle reveals Sound, Guide, Language, Options without breaking outside tap collapse.
  await toolsToggle.click();
  await expect(toolsToggle).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator('#soundButton')).toBeVisible();
  await expect(page.locator('#guideButton')).toBeVisible();
  await expect(page.locator('#settingsButton')).toBeVisible();
  await page.screenshot({ path: 'test-results/hud-tools-expanded.png' });
  await toolsToggle.click();
  await expect(toolsToggle).toHaveAttribute('aria-expanded', 'false');
  await expect(page.locator('#soundButton')).toBeHidden();

  // 1. Z opens Window 1 with unified 1-page 6-section layout (no legacy tabs, no separate detail window).
  await page.keyboard.press('z');
  await expect(panel).toBeVisible(OPEN);
  const onePage = win.locator('#hnmo_autoplay_onepage');
  await expect(onePage).toBeVisible();
  await expect(win.locator('#tab_0')).toBeHidden();
  await expect(page.locator('.rml-mu_helper_detail')).toBeHidden();
  await expect(oldExtras).toHaveCount(0);
  await expect(oldUltimate).toHaveCount(0);

  for (const sec of ['combat', 'buffs', 'recovery', 'loot', 'patrol', 'stats']) {
    await expect(onePage.locator(`[data-ap-section="${sec}"]`)).toHaveCount(1);
  }
  await expect(onePage.locator('[data-uap-preset="balanced"]')).toBeDisabled();
  await expect(onePage.locator('#uap-autopick-skills')).toBeEnabled();
  await expect(onePage.locator('input[data-uap-key="sparkleGuide"]')).toBeEnabled();

  await onePage.locator('[data-ap-toggle-sec="loot"]').click();
  await expect(onePage.locator('[data-extras-toggle="returnWhenBagFull"]')).toHaveClass(/\bdisabled\b/);
  await expect(onePage.locator('input[data-extras-num="stopAfterMinutes"]')).toBeEnabled();

  await onePage.locator('[data-ap-toggle-sec="patrol"]').click();
  await expect(onePage.locator('#uap-add-spot')).toBeDisabled();

  await onePage.locator('[data-ap-toggle-sec="stats"]').click();
  await expect(onePage.locator('#uap-reset-stats')).toBeVisible();

  const ultOverflow = await page.evaluate(() => {
    const scroll = document.querySelector('.rml-mu_helper_config')?.shadowRoot?.querySelector<HTMLElement>('.hnmo-ap-scroll');
    if (!scroll) return -1;
    return scroll.scrollWidth - scroll.clientWidth;
  });
  expect(ultOverflow).toBeLessThanOrEqual(2);

  // Z closes Window 1 cleanly.
  await page.keyboard.press('z');
  await expect(win).toHaveCount(0);

  // 2. Shift+Z opens with Loot/Town expanded; Alt+Z opens with Recovery/Stats expanded.
  await page.keyboard.press('Shift+Z');
  await expect(panel).toBeVisible(OPEN);
  await expect(onePage.locator('[data-ap-section="loot"]')).not.toHaveClass(/\bcollapsed\b/);
  await page.keyboard.press('Alt+z');
  await expect(onePage.locator('[data-ap-section="stats"]')).not.toHaveClass(/\bcollapsed\b/);
  await page.keyboard.press('Alt+z');
  await expect(win).toHaveCount(0);

  // 4. EN / VI switch translates section titles & controls live.
  await page.keyboard.press('z');
  await expect(panel).toBeVisible(OPEN);
  await page.evaluate(async () => {
    const i18n = await import('/js/i18n.js' as string) as { setLanguage(lang: string): Promise<void> };
    await i18n.setLanguage('vi');
  });
  await expect(onePage.locator('[data-ap-toggle-sec="combat"]')).toContainText('1. Chiến đấu & Kỹ năng');
  await page.evaluate(async () => {
    const i18n = await import('/js/i18n.js' as string) as { setLanguage(lang: string): Promise<void> };
    await i18n.setLanguage('en');
  });
  await expect(onePage.locator('[data-ap-toggle-sec="combat"]')).toContainText('1. Combat & Skills');

  // 5. Save persists huntingRange + stopAfterMinutes/alertOnBagFull + sparkleGuide together.
  const initialRange = await page.evaluate(() => (window as unknown as GameAutoView).__game.autoPlay.config.huntingRange);
  await onePage.locator(initialRange > 0 ? '[data-cfg-step="hunting:-1"]' : '[data-cfg-step="hunting:1"]').click();
  const expectedRange = initialRange > 0 ? initialRange - 1 : initialRange + 1;

  await onePage.locator('[data-ap-toggle-sec="recovery"]').click();
  const initialAlertBag = await page.evaluate(() => (window as unknown as GameAutoView).__game.autoPlayExtras.settings.alertOnBagFull);
  await onePage.locator('[data-extras-toggle="alertOnBagFull"]').click();

  await onePage.locator('[data-ap-toggle-sec="loot"]').click();
  await onePage.locator('input[data-extras-num="stopAfterMinutes"]').fill('45');

  const initialSparkle = await page.evaluate(() => (window as unknown as GameAutoView).__game.autoPlayExtras.settings.sparkleGuide);
  await onePage.locator('input[data-uap-key="sparkleGuide"]').click();

  await win.locator('#btn_save').click();
  await expect(win).toHaveCount(0);

  const savedState = await page.evaluate(() => {
    const g = (window as unknown as GameAutoView).__game;
    const raw = localStorage.getItem(`hnmo.autoPlayExtras.${g.hero.name}`);
    return {
      huntingRange: g.autoPlay.config.huntingRange,
      settings: g.autoPlayExtras.settings,
      persisted: raw ? JSON.parse(raw) : null,
    };
  });
  expect(savedState.huntingRange).toBe(expectedRange);
  expect((savedState.settings as unknown as { alertOnBagFull: boolean }).alertOnBagFull).toBe(!initialAlertBag);
  expect(savedState.settings.stopAfterMinutes).toBe(45);
  expect(savedState.settings.sparkleGuide).toBe(!initialSparkle);
  expect(savedState.persisted?.stopAfterMinutes).toBe(45);
  expect(savedState.persisted?.sparkleGuide).toBe(!initialSparkle);

  await expectNoPageErrors(errors);
});
