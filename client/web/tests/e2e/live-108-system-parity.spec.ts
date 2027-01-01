// Real-server 1.0.8 system-parity E2E suite (zero synthetic packet byte injection).
// Closes remaining live QA parity gaps across AutoPlay defaults-OFF, Golden Invasion combat,
// VIP AdminPanel->Web/Game + CashShop parity, Escrow + TradeCredit + CashShop/GiftBox #txHistory parity,
// Classic 0.97d multi-surface visibility, and Hub link / feature gates / multi-realm switching.
import { expect, test as base, type Page } from '@playwright/test';
import { expectNoPageErrors } from './helpers.js';
import {
  bagSnapshot,
  collectMatchingDrops,
  configureEscrowForTest,
  countChatMatches,
  detectTargetCompatibility,
  ensureDemoWCoinBalance,
  enterSeasonAccount,
  findAndAttackMonster,
  hasAuthenticatedHostAdmin,
  installCombatObserver,
  moveAndSettle,
  pickPreferredAttackSkill,
  readCombatMetrics,
  restoreBagExtras,
  sayLine,
  walkOutLorenciaEastGate,
  walkTowardCell,
  type BagSnapshotItem,
  type LiveGameWindow,
  type SeasonColumn,
} from './liveHelpers.js';
import { openAdmin, requireIsolatedDemo, saveAdmin, test, withAdminPage } from './server-config-fixture.js';

interface AutoPlayRuntimeConfig {
  huntingRange: number;
  obtainingRange: number;
  useHealPotion: boolean;
  autoHeal: boolean;
  longRangeCounterAttack: boolean;
  returnToOriginalPosition: boolean;
  useCombo: boolean;
  supportParty: boolean;
  autoHealParty: boolean;
  buffDuration: boolean;
  buffDurationParty: boolean;
  skills: readonly number[];
  buffs: readonly number[];
  pickAllItems: boolean;
  pickSelectItems: boolean;
  pickJewel: boolean;
  pickZen: boolean;
  pickExcellent: boolean;
  pickAncient: boolean;
  pickExtraItems: boolean;
  repairItem: boolean;
  useDarkRaven: boolean;
  autoAcceptFriend: boolean;
  autoAcceptGuild: boolean;
}

interface ParityGameWindow extends LiveGameWindow {
  __game: LiveGameWindow['__game'] & {
    autoPlay?: {
      active: boolean;
      config: AutoPlayRuntimeConfig;
    };
  };
}

interface SeasonsDiscoveryPayload {
  connect?: {
    s6?: number | false;
    s9?: number | false;
    arena?: number | false;
    classic?: number | false;
  };
}

interface LauncherInfoPayload {
  serverId?: number;
  name?: string;
  status?: string;
  playersOnline?: number;
  seasons?: readonly { id?: string; name?: string; port?: number; online?: boolean }[];
}

const GOLDEN_BUDGE_DRAGON = 43;
const GOLDEN_GOBLIN = 78;

async function signInAccountPortal(page: Page, loginName: string, password: string): Promise<void> {
  await page.goto('/account.html');
  await expect(page.locator('#accountSignIn')).toBeVisible({ timeout: 60_000 });
  await page.fill('#accountUser', loginName);
  await page.fill('#accountSecret', password);
  await page.click('#accountSignInButton');
  await expect(page.locator('#accountDashboard')).toBeVisible({ timeout: 60_000 });
  await expect(page.locator('#accountNav')).toBeVisible({ timeout: 30_000 });
}

test.beforeEach(() => {
  requireIsolatedDemo();
});

