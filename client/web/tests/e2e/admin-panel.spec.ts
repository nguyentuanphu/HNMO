// The admin panel (ADMIN_URL, default the local server's panel on 127.0.0.1:8095): its main pages
// render without errors, the sidebar reaches every kind of game data, an edit page and the plugin
// settings dialog open, and the layout works on a phone and in dark mode. Run against a server
// whose panel needs no login (a local save without admin users). Nothing is saved.
import { test, expect, type Page } from '@playwright/test';

const adminUrl = (process.env.ADMIN_URL ?? 'http://127.0.0.1:8095').replace(/\/$/, '');
const shots = process.env.ADMIN_SHOTS ?? 'test-results';

test.use({ baseURL: adminUrl, viewport: { width: 1280, height: 720 }, deviceScaleFactor: 1 });

/** Collects page errors and failed Blazor circuits of a page. */
function watchErrors(page: Page): string[] {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  page.on('console', (message) => {
    if (message.type() === 'error' && !/favicon/i.test(message.text())) errors.push(`${message.text()} (${message.location().url})`);
  });
  return errors;
}

/** Opens a page of the panel and waits until the interactive circuit has rendered it. */
async function open(page: Page, path: string): Promise<void> {
  await page.goto(path, { waitUntil: 'networkidle' });
  await expect(page.locator('.sidebar .hn-brand')).toBeVisible();
}

/** Checks that the page shows no error: no Blazor error bar, no page errors. */
async function expectHealthy(page: Page, errors: string[]): Promise<void> {
  await expect(page.locator('#blazor-error-ui')).toBeHidden();
  expect(errors, errors.join('\n')).toEqual([]);
}

/** The visible data rows of the first table on the page (the grids keep empty rows for paging). */
function dataRows(page: Page) {
  return page.locator('article.content table tbody tr:visible');
}

test('home shows the dashboard with servers, players, accounts and shortcuts', async ({ page }) => {
  const errors = watchErrors(page);
  await open(page, '/');
  await expect(page.locator('h1')).toHaveText(/Dashboard/);
  await expect(page.locator('.dashboard-statistics .card')).toHaveCount(4);
  await expect(page.locator('.list-group-item').first()).toBeVisible();
  await expect(page.locator('.quick-link')).not.toHaveCount(0);
  // The menu groups by the order of a host's work (N130).
  for (const section of ['Start here', 'Identity & Website', 'Connection & Server', 'Payments & VIP', 'Team & Access', 'Shared (all seasons)', 'Players (this season)', 'Shops & trading', 'Events & rewards', 'Game rules', 'Items & crafting', 'World & NPCs', 'System', 'Help']) {
    await expect(page.locator('.sidebar .nav-section', { hasText: section })).toBeVisible();
  }
  // There is no Advanced group any more (owner decision, 6 Dec): its pages are in the groups they belong to.
  await expect(page.locator('.sidebar .hn-nav-group__name', { hasText: /^Advanced$/ })).toHaveCount(0);
  await page.screenshot({ path: `${shots}/admin-home.png` });
  await expectHealthy(page, errors);
});

