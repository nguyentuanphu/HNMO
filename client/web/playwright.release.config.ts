import { defineConfig } from '@playwright/test';

process.env.HNMO_DEVELOPER_HUB ??= 'off';

export default defineConfig({
  testDir: './tests/release',
  timeout: 15 * 60_000,
  workers: 1,
  retries: 0,
  reporter: 'list',
  use: {
    baseURL: process.env.BASE_URL ?? 'http://127.0.0.1:8081',
    viewport: { width: 1280, height: 720 },
    serviceWorkers: 'block',
    screenshot: 'only-on-failure',
  },
});
