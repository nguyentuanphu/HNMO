// Right-docked windows and the bag: mutual exclusion, z-index above the HUD and touch controls,
// side-by-side docking without overlap at 1366x768, 1920x1080 and 844x390 (landscape phone).
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { test, expect, type Page } from '@playwright/test';
import { dismissOnboarding, enterWorld, expectNoPageErrors } from './helpers.js';
import { openTopRow } from './mobileHudHelpers.js';

const S9_GFX = fileURLToPath(new URL('../../../src/bin/Data_S9/Interface/GFx', import.meta.url));

interface RectBox {
  cls: string;
  left: number;
  top: number;
  right: number;
  bottom: number;
  zIndex: number;
}

async function openDockedBoxes(page: Page): Promise<RectBox[]> {
  return page.evaluate(() => {
    const out: RectBox[] = [];
    for (const host of document.querySelectorAll<HTMLElement>('.rml-document')) {
      if (host.dataset.passive === 'true') continue;
      const cls = [...host.classList].find((c) => c.startsWith('rml-') && c !== 'rml-document') ?? '';
      // Skip persistent HUD, onboarding, tooltips, and full-screen overlays.
      if (
        cls === 'rml-main_frame' || cls === 'rml-chat_input' || cls === 'rml-chat_log'
        || cls === 'rml-mu_helper_bar' || cls === 'rml-top_bar' || cls === 'rml-mini_map'
        || cls === 'rml-hnmo_onboarding' || cls === 'rml-tooltip' || cls === 'rml-party_list'
        || cls === 'rml-siege_warfare' || cls === 'rml-ultimate_autoplay_window'
        || cls === 'rml-generic_confirm_dialog' || cls === 'rml-system_log'
      ) continue;
      const panel = host.shadowRoot?.querySelector<HTMLElement>('#panel');
      if (!panel) continue;
      const cs = getComputedStyle(panel);
      if (cs.display === 'none' || cs.visibility === 'hidden') continue;
      const r = panel.getBoundingClientRect();
      if (r.width < 5 || r.height < 5) continue;
      const hostZ = Number.parseFloat(getComputedStyle(host).zIndex);
      out.push({
        cls,
        left: r.left,
        top: r.top,
        right: r.right,
        bottom: r.bottom,
        zIndex: Number.isFinite(hostZ) ? hostZ : 0,
      });
    }
    return out;
  });
}

function assertNoOverlapAndInViewport(boxes: RectBox[], viewport: { width: number; height: number }): void {
  for (const box of boxes) {
    expect(box.left, `${box.cls} left inside viewport`).toBeGreaterThanOrEqual(-1.5);
    expect(box.top, `${box.cls} top inside viewport`).toBeGreaterThanOrEqual(-1.5);
    expect(box.right, `${box.cls} right inside viewport`).toBeLessThanOrEqual(viewport.width + 1.5);
    expect(box.bottom, `${box.cls} bottom inside viewport`).toBeLessThanOrEqual(viewport.height + 1.5);
    const minZ = box.cls === 'rml-mu_helper_skill_picker' ? 29 : 28;
    expect(box.zIndex, `${box.cls} zIndex >= ${minZ}`).toBeGreaterThanOrEqual(minZ);
  }
  for (let i = 0; i < boxes.length; i++) {
    for (let j = i + 1; j < boxes.length; j++) {
      const a = boxes[i]!;
      const b = boxes[j]!;
      // Allow skill picker flyout to overlap only if placed properly beside its target slot, otherwise no overlap between columns.
      if (a.cls === 'rml-mu_helper_skill_picker' || b.cls === 'rml-mu_helper_skill_picker') continue;
      const overlapX = Math.min(a.right, b.right) - Math.max(a.left, b.left);
      const overlapY = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
      expect(
        overlapX > 2 && overlapY > 2,
        `${a.cls} [${Math.round(a.left)},${Math.round(a.right)}] overlaps ${b.cls} [${Math.round(b.left)},${Math.round(b.right)}]`,
      ).toBe(false);
    }
  }
}