test('the old addresses of merged pages open the merged page (i045)', async ({ page }) => {
  const errors = watchErrors(page);
  const moved: [string, RegExp, string][] = [
    ['/server-log', /\/server-logs\?tab=live$/, '#logs-tab-live'],
    ['/logfiles', /\/server-logs\?tab=files$/, '#logs-tab-files'],
    ['/hnmo-update', /\/updates\?tab=hnmo$/, '#updates-tab-hnmo'],
    ['/config-updates', /\/updates\?tab=data$/, '#updates-tab-data'],
    ['/merchants/legacy', /\/merchants$/, 'article.content h1'],
    ['/host', /\/#host-overview$/, 'article.content h1'],
  ];
  for (const [old, now, shown] of moved) {
    await open(page, old);
    await expect(page).toHaveURL(now);
    await expect(page.locator(shown).first()).toBeVisible();
  }
  // The scope badge of a page (i043).
  await expect(page.locator('#page-scope-badge')).toBeVisible();
  await expectHealthy(page, errors);
});

test('own pages of the plug-in features and the moved buttons (i046, i047)', async ({ page }) => {
  const errors = watchErrors(page);
  const pages: [string, string][] = [
    ['/coins-currencies', '#coins-goblin-points'],
    ['/stat-reset', '#stat-reset-settings'],
    ['/monster-strength', '#monster-strength-settings'],
    ['/server-announcements', '#server-announcements-settings'],
    ['/connection-limits', '#connection-limits-per-ip'],
    ['/payments', '#payments-totals'],
  ];
  for (const [path, card] of pages) {
    await open(page, path);
    await expect(page.locator(card)).toBeVisible({ timeout: 30_000 });
    await expect(page.locator('#page-scope-badge')).toBeVisible();
  }
  // Stop HNMO is on Server control; the Logs page links there; Accounts has no Email or VIP button.
  await open(page, '/server-control');
  await expect(page.locator('#server-control-stop-button')).toBeVisible();
  await open(page, '/server-logs');
  await expect(page.locator('#server-log-stop-moved')).toHaveAttribute('href', 'server-control');
  await open(page, '/accounts');
  await expect(page.locator('article.content a[href="email-settings"], article.content a[href="vip"]')).toHaveCount(0);
  await expectHealthy(page, errors);
});

test('accounts list and an account edit page', async ({ page }) => {
  const errors = watchErrors(page);
  await open(page, '/accounts');
  await expect(page.locator('h1')).toHaveText(/Accounts/);
  await expect(dataRows(page).nth(1)).toBeVisible({ timeout: 30_000 });
  await page.screenshot({ path: `${shots}/admin-accounts.png` });
  await page.locator('article.content a.btn-primary[href^="edit-account/"]').first().click();
  await expect(page.locator('h1')).toHaveText(/Edit/, { timeout: 30_000 });
  await expect(page.locator('article.content input.form-control:visible').nth(1)).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('.form-actions button[type=submit]')).toBeVisible();
  await page.screenshot({ path: `${shots}/admin-account-edit.png` });
  await expectHealthy(page, errors);
});

test('game configuration editor shows its fields', async ({ page }) => {
  const errors = watchErrors(page);
  await open(page, '/edit-config/HNMO.DataModel.Configuration.GameConfiguration/');
  await expect(page.locator('h1')).toHaveText(/Game Configuration/, { timeout: 30_000 });
  await expect.poll(() => page.locator('article.content form input').count(), { timeout: 60_000 }).toBeGreaterThan(10);
  await page.screenshot({ path: `${shots}/admin-game-configuration.png` });
  await expectHealthy(page, errors);
});

test('plugins list and the settings dialog of a plugin', async ({ page }) => {
  const errors = watchErrors(page);
  await open(page, '/plugins');
  await expect(page.locator('h1')).toHaveText(/Plugins/);
  await expect(dataRows(page).nth(1)).toBeVisible({ timeout: 30_000 });
  await page.locator('article.content button:has(.oi-cog)').first().click();
  const dialog = page.locator('.modal.show .modal-content');
  await expect(dialog).toBeVisible();
  await page.screenshot({ path: `${shots}/admin-plugin-dialog.png` });
  await dialog.locator('.btn-close, button:has-text("Cancel")').first().click();
  await expect(dialog).toBeHidden();
  await expectHealthy(page, errors);
});

// The raw data editors of the "Advanced: raw data" menu group (ConfigNavMenu.cs; NavMenuTests checks the menu itself).
const rawEditors = [
  'edit-config/HNMO.DataModel.Configuration.SystemConfiguration/',
  'edit-config/HNMO.DataModel.Configuration.GameConfiguration/',
  ...[
    'Skill', 'MasterSkillRoot', 'MagicEffectDefinition', 'CharacterClass', 'CashShopConfiguration',
    'MiniGameDefinition', 'CastleSiegeConfiguration', 'DuelConfiguration', 'JewelMix', 'DropItemGroup',
    'GameMapDefinition', 'MonsterDefinition', 'WarpInfo', 'GameClientDefinition', 'GameServerConfiguration',
  ].map((type) => `edit-config-grid/HNMO.DataModel.Configuration.${type}/`),
  ...[
    'LetterBody', 'GensMember', 'CashShopStorageItem', 'CastleSiegeData', 'CrywolfData',
  ].map((type) => `edit-config-grid/HNMO.DataModel.Entities.${type}/`),
  ...[
    'ItemDefinition', 'ItemOptionDefinition', 'ItemOptionType', 'ItemSetGroup', 'ItemOptionCombinationBonus',
    'ItemLevelBonusTable', 'ItemStatProfile', 'ItemPriceDefinition', 'ItemSlotType',
  ].map((type) => `edit-config-grid/HNMO.DataModel.Configuration.Items.${type}/`),
  ...[
    'ItemCrafting',
  ].map((type) => `edit-config-grid/HNMO.DataModel.Configuration.ItemCrafting.${type}/`),
  ...[
    'QuestDefinition',
  ].map((type) => `edit-config-grid/HNMO.DataModel.Configuration.Quests.${type}/`),
  ...[
    'AttributeDefinition', 'AttributeRelationship', 'ConstValueAttribute',
  ].map((type) => `edit-config-grid/HNMO.AttributeSystem.${type}/`),
];

