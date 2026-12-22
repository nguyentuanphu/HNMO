import { defineConfig } from '@playwright/test';
import { loopbackHubOrOff } from './tests/release/b9-b10-helpers.mjs';

// Never the real hub: only a loopback address (the black hole of the B10 soak) may come from the shell.
process.env.HNMO_DEVELOPER_HUB = loopbackHubOrOff(process.env.HNMO_DEVELOPER_HUB);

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
