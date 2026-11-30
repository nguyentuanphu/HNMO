// The host sets up bank top-ups on the admin panel (Bank top-ups), a player asks for a transfer code on the top-up
// page, the host presses Received, and the player's page shows the coins as added. Demo server and bridge.
// It changes the bank settings (accounts, rate, switch) and credits coins to a player, and the coins cannot be taken
// back: run it only on a fresh, isolated demo server (HNMO_E2E_ISOLATED_DEMO=1). The settings are put back (and read
// back) after the test, even when it fails.
import { expect, type Page } from '@playwright/test';
import { injectConfigFault, openAdmin, requireIsolatedDemo, saveAdmin, test, withAdminPage } from './server-config-fixture.js';

const bankPath = '/bank-topups';
const ready = '#bank-settings';
const saved = /Saved\.|Đã lưu\./;

test.describe.configure({ retries: 0 });
test.beforeEach(requireIsolatedDemo);

interface BankAccount { bin: string; number: string; holder: string; shown: boolean }
interface BankSettings {
  active: boolean;
  holder: string;
  rate: string;
  minimum: string;
  coin: string;
  prefix: string;
  casso: string;
  sepay: string;
  accounts: BankAccount[];
}

const accountRows = (page: Page) => page.locator('#bank-accounts tr.bank-account');

async function readSettings(page: Page): Promise<BankSettings> {
  await openAdmin(page, bankPath, ready);
  const value = (selector: string) => page.locator(selector).inputValue();
  const accounts = await accountRows(page).evaluateAll(rows => rows.map(row => {
    const pick = (row.querySelector('.bank-pick') as HTMLSelectElement).value;
    const own = row.querySelector('.bank-bin') as HTMLInputElement | null;
    return {
      bin: pick === 'other' ? own?.value ?? '' : pick,
      number: (row.querySelector('.bank-number') as HTMLInputElement).value,
      holder: (row.querySelector('.bank-holder') as HTMLInputElement).value,
      shown: (row.querySelector('.bank-shown') as HTMLInputElement).checked,
    };
  }));
  return {
    active: await page.locator('#bank-active').isChecked(),
    holder: await value('#bank-holder-default'),
    rate: await value('#bank-rate'),
    minimum: await value('#bank-minimum'),
    coin: await value('#bank-coin'),
    prefix: await value('#bank-prefix'),
    casso: await value('#bank-casso'),
    sepay: await value('#bank-sepay'),
    accounts,
  };
}

async function fill(page: Page, selector: string, text: string): Promise<void> {
  const input = page.locator(selector);
  await input.fill(text);
  await input.press('Tab');
}

// Puts the whole settings form into the given state and saves it. The page is server-rendered first: the clicks are
// repeated until the live circuit answers.
async function writeSettings(page: Page, settings: BankSettings): Promise<void> {
  await openAdmin(page, bankPath, ready);
  const rows = accountRows(page);
  await expect(async () => {
    // The QR preview column overlaps the row buttons at this width: send the click to the button itself.
    if (await rows.count() > 0) await rows.first().locator('button.btn-outline-danger').dispatchEvent('click');
    await expect(rows).toHaveCount(0, { timeout: 1_000 });
  }).toPass({ timeout: 60_000 });
  for (const [index, account] of settings.accounts.entries()) {
    await page.locator('#bank-add').click();
    await expect(rows).toHaveCount(index + 1);
    const row = rows.nth(index);
    const listed = await row.locator('.bank-pick option').evaluateAll((options, bin) => options.some(option => (option as HTMLOptionElement).value === bin), account.bin);
    await row.locator('.bank-pick').selectOption(listed ? account.bin : 'other');
    if (!listed) {
      await row.locator('.bank-bin').fill(account.bin);
      await row.locator('.bank-bin').press('Tab');
    }
    await row.locator('.bank-number').fill(account.number);
    await row.locator('.bank-number').press('Tab');
    await row.locator('.bank-holder').fill(account.holder);
    await row.locator('.bank-holder').press('Tab');
    await row.locator('.bank-shown').setChecked(account.shown);
  }
  await fill(page, '#bank-holder-default', settings.holder);
  await fill(page, '#bank-rate', settings.rate);
  await fill(page, '#bank-minimum', settings.minimum);
  await page.locator('#bank-coin').selectOption(settings.coin);
  await fill(page, '#bank-prefix', settings.prefix);
  await fill(page, '#bank-casso', settings.casso);
  await fill(page, '#bank-sepay', settings.sepay);
  await page.locator('#bank-active').setChecked(settings.active);
  await saveAdmin(page, '#bank-save', saved);
}

