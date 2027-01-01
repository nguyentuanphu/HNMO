// The three AdminPanel setup steps (/create-host-account, /setup, /finish-setup) against ADMIN_URL
// (default http://127.0.0.1:8095): verifies each step loads without Blazor/page errors and fits
// cleanly on desktop (1280x720) and phone (390x844).
import { test, expect, type Page } from '@playwright/test';

const adminUrl = (process.env.ADMIN_URL ?? 'http://127.0.0.1:8095').replace(/\/$/, '');

test.use({ baseURL: adminUrl, viewport: { width: 1280, height: 720 }, deviceScaleFactor: 1 });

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

const SETUP_STEPS = [
  { name: 'create-host-account', path: '/create-host-account' },
  { name: 'setup', path: '/setup' },
  { name: 'finish-setup', path: '/finish-setup' },
] as const;

for (const step of SETUP_STEPS) {
  test(`setup step ${step.name} renders cleanly without errors or horizontal overflow`, async ({ page }) => {
    const errors = watchErrors(page);
    for (const vp of [{ width: 1280, height: 720 }, { width: 390, height: 844 }]) {
      await page.setViewportSize(vp);
      const response = await page.goto(step.path, { waitUntil: 'networkidle' });
      expect(response?.status() ?? 0).toBeLessThan(500);
      await expect(page.locator('#blazor-error-ui')).toBeHidden();
      await expect(page.locator('body')).not.toBeEmpty();
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1);
      expect(overflow, `${step.path} overflow at ${vp.width}x${vp.height}`).toBe(false);
    }
    expect(errors, errors.join('\n')).toEqual([]);
  });
}
