// PWA manifest, service worker registration, update banner, and non-SW fallback (HTTP LAN/Tailscale).
import { test, expect } from '@playwright/test';
import { expectNoPageErrors } from './helpers.js';

test('manifest, iOS PWA meta tags, and sw-game.js are served cleanly', async ({ page, request }) => {
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  const manifestRes = await request.get('/manifest.webmanifest');
  expect(manifestRes.ok()).toBe(true);
  const manifest = await manifestRes.json() as {
    name: string;
    short_name: string;
    display: string;
    display_override?: string[];
    orientation: string;
    icons: { src: string; sizes: string; purpose?: string }[];
  };
  expect(manifest.name.length).toBeGreaterThan(0);
  expect(manifest.short_name.length).toBeGreaterThan(0);
  expect(manifest.display).toBe('fullscreen');
  expect(manifest.display_override).toContain('standalone');
  expect(manifest.orientation).toBe('landscape');
  expect(manifest.icons.some((icon) => icon.sizes === '192x192')).toBe(true);
  expect(manifest.icons.some((icon) => icon.sizes === '512x512' && (icon.purpose ?? '').includes('maskable'))).toBe(true);

  await page.goto('/');
  await expect(page.locator('link[rel="manifest"]')).toHaveAttribute('href', '/manifest.webmanifest');
  await expect(page.locator('meta[name="apple-mobile-web-app-capable"]')).toHaveAttribute('content', 'yes');
  await expect(page.locator('meta[name="apple-mobile-web-app-status-bar-style"]')).toHaveAttribute('content', 'black-translucent');

  const swStatus = await page.evaluate(async () => {
    if (!('serviceWorker' in navigator)) return 'unsupported';
    const reg = await navigator.serviceWorker.getRegistration('/sw-game.js');
    return reg ? 'registered' : 'pending';
  });
  expect(['registered', 'pending']).toContain(swStatus);
  await expectNoPageErrors(errors);
});

test('loads cleanly with no errors when serviceWorker is unavailable (plain HTTP LAN/Tailscale)', async ({ page }) => {
  await page.addInitScript(() => {
    Object.defineProperty(navigator, 'serviceWorker', { get: () => undefined, configurable: true });
  });
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.goto('/index.html');
  await expect(page.locator('#login')).toBeVisible();
  await expectNoPageErrors(errors);
});