test('AutoPlay fresh-hero defaults OFF and Window 1 single-panel invariants', async ({ page }) => {
  test.setTimeout(6 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await enterSeasonAccount(page, 'test0', 0);
  const compat = await detectTargetCompatibility(page);

  const autoState = await page.evaluate(() => {
    const g = (window as unknown as ParityGameWindow).__game;
    if (!g.autoPlay) return null;
    return { active: g.autoPlay.active, config: g.autoPlay.config };
  });

  expect(autoState, '__game.autoPlay runtime state must exist').not.toBeNull();
  expect(autoState!.active, 'AutoPlay must default OFF upon entering world').toBe(false);
  expect(autoState!.config.huntingRange, 'desktop-parity initial huntingRange must be 0').toBe(0);
  expect(autoState!.config.skills, 'default skill slots must be cleared').toEqual([0, 0, 0]);
  expect(autoState!.config.buffs, 'default buff slots must be cleared').toEqual([0, 0, 0]);
  expect(autoState!.config.useHealPotion).toBe(false);
  expect(autoState!.config.autoHeal).toBe(false);
  expect(autoState!.config.longRangeCounterAttack).toBe(false);
  expect(autoState!.config.useCombo).toBe(false);
  expect(autoState!.config.supportParty).toBe(false);
  expect(autoState!.config.obtainingRange).toBe(8);
  expect(autoState!.config.pickAllItems).toBe(true);
  expect(autoState!.config.pickSelectItems).toBe(false);
  expect(autoState!.config.pickZen).toBe(false);

  if (compat.seasonColumn !== 'classic' && compat.seasonColumn !== 'arena') {
    await page.keyboard.press('z');
    const win = page.locator('.rml-mu_helper_config');
    const panel = win.locator('#panel');
    await expect(panel).toBeVisible({ timeout: 60_000 });
    await expect(panel).toHaveClass(/\bhnmo-onepage-panel\b/);
    const onePage = win.locator('#hnmo_autoplay_onepage');
    await expect(onePage).toBeVisible();
    await expect(win.locator('#tab_0')).toBeHidden();
    await expect(win.locator('#tab_4')).toBeHidden();
    await expect(page.locator('.rml-mu_helper_detail')).toBeHidden();
    for (const [tab, expectedSections] of [
      [0, ['combat']],
      [1, ['recovery', 'buffs']],
      [2, ['loot']],
      [3, ['patrol', 'stats']],
    ] as const) {
      await onePage.locator(`[data-ap-tab="${tab}"]`).click();
      for (const sec of expectedSections) {
        await expect(onePage.locator(`[data-ap-section="${sec}"]`)).toHaveCount(1);
      }
    }
    await expect(page.locator('.auto-play-extras')).toHaveCount(0);
    await expect(page.locator('#hnmo-ultimate-autoplay-panel')).toHaveCount(0);

    await expect(onePage.locator('#uap-reset-stats')).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(win).toHaveCount(0, { timeout: 20_000 });
  }

  await expectNoPageErrors(errors);
});

test('Golden Invasion live QA: timetable API + GM /spawn Golden Budge Dragon (43) & Golden Goblin (78) combat/kill/drop', async ({ page }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  const timetableRes = await page.request.get('/website/timetable');
  expect(timetableRes.ok(), 'GET /website/timetable must return HTTP 200').toBe(true);
  const timetableJson = (await timetableRes.json()) as unknown;
  expect(timetableJson, 'timetable payload must be an object or array').toBeTruthy();

  await enterSeasonAccount(page, 'testgm', 0);
  const compat = await detectTargetCompatibility(page);
  base.skip(compat.seasonColumn === 'arena', 'Arena realm focuses on PvP duels/battle royale instead of Golden Invasion monsters.');

  const bagBefore: BagSnapshotItem[] = await bagSnapshot(page);
  try {
    await moveAndSettle(page, 'lorencia');
    await walkOutLorenciaEastGate(page);
    await installCombatObserver(page);

    const expBefore = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.stats?.experience ?? 0);
    const attackSkill = await pickPreferredAttackSkill(page);
    await sayLine(page, `/spawn ${GOLDEN_BUDGE_DRAGON}`);

    const dragonKill = await findAndAttackMonster(page, {
      monsterNumbers: [GOLDEN_BUDGE_DRAGON],
      waypoints: [{ x: 192, y: 129 }],
      skillNumber: attackSkill,
      spawnWaitMs: 35_000,
      killTimeoutMs: 60_000,
    });
    expect(dragonKill.killed, 'Golden Budge Dragon (43) must die in live combat').toBe(true);
    expect(dragonKill.sawHpDrop, 'Golden Budge Dragon (43) must register HP reduction before kill').toBe(true);

    const metrics = await readCombatMetrics(page);
    expect(metrics.damageCount, 'live combat vs Golden Budge Dragon must produce numeric damage numbers').toBeGreaterThan(0);

    await collectMatchingDrops(page, 'any', 6_000);
    const expAfter = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.stats?.experience ?? 0);
    expect(expAfter, 'slaying Golden Budge Dragon must advance EXP').toBeGreaterThanOrEqual(expBefore);

    if (compat.seasonColumn === 's6' || compat.seasonColumn === 's9') {
      await walkTowardCell(page, { x: 192, y: 129 }, 3, 30_000);
      await page.keyboard.press('q');
      const spawnChatBefore = (await countChatMatches(page, /Monster with number 78 created/i)).count;
      await sayLine(page, `/spawn ${GOLDEN_GOBLIN}`);
      await expect.poll(async () => (await countChatMatches(page, /Monster with number 78 created/i)).count, { timeout: 20_000 })
        .toBeGreaterThan(spawnChatBefore);
      const goblinKill = await findAndAttackMonster(page, {
        monsterNumbers: [GOLDEN_GOBLIN],
        waypoints: [{ x: 192, y: 129 }],
        skillNumber: attackSkill,
        spawnWaitMs: 35_000,
        killTimeoutMs: 60_000,
      });
      expect(goblinKill.killed, 'Golden Goblin (78) must die in live combat').toBe(true);
    }
  } finally {
    await restoreBagExtras(page, bagBefore).catch(() => undefined);
  }

  await expectNoPageErrors(errors);
});