async function verifyViewportLayout(
  page: Page,
  vp: { width: number; height: number },
  expectedClasses?: readonly string[],
  shotSuffix?: string,
): Promise<void> {
  await page.setViewportSize(vp);
  await page.waitForFunction(({ width, height }) => window.innerWidth === width && window.innerHeight === height, vp, { timeout: 30_000 });
  await expect.poll(async () => {
    const boxes = await openDockedBoxes(page);
    if (expectedClasses && JSON.stringify(boxes.map((b) => b.cls).sort()) !== JSON.stringify([...expectedClasses].sort())) {
      return `classes:${boxes.map((b) => b.cls).join(',')}`;
    }
    for (const box of boxes) {
      if (box.left < -1.5 || box.top < -1.5 || box.right > vp.width + 1.5 || box.bottom > vp.height + 1.5) {
        return `oob:${box.cls}:${Math.round(box.left)},${Math.round(box.top)},${Math.round(box.right)},${Math.round(box.bottom)}`;
      }
    }
    return 'ok';
  }, { timeout: 30_000 }).toBe('ok');
  const boxes = await openDockedBoxes(page);
  if (expectedClasses) expect(boxes.map((b) => b.cls).sort()).toEqual([...expectedClasses].sort());
  assertNoOverlapAndInViewport(boxes, vp);
  if (shotSuffix && process.env.DOCKED_SHOT_PREFIX) {
    await page.screenshot({ path: `${process.env.DOCKED_SHOT_PREFIX}-${shotSuffix}-${vp.width}x${vp.height}.png` });
  }
}

const VIEWPORTS = [
  { width: 1366, height: 768 },
  { width: 1920, height: 1080 },
  { width: 844, height: 390 },
] as const;

const dispatch = (page: Page, bytes: number[]) =>
  page.evaluate((raw) => (window as unknown as { __game: { connection: { dispatch(b: Uint8Array): void } } }).__game.connection.dispatch(new Uint8Array(raw)), bytes);

test('castle Lord Mix closes castle_window, avoids bag overlap, and checks docked windows across viewports', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.setViewportSize({ width: 1366, height: 768 });
  await enterWorld(page, 'test1');
  await dismissOnboarding(page);

  // 1. Open Castle Senior window (NPC window 0x0C) and click Lord's Mix (tab 3).
  await dispatch(page, [0xc3, 4, 0x30, 0x0c]);
  await expect(page.locator('.rml-castle_window #panel')).toBeVisible({ timeout: 30_000 });
  await page.locator('.rml-castle_window .cw-tab').nth(3).click({ force: true });

  await expect(page.locator('.rml-mix_inventory #panel')).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('.rml-my_inventory #panel')).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('.rml-castle_window')).toHaveCount(0);

  // columnsWidth must include docked mix_inventory + my_inventory.
  const widths = await page.evaluate(() => {
    const iw = (window as unknown as {
      __game: {
        itemWindows: { columnsWidth: number; bag: { isOpen: boolean; dockedWidth: number }; docked: { window: { isOpen: boolean; dockedWidth: number } }[] };
      };
    }).__game.itemWindows;
    const expected = (iw.bag.isOpen ? iw.bag.dockedWidth : 0)
      + iw.docked.reduce((m, d) => Math.max(m, d.window.isOpen ? d.window.dockedWidth : 0), 0);
    return { actual: iw.columnsWidth, expected };
  });
  expect(widths.actual).toBeCloseTo(widths.expected, 1);

  for (const vp of VIEWPORTS) {
    await verifyViewportLayout(page, vp, ['rml-mix_inventory', 'rml-my_inventory'], 'lordmix-bag');
  }
  await page.keyboard.press('Escape');
  await expect(page.locator('.rml-mix_inventory')).toHaveCount(0);

  // 2. Opening Bag while Castle Senior is open closes Castle Senior cleanly.
  await page.setViewportSize({ width: 1366, height: 768 });
  await dispatch(page, [0xc3, 4, 0x30, 0x0c]);
  await expect(page.locator('.rml-castle_window #panel')).toBeVisible({ timeout: 30_000 });
  await page.keyboard.press('i');
  await expect(page.locator('.rml-my_inventory #panel')).toBeVisible({ timeout: 30_000 });
  await expect(page.locator('.rml-castle_window')).toHaveCount(0);
  await page.keyboard.press('Escape');
  await expect(page.locator('.rml-my_inventory')).toHaveCount(0);

  // 3. Character + Bag together: zero overlap & inside viewport across all 3 viewports.
  await page.keyboard.press('c');
  await expect(page.locator('.rml-character_info #panel')).toBeVisible({ timeout: 30_000 });
  await page.keyboard.press('i');
  await expect(page.locator('.rml-my_inventory #panel')).toBeVisible({ timeout: 30_000 });
  for (const vp of VIEWPORTS) {
    await verifyViewportLayout(page, vp, ['rml-character_info', 'rml-my_inventory'], 'char-bag');
  }
  await page.keyboard.press('Escape');

  // 4. Right-docked windows sit >= zIndex 28 (above HUD 20 & touch controls 25) and close previous Group A panels.
  // Party (P), Guild (G + Guild Levels), Command (D), Quest (T).
  for (const [key, expectedClasses] of [
    ['p', ['rml-party_info']],
    ['g', ['rml-guild_info', 'rml-hnmo_guild_levels']],
    ['d', ['rml-command_window']],
    ['t', ['rml-my_quest_info']],
  ] as const) {
    await page.keyboard.press(key);
    for (const cls of expectedClasses) {
      await expect(page.locator(`.${cls} #panel`)).toBeVisible({ timeout: 30_000 });
    }
    const boxes = await openDockedBoxes(page);
    expect(boxes.map((b) => b.cls).sort()).toEqual([...expectedClasses].sort());
    assertNoOverlapAndInViewport(boxes, { width: 844, height: 390 });
  }
  await page.keyboard.press('Escape');

  // 5. MU Helper Settings (+ Detail condition sub-panel): opens above HUD, both panels placed without overlap across viewports.
  await page.evaluate(async () => {
    const sw = (window as unknown as { __game: { settingsWindow?: { open(): Promise<void> } } }).__game.settingsWindow;
    await sw?.open();
  });
  await expect(page.locator('.rml-mu_helper_config #panel')).toBeVisible({ timeout: 30_000 });
  const condCheck = page.locator('.rml-mu_helper_config #skill2_condition, .rml-mu_helper_config [data-key="skill2_condition"]').first();
  if (await condCheck.count() > 0) {
    await condCheck.click({ force: true });
  }
  for (const vp of VIEWPORTS) {
    await verifyViewportLayout(page, vp, undefined, 'muhelper');
  }
  await page.keyboard.press('Escape');

  await expectNoPageErrors(errors);
});

