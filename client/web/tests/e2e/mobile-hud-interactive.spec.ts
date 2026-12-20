// Real-server Mobile & Tablet Landscape interactive HUD & classic artwork E2E suite.
// Verifies 844x390, 932x430, and 1024x768 landscape HUD interactivity, RmlUi artwork (Zen, items, frames),
// non-overlapping touch controls, portrait prompt/lock behavior, and Classic 0.97d compatibility.
import { expect, type Page } from '@playwright/test';
import { ensureLorenciaSafeZone, expectNoPageErrors } from './helpers.js';
import {
  detectTargetCompatibility,
  enterSeasonAccount,
  moveAndSettle,
  walkOutLorenciaEastGate,
  type LiveGameWindow,
  type SeasonColumn,
} from './liveHelpers.js';
import {
  assertIdleHudLayoutClean,
  assertTargetUnoccludedAndTap,
  ensureTouchHudActive,
  inspectRmlArtwork,
  MOBILE_LANDSCAPE_VIEWPORTS,
  openMobileMenuAndTapItem,
  probeControlHitTest,
  verifyWindowLifecycleAndClose,
  type MobileAutoPlayWindow,
  type MobileViewportSpec,
} from './mobileHudHelpers.js';
import { requireIsolatedDemo, test } from './server-config-fixture.js';

test.describe.configure({ mode: 'serial' });

test.beforeEach(() => {
  requireIsolatedDemo();
});