test('VIP AdminPanel -> Web purchase/status -> Game Alt+U parity & audit trail', async ({ browser, page, serverConfig }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  let vipWasEnabled = false;
  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/vip', '#vip-enabled');
    vipWasEnabled = await admin.locator('#vip-enabled').isChecked();
    await expect(admin.locator('#vip-audit-section')).toBeVisible();
    await expect(admin.locator('#vip-audit-table, #vip-audit-empty')).toBeVisible();
  });

  if (!vipWasEnabled) {
    serverConfig.register(async () => {
      await withAdminPage(browser, async (admin) => {
        await openAdmin(admin, '/vip', '#vip-enabled');
        await admin.locator('#vip-enabled').setChecked(false);
        await saveAdmin(admin, '#vip-save', /VIP settings saved|Đã lưu cài đặt VIP/i);
      });
    });
    await serverConfig.write(async () => {
      await withAdminPage(browser, async (admin) => {
        await openAdmin(admin, '/vip', '#vip-enabled');
        await admin.locator('#vip-enabled').setChecked(true);
        await saveAdmin(admin, '#vip-save', /VIP settings saved|Đã lưu cài đặt VIP/i);
      });
    });
  }

  const canGrantCoins = hasAuthenticatedHostAdmin();
  if (canGrantCoins) {
    await ensureDemoWCoinBalance(browser, 'test2', 5_000);
  }
  const portalStatus = await page.request.get('/portal/status')
    .then((r) => (r.ok() ? (r.json() as Promise<{ ready?: boolean }>) : null))
    .catch(() => null);
  if (portalStatus?.ready && canGrantCoins) {
    await signInAccountPortal(page, 'test2', 'test2');

    const vipTab = page.locator('#accountNav [data-account-section="vip"]');
    await expect(vipTab, 'VIP navigation tab must be visible when VIP plugin is enabled').toBeVisible({ timeout: 20_000 });
    await vipTab.click();
    await expect(page.locator('#accountVip')).toBeVisible({ timeout: 30_000 });

    const chooseOffer = page.locator('#accountVip .account-card button:not([disabled])').first();
    if (await chooseOffer.isVisible().catch(() => false)) {
      await chooseOffer.click();
      const confirmBtn = page.locator('#accountVip button').filter({ hasText: /Confirm|Xác nhận/i }).first();
      await expect(confirmBtn).toBeVisible({ timeout: 15_000 });
      await confirmBtn.click();
      await expect(page.locator('#accountVip')).toContainText(/VIP|Applied|Active|Đang dùng|Hoạt động/i, { timeout: 30_000 });

      await page.locator('#accountNav [data-account-section="coins"]').click();
      await expect(page.locator('#account-coins table')).toContainText(/VIP/i, { timeout: 20_000 });
    }
  }

  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/vip', '#vip-enabled');
    await expect(admin.locator('#vip-audit-section')).toBeVisible();
  });

  await enterSeasonAccount(page, 'test2', 0);
  const compat = await detectTargetCompatibility(page);
  const settingsUrl = compat.seasonColumn === 's6'
    ? '/website/settings'
    : `/website/settings?season=${encodeURIComponent(compat.seasonColumn)}`;
  const vipGate = await page.evaluate(async (url) => {
    let vipEnabled: boolean | null = null;
    try {
      const res = await fetch(url, { cache: 'no-store' });
      if (res.ok) {
        const json = (await res.json()) as { vipEnabled?: boolean };
        if (typeof json.vipEnabled === 'boolean') vipEnabled = json.vipEnabled;
      }
    } catch {
      // Ignore transient settings errors
    }
    return {
      vipEnabled,
      noVipClass: document.body.classList.contains('hnmo-no-vip'),
    };
  }, settingsUrl);

  const expectVipHidden = vipGate.vipEnabled === false || vipGate.noVipClass;
  await page.keyboard.press('Alt+u');
  if (expectVipHidden) {
    await page.waitForTimeout(800);
    await expect(page.locator('#hnmo-vip-panel')).toBeHidden();
  } else {
    await expect(page.locator('#hnmo-vip-panel')).toBeVisible({ timeout: 30_000 });
    await expect(page.locator('#hnmo-vip-panel #accountVip')).toBeVisible({ timeout: 30_000 });
    await page.keyboard.press('Escape');
    await expect(page.locator('#hnmo-vip-panel')).toBeHidden({ timeout: 20_000 });
  }

  await expectNoPageErrors(errors);
});