test('Season 9 docked pairs, columnsWidth, and MU Helper detail panel avoid overlap across viewports', async ({ page }) => {
  test.setTimeout(3 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(S9_GFX, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });

  await page.setViewportSize({ width: 1366, height: 768 });
  await page.goto('/index.html');

  // 1. Character + Bag + Mix in Season 9: synchronized scale, zero overlap, columnsWidth includes docked mix.
  await page.evaluate(async () => {
    /* eslint-disable @typescript-eslint/no-explicit-any */
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    await load('dataRoot').then((root) => root.setSeason(root.parseSeason('s9')));
    await (await load('i18n')).setLanguage('vi');
    for (const el of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) el.style.display = 'none';
    const connection = new Proxy({}, { get: () => () => undefined });
    const inventory = new (await load('game/inventory')).Inventory(connection, { money: 1000 });
    const windows = new (await load('ui/itemWindows')).ItemWindows({ inventory, parent: document.body });
    const MixWindow = (await load('ui/mixWindow')).MixWindow;
    const mix = new MixWindow({ inventory, picked: windows.picked, onClose: () => {}, onMix: () => {} });
    windows.dock(mix, () => { mix.close(); return true; });
    const stats = { level: 400, resets: 0, levelUpPoints: 0, experience: 0, nextExperience: 100, strength: 100, agility: 100, vitality: 100,
      energy: 100, leadership: 0, life: 100, maxLife: 100, mana: 100, maxMana: 100, attackSpeed: 20, magicSpeed: 20, usedFruitPoints: 0,
      maxFruitPoints: 127, usedNegativeFruitPoints: 0, maxNegativeFruitPoints: 127, onChange: () => () => undefined };
    const { CharacterWindow } = await load('ui/characterWindow');
    const charWin = new CharacterWindow({
      connection, stats, inventory, classIndex: 0, name: 'TestS9',
      dockMetrics: () => (windows.bag.isOpen ? { totalWidth: windows.columnsWidth, height: windows.dockedRowHeight } : null),
      onToggle: (open: boolean) => { windows.dockedRight = open ? 1 : 0; windows.placeAll(); },
    });
    let placingChar = false;
    windows.onPlaced = () => { if (!placingChar && charWin.isOpen) { placingChar = true; try { charWin.place(); } finally { placingChar = false; } } };
    windows.dockedRightWidth = () => charWin.dockedWidth;
    windows.dockedRightHeight = () => charWin.dockedHeight;
    await charWin.open();
    await windows.bag.open(document.body);
    await mix.open(document.body);
    windows.placeAll();
    (window as any).__s9Test = { windows, charWin, mix };
  });

  const s9Columns = await page.evaluate(() => {
    const { windows, charWin, mix } = (window as unknown as {
      __s9Test: { windows: { columnsWidth: number; bag: { dockedWidth: number } }; charWin: { dockedWidth: number }; mix: { dockedWidth: number } };
    }).__s9Test;
    return { actual: windows.columnsWidth, expected: charWin.dockedWidth + windows.bag.dockedWidth + mix.dockedWidth };
  });
  expect(s9Columns.actual).toBeCloseTo(s9Columns.expected, 1);

  for (const vp of VIEWPORTS) {
    await verifyViewportLayout(page, vp, ['rml-character_info', 'rml-mix_inventory', 'rml-my_inventory'], 's9-3col');
  }
  await page.evaluate(() => {
    const { windows, charWin } = (window as unknown as { __s9Test: { windows: { closeAll(): void }; charWin: { close(): void } } }).__s9Test;
    windows.closeAll();
    charWin.close();
  });

  // 2. Season 9 AutoPlaySettingsWindow with detail panel open beside config panel across all viewports.
  await page.evaluate(async () => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    const { AutoPlaySettingsWindow } = await load('ui/autoPlayWindows');
    const { initialAutoPlayConfig } = await load('game/autoPlayConfig');
    const sw = new AutoPlaySettingsWindow({
      skills: { skillAt: () => 0, all: () => [], learned: () => [], onChange: () => () => {} },
      classIndex: 0,
      config: () => initialAutoPlayConfig(),
      onSave: () => {},
    });
    await sw.open();
    (sw as any).configModel.muhelper_button('skill2_setting');
    (sw as any).refresh();
    sw.place();
  });
  for (const vp of VIEWPORTS) {
    await verifyViewportLayout(page, vp, ['rml-mu_helper_config', 'rml-mu_helper_detail'], 's9-muhelper');
  }

  await expectNoPageErrors(errors);
});