async function runMobileLandscapeControlSweep(
  page: Page,
  vp: MobileViewportSpec,
  seasonOverride?: SeasonColumn,
): Promise<void> {
  const account = (seasonOverride ?? process.env.HNMO_SEASON_COLUMN)?.trim().toLowerCase() === 'classic'
    ? 'test300'
    : 'test400';

  await enterSeasonAccount(page, account, 0, seasonOverride);
  const compat = await detectTargetCompatibility(page, seasonOverride);
  if (compat.seasonColumn !== 'arena') {
    await ensureLorenciaSafeZone(page);
  }
  await ensureTouchHudActive(page, vp);

  // Confirm viewport meta includes viewport-fit=cover and initial HUD layout has zero overlap/overflow.
  const metaViewport = await page.locator('meta[name="viewport"]').getAttribute('content');
  expect(metaViewport ?? '', 'index.html viewport meta must include viewport-fit=cover').toContain('viewport-fit=cover');
  await expect(page.locator('#mobileHeroCard')).toBeVisible();
  await expect(page.locator('#mobileExpLine')).toBeVisible();
  await assertIdleHudLayoutClean(page, vp);

  // 1. Hero Card expand/collapse + Power Saver + Alt ground names + Quick Sound toggle.
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileHeroCard', label: 'Hero card expand' });
  await expect(page.locator('#mobileHeroCard')).toHaveClass(/\bmh-expanded\b/);
  await expect(page.locator('#mobileStatusLine')).toBeVisible();
  await assertTargetUnoccludedAndTap(page, { selector: '#mobilePowerSave', label: 'Power save toggle' });
  await expect(page.locator('#mobilePowerSave')).toHaveClass(/\bon\b/);
  await assertTargetUnoccludedAndTap(page, { selector: '#mobilePowerSave', label: 'Power save restore' });
  await expect(page.locator('#mobilePowerSave')).not.toHaveClass(/\bon\b/);
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileHeroCard', label: 'Hero card collapse' });
  await expect(page.locator('#mobileHeroCard')).not.toHaveClass(/\bmh-expanded\b/);

  await assertTargetUnoccludedAndTap(page, { selector: '#touchBar button.names', label: 'Alt ground labels toggle on' });
  await expect(page.locator('#touchBar button.names')).toHaveClass(/\bon\b/);
  await assertTargetUnoccludedAndTap(page, { selector: '#touchBar button.names', label: 'Alt ground labels toggle off' });
  await expect(page.locator('#touchBar button.names')).not.toHaveClass(/\bon\b/);

  if (await page.locator('#mobileSoundQuick').isVisible().catch(() => false)) {
    const initiallyMuted = await page.locator('#mobileSoundQuick').evaluate((el) => el.classList.contains('muted'));
    await assertTargetUnoccludedAndTap(page, { selector: '#mobileSoundQuick', label: 'Quick sound mute toggle' });
    await expect.poll(() => page.locator('#mobileSoundQuick').evaluate((el) => el.classList.contains('muted')))
      .toBe(!initiallyMuted);
    await assertTargetUnoccludedAndTap(page, { selector: '#mobileSoundQuick', label: 'Quick sound mute restore' });
    await expect.poll(() => page.locator('#mobileSoundQuick').evaluate((el) => el.classList.contains('muted')))
      .toBe(initiallyMuted);
  }

  // 2. Menu / More Sheet: 7 menu groups, QoL Loot Filter cycle, clean Close button tap.
  const menuBtnSelector = (await page.locator('#touchBar button.more:visible').count()) > 0
    ? '#touchBar button.more'
    : '#mobileMenuBtn';
  await assertTargetUnoccludedAndTap(page, { selector: menuBtnSelector, label: 'Open Menu sheet' });
  await expect(page.locator('#mobileHudSheet')).toBeVisible({ timeout: 15_000 });
  await expect(page.locator('#mobileMenuGroups .mh-menu-group')).toHaveCount(7);
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileQolLootFilter', label: 'Cycle QoL loot filter' });
  await expect(page.locator('#mobileQolLootFilter')).toContainText(/Jewels|Ngọc/i);
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileHudSheet .mh-sheet-head button', label: 'Close Menu sheet' });
  await expect(page.locator('#mobileHudSheet')).toBeHidden();

  // 3. Character Info via Menu (authentic RmlUi frame + close buttons).
  await openMobileMenuAndTapItem(page, { group: 'character', itemKey: 'c', label: 'Character Info' });
  await verifyWindowLifecycleAndClose(page, {
    hostSelector: '.rml-character_info',
    panelSelector: '#panel',
    closeSelectors: [
      { hostSelector: '.rml-character_info', selector: '#btn_exit' },
      { hostSelector: '.rml-character_info', selector: '#frame_corner_close' },
    ],
    verifyArtwork: true,
    checkCanvasBleed: true,
    label: 'Character Info',
  });

  // 4. Inventory via top-right Bag button: verify RmlUi game artwork, Zen box, grid slots, & 3D item canvases.
  await assertTargetUnoccludedAndTap(page, { selector: '#touchBar button[data-key="i"]', label: 'Open Bag' });
  await expect(page.locator('.rml-my_inventory #panel')).toBeVisible({ timeout: 45_000 });

  const expectedGoldFormatted = await page.evaluate(() => {
    const money = (window as unknown as LiveGameWindow).__game.inventory.money;
    return Math.floor(money).toLocaleString('en-US');
  });
  const totalOwnedItems = await page.evaluate(() => (window as unknown as LiveGameWindow).__game.inventory.items.size);

  await expect(page.locator('.rml-my_inventory #gold_bg')).toBeVisible();
  await expect(page.locator('.rml-my_inventory #gold_text')).toHaveText(expectedGoldFormatted);
  await expect(page.locator('.rml-my_inventory #item_grid .item-cell')).toHaveCount(64);
  await expect(page.locator('.rml-my_inventory #slot_weapon_right')).toBeAttached();
  await expect(page.locator('.rml-my_inventory #slot_helm')).toBeAttached();

  await expect.poll(async () => {
    const art = await inspectRmlArtwork(page, '.rml-my_inventory');
    return art.styledSpriteCount + art.imgSpriteCount;
  }, { timeout: 25_000, message: 'Inventory must render RmlUi sprite artwork' }).toBeGreaterThan(0);

  if (totalOwnedItems > 0) {
    await expect.poll(async () => (await inspectRmlArtwork(page, '.rml-my_inventory')).nonBlankCanvasCount, {
      timeout: 25_000,
      message: 'Inventory item slots must render genuine non-blank 3D item artwork',
    }).toBeGreaterThan(0);
  }

  await verifyWindowLifecycleAndClose(page, {
    hostSelector: '.rml-my_inventory',
    panelSelector: '#panel',
    closeSelectors: [
      { hostSelector: '.rml-my_inventory', selector: '#btn_exit' },
      { hostSelector: '.rml-my_inventory', selector: '#frame_corner_close' },
    ],
    verifyArtwork: true,
    checkCanvasBleed: true,
    label: 'Inventory',
  });

  // 5. Minimap Radar drawer + Full Map (.rml-mini_map) + Warp (.rml-move_command).
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileMiniMapToggle', label: 'Expand Radar Minimap' });
  await expect(page.locator('#mobileMiniMap')).not.toHaveClass(/\bmh-map-closed\b/);
  await expect(page.locator('#mobileMiniMapCanvas')).toBeVisible();
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileMiniMapToggle', label: 'Collapse Radar Minimap' });
  await expect(page.locator('#mobileMiniMap')).toHaveClass(/\bmh-map-closed\b/);

  await openMobileMenuAndTapItem(page, { group: 'character', itemKey: 'Tab', label: 'Full Map' });
  await verifyWindowLifecycleAndClose(page, {
    hostSelector: '.rml-mini_map',
    panelSelector: '.clip',
    closeSelectors: [{ hostSelector: '.rml-mini_map', selector: '.close' }],
    verifyArtwork: true,
    label: 'Full Map',
  });

  await openMobileMenuAndTapItem(page, { group: 'character', itemKey: 'm', label: 'Move/Warp' });
  await verifyWindowLifecycleAndClose(page, {
    hostSelector: '.rml-move_command',
    panelSelector: '#panel',
    closeSelectors: [{ hostSelector: '.rml-move_command', selector: '#close_bar' }],
    // move_command uses a flat rgba panel & close bar with no frame sprite chrome by design.
    label: 'Move / Warp',
  });

  // 6. Party, Guild, Friends & Commands via Menu Social group.
  await openMobileMenuAndTapItem(page, { group: 'social', itemKey: 'p', label: 'Party' });
  await verifyWindowLifecycleAndClose(page, {
    hostSelector: '.rml-party_info',
    panelSelector: '#panel',
    closeSelectors: [
      { hostSelector: '.rml-party_info', selector: '#btn_exit' },
      { hostSelector: '.rml-party_info', selector: '#frame_corner_close' },
    ],
    verifyArtwork: true,
    label: 'Party',
  });

  await openMobileMenuAndTapItem(page, { group: 'social', itemKey: 'g', label: 'Guild' });
  await verifyWindowLifecycleAndClose(page, {
    hostSelector: '.rml-guild_info',
    panelSelector: '#panel',
    closeSelectors: [
      { hostSelector: '.rml-guild_info', selector: '#btn_exit' },
      { hostSelector: '.rml-guild_info', selector: '#frame_corner_close' },
    ],
    verifyArtwork: true,
    label: 'Guild',
  });

  await openMobileMenuAndTapItem(page, { group: 'social', itemKey: 'f', label: 'Friends' });
  await verifyWindowLifecycleAndClose(page, {
    hostSelector: '.rml-friend_shell',
    panelSelector: '#panel',
    closeSelectors: [{ hostSelector: '.rml-friend_shell', selector: '#btn_close' }],
    verifyArtwork: true,
    label: 'Friends',
  });

  await openMobileMenuAndTapItem(page, { group: 'social', itemKey: 'd', label: 'Commands' });
  await verifyWindowLifecycleAndClose(page, {
    hostSelector: '.rml-command_window',
    panelSelector: '#panel',
    closeSelectors: [
      { hostSelector: '.rml-command_window', selector: '#btn_exit' },
      { hostSelector: '.rml-command_window', selector: '#frame_corner_close' },
    ],
    verifyArtwork: true,
    label: 'Command Window',
  });

  // 7. AutoPlay / MU Helper Settings, CashShop vs Classic disabled, VIP (Alt+U), Escrow (Shift+F6).
  const vipSettingsUrl = compat.seasonColumn === 's6'
    ? '/website/settings'
    : `/website/settings?season=${encodeURIComponent(compat.seasonColumn)}`;
  const realmFlags = await page.evaluate(async (url) => {
    let vipEnabled = true;
    try {
      const res = await fetch(url, { cache: 'no-store' });
      if (res.ok) {
        const json = (await res.json()) as { vipEnabled?: boolean };
        if (typeof json.vipEnabled === 'boolean') vipEnabled = json.vipEnabled;
      }
    } catch {
      // Keep default true if settings probe unavailable.
    }
    const cls = document.body.classList;
    const cs = (window as unknown as LiveGameWindow).__game.cashShop;
    return {
      noCashShop: cls.contains('hnmo-no-cash-shop'),
      noVip: cls.contains('hnmo-no-vip') || !vipEnabled,
      noMuHelper: cls.contains('hnmo-no-mu-helper'),
      noEscrow: cls.contains('hnmo-no-escrow'),
      isClassicBody: cls.contains('hnmo-classic-realm'),
      hasCashShopAvailable: Boolean(cs?.available ?? cs?.script),
    };
  }, vipSettingsUrl);

  if (!realmFlags.noMuHelper) {
    await assertTargetUnoccludedAndTap(page, { selector: menuBtnSelector, label: 'Open Menu for AutoPlay Settings' });
    await expect(page.locator('#mobileHudSheet')).toBeVisible({ timeout: 15_000 });
    await assertTargetUnoccludedAndTap(page, { selector: '#mobileQolAuto', label: 'Open MU Helper Settings' });
    await verifyWindowLifecycleAndClose(page, {
      hostSelector: '.rml-mu_helper_config',
      panelSelector: '#panel',
      closeSelectors: [
        { hostSelector: '.rml-mu_helper_config', selector: '#btn_exit' },
        { hostSelector: '.rml-mu_helper_config', selector: '#frame_corner_close' },
      ],
      verifyArtwork: true,
      label: 'MU Helper Settings',
    });
  } else {
    await expect(page.locator('#mobileAutoToggle')).toBeHidden();
  }

  if (compat.seasonColumn === 'classic' || realmFlags.noCashShop || !realmFlags.hasCashShopAvailable) {
    await assertTargetUnoccludedAndTap(page, { selector: menuBtnSelector, label: 'Open Menu Trade group (no-shop)' });
    await expect(page.locator('#mobileHudSheet')).toBeVisible({ timeout: 15_000 });
    await assertTargetUnoccludedAndTap(page, {
      selector: '#mobileMenuGroups .mh-menu-group[data-group="trade"]',
      label: 'Trade group (no-shop)',
    });
    await expect(page.locator('#mobileMenuGroups .mh-menu-item[data-key="x"]')).toHaveCount(0);
    await assertTargetUnoccludedAndTap(page, { selector: '#mobileHudSheet .mh-sheet-head button', label: 'Close Menu (no-shop)' });
    await page.keyboard.press('x');
    await page.waitForTimeout(600);
    await expect(page.locator('.rml-in_game_shop')).toHaveCount(0);
  } else {
    await openMobileMenuAndTapItem(page, { group: 'trade', itemKey: 'x', label: 'Cash Shop' });
    await verifyWindowLifecycleAndClose(page, {
      hostSelector: '.rml-in_game_shop',
      panelSelector: '#panel',
      closeSelectors: [{ hostSelector: '.rml-in_game_shop', selector: '#igs_close' }],
      verifyArtwork: true,
      label: 'Cash Shop',
    });
  }

  if (!realmFlags.noVip) {
    await openMobileMenuAndTapItem(page, { group: 'trade', itemText: /\bVIP\b/i, label: 'VIP Menu' });
    await verifyWindowLifecycleAndClose(page, {
      panelSelector: '#hnmo-vip-panel .hnmo-panel',
      closeSelectors: [{ selector: '#hnmo-vip-panel .hnmo-panel-close' }],
      label: 'VIP Panel',
    });
    await page.keyboard.press('Alt+u');
    await expect(page.locator('#hnmo-vip-panel .hnmo-panel')).toBeVisible({ timeout: 20_000 });
    await page.keyboard.press('Alt+u');
    await expect(page.locator('#hnmo-vip-panel')).toBeHidden({ timeout: 20_000 });
  }

  if (!realmFlags.noEscrow && !realmFlags.isClassicBody) {
    await openMobileMenuAndTapItem(page, { group: 'trade', itemText: /Escrow|Ký quỹ/i, label: 'Escrow Menu' });
    await verifyWindowLifecycleAndClose(page, {
      panelSelector: '#hnmo-escrow-panel .hnmo-panel',
      closeSelectors: [{ selector: '#hnmo-escrow-panel .hnmo-panel-close' }],
      label: 'Escrow Panel',
    });
    await page.keyboard.press('Shift+F6');
    await expect(page.locator('#hnmo-escrow-panel .hnmo-panel')).toBeVisible({ timeout: 20_000 });
    await page.keyboard.press('Shift+F6');
    await expect(page.locator('#hnmo-escrow-panel')).toBeHidden({ timeout: 20_000 });
  }

  // 8. Chat toggle, channel tab tap, send genuine chat message, and collapse cleanly.
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileChatToggle', label: 'Open Mobile Chat' });
  await expect(page.locator('#mobileChatBox')).toBeVisible();
  const chatToken = `mobile-${vp.name}-${Date.now()}`;
  await assertTargetUnoccludedAndTap(page, { selector: '.mh-chat-tab', index: 0, label: 'Chat All tab' });
  await page.locator('#mobileChatInput').fill(chatToken);
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileChatBox .mh-chat-input-row button[type="submit"]', label: 'Send mobile chat' });
  await expect.poll(
    () => page.evaluate((tok) => (window as unknown as LiveGameWindow).__game.chat.entries.some((e) => e.text.includes(tok)), chatToken),
    { timeout: 20_000 },
  ).toBe(true);
  await expect(page.locator('#mobileChatLines')).toContainText(chatToken);
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileChatToggle', label: 'Close Mobile Chat' });
  await expect(page.locator('#mobileChatBox')).toBeHidden();

  // 9. Skills / Hotbar, Skill Page (1/2 <-> 2/2), Potion Slots, Target Lock, Pick, & Live AutoPlay Toggle.
  await expect(page.locator('#mobileSkillPage')).toHaveText('1/2');
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileSkillPage', label: 'Switch skill page to 2/2' });
  await expect(page.locator('#mobileSkillPage')).toHaveText('2/2');
  await expect(page.locator('#touchFight button').first()).toContainText('6');
  await assertTargetUnoccludedAndTap(page, { selector: '#mobileSkillPage', label: 'Restore skill page to 1/2' });
  await expect(page.locator('#mobileSkillPage')).toHaveText('1/2');

  for (let slot = 0; slot < 5; slot++) {
    const skillProbe = await probeControlHitTest(page, { selector: '#touchFight button:not(.potion):not(.fight)', index: slot });
    expect(skillProbe.ok, `Skill slot ${slot + 1} touch hit-test: ${skillProbe.reason ?? 'unknown'}`).toBe(true);
  }
  await assertTargetUnoccludedAndTap(page, { selector: '#touchFight button:not(.potion):not(.fight)', index: 0, label: 'Skill hotbar slot 1' });

  const visiblePotionCount = await page.locator('#touchFight button.potion:visible').count();
  expect(visiblePotionCount, 'At least Q & W potion slots must be visible on touch HUD').toBeGreaterThanOrEqual(2);
  for (let pIdx = 0; pIdx < visiblePotionCount; pIdx++) {
    await expect(page.locator('#touchFight button.potion:visible').nth(pIdx)).toHaveAttribute('data-count', /.+/);
  }
  await assertTargetUnoccludedAndTap(page, { selector: '#touchFight button.potion', index: 0, label: 'Potion slot Q' });

  await assertTargetUnoccludedAndTap(page, { selector: '#mobileTargetLock', label: 'Cycle target lock' });
  await assertTargetUnoccludedAndTap(page, { selector: '#mobilePickBtn', label: 'Pick nearest item' });

  if (compat.seasonColumn !== 'arena' && !realmFlags.noMuHelper) {
    // Safe-zone click verifies reactive warning; combat-zone click verifies real AutoPlay start/stop.
    const safeWarnBefore = await page.evaluate(
      () => (window as unknown as LiveGameWindow).__game.chat.entries.filter((e) => /safe zone/i.test(e.text)).length,
    );
    await assertTargetUnoccludedAndTap(page, { selector: '#mobileAutoToggle', label: 'AutoPlay safe-zone check' });
    await expect.poll(
      () => page.evaluate(() => (window as unknown as LiveGameWindow).__game.chat.entries.filter((e) => /safe zone/i.test(e.text)).length),
      { timeout: 10_000 },
    ).toBeGreaterThan(safeWarnBefore);

    await walkOutLorenciaEastGate(page);
    await assertTargetUnoccludedAndTap(page, { selector: '#touchFight button.fight', label: 'Touch ATK button outside gate' });
    await assertTargetUnoccludedAndTap(page, { selector: '#mobileAutoToggle', label: 'AutoPlay ON outside gate' });
    await expect.poll(
      () => page.evaluate(() => (window as unknown as MobileAutoPlayWindow).__game.autoPlay?.active ?? false),
      { timeout: 25_000 },
    ).toBe(true);
    await expect(page.locator('#mobileAutoToggle')).toHaveClass(/\bon\b/);

    await assertTargetUnoccludedAndTap(page, { selector: '#mobileAutoToggle', label: 'AutoPlay OFF outside gate' });
    await expect.poll(
      () => page.evaluate(() => (window as unknown as MobileAutoPlayWindow).__game.autoPlay?.active ?? false),
      { timeout: 25_000 },
    ).toBe(false);
    await moveAndSettle(page, 'lorencia');
  } else {
    await assertTargetUnoccludedAndTap(page, { selector: '#touchFight button.fight', label: 'Touch ATK button' });
  }
}