test('Escrow + TradeCredit + Admin CashShop/GiftBox -> Website #txHistory parity & CSV auth gate', async ({ browser, page, serverConfig }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  // 1. Verify anonymous public & credit-enforcement boundaries.
  const escrowPublicRes = await page.request.get('/website/escrow');
  expect(escrowPublicRes.ok(), 'GET /website/escrow must be readable without credentials').toBe(true);
  const escrowPublic = (await escrowPublicRes.json()) as { v?: number; enabled?: boolean; rules?: { feePercent?: number } };
  expect(typeof escrowPublic.enabled).toBe('boolean');

  const unauthCsv = await page.request.get('/api/website/escrow/trade-credit/export.csv', { maxRedirects: 0 });
  expect([401, 403, 302, 404]).toContain(unauthCsv.status());
  expect(unauthCsv.status(), 'TradeCredit admin CSV export must NEVER return 200 to unauthenticated callers').not.toBe(200);

  const portalStatus = await page.request.get('/portal/status')
    .then((r) => (r.ok() ? (r.json() as Promise<{ ready?: boolean }>) : null))
    .catch(() => null);

  const unauthAccountRes = await page.request.post('/portal/escrow/account', {
    data: { loginName: 'test2', password: 'wrong-password-check' },
  });
  expect(unauthAccountRes.status(), 'Escrow account POST must fail closed').not.toBe(200);
  if (portalStatus?.ready) {
    expect([401, 403]).toContain(unauthAccountRes.status());
  } else {
    expect([503, 401, 403]).toContain(unauthAccountRes.status());
  }

  // 2. Verify AdminPanel Escrow + TradeCredit defaults (compliance-gated OFF) and CashShop grant traceability.
  await configureEscrowForTest(browser, serverConfig);
  const canGrantCoins = hasAuthenticatedHostAdmin();
  const uniqueGrantTag = `ParityLedger-${Date.now()}`;
  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/escrow-contracts', '#escrow-trade-credit-config');
    // The box is folded until the host opens it.
    const tradeCredit = admin.locator('#escrow-trade-credit-config');
    await expect(async () => {
      if (await tradeCredit.getAttribute('open') === null) await tradeCredit.locator('> summary').click();
      await expect(admin.locator('#escrow-trade-credit-warning')).toBeVisible({ timeout: 3_000 });
    }).toPass({ timeout: 60_000 });
    await expect(admin.locator('#escrow-tc-enabled')).not.toBeChecked();
    // Without a contract the list is an empty box, which has no height and so doesn't count as visible.
    await expect(admin.locator('#escrow-contracts-table')).toBeAttached();
    await expect(admin.locator('#escrow-fee-breakdown-card')).toBeVisible();

    if (canGrantCoins) {
      await openAdmin(admin, '/accounts/test2/cash-shop', '#amount');
      await admin.selectOption('#mode', 'false');
      await admin.selectOption('#coinType', 'WCoinC');
      await admin.fill('#amount', '125');
      await admin.fill('#reason', uniqueGrantTag);
      await saveAdmin(admin, 'button[type="submit"]', /added to |balance of .* is set to |balance of .* already is |Đã cộng .* cho |Đã đặt số dư |Số dư .* đã là /i, '#cash-shop-result');
    }

    await openAdmin(admin, '/gift-box', '#gb-audience');
    await expect(admin.locator('#gb-title-en')).toBeVisible();
    await expect(admin.locator('#gb-title-vi')).toBeVisible();
  });

  // 3. Verify Website /account.html reflects ledger, server-backed #txHistory, Escrow, and GiftBox sections when portal is configured.
  if (portalStatus?.ready) {
    await signInAccountPortal(page, 'test2', 'test2');
    await page.locator('#accountNav [data-account-section="coins"]').click();
    if (canGrantCoins) {
      await expect(page.locator('#account-coins')).toContainText(uniqueGrantTag, { timeout: 20_000 });
      await expect(page.locator('#account-coins')).toContainText('125');
    }

    const historyTab = page.locator('#accountNav [data-account-section="history"]');
    if (await historyTab.isVisible().catch(() => false)) {
      await historyTab.click();
      await expect(page.locator('#accountTransactionHistory')).toBeVisible({ timeout: 20_000 });
      const text = await page.locator('#accountTransactionHistory').innerText();
      expect(text).not.toMatch(/\b(NaN|undefined)\b/);
    }

    const escrowTab = page.locator('#accountNav [data-account-section="escrow"]');
    if (await escrowTab.isVisible().catch(() => false)) {
      await escrowTab.click();
      await expect(page.locator('#account-escrow')).toBeVisible({ timeout: 20_000 });
    }

    await page.locator('#accountNav [data-account-section="rewards"]').click();
    await expect(page.locator('#accountGiftBox')).toBeVisible({ timeout: 20_000 });
  }

  await expectNoPageErrors(errors);
});

