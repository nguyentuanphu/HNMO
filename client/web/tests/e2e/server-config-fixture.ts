import { expect, test as base, type Browser, type Locator, type Page, type TestInfo } from '@playwright/test';

const adminUrl = process.env.ADMIN_URL ?? 'http://127.0.0.1:8095';
const gameUrl = process.env.BASE_URL ?? 'http://127.0.0.1:8081';
const adminReadyTimeout = 120_000;
const restoreTimeout = 180_000;

type ServerConfig = {
  register: (restore: () => Promise<void>) => void;
  write: (operation: () => Promise<void>) => Promise<void>;
};

export const test = base.extend<{ serverConfig: ServerConfig }>({
  serverConfig: [async ({}, use) => {
    let pending: Promise<void> | undefined;
    let restore: (() => Promise<void>) | undefined;
    try {
      await use({
        register(rollback) {
          if (restore) throw new Error('Register one server configuration snapshot per test.');
          restore = rollback;
        },
        write(operation) {
          if (!restore) throw new Error('Capture a server configuration snapshot before writing.');
          const result = Promise.resolve(pending).then(operation);
          // Wait for the write to settle before restoring, even if the test body times out.
          // The caller receives the original rejection.
          pending = result.then(() => undefined, () => undefined);
          return result;
        },
      });
    } finally {
      await pending;
      if (restore) {
        await restore();
        console.log('[server-config] restored and verified');
      }
    }
  }, { timeout: restoreTimeout }],
});

export function requireIsolatedDemo(): void {
  test.skip(process.env.HNMO_E2E_ISOLATED_DEMO !== '1', 'Requires a fresh, exclusive local demo server.');
  for (const url of [adminUrl, gameUrl]) {
    if (!['localhost', '127.0.0.1', '[::1]'].includes(new URL(url).hostname)) {
      throw new Error('Admin and game URLs must both point to the local isolated demo.');
    }
  }
}

export async function openAdmin(page: Page, path: string, ready: string): Promise<void> {
  const url = new URL(path, adminUrl).href;
  await page.goto(url, { waitUntil: 'networkidle', timeout: 30_000 });
  const user = process.env.ADMIN_USER;
  const password = process.env.ADMIN_PASSWORD;
  await expect(async () => {
    const control = page.locator(ready);
    const interactive = page.locator('[data-circuit="1"]');
    if (await interactive.isVisible() && await control.isVisible()) return;
    if (user && password && await page.locator('#login-name').isVisible()) {
      // The prerendered login form can appear before its interactive circuit starts.
      await page.locator('#login-name').fill(user);
      await page.locator('#login-password').fill(password);
      await page.locator('button[type=submit]').first().click();
      await page.locator('#login-name').waitFor({ state: 'hidden', timeout: 5_000 });
      if (!await control.isVisible()) await page.goto(url, { waitUntil: 'networkidle', timeout: 15_000 });
    }
    await expect(interactive).toBeVisible({ timeout: 5_000 });
    await expect(control).toBeVisible({ timeout: 5_000 });
  }).toPass({ timeout: adminReadyTimeout });
}

export async function withAdminPage<T>(browser: Browser, action: (page: Page) => Promise<T>): Promise<T> {
  // Keep the admin write and restore independent of the test's page/context fixtures.
  const context = await browser.newContext();
  context.setDefaultTimeout(15_000);
  try {
    return await action(await context.newPage());
  } finally {
    await context.close();
  }
}

/** Opens one entry of a list ("details.edit-row") if it is closed; its fields can only be used while it is open. */
export async function openRow(row: Locator): Promise<Locator> {
  if (await row.getAttribute('open') === null) await row.locator('.edit-row__text').first().click();
  await expect(row).toHaveAttribute('open');
  return row;
}

export async function saveAdmin(page: Page, button: string, confirmation: RegExp, confirmationSelector?: string): Promise<void> {
  await page.locator(button).click();
  const status = confirmationSelector
    ? page.locator(confirmationSelector).filter({ hasText: confirmation })
    : page.getByText(confirmation, { exact: false });
  await expect(status).toBeVisible({ timeout: 15_000 });
  await expect(page.locator(button)).toBeEnabled({ timeout: 15_000 });
  await expect(page.locator('#blazor-error-ui')).toBeHidden();
}

export function formValues(fields: Locator): Promise<(string | boolean)[]> {
  return fields.evaluateAll(elements => elements.map(element => {
    const input = element as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement;
    return input instanceof HTMLInputElement && input.type === 'checkbox' ? input.checked : input.value;
  }));
}

export async function injectConfigFault(stage: 'setup' | 'timeout', info: TestInfo): Promise<void> {
  if (process.env.HNMO_E2E_CONFIG_FAULT !== stage) return;
  console.log(`[server-config] injected ${stage} fault after confirmed save`);
  if (stage === 'setup') throw new Error('Injected setup failure after confirmed save');
  info.setTimeout(1);
  await new Promise<never>(() => {});
}
