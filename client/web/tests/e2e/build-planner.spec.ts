import { test, expect } from '@playwright/test';

test.describe('Offline Character Build Planner (website & phone)', () => {
  test('build-planner.html works across all 4 realms, classes, points, results, EN/VI, and mobile viewport', async ({ page }) => {
    await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
    await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));

    await page.goto('/build-planner.html');

    // Four realms all present and interactive
    for (const realm of ['classic', 's6', 's9', 'arena']) {
      await expect(page.locator(`.bp-realm-btn[data-realm="${realm}"]`)).toBeVisible();
    }

    // Switch to Classic: restricts to 4 classes and level cap 350
    await page.locator('.bp-realm-btn[data-realm="classic"]').click();
    await expect(page.locator('.bp-class option')).toHaveCount(4);
    await expect(page.locator('.bp-level')).toHaveAttribute('max', '350');

    // Switch to Arena: allows all 7 classes and level cap 400
    await page.locator('.bp-realm-btn[data-realm="arena"]').click();
    await expect(page.locator('.bp-class option')).toHaveCount(7);
    await expect(page.locator('.bp-level')).toHaveAttribute('max', '400');

    // Switch to DL: Command input becomes visible & enabled
    await page.locator('.bp-class').selectOption('DL');
    await expect(page.locator('.bp-cmd-wrap')).toBeVisible();
    await page.locator('.bp-stat[data-stat="cmd"]').fill('500');
    await expect(page.locator('.bp-results-grid')).toContainText('Attack');

    // Save local build & verify preset appears
    await page.locator('.bp-name').fill('Arena DL');
    await page.locator('.bp-save').click();
    await expect(page.locator('.bp-presets-list')).toContainText('Arena DL');
    await expect(page.locator('.bp-code')).toHaveValue(/^hnmo-b1\./);

    // Switch to VI and verify localization
    await page.locator('.bp-lang-btn[data-bp-lang="vi"]').click();
    await expect(page.locator('.bp-title')).toContainText('Bảng Tính Chỉ Số');

    // Check desktop & phone viewports for zero horizontal overflow
    for (const width of [1280, 375]) {
      await page.setViewportSize({ width, height: 844 });
      const fits = await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth);
      expect(fits, `horizontal overflow at ${width}px`).toBe(true);
    }
  });

  test('phone/game login screen opens Build Planner overlay offline without leaving page', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 844 });
    await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
    await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));

    await page.goto('/index.html');
    await page.locator('#loginPlanner').click();
    const overlay = page.locator('#plannerOverlay');
    await expect(overlay).toBeVisible();
    await overlay.locator('.bp-realm-btn[data-realm="s9"]').click();
    await overlay.locator('.bp-class').selectOption('SUM');
    await expect(overlay.locator('.bp-results-grid')).toContainText('Magic Attack');
    await overlay.locator('.close').click();
    await expect(overlay).toBeHidden();
  });
});