for (const vp of MOBILE_LANDSCAPE_VIEWPORTS) {
  test(`mobile HUD interactive controls & classic artwork pass on ${vp.name} (${vp.width}x${vp.height})`, async ({ browser }) => {
    test.setTimeout(6 * 60_000);
    const errors: string[] = [];
    const ctx = await browser.newContext({
      viewport: { width: vp.width, height: vp.height },
      isMobile: vp.isMobile,
      hasTouch: vp.hasTouch,
    });
    const page = await ctx.newPage();
    page.on('pageerror', (err) => errors.push(`${vp.name}: ${err.message}`));

    try {
      await runMobileLandscapeControlSweep(page, vp);
    } finally {
      await ctx.close();
    }
    await expectNoPageErrors(errors);
  });
}

test('portrait lock / rotate prompt behavior enforces phone landscape-only and allows tablets', async ({ browser, request }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];

  const manifestRes = await request.get('/manifest.webmanifest');
  expect(manifestRes.status()).toBe(200);
  const manifest = (await manifestRes.json()) as { display: string; icons: unknown[] };
  expect(manifest.display).toBe('fullscreen');
  expect(manifest.icons.length).toBeGreaterThanOrEqual(2);

  const phoneVp = MOBILE_LANDSCAPE_VIEWPORTS[0];
  const ctx = await browser.newContext({
    viewport: { width: phoneVp.width, height: phoneVp.height },
    isMobile: true,
    hasTouch: true,
  });
  const page = await ctx.newPage();
  page.on('pageerror', (err) => errors.push(`portrait-lock: ${err.message}`));

  try {
    const account = process.env.HNMO_SEASON_COLUMN?.trim().toLowerCase() === 'classic' ? 'test300' : 'test400';
    await enterSeasonAccount(page, account, 0);
    await ensureTouchHudActive(page, phoneVp);

    // 1. Landscape hides rotate overlay cleanly.
    await expect(page.locator('#touchRotate')).toBeHidden();

    // 2. Phone portrait (390x844) displays mandatory landscape prompt (#touchRotate.shown).
    await page.setViewportSize({ width: 390, height: 844 });
    await page.evaluate(() => window.dispatchEvent(new Event('resize')));
    await expect(page.locator('#touchRotate')).toBeVisible({ timeout: 10_000 });
    await expect(page.locator('#touchRotate')).toContainText(/Turn your phone sideways|Xoay ngang điện thoại/i);

    // 3. Rotating back to landscape auto-hides #touchRotate without manual dismissal.
    await page.setViewportSize({ width: 844, height: 390 });
    await page.evaluate(() => window.dispatchEvent(new Event('resize')));
    await expect(page.locator('#touchRotate')).toBeHidden({ timeout: 10_000 });

    // 4. Portrait CTA calls landscape lock handler while keeping #touchRotate shown until landscape (#707).
    await page.setViewportSize({ width: 390, height: 844 });
    await page.evaluate(() => {
      const w = window as unknown as { __lockCalled?: string[] };
      w.__lockCalled = [];
      const orientationObj = screen.orientation as ScreenOrientation & { lock?: (o: string) => Promise<void> };
      try {
        Object.defineProperty(orientationObj, 'lock', {
          configurable: true,
          value: (orientation: string) => {
            w.__lockCalled?.push(orientation);
            return Promise.resolve();
          },
        });
      } catch {
        // Ignore read-only environments; still verify button keeps guard active while portrait.
      }
      document.documentElement.requestFullscreen = () => Promise.resolve();
      window.dispatchEvent(new Event('resize'));
    });
    await expect(page.locator('#touchRotate')).toBeVisible({ timeout: 10_000 });
    await page.locator('#touchRotate button').tap();
    await expect(page.locator('#touchRotate')).toBeVisible({ timeout: 10_000 });
    const lockCalls = await page.evaluate(() => (window as unknown as { __lockCalled?: string[] }).__lockCalled ?? []);
    if (lockCalls.length > 0) {
      expect(lockCalls).toContain('landscape');
    }
    await page.setViewportSize({ width: 844, height: 390 });
    await page.evaluate(() => window.dispatchEvent(new Event('resize')));
    await expect(page.locator('#touchRotate')).toBeHidden({ timeout: 10_000 });

    // 5. Tablet portrait (768x1024, width > 600px) does NOT lock out tablet users with #touchRotate.
    await page.setViewportSize({ width: 768, height: 1024 });
    await page.evaluate(() => window.dispatchEvent(new Event('resize')));
    await expect(page.locator('#touchRotate')).toBeHidden();
  } finally {
    await ctx.close();
  }
  await expectNoPageErrors(errors);
});