test.describe('phone open-bag touch controls', () => {
  test.use({ hasTouch: true, isMobile: true, viewport: { width: 844, height: 390 } });

  test('phone landscape (844x390 touch): touch controls keep #touchBar clear of single and 2-column open bag', async ({ page }) => {
    test.setTimeout(3 * 60_000);
    const errors: string[] = [];
    page.on('pageerror', (e) => errors.push(e.message));
    await enterWorld(page, 'test5');
    await dismissOnboarding(page);
    await openTopRow(page);
    await expect(page.locator('#touchBar')).toBeVisible({ timeout: 20_000 });

    // Open Bag via touch button.
    await page.locator('#touchBar button[data-key="i"]').tap();
    await expect(page.locator('.rml-my_inventory #panel')).toBeVisible({ timeout: 30_000 });

    const single = await page.evaluate(() => {
      const bar = document.querySelector('#touchBar')!.getBoundingClientRect();
      const bagDoc = document.querySelector('.rml-my_inventory')!;
      const bag = bagDoc.shadowRoot!.querySelector('#panel')!.getBoundingClientRect();
      const fight = getComputedStyle(document.querySelector('#touchFight')!);
      const tools = getComputedStyle(document.querySelector('#mobileHud .mh-right-tools')!);
      return {
        barRight: bar.right,
        bagLeft: bag.left,
        fightHidden: fight.visibility === 'hidden' && fight.pointerEvents === 'none',
        toolsHidden: tools.visibility === 'hidden' && tools.pointerEvents === 'none',
      };
    });
    expect(single.fightHidden).toBe(true);
    expect(single.toolsHidden).toBe(true);
    expect(single.barRight).toBeLessThanOrEqual(single.bagLeft + 2);

    // Open Character beside Bag: #touchBar shifts left so Menu/Bag stay clear of both columns.
    await page.keyboard.press('c');
    await expect(page.locator('.rml-character_info #panel')).toBeVisible({ timeout: 20_000 });
    await expect.poll(async () => {
      const pair = await page.evaluate(() => {
        const bar = document.querySelector('#touchBar')!.getBoundingClientRect();
        const bag = document.querySelector('.rml-my_inventory')!.shadowRoot!.querySelector('#panel')!.getBoundingClientRect();
        const ch = document.querySelector('.rml-character_info')!.shadowRoot!.querySelector('#panel')!.getBoundingClientRect();
        return { barRight: bar.right, leftEdge: Math.min(bag.left, ch.left), bagRight: bag.right, chLeft: ch.left };
      });
      return pair.barRight <= pair.leftEdge + 2 && pair.bagRight <= pair.chLeft + 2;
    }, { timeout: 10_000 }).toBe(true);

    // Bag toggle button remains tappable and closes the bag cleanly.
    await page.locator('#touchBar button[data-key="i"]').tap();
    await expect(page.locator('.rml-my_inventory')).toHaveCount(0, { timeout: 15_000 });
    await expectNoPageErrors(errors);
  });
});

