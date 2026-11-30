// Real-ticket reconnect audit (tests/reconnect-real): its own config, so the normal suite never runs it and it never
// runs against anything but the isolated loopback stack of tests/reconnect-real/stack.sh.
//   HNMO_DEVELOPER_HUB=off BASE_URL=http://127.0.0.1:8081 npx playwright test -c playwright.reconnect-real.config.ts --workers=1
import { defineConfig } from '@playwright/test';

process.env.HNMO_DEVELOPER_HUB = 'off';

export default defineConfig({
  testDir: 'tests/reconnect-real',
  testMatch: /.*\.spec\.ts/,
  timeout: 25 * 60_000,
  expect: { timeout: 60_000 },
  workers: 1,
  retries: 0,
  fullyParallel: false,
  reporter: [['list']],
  outputDir: 'test-results/reconnect-real/output',
  use: {
    baseURL: process.env.BASE_URL ?? 'http://127.0.0.1:8081',
    viewport: { width: 1280, height: 720 },
    browserName: 'chromium',
    // Playwright's page.route and routeWebSocket never see requests a service worker answers.
    serviceWorkers: 'block',
    // Nothing that could keep a cookie, ticket, URL fragment or payload.
    trace: 'off',
    video: 'off',
    screenshot: 'off',
    // HNMO_CHROME: a Chrome binary to use when Playwright's own browser is not installed.
    launchOptions: { executablePath: process.env.HNMO_CHROME || undefined, args: ['--use-gl=angle', '--use-angle=swiftshader'] },
  },
});