test('Classic 0.97d Mobile HUD enforces disabled CashShop X alongside /website/settings?season=classic VIP policy and authentic UI', async ({ browser, request }) => {
  test.setTimeout(6 * 60_000);
  const seasonsRes = await request.get('/data/seasons.json');
  const seasonsJson = seasonsRes.ok()
    ? ((await seasonsRes.json()) as { classic?: unknown; realms?: Record<string, { state?: string; ready?: boolean }> })
    : {};
  const hasClassicRealm = Boolean(seasonsJson.classic)
    || Boolean(seasonsJson.realms?.classic && seasonsJson.realms.classic.state?.trim().toLowerCase() !== 'off')
    || process.env.HNMO_SEASON_COLUMN?.trim().toLowerCase() === 'classic';
  test.skip(!hasClassicRealm, 'Target host does not expose a Classic (0.97d) realm.');

  const errors: string[] = [];
  const vp = MOBILE_LANDSCAPE_VIEWPORTS[0];
  const ctx = await browser.newContext({
    viewport: { width: vp.width, height: vp.height },
    isMobile: true,
    hasTouch: true,
  });
  const page = await ctx.newPage();
  page.on('pageerror', (err) => errors.push(`classic-mobile: ${err.message}`));

  try {
    await runMobileLandscapeControlSweep(page, vp, 'classic');

    // Double-check Classic 0.97d gating invariants explicitly.
    const classicState = await page.evaluate(() => {
      const cls = document.body.classList;
      return {
        noCashShop: cls.contains('hnmo-no-cash-shop'),
        classicRealmClass: cls.contains('hnmo-classic-realm'),
        noMuHelper: cls.contains('hnmo-no-mu-helper'),
        noSdShield: cls.contains('hnmo-no-sd-shield'),
        noGens: cls.contains('hnmo-no-gens'),
        cashShopScript: Boolean((window as unknown as LiveGameWindow).__game.cashShop?.script),
      };
    });
    expect(classicState.noCashShop, 'Classic 0.97d must carry body.hnmo-no-cash-shop').toBe(true);
    expect(classicState.cashShopScript, 'Classic 0.97d must not load CashShop script').toBe(false);

    if (classicState.classicRealmClass) {
      expect(classicState.noMuHelper, 'Classic 0.97d client must mark hnmo-no-mu-helper').toBe(true);
      expect(classicState.noSdShield, 'Classic 0.97d client must mark hnmo-no-sd-shield').toBe(true);
      expect(classicState.noGens, 'Classic 0.97d client must mark hnmo-no-gens').toBe(true);
      await expect(page.locator('#mobileAutoToggle')).toBeHidden();
      await expect(page.locator('#mobileHeroCard .mh-bar.sd')).toBeHidden();
    }
  } finally {
    await ctx.close();
  }
  await expectNoPageErrors(errors);
});
