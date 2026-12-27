// Host profile "Tailscale cho người chơi" card: checks Vietnamese copy, light/dark themes,
// 390px mobile 44px touch targets and no horizontal overflow, and captures screenshots.
import { mkdirSync } from 'node:fs';
import { expect, test, type Page } from '@playwright/test';

const adminUrl = (process.env.ADMIN_URL ?? 'http://127.0.0.1:8095').replace(/\/$/, '');
const shots = process.env.ADMIN_SHOTS ?? 'test-results/tailscale-card';

test.use({ baseURL: adminUrl, deviceScaleFactor: 1 });

function watchErrors(page: Page): string[] {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  page.on('console', (message) => {
    if (message.type() === 'error' && !/favicon/i.test(message.text())) {
      errors.push(`${message.text()} (${message.location().url})`);
    }
  });
  return errors;
}

for (const width of [390, 1366]) {
  for (const theme of ['light', 'dark'] as const) {
    test(`host profile tailscale card renders in Vietnamese at ${width}px (${theme})`, async ({ browser }) => {
      mkdirSync(shots, { recursive: true });
      const height = width === 390 ? 844 : 768;
      const context = await browser.newContext({
        baseURL: adminUrl,
        viewport: { width, height },
        deviceScaleFactor: 1,
      });

      try {
        const page = await context.newPage();
        const errors = watchErrors(page);

        await page.goto('/Culture/Set?culture=vi&redirectUri=%2Fhost-profile', { waitUntil: 'networkidle' });
        await page.goto(`/Theme/Set?theme=${theme}&redirectUri=%2Fhost-profile`, { waitUntil: 'networkidle' });

        await expect(page.locator('html')).toHaveAttribute('data-bs-theme', theme);
        await expect(page.locator('html')).toHaveAttribute('lang', /^vi/i);
        await expect(page.locator('[data-circuit="1"]')).toBeVisible({ timeout: 30_000 });

        const card = page.locator('#profile-tailscale-players');
        await expect(card).toBeVisible({ timeout: 30_000 });
        await expect(card.locator('#profile-tailscale-players-title')).toHaveText('Tailscale cho người chơi');
        await expect(card.locator('label[for="tailscale-players"]')).toHaveText('Hiện Tailscale cho người chơi');
        await expect(card.locator('#tailscale-players-state')).toBeVisible();

        const stateText = await card.locator('#tailscale-players-state').innerText();
        expect(stateText.trim().length).toBeGreaterThan(0);
        expect(stateText).not.toContain('máy chủ này');
        expect(stateText).not.toContain('||');

        const scrollWidth = await page.evaluate(() => document.documentElement.scrollWidth);
        expect(scrollWidth).toBeLessThanOrEqual(width);

        if (width === 390) {
          const switchRowBox = await card.locator('.hn-tailscale-switch').boundingBox();
          const labelBox = await card.locator('label[for="tailscale-players"]').boundingBox();
          expect(switchRowBox?.height ?? 0).toBeGreaterThanOrEqual(44);
          expect(labelBox?.height ?? 0).toBeGreaterThanOrEqual(44);
        }

        await card.scrollIntoViewIfNeeded();
        await page.evaluate(() => document.fonts?.ready);
        await card.screenshot({ path: `${shots}/tailscale-card-${width}-${theme}-vi.png` });
        await page.screenshot({ path: `${shots}/host-profile-${width}-${theme}-vi.png` });

        await expect(page.locator('#blazor-error-ui')).toBeHidden();
        expect(errors, errors.join('\n')).toEqual([]);
      } finally {
        await context.close();
      }
    });
  }
}
