// Own Playwright config for the NPC sweep probe. The default client/web config (testDir tests/e2e) and the
// "Web game tests" workflow never see it; run it only by name (see README.md).
import { defineConfig } from '@playwright/test';

process.env.HNMO_DEVELOPER_HUB ??= 'off';

export default defineConfig({
  testDir: '.',
  testMatch: 'npc-sweep.spec.ts',
  timeout: 5 * 60_000,
  expect: { timeout: 60_000 },
  workers: 1, // one game server and one account: the maps run one after another
  retries: 0,
  reporter: 'list',
  use: {
    baseURL: process.env.BASE_URL ?? 'http://127.0.0.1:8081',
    viewport: { width: 1280, height: 720 },
    serviceWorkers: 'block',
    screenshot: 'off',
    trace: 'off',
    launchOptions: {
      args: ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--no-proxy-server'],
    },
  },
});
