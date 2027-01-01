import { test, expect } from '@playwright/test';

test.describe('Offline Character Build Planner (website & phone)', () => {
  test('build-planner.html works across all 4 realms, classes, points, results, EN/VI, and mobile viewport', async ({ page }) => {
    await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
    await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));
    await page.route('**/data/seasons.json', (route) => route.fulfill({
      json: {
        classic: { enabled: true },
        s6: { enabled: true },
        s9: { enabled: true },
        arena: { enabled: true },
      },
    }));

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

  test('build-planner.html shows only the single running season when seasons.json has one active', async ({ page }) => {
    await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
    await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));
    await page.route('**/data/seasons.json', (route) => route.fulfill({
      json: {
        s6: { enabled: true },
        classic: { enabled: false },
        s9: { enabled: false },
        arena: { enabled: false },
      },
    }));

    await page.goto('/build-planner.html');
    await expect(page.locator('.bp-realm-btn[data-realm="s6"]')).toBeVisible();
    await expect(page.locator('.bp-realm-btn[data-realm="classic"]')).toBeHidden();
    await expect(page.locator('.bp-realm-btn[data-realm="s9"]')).toBeHidden();
    await expect(page.locator('.bp-realm-btn[data-realm="arena"]')).toBeHidden();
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

  test('loading a saved build loads the target season host numbers and rejects missing classes without switching to DW', async ({ page }) => {
    await page.route('**/website/settings', (route) => route.fulfill({ json: { theme: 'classic' } }));
    await page.route('**/game-name.json', (route) => route.fulfill({ json: { name: 'HNMO' } }));
    await page.route('**/website/build-calculator**', (route) => route.fulfill({ status: 503 }));
    await page.route('**/website/server-guide**', (route) => route.fulfill({ status: 503 }));
    await page.route('**/website/resets**', (route) => route.fulfill({ status: 503 }));

    await page.addInitScript(() => {
      localStorage.setItem('hnmo.planner.v1.config.s6', JSON.stringify({ maxLevel: 400, pointsPerReset: 500 }));
      localStorage.setItem('hnmo.planner.v1.config.s9', JSON.stringify({ maxLevel: 450, pointsPerReset: 900, pointsPerLevel: { DK: 8 } }));
      localStorage.setItem('hnmo.planner.v1.presets', JSON.stringify([
        {
          id: 'p-s9',
          name: 'S9 DK',
          classCode: 'DK',
          realmKey: 's9',
          level: 450,
          resets: 1,
          stats: { str: 28, agi: 20, vit: 25, ene: 10, cmd: 0 },
          updatedAtUtc: '2027-01-01T00:00:00.000Z',
        },
        {
          id: 'p-bad-classic-dl',
          name: 'Bad Classic DL',
          classCode: 'DL',
          realmKey: 'classic',
          level: 350,
          resets: 0,
          stats: { str: 26, agi: 20, vit: 20, ene: 15, cmd: 25 },
          updatedAtUtc: '2027-01-01T00:00:00.000Z',
        },
      ]));
    });

    await page.goto('/build-planner.html');
    await page.locator('.bp-preset-load', { hasText: 'S9 DK' }).click();
    await expect(page.locator('.bp-level')).toHaveAttribute('max', '450');
    await expect(page.locator('.bp-level')).toHaveValue('450');
    // 449 * 8 + 900 = 4492
    await expect(page.locator('.bp-pts-available')).toContainText('4,492');

    // Disallowed class in Classic stays on DK (does NOT silently switch to DW) and shows error.
    await page.locator('.bp-preset-load', { hasText: 'Bad Classic DL' }).click();
    await expect(page.locator('.bp-class')).toHaveValue('DK');
    await expect(page.locator('.bp-status')).toContainText('does not exist in Classic 0.97d');
  });
});