test('the raw data editors are not in the menu and each of them opens a working page', async ({ page }) => {
  test.setTimeout(15 * 60_000);
  const errors = watchErrors(page);
  await open(page, '/');
  // Open every menu group, one click per render: without a signed-in Administrator who turned on "Show advanced
  // tools" (i330) no group lists a raw data editor.
  const groups = page.locator('.sidebar .hn-nav-group__toggle[aria-expanded="false"]');
  for (let closed = await groups.count(); closed > 0; closed = await groups.count()) {
    await groups.first().click();
    await expect(groups).toHaveCount(closed - 1);
  }
  await expect(page.locator('.sidebar a.nav-link').first()).toBeVisible();
  await expect(page.locator('.sidebar :is(.hn-nav-raw, a[href*="edit-config"])')).toHaveCount(0);
  const failures: string[] = [];
  for (const href of rawEditors) {
    const response = await page.goto(`/${href}`, { waitUntil: 'networkidle' });
    if (!response?.ok()) failures.push(`${href}: HTTP ${response?.status() ?? 'no response'}`);
    const broken = await page.locator('#blazor-error-ui').isVisible();
    // Some pages (map and terrain editors, setup, logs) have no heading but a canvas, form or card.
    const content = page.locator('article.content').locator(':is(h1, h2, h3, h4, canvas, form, table, .card, .alert, select)').first();
    const rendered = await content.isVisible({ timeout: 30_000 }).catch(() => false)
      || await content.waitFor({ state: 'visible', timeout: 30_000 }).then(() => true, () => false);
    if (broken || !rendered) failures.push(`${href}: ${broken ? 'error bar' : 'nothing rendered'}`);
    // The generic grids: the first entry opens in the editor.
    if (href.startsWith('edit-config-grid/')) {
      const edit = page.locator('article.content table tbody tr:visible a.btn-primary').first();
      if (await edit.count() > 0) {
        await edit.click();
        await expect(page.locator('article.content h1')).toHaveText(/Edit/, { timeout: 30_000 }).catch(() => {});
        const formOk = await page.locator('article.content form').first().isVisible({ timeout: 30_000 }).catch(() => false);
        if (!formOk || await page.locator('#blazor-error-ui').isVisible()) failures.push(`${href}: edit page`);
      }
    }
  }
  expect(failures, failures.join('\n')).toEqual([]);
  await expectHealthy(page, errors);
});

test('phone layout: the menu opens from the top bar', async ({ browser }) => {
  const context = await browser.newContext({ baseURL: adminUrl, viewport: { width: 390, height: 844 }, deviceScaleFactor: 1 });
  try {
    const page = await context.newPage();
    const errors = watchErrors(page);
    await open(page, '/');
    const menu = page.locator('.sidebar .nav-scrollable');
    await expect(menu).toBeHidden();
    const width = await page.evaluate(() => document.documentElement.scrollWidth);
    expect(width).toBeLessThanOrEqual(390);
    await page.screenshot({ path: `${shots}/admin-phone-home.png` });
    await page.locator('.sidebar button.navbar-toggler').click();
    await expect(menu).toBeVisible();
    await page.screenshot({ path: `${shots}/admin-phone-menu.png` });
    // Accounts sits in the "Shared (all seasons)" group, which starts closed (its links are rendered only when open).
    const accounts = menu.locator('a.nav-link[href="accounts"]');
    if (await accounts.count() === 0) {
      await menu.locator('[data-nav-group="shared"] .hn-nav-group__toggle').click();
    }
    await accounts.click();
    await expect(page.locator('h1')).toHaveText(/Accounts/);
    await expect(menu).toBeHidden();
    await expectHealthy(page, errors);
  } finally {
    await context.close();
  }
});

test('dark mode switches with the theme button', async ({ page }) => {
  const errors = watchErrors(page);
  await open(page, '/');
  await expect(page.locator('[data-circuit="1"]')).toBeVisible();
  const before = await page.locator('html').getAttribute('data-bs-theme');
  await page.locator('.theme-selector').click();
  await expect(page.locator('html')).not.toHaveAttribute('data-bs-theme', before ?? '');
  await expect(page.locator('[data-circuit="1"]')).toBeVisible();
  await page.screenshot({ path: `${shots}/admin-home-other-theme.png` });
  await page.locator('.theme-selector').click();
  await expect(page.locator('html')).toHaveAttribute('data-bs-theme', before ?? 'light');
  await expectHealthy(page, errors);
});
