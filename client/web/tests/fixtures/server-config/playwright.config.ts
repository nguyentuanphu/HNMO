import { defineConfig } from '@playwright/test';

process.env.HNMO_DEVELOPER_HUB ??= 'off';

export default defineConfig({
  testDir: '.',
  workers: 1,
  retries: 0,
  timeout: 10_000,
  reporter: 'list',
});