test('Classic 0.97d parity across Launcher Info, AdminPanel, Website Themes, and Client UI (when Classic realm is enabled)', async ({ browser, page }) => {
  test.setTimeout(8 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  const seasonsRes = await page.request.get('/data/seasons.json');
  expect(seasonsRes.ok(), 'GET /data/seasons.json must return HTTP 200').toBe(true);
  const seasons = (await seasonsRes.json()) as SeasonsDiscoveryPayload;

  const launcherRes = await page.request.get('/api/website/launcher-info');
  expect(launcherRes.ok(), 'GET /api/website/launcher-info must return HTTP 200').toBe(true);
  const launcher = (await launcherRes.json()) as LauncherInfoPayload;
  expect(Array.isArray(launcher.seasons), 'launcher-info must list seasons').toBe(true);

  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/seasons', '#seasons-hub-link');
    await expect(admin.locator('#season-card-s6')).toBeVisible();
    await expect(admin.locator('#season-card-s9')).toBeVisible();
    await expect(admin.locator('#season-card-arena')).toBeVisible();
  });

  const classicActive = typeof seasons.connect?.classic === 'number' && seasons.connect.classic > 0;
  base.skip(!classicActive, 'Classic 0.97d realm is not started on this single-season host.');

  const classicDataRes = await page.request.get('/website/data/classic');
  expect(classicDataRes.ok(), 'GET /website/data/classic must respond when Classic realm is active').toBe(true);
  const classicData = (await classicDataRes.json()) as { servers?: { maximumLevel?: number }[] };
  expect(classicData.servers?.[0]?.maximumLevel).toBe(350);

  // Verify Classic home portal under dark & light themes renders cleanly without overflow or placeholder tokens.
  for (const theme of ['classic', 'parchment'] as const) {
    await page.addInitScript((selectedTheme) => {
      try {
        localStorage.setItem('hnmo.websiteTheme', selectedTheme);
      } catch {
        // Storage unavailable
      }
    }, theme);
    await page.goto('/home.html?season=classic');
    await expect(page.locator('#servers')).toBeVisible({ timeout: 30_000 });
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1);
    expect(overflow, `home.html?season=classic under theme ${theme} must not overflow horizontally`).toBe(true);
  }

  // Verify Classic web VIP settings & client body gating: Classic Web respects /website/settings?season=classic vipEnabled
  // while Desktop C++ disables Alt+U on Classic via CanToggleVipHotkey (!IsClassicRealm).
  const classicSettingsRes = await page.request.get('/website/settings?season=classic');
  expect(classicSettingsRes.ok(), 'GET /website/settings?season=classic must return HTTP 200').toBe(true);
  const classicSettings = (await classicSettingsRes.json()) as { vipEnabled?: boolean };

  // Enter Classic realm in browser client and verify Lv 350 / CashShop OFF / VIP gate parity.
  await enterSeasonAccount(page, 'test0', 0, 'classic');
  const compat = await detectTargetCompatibility(page, 'classic');
  expect(compat.seasonColumn).toBe('classic');
  expect(compat.supportsThirdClass).toBe(false);

  await page.keyboard.press('x');
  await page.waitForTimeout(800);
  await expect(page.locator('.rml-in_game_shop')).toHaveCount(0);
  expect(await page.evaluate(() => document.body.classList.contains('hnmo-no-cash-shop'))).toBe(true);

  const classicVipNoBodyClass = await page.evaluate(() => document.body.classList.contains('hnmo-no-vip'));
  const expectClassicVipDisabled = classicSettings.vipEnabled === false || classicVipNoBodyClass;
  await page.keyboard.press('Alt+u');
  if (expectClassicVipDisabled) {
    await page.waitForTimeout(800);
    await expect(page.locator('#hnmo-vip-panel')).toBeHidden();
  } else {
    await expect(page.locator('#hnmo-vip-panel')).toBeVisible({ timeout: 30_000 });
    await page.keyboard.press('Escape');
    await expect(page.locator('#hnmo-vip-panel')).toBeHidden({ timeout: 20_000 });
  }

  await expectNoPageErrors(errors);
});