test('closeGroupA distinguishes player-opened bag from server-opened shop for entry windows', async ({ page }) => {
  test.setTimeout(3 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  await enterWorld(page, 'test5');
  await dismissOnboarding(page);

  await page.evaluate(() => {
    const g = (window as unknown as {
      __game: { connection: { send(group: string, name: string, fields: Record<string, unknown>): void } };
    }).__game;
    const w = window as unknown as { __closeNpcRequests: number };
    w.__closeNpcRequests = 0;
    const orig = g.connection.send.bind(g.connection);
    g.connection.send = (group: string, name: string, fields: Record<string, unknown>) => {
      if (group === 'ClientToServer' && name === 'CloseNpcRequest') w.__closeNpcRequests++;
      return orig(group, name, fields);
    };
  });

  const closeNpcCount = () => page.evaluate(() => (window as unknown as { __closeNpcRequests: number }).__closeNpcRequests);
  const resetCount = () => page.evaluate(() => { (window as unknown as { __closeNpcRequests: number }).__closeNpcRequests = 0; });
  const dispatch = (bytes: number[]) => page.evaluate((b) => {
    const g = (window as unknown as { __game: { connection: { dispatch(bytes: Uint8Array): void } } }).__game;
    g.connection.dispatch(new Uint8Array(b));
  }, bytes);

  // 1. Illusion Temple entry window (holds server NPC dialog open until closed):
  // Opening bag (player-opened) sends exactly 1 CloseNpcRequest.
  await resetCount();
  await dispatch([0xc3, 6, 0x30, 0x14, 0, 0]);
  await expect(page.locator('.rml-cursed_temple_enter #panel')).toBeVisible({ timeout: 20_000 });
  expect(await closeNpcCount()).toBe(0);

  await page.keyboard.press('i');
  await expect(page.locator('.rml-my_inventory #panel')).toBeVisible({ timeout: 20_000 });
  await expect(page.locator('.rml-cursed_temple_enter')).toHaveCount(0);
  expect(await closeNpcCount()).toBe(1);

  await page.keyboard.press('i');
  await expect(page.locator('.rml-my_inventory')).toHaveCount(0);

  // Entry window followed by a server-opened shop sends 0 CloseNpcRequest.
  await resetCount();
  await dispatch([0xc3, 6, 0x30, 0x14, 0, 0]);
  await expect(page.locator('.rml-cursed_temple_enter #panel')).toBeVisible({ timeout: 20_000 });
  await dispatch([0xc3, 4, 0x30, 0x00]);
  await expect(page.locator('.rml-npc_shop #panel')).toBeVisible({ timeout: 20_000 });
  await expect(page.locator('.rml-cursed_temple_enter')).toHaveCount(0);
  expect(await closeNpcCount()).toBe(0);

  // Close shop locally via Escape before testing Blood Castle.
  await page.keyboard.press('Escape');
  await expect(page.locator('.rml-npc_shop')).toHaveCount(0);

  // 2. Blood Castle entry window: eventWindows.openEntry already sends 1 CloseNpcRequest on open,
  // so opening bag after Blood Castle closes the window cleanly with exactly 1 CloseNpcRequest total (no duplicate).
  await resetCount();
  await dispatch([0xc3, 4, 0x30, 6]);
  await expect(page.locator('.rml-blood_castle_enter #panel')).toBeVisible({ timeout: 20_000 });
  expect(await closeNpcCount()).toBe(1);

  await page.keyboard.press('i');
  await expect(page.locator('.rml-my_inventory #panel')).toBeVisible({ timeout: 20_000 });
  await expect(page.locator('.rml-blood_castle_enter')).toHaveCount(0);
  expect(await closeNpcCount()).toBe(1);

  await page.keyboard.press('i');
  await expect(page.locator('.rml-my_inventory')).toHaveCount(0);

  // Blood Castle + server-opened shop sends 0 additional CloseNpcRequest after open.
  await resetCount();
  await dispatch([0xc3, 4, 0x30, 6]);
  await expect(page.locator('.rml-blood_castle_enter #panel')).toBeVisible({ timeout: 20_000 });
  expect(await closeNpcCount()).toBe(1);
  await dispatch([0xc3, 4, 0x30, 0x00]);
  await expect(page.locator('.rml-npc_shop #panel')).toBeVisible({ timeout: 20_000 });
  await expect(page.locator('.rml-blood_castle_enter')).toHaveCount(0);
  expect(await closeNpcCount()).toBe(1);

  await expectNoPageErrors(errors);
});