test('a player gets a VietQR transfer code and the host confirms it once', async ({ browser, page, serverConfig }, info) => {
  test.setTimeout(6 * 60_000);
  const initial = await withAdminPage(browser, readSettings);
  // Registered before the first write: the settings come back (and are read back) even if this test fails or times out.
  serverConfig.register(() => withAdminPage(browser, async admin => {
    await writeSettings(admin, initial);
    expect(await readSettings(admin), 'bank settings restored').toEqual(initial);
  }));

  // The host sets up one bank account and switches top-ups on.
  await serverConfig.write(() => withAdminPage(browser, async admin => {
    await openAdmin(admin, bankPath, ready);
    const rows = accountRows(admin);
    await expect(async () => {
      if (await rows.count() === 0) await admin.locator('#bank-add').click();
      await expect(rows.first()).toBeVisible({ timeout: 1_000 });
    }).toPass({ timeout: 60_000 });
    const row = rows.first();
    await row.locator('.bank-pick').selectOption('970422');
    await row.locator('.bank-number').fill('0909123456');
    await row.locator('.bank-number').press('Tab');
    await admin.locator('#bank-holder-default').fill('NGUYEN VAN A');
    await admin.locator('#bank-holder-default').press('Tab');
    await admin.locator('#bank-active').check();
    await expect(admin.locator('#bank-preview svg')).toBeVisible();
    await saveAdmin(admin, '#bank-save', saved);
  }));
  await injectConfigFault('setup', info);
  await injectConfigFault('timeout', info);

  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/topup.html');
  await expect(page.locator('#topup')).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('#banks button')).toHaveText(['MB Bank']);
  await page.fill('#account', 'test2');
  await page.fill('#amount', '50000');
  await page.locator('#create').click();
  const code = page.locator('#message');
  await expect(code).toHaveText(/^HNMO[A-Z2-9]{6}$/, { timeout: 20_000 });
  const transferCode = await code.textContent() ?? '';
  await expect(page.locator('#qr')).toBeVisible();
  expect(await page.locator('#qr').getAttribute('data-vietqr')).toContain(transferCode);
  await expect(page.locator('#statusText')).toHaveClass(/pending/);
  await expect(page.locator('#history .history-row')).toHaveCount(1);
  const width = await page.evaluate(() => document.documentElement.scrollWidth);
  expect(width).toBeLessThanOrEqual(390);

  // The host sees the money and presses Received: the coins are added once (this credit stays on the demo).
  await serverConfig.write(() => withAdminPage(browser, async admin => {
    await openAdmin(admin, bankPath, ready);
    await admin.locator('#bank-refresh').click();
    const topUp = admin.locator(`#bank-topups tr.bank-topup[data-code="${transferCode}"]`);
    await expect(topUp).toBeVisible();
    await topUp.locator('.bank-received').click();
    await admin.locator('#bank-filter').selectOption('credited');
    await expect(admin.locator(`#bank-topups tr.bank-topup[data-code="${transferCode}"]`)).toBeVisible({ timeout: 20_000 });
  }));

  await page.reload();
  await expect(page.locator('#history .state.credited')).toHaveCount(1, { timeout: 30_000 });
});