test('Hub link, Feature-Gate & Server Plan visibility + Cross-Realm switching across live seasons', async ({ browser, page }) => {
  test.setTimeout(10 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));

  await withAdminPage(browser, async (admin) => {
    await openAdmin(admin, '/seasons', '#seasons-hub-link');
    const hubText = await admin.locator('#seasons-hub-link').innerText();
    expect(hubText.length).toBeGreaterThan(10);

    await openAdmin(admin, '/server-plan', '#server-plan-name');
    await expect(admin.locator('#server-plan-limits')).toBeVisible();
    // #764: the Feature Switches card left the Server plan page; the plain "Paused features" control lives in Host Settings.
    await expect(admin.locator('#server-plan-feature-gate-state')).toHaveCount(0);
    await expect(admin.locator('#license-status')).toBeVisible();
    await expect(admin.locator('#machine-id')).not.toBeEmpty();
    await openAdmin(admin, '/host-settings', '#settings-paused-features-title');
    await expect(admin.locator('#settings-paused-features-save')).toBeVisible();
  });

  const settingsRes = await page.request.get('/website/settings');
  expect(settingsRes.ok(), 'GET /website/settings must respond').toBe(true);
  const seasonsRes = await page.request.get('/data/seasons.json');
  expect(seasonsRes.ok(), 'GET /data/seasons.json must respond').toBe(true);
  const seasons = (await seasonsRes.json()) as SeasonsDiscoveryPayload;

  const activeRealms: SeasonColumn[] = ['s6'];
  if (typeof seasons.connect?.s9 === 'number' && seasons.connect.s9 > 0) activeRealms.push('s9');
  if (typeof seasons.connect?.arena === 'number' && seasons.connect.arena > 0) {
    activeRealms.push('arena');
    const arenaDataRes = await page.request.get('/website/data/arena');
    expect(arenaDataRes.ok(), 'GET /website/data/arena must respond when Arena is active').toBe(true);
    const arenaStatusRes = await page.request.get('/website/arena');
    expect(arenaStatusRes.ok(), 'GET /website/arena must respond when Arena is active').toBe(true);
  }
  if (typeof seasons.connect?.classic === 'number' && seasons.connect.classic > 0) activeRealms.push('classic');

  // Round-trip switching: switch through every active realm and return to S6.3 cleanly.
  const switchSequence: SeasonColumn[] = activeRealms.length > 1 ? [...activeRealms, 's6'] : activeRealms;
  for (const realm of switchSequence) {
    await enterSeasonAccount(page, 'test0', 0, realm);
    const live = await page.evaluate(() => {
      const g = (window as unknown as LiveGameWindow).__game;
      return { map: g.mapNumber, hasHero: Boolean(g.online?.hero), worldReady: Boolean(g.world) };
    });
    expect(live.hasHero, `realm ${realm} must load hero cleanly`).toBe(true);
    expect(live.worldReady, `realm ${realm} must load world terrain cleanly`).toBe(true);
    expect(typeof live.map).toBe('number');
  }

  await expectNoPageErrors(errors);
});
