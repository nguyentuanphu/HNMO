// Mobile & Tablet Web App + Modern Touch HUD tests (ROADMAP 17.1-17.8):
// - /sw-game.js PWA service worker script + /home.html viewport-fit=cover & responsive mobile layout
// - Saved accounts multi-login switcher on /index.html (EN/VI, no plaintext password stored)
// - MobileHud module: Hero card, collapsible top ribbon, minimap tap-to-walk & pinch/zoom,
//   virtual thumbstick drag vector, swipeable tabbed chat + 5 editable macros, bottom-sheet QoL,
//   Battery Saver (30 FPS) / 120 FPS cap / Wake Lock settings, and EN/VI live switching.
import { test, expect } from '@playwright/test';
import { openTopRow } from './mobileHudHelpers.js';

test.use({ hasTouch: true, viewport: { width: 844, height: 390 } });

test('PWA service worker, home responsive viewport, and saved multi-account switcher (EN/VI)', async ({ page, request }) => {
  const swResp = await request.get('/sw-game.js');
  expect(swResp.status()).toBe(200);
  const swText = await swResp.text();
  expect(swText).toContain('NEVER_CACHE_PREFIXES');
  expect(swText).toContain('/relay');

  // Home page has viewport-fit=cover and renders cleanly on portrait phone (390x844) and tablet (1024x768)
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/home.html');
  const viewportMeta = await page.locator('meta[name="viewport"]').getAttribute('content');
  expect(viewportMeta).toContain('viewport-fit=cover');

  const homeOverflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  expect(homeOverflow).toBeLessThanOrEqual(4);

  // Pre-seed two saved accounts on /index.html (never storing passwords) and test switcher + EN/VI
  await page.setViewportSize({ width: 844, height: 390 });
  await page.addInitScript(() => {
    localStorage.setItem('hnmo.savedAccounts', JSON.stringify([
      { username: 'knight01', host: '127.0.0.1', port: '44406', relay: 'ws://127.0.0.1:18080/relay', updatedAt: 100 },
      { username: 'elf02', host: '127.0.0.1', port: '44407', relay: 'ws://127.0.0.1:18080/relay', updatedAt: 90 },
    ]));
  });
  await page.goto('/index.html?devlogin=1');

  const savedBox = page.locator('#savedAccounts');
  await expect(savedBox).toBeVisible();
  await expect(savedBox).toContainText('Saved accounts');
  await expect(savedBox.locator('.saved-account-pick')).toHaveCount(2);

  // Tap elf02 chip fills username & port without storing any password
  await savedBox.locator('.saved-account-pick', { hasText: 'elf02' }).click();
  await expect(page.locator('#username')).toHaveValue('elf02');
  await expect(page.locator('#port')).toHaveValue('44407');

  // Remove knight01 chip updates DOM & localStorage
  await savedBox.locator('.saved-account-del').first().click();
  await expect(savedBox.locator('.saved-account-pick')).toHaveCount(1);

  // Switch to VI and verify Saved accounts heading updates
  await page.locator('#loginLanguage button[data-lang="vi"]').click();
  await expect(savedBox).toContainText('Tài khoản đã lưu');
});

test('Modern Touch HUD: thumbstick vector, minimap tap-to-walk/zoom, swipeable chat & 5 macros, QoL & EN/VI', async ({ page }) => {
  await page.goto('/index.html?devlogin=1');
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  const harness = await page.evaluate(async () => {
    const jsBase = '/js';
    const { Chat } = await import(`${jsBase}/game/chat.js`);
    const { MobileHud } = await import(`${jsBase}/ui/mobileHud.js`);
    const { BATTERY_SAVER, FPS_CAPS, isBatterySaver } = await import(`${jsBase}/render/quality.js`);
    const { setLanguage } = await import(`${jsBase}/i18n.js`);

    const sentChat: string[] = [];
    const walkedTo: { x: number; y: number }[] = [];
    const sticks: { nx: number; ny: number }[] = [];
    const qolCalls: string[] = [];

    const chat = new Chat();
    chat.enable((text: string) => sentChat.push(text), false);
    chat.add('Welcome to Lorencia', 'system');
    chat.add('Party spot at LT7', 'party', 'WizardPro');

    const hud = new MobileHud({
      chat,
      stickMove: (nx: number, ny: number) => sticks.push({ nx, ny }),
      walkToCell: (cell: { x: number; y: number }) => walkedTo.push(cell),
      fight: () => qolCalls.push('fight'),
      cycleTarget: () => 'Golden Dragon',
      pickNearest: () => { qolCalls.push('pick'); return true; },
      toggleAutoPlay: () => qolCalls.push('auto'),
      openAutoSettings: () => qolCalls.push('autoSettings'),
      openBag: () => qolCalls.push('bag'),
      openCharacter: () => qolCalls.push('char'),
      openParty: () => qolCalls.push('party'),
      openWarp: () => qolCalls.push('warp'),
      openFullMap: () => qolCalls.push('fullMap'),
      openRanking: () => qolCalls.push('ranking'),
      openGuide: () => qolCalls.push('guide'),
      openTimetable: () => qolCalls.push('timetable'),
      openCashShop: () => qolCalls.push('shop'),
      openSettings: () => qolCalls.push('settings'),
      sendCommand: (cmd: string) => qolCalls.push(`cmd:${cmd}`),
      triggerAutoBuff: () => qolCalls.push('autoBuff'),
      toggleHidePlayers: () => true,
      toggleBatterySaver: () => true,
      toggleWakeLock: () => true,
      sellJunk: () => qolCalls.push('sellJunk'),
      repairAll: () => qolCalls.push('repairAll'),
    });

    // Expose touch fight bar inside DOM so button-sync is tested too
    const login = document.getElementById('login');
    if (login) login.hidden = true;
    hud.setMode('modern');
    hud.setInWorld(true);
    hud.update({
      heroName: 'DKKySi',
      className: 'Dark Knight',
      classIndex: 1,
      level: 347,
      resets: 5,
      safeZone: true,
      fps: 120,
      batterySaver: isBatterySaver(BATTERY_SAVER),
      wakeLock: true,
      hideOtherPlayers: false,
      autoPlayActive: true,
      hp: 5200,
      maxHp: 5293,
      sd: 1500,
      maxSd: 1600,
      mp: 3200,
      maxMp: 3393,
      ag: 800,
      maxAg: 900,
      expFraction: 0.425,
      expPercentText: '42.50%',
      mapNumber: 0,
      mapName: 'Lorencia',
      cell: { x: 130, y: 63 },
      buffs: [{ label: 'Greater', secondsLeft: 45 }],
      partyDots: [{ name: 'ElfHealer', cell: { x: 135, y: 68 } }],
      targetName: null,
      skillHotkeys: [
        { hotkey: '1', selected: true, cooldown: 0, usable: true },
        { hotkey: '2', selected: false, cooldown: 0, usable: true },
        { hotkey: '3', selected: false, cooldown: 0, usable: true },
        { hotkey: '4', selected: false, cooldown: 0, usable: true },
        { hotkey: '5', selected: false, cooldown: 0, usable: true },
      ],
      potionCounts: [245, 198, 0, 99],
    });

    (window as unknown as Record<string, unknown>).__mhTest = { sentChat, walkedTo, sticks, qolCalls, hud, setLanguage };
    return { has120Fps: FPS_CAPS.includes(120), batteryCheck: isBatterySaver(BATTERY_SAVER) };
  });

  expect(harness.has120Fps).toBe(true);
  expect(harness.batteryCheck).toBe(true);

  await expect(page.locator('#mobileHud')).toBeVisible();
  await expect(page.locator('#mobileHeroCard')).toContainText('DKKySi');
  await expect(page.locator('#mobileHeroCard')).toContainText('Safe Zone');

  // 0. Compact by default: the chat closed, the map small, no HUD part over the centre 40% of the screen.
  await expect(page.locator('#mobileChatBox')).toBeHidden();
  await expect(page.locator('#mobileMiniMap')).toHaveClass(/mh-map-closed/);
  const overCentre = await page.evaluate(() => {
    const w = innerWidth, h = innerHeight;
    const box = { left: w * 0.3, right: w * 0.7, top: h * 0.3, bottom: h * 0.7 };
    const parts = [...document.querySelectorAll('#mobileHud *, #touchFight button, #touchBar button')] as HTMLElement[];
    return parts.filter((el) => {
      if (el.id === 'mobileRightTools') return false; // only the layer which holds the buttons
      const r = el.getBoundingClientRect();
      if (r.width === 0 || r.height === 0 || getComputedStyle(el).visibility === 'hidden') return false;
      return r.left < box.right && r.right > box.left && r.top < box.bottom && r.bottom > box.top;
    }).map((el) => el.id || el.className);
  });
  expect(overCentre).toEqual([]);

  // 1. One top row: auto play on / off and the menu; the mini map opens from its round button.
  await expect(page.locator('#mobileAutoToggle')).toContainText('Auto ON');
  await openTopRow(page);
  // The menu: the HUD's button, or the key bar's when the touch key bar shows on this page.
  const menuButton = page.locator('#mobileMenuBtn:visible, #touchBar button.more:visible');
  await expect(menuButton).toHaveCount(1);
  await page.locator('#mobileMiniMapToggle').click();
  await expect(page.locator('#mobileMiniMap')).toContainText('Lorencia 130,63');
  await expect(page.locator('#mobileMiniMapCanvas')).toBeVisible();

  // 2. Virtual Analog Thumbstick drag emits normalized vector then resets to 0
  const stick = page.locator('#mobileThumbstick');
  const box = (await stick.boundingBox())!;
  await page.mouse.move(box.x + box.width / 2, box.y + box.height / 2);
  await page.mouse.down();
  await page.mouse.move(box.x + box.width / 2 + 28, box.y + box.height / 2 - 20, { steps: 4 });
  const activeVec = await stick.evaluate((el) => ({ nx: Number(el.dataset.nx), ny: Number(el.dataset.ny) }));
  expect(activeVec.nx).toBeGreaterThan(0.2);
  expect(activeVec.ny).toBeLessThan(-0.15);
  await page.mouse.up();
  const resetVec = await stick.evaluate((el) => ({ nx: Number(el.dataset.nx), ny: Number(el.dataset.ny) }));
  expect(resetVec).toEqual({ nx: 0, ny: 0 });

  // 3. Minimap tap-to-walk calculates non-center target cell
  const mapCanvas = page.locator('#mobileMiniMapCanvas');
  const mBox = (await mapCanvas.boundingBox())!;
  await page.mouse.click(mBox.x + mBox.width * 0.85, mBox.y + mBox.height * 0.7);
  const walks = await page.evaluate(() => (window as unknown as { __mhTest: { walkedTo: { x: number; y: number }[] } }).__mhTest.walkedTo);
  expect(walks.length).toBeGreaterThanOrEqual(1);
  expect(walks[0].x).toBeGreaterThanOrEqual(0);
  expect(walks[0].x).toBeLessThanOrEqual(255);

  // 4. Target lock (on the fight ring) says the locked monster
  await page.locator('#mobileTargetLock').click();
  await expect(page.locator('#mobileTargetLock')).toHaveAttribute('title', /Golden Dragon/);
  await expect(page.locator('#mobileTargetLock')).toHaveClass(/on/);

  // 5. Chat opens from its button; macros (click + edit & save) and EN/VI language switch
  await page.locator('#mobileChatToggle').click();
  await expect(page.locator('#mobileChatBox')).toBeVisible();
  await page.locator('#mobileMacroBar button[data-macro="0"]').click();
  await page.locator('#mobileMacroEditBtn').click();
  await expect(page.locator('#mobileHudSheet')).toBeVisible();
  const macroInputs = page.locator('#mobileHudSheet .mh-macro-row input');
  await expect(macroInputs).toHaveCount(10); // 5 label + 5 text inputs
  await macroInputs.nth(0).fill('Boss!');
  await macroInputs.nth(1).fill('Boss up in Tarkan!');
  await page.locator('#mobileMacroSaveBtn').click();
  await expect(page.locator('#mobileMacroBar button[data-macro="0"]')).toContainText('Boss!');

  // 6. Quick QoL menu sheet (Sell Junk / Repair All / Auto-Loot Filter)
  await menuButton.click();
  await expect(page.locator('#mobileHudSheet')).toBeVisible();
  await page.locator('#mobileQolLootFilter').click();
  await expect(page.locator('#mobileQolLootFilter')).toContainText('Jewels + Exc');
  await page.locator('#mobileQolSellJunk').click();
  const calls = await page.evaluate(() => (window as unknown as { __mhTest: { qolCalls: string[]; sentChat: string[] } }).__mhTest);
  expect(calls.qolCalls).toContain('sellJunk');
  expect(calls.sentChat).toContain('Hello!');

  // 7. Language switch to VI updates HUD zone + tabs cleanly
  await page.evaluate(() => (window as unknown as { __mhTest: { setLanguage(l: string): Promise<void> } }).__mhTest.setLanguage('vi'));
  await expect(page.locator('#mobileHeroCard')).toContainText('An Toàn');
  await expect(page.locator('#mobileChatBox')).toContainText('Thế giới');

  // 8. Hero bars with numbers, no target bar without a target, the skill page and the grouped menu
  await expect(page.locator('#mobileHeroCard')).toContainText('HP 5200 / 5293');
  await expect(page.locator('#mobileHeroCard')).toContainText('SD 1500 / 1600');
  await expect(page.locator('#mobileTargetBar')).toBeHidden();
  await expect(page.locator('#mobileSkillPage')).toHaveText('1/2');
  await page.locator('#mobileSkillPage').click();
  await expect(page.locator('#mobileSkillPage')).toHaveText('2/2');
  await page.locator('#mobileSkillPage').click();
  await menuButton.click();
  await expect(page.locator('#mobileMenuGroups .mh-menu-group')).toHaveCount(7);
  await page.locator('#mobileMenuGroups .mh-menu-group').nth(1).click();
  await expect(page.locator('#mobileMenuGroups .mh-menu-item').first()).toBeVisible();
  // Warp, Auto buff and Party live in the menu now (Character / Social groups).
  await page.locator('#mobileMenuGroups .mh-menu-group').nth(0).click();
  await page.locator('#mobileMenuGroups .mh-menu-item', { hasText: 'Tự buff' }).click();
  await expect(page.locator('#mobileHudSheet')).toBeHidden();
  const after = await page.evaluate(() => (window as unknown as { __mhTest: { qolCalls: string[] } }).__mhTest.qolCalls);
  expect(after).toContain('autoBuff');

  // 9. Narrow (640x360) and Large-scale (1.18x @ 844x390) top-bar AABB collision check with target locked + #touchBar shown
  const checkTopBarOverlap = async (label: string) => {
    const overlap = await page.evaluate(() => {
      const ids = ['mobileHeroCard', 'mobileTargetBar', 'touchBar', 'mobileAutoToggle'];
      const els: { id: string; rect: DOMRect }[] = ids
        .map((id) => ({ id, el: document.getElementById(id) }))
        .filter((x): x is { id: string; el: HTMLElement } => !!x.el && x.el.getBoundingClientRect().width > 0)
        .map((x) => ({ id: x.id, rect: x.el.getBoundingClientRect() }));
      const radar = document.querySelector('#mobileHud .mh-map-btn');
      if (radar) els.push({ id: 'mobileRadarBtn', rect: radar.getBoundingClientRect() });
      const hits: string[] = [];
      for (let i = 0; i < els.length; i++) {
        for (let j = i + 1; j < els.length; j++) {
          const a = els[i].rect;
          const b = els[j].rect;
          const ox = Math.min(a.right, b.right) - Math.max(a.left, b.left);
          const oy = Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top);
          if (ox > 0.5 && oy > 0.5) hits.push(`${els[i].id}<->${els[j].id} (${ox.toFixed(1)}x${oy.toFixed(1)})`);
        }
      }
      return { count: els.length, hits };
    });
    expect(overlap.count, `${label}: expected all 5 top-bar elements visible`).toBe(5);
    expect(overlap.hits, `${label}: top-bar elements overlap`).toEqual([]);
  };

  await page.evaluate(() => {
    const touchBar = document.getElementById('touchBar');
    touchBar?.classList.add('shown');
    const api = (window as unknown as {
      __mhTest: {
        hud: { update: (s: Record<string, unknown>) => void; cycleScale: () => void };
      };
    }).__mhTest;
    api.hud.update({
      heroName: 'DKKySi',
      className: 'Dark Knight',
      classIndex: 1,
      level: 347,
      resets: 5,
      safeZone: true,
      fps: 120,
      batterySaver: true,
      wakeLock: true,
      hideOtherPlayers: false,
      autoPlayActive: true,
      hp: 5200,
      maxHp: 5293,
      sd: 1500,
      maxSd: 1600,
      mp: 3200,
      maxMp: 3393,
      ag: 800,
      maxAg: 900,
      expFraction: 0.425,
      expPercentText: '42.50%',
      mapNumber: 0,
      mapName: 'Lorencia',
      cell: { x: 130, y: 63 },
      buffs: [{ label: 'Greater', secondsLeft: 45 }],
      partyDots: [{ name: 'ElfHealer', cell: { x: 135, y: 68 } }],
      targetName: 'Golden Dragon',
      targetBoss: true,
      targetHpFraction: 0.72,
      skillHotkeys: [
        { hotkey: '1', selected: true, cooldown: 0, usable: true },
        { hotkey: '2', selected: false, cooldown: 0, usable: true },
        { hotkey: '3', selected: false, cooldown: 0, usable: true },
        { hotkey: '4', selected: false, cooldown: 0, usable: true },
        { hotkey: '5', selected: false, cooldown: 0, usable: true },
      ],
      potionCounts: [245, 198, 0, 99],
    });
  });

  await expect(page.locator('#mobileTargetBar')).toBeVisible();
  await page.setViewportSize({ width: 640, height: 360 });
  await checkTopBarOverlap('640x360@1.0x');

  await page.setViewportSize({ width: 844, height: 390 });
  await page.evaluate(() => {
    const api = (window as unknown as { __mhTest: { hud: { cycleScale: () => void } } }).__mhTest;
    api.hud.cycleScale(); // Normal -> Large, as large as every part still has its own place on this page
  });
  await expect.poll(async () => page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--mh-scale').trim())).toBe('1.04');
  await checkTopBarOverlap('844x390@large');

  expect(errors).toEqual([]);
});

test('Must-Fix #5: siege_warfare, crywolf, and passive ProgressBox keep touch combat controls visible while party_info suppresses them', async ({ page }) => {
  await page.goto('/index.html?devlogin=1');

  await page.evaluate(async () => {
    const jsBase = '/js';
    const { Chat } = await import(`${jsBase}/game/chat.js`);
    const { MobileHud } = await import(`${jsBase}/ui/mobileHud.js`);
    const { openDocument } = await import(`${jsBase}/ui/rml.js`);
    const { ProgressBox } = await import(`${jsBase}/ui/fieldEventDocs.js`);

    const chat = new Chat();
    const hud = new MobileHud({
      chat,
      stickMove: () => {},
      walkToCell: () => {},
      fight: () => {},
      cycleTarget: () => null,
      pickNearest: () => false,
      toggleAutoPlay: () => {},
      openAutoSettings: () => {},
      openBag: () => {},
      openCharacter: () => {},
      openParty: () => {},
      openWarp: () => {},
      openFullMap: () => {},
      openRanking: () => {},
      openGuide: () => {},
      openTimetable: () => {},
      openCashShop: () => {},
      openSettings: () => {},
      sendCommand: () => {},
      triggerAutoBuff: () => {},
      toggleHidePlayers: () => false,
      toggleBatterySaver: () => false,
      toggleWakeLock: () => false,
      sellJunk: () => {},
      repairAll: () => {},
    });
    const login = document.getElementById('login');
    if (login) login.hidden = true;
    hud.setMode('modern');
    hud.setInWorld(true);
    document.getElementById('touchFight')?.classList.add('shown');

    const safeModel = new Proxy({}, {
      get(_target, prop) {
        if (prop === 'ranks' || prop === 'lines' || prop === 'strips' || prop === 'empty_state_lines' || prop === 'members') return [];
        if (prop === 'visible' || prop === 'has_party') return false;
        if (prop === 'text_px' || prop === 'progress_width' || prop === 'seal_percent') return 12;
        if (typeof prop === 'string' && prop.includes('percent')) return 50;
        return '';
      },
    });
    const docs: { close: () => void }[] = [];
    docs.push(await openDocument('siege_warfare', safeModel, { parent: document.body }));
    docs.push(await openDocument('crywolf', safeModel, { parent: document.body }));
    const progress = new ProgressBox();
    progress.show(['Sealing Crown'], 10_000);
    (window as unknown as Record<string, unknown>).__mustFix5 = { docs, progress, openDocument, safeModel };
  });

  await expect(page.locator('.rml-siege_warfare')).toHaveCount(1, { timeout: 5000 });
  await expect(page.locator('.rml-crywolf')).toHaveCount(1, { timeout: 5000 });
  await expect(page.locator('.rml-message_box_view')).toHaveCount(1, { timeout: 5000 });

  await expect.poll(() => page.evaluate(() => document.body.getAttribute('data-panel-open')), { timeout: 5000 }).toBeNull();
  await expect(page.locator('#touchFight .fight')).toBeVisible({ timeout: 5000 });

  // Opening a real interactive panel MUST suppress touch combat controls
  await page.evaluate(async () => {
    const ctx = (window as unknown as {
      __mustFix5: {
        docs: { close: () => void }[];
        progress: { close: () => void };
        openDocument: (name: string, model: unknown, opts?: Record<string, unknown>) => Promise<{ close: () => void }>;
        safeModel: unknown;
      };
    }).__mustFix5;
    const partyDoc = await ctx.openDocument('party_info', ctx.safeModel, { parent: document.body });
    ctx.docs.push(partyDoc);
  });
  await expect(page.locator('.rml-party_info')).toHaveCount(1, { timeout: 5000 });
  await expect.poll(() => page.evaluate(() => document.body.getAttribute('data-panel-open')), { timeout: 5000 }).toBe('true');
  await expect(page.locator('#touchFight')).toBeHidden({ timeout: 5000 });
});

test('Should-Fix #1: panel-fit CSS, CommandWindow, and HnmoModalPanel do not distort narrow fine-pointer desktop windows', async ({ browser }) => {
  const ctx = await browser.newContext({ hasTouch: false, viewport: { width: 760, height: 480 } });
  const page = await ctx.newPage();
  try {
    await page.goto('/index.html?devlogin=1');
    const setup = await page.evaluate(async () => {
      document.body.classList.remove('hnmo-modern-hud');
      const jsBase = '/js';
      const { openDocument } = await import(`${jsBase}/ui/rml.js`);
      const { CommandWindow } = await import(`${jsBase}/ui/commandWindow.js`);
      const { HnmoModalPanel } = await import(`${jsBase}/ui/hnmoPanel.js`);

      const doc = await openDocument('my_inventory', {
        text_px: 12, window_title: 'Inventory', exit_tooltip: 'Close',
        items: [], tabs: [],
      }, { parent: document.body });
      const cmd = new CommandWindow({
        allowed: () => true,
        playerAt: () => null,
        onToggle: () => {},
        click: () => {},
        onSpecial: () => {},
        onOpen: () => {},
      });
      await cmd.open();
      const modal = new HnmoModalPanel('desktopNarrowTest', 'Test Modal');
      modal.open();
      return {
        finePointer: window.matchMedia('(pointer: fine)').matches,
        invMaxWidth: getComputedStyle(doc.$('#panel')!).maxWidth,
        invOverflowY: getComputedStyle(doc.$('#panel')!).overflowY,
        cmdOverflow: document.querySelector<HTMLElement>('.rml-command_window')!.shadowRoot!.querySelector<HTMLElement>('#panel')!.style.overflow,
        modalBottom: getComputedStyle(document.querySelector<HTMLElement>('.hnmo-modal')!).bottom,
      };
    });

    expect(setup.finePointer).toBe(true);
    expect(setup.invMaxWidth).toBe('none');
    expect(setup.invOverflowY).toBe('visible');
    expect(setup.cmdOverflow).toBe('visible');
    expect(setup.modalBottom).not.toBe('0px');

    // Enabling modern touch HUD MUST restore mobile/touch fit behavior
    const touchState = await page.evaluate(() => {
      document.body.classList.add('hnmo-modern-hud');
      window.dispatchEvent(new Event('resize'));
      const invPanel = document.querySelector<HTMLElement>('.rml-my_inventory')!.shadowRoot!.querySelector<HTMLElement>('#panel')!;
      const cmdPanel = document.querySelector<HTMLElement>('.rml-command_window')!.shadowRoot!.querySelector<HTMLElement>('#panel')!;
      const modal = document.querySelector<HTMLElement>('.hnmo-modal')!;
      return {
        invMaxWidth: getComputedStyle(invPanel).maxWidth,
        invOverflowY: getComputedStyle(invPanel).overflowY,
        cmdOverflow: cmdPanel.style.overflow,
        modalInside: ((box) => box.left >= 0 && box.top >= 0 && box.right <= innerWidth && box.bottom <= innerHeight)(modal.getBoundingClientRect()),
        modalAboveKeyboard: (() => {
          document.documentElement.style.setProperty('--hnmo-keyboard-inset', '200px');
          return modal.getBoundingClientRect().bottom <= innerHeight - 200;
        })(),
      };
    });

    expect(touchState.invMaxWidth).not.toBe('none');
    expect(touchState.invOverflowY).toBe('auto');
    expect(touchState.cmdOverflow).toBe('auto');
    expect(touchState.modalInside).toBe(true);
    expect(touchState.modalAboveKeyboard).toBe(true);
  } finally {
    await ctx.close();
  }
});

test('Should-Fix #2: OnboardingWindow clears doc.root pointer-events:none and touch styles when leaving touch mode', async ({ page }) => {
  await page.goto('/index.html?devlogin=1');
  const before = await page.evaluate(async () => {
    const jsBase = '/js';
    const { OnboardingWindow } = await import(`${jsBase}/ui/onboardingWindow.js`);
    document.body.classList.add('hnmo-modern-hud');
    const win = new OnboardingWindow({
      send: () => {},
      message: () => {},
      itemName: () => 'Kris',
      mapName: () => 'Lorencia',
      heroMap: () => 0,
      heroCell: () => ({ x: 130, y: 120 }),
    });
    const payload = new TextEncoder().encode(JSON.stringify({
      v: 1,
      status: 'active',
      steps: [{
        id: 'hunt1', kind: 'hunt', titleEn: 'First Hunt', titleVi: 'Săn đầu',
        hintEn: 'Defeat Spiders', hintVi: 'Đánh Nhện', target: 5, optional: false,
        done: false, skipped: false, reward: { zen: 1000, coins: 0, coinType: 'WCoinC', items: [] },
      }],
      current: { id: 'hunt1', value: 1, target: 5 },
      done: 0,
      total: 1,
      final: { zen: 5000, coins: 0, coinType: 'WCoinC', items: [] },
      owed: [],
    }));
    const pkt = new Uint8Array(5 + payload.length);
    pkt[0] = 0xC2;
    pkt[1] = (pkt.length >> 8) & 0xff;
    pkt[2] = pkt.length & 0xff;
    pkt[3] = 0xF5;
    pkt[4] = 0x0F;
    pkt.set(payload, 5);
    win.handle(pkt);
    await win.open();
    for (let i = 0; i < 40; i++) {
      if (document.querySelector('.rml-hnmo_onboarding')?.shadowRoot?.querySelector('#panel')) break;
      await new Promise((r) => setTimeout(r, 25));
    }
    const root = document.querySelector<HTMLElement>('.rml-hnmo_onboarding')!.shadowRoot!.querySelector<HTMLElement>('.rml-body')!;
    const scrollEl = root.querySelector<HTMLElement>('.ob-scroll');
    return {
      pointerEvents: root.style.pointerEvents,
      hasTouchClass: root.classList.contains('hnmo-onboarding-touch'),
      touchVar: root.style.getPropertyValue('--ob-touch-36'),
      scrollMaxHeight: scrollEl?.style.maxHeight ?? '',
    };
  });

  expect(before.hasTouchClass).toBe(true);
  expect(before.touchVar).not.toBe('');
  expect(before.scrollMaxHeight).not.toBe('');

  const after = await page.evaluate(() => {
    document.body.classList.remove('hnmo-modern-hud');
    window.dispatchEvent(new Event('resize'));
    const root = document.querySelector<HTMLElement>('.rml-hnmo_onboarding')!.shadowRoot!.querySelector<HTMLElement>('.rml-body')!;
    const scrollEl = root.querySelector<HTMLElement>('.ob-scroll');
    return {
      pointerEvents: root.style.pointerEvents,
      hasTouchClass: root.classList.contains('hnmo-onboarding-touch'),
      touchVar: root.style.getPropertyValue('--ob-touch-36'),
      scrollMaxHeight: scrollEl?.style.maxHeight ?? '',
      scrollOverflowY: scrollEl?.style.overflowY ?? '',
    };
  });

  expect(after.pointerEvents).toBe('');
  expect(after.hasTouchClass).toBe(false);
  expect(after.touchVar).toBe('');
  expect(after.scrollMaxHeight).toBe('');
  expect(after.scrollOverflowY).toBe('');
});

test('a very small phone: the target bar stays clear of the open hero card and on the screen', async ({ page }) => {
  await page.setViewportSize({ width: 540, height: 390 });
  await page.goto('/index.html?devlogin=1');

  await page.evaluate(async () => {
    const jsBase = '/js';
    const { Chat } = await import(`${jsBase}/game/chat.js`);
    const { MobileHud } = await import(`${jsBase}/ui/mobileHud.js`);

    const chat = new Chat();
    const hud = new MobileHud({
      chat,
      stickMove: () => {},
      walkToCell: () => {},
      fight: () => {},
      cycleTarget: () => null,
      pickNearest: () => false,
      toggleAutoPlay: () => {},
      openAutoSettings: () => {},
      openBag: () => {},
      openCharacter: () => {},
      openParty: () => {},
      openWarp: () => {},
      openFullMap: () => {},
      openRanking: () => {},
      openGuide: () => {},
      openTimetable: () => {},
      openCashShop: () => {},
      openSettings: () => {},
      sendCommand: () => {},
      triggerAutoBuff: () => {},
      toggleHidePlayers: () => false,
      toggleBatterySaver: () => false,
      toggleWakeLock: () => false,
      sellJunk: () => {},
      repairAll: () => {},
    });
    const login = document.getElementById('login');
    if (login) login.hidden = true;
    document.body.classList.add('in-world');
    hud.setMode('modern');
    hud.setInWorld(true);
    hud.update({
      heroName: 'DarkKnight',
      classIndex: 1,
      level: 320,
      resets: 5,
      safeZone: false,
      mapName: 'Lorencia',
      cell: { x: 120, y: 120 },
      life: 1000,
      maxLife: 1000,
      mana: 400,
      maxMana: 400,
      ag: 200,
      maxAg: 200,
      sd: 500,
      maxSd: 500,
      expFraction: 0.4,
      expPercentText: '40%',
      autoPlayActive: false,
      hideOtherPlayers: false,
      batterySaver: false,
      wakeLock: false,
      buffs: [],
      partyDots: [],
      targetName: 'Golden Dragon',
      targetHealth: 0.85,
      targetIsBoss: true,
      skillHotkeys: [],
      potionCounts: [0, 0, 0, 0],
    });
    (window as unknown as Record<string, unknown>).__narrowHud = hud;
  });

  await page.locator('#mobileHud .mh-hero').click();
  await expect(page.locator('#mobileHud .mh-hero.mh-expanded')).toHaveCount(1);
  await expect(page.locator('#mobileTargetBar')).toBeVisible();

  const metrics = await page.evaluate(() => {
    const rect = document.getElementById('mobileTargetBar')!.getBoundingClientRect();
    return {
      viewportWidth: window.innerWidth,
      left: rect.left,
      card: document.getElementById('mobileHeroCard')!.getBoundingClientRect().right,
      right: rect.right,
    };
  });

  expect(metrics.left).toBeGreaterThanOrEqual(metrics.card);
  expect(metrics.right).toBeLessThanOrEqual(metrics.viewportWidth - 8);
});

test('both button layouts: no touch control covers another one, and each is big enough for a finger', async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem('hnmo.language', 'vi'));
  await page.goto('/index.html?devlogin=1');
  await page.evaluate(async () => {
    const jsBase = '/js';
    const { Chat } = await import(`${jsBase}/game/chat.js`);
    const { MobileHud } = await import(`${jsBase}/ui/mobileHud.js`);
    const { setLanguage } = await import(`${jsBase}/i18n.js`);
    await setLanguage('vi');
    const login = document.getElementById('login');
    if (login) login.hidden = true;
    document.body.classList.add('in-world');
    const chat = new Chat();
    chat.enable(() => undefined, false);
    chat.add('Tổ đội ở LT7', 'party', 'WizardPro');
    const hud = new MobileHud(new Proxy({ chat }, { get: (target, key) => (key === 'chat' ? target.chat : () => null) }));
    hud.setMode('modern');
    hud.setInWorld(true);
    document.getElementById('touchBar')?.classList.add('shown');
    document.getElementById('touchFight')?.classList.add('shown');
    const refresh = () => hud.update({
      heroName: 'DKKySi1234', className: 'Dark Knight', classIndex: 1, level: 400, resets: 99, safeZone: true, fps: 120,
      batterySaver: false, wakeLock: true, hideOtherPlayers: false, autoPlayActive: false, hp: 5200, maxHp: 5293, sd: 1500, maxSd: 1600,
      mp: 3200, maxMp: 3393, ag: 800, maxAg: 900, expFraction: 0.4, expPercentText: '40.00%', mapNumber: 0, mapName: 'Lorencia',
      cell: { x: 130, y: 63 }, buffs: [{ buff: 5, label: 'Greater', secondsLeft: 45 }, { label: 'VIP', secondsLeft: 0 }], partyDots: [],
      targetName: 'Golden Dragon', targetIsBoss: true, targetHealth: 0.7, quest: { title: 'Săn 5 Nhện', detail: '1/5' },
      skillHotkeys: ['1', '2', '3', '4', '5'].map((hotkey, at) => ({ hotkey, selected: false, cooldown: 0, usable: true, skillId: 41 + at })),
      potionCounts: [245, 198, 3, 99],
    });
    refresh();
    (window as unknown as Record<string, unknown>).__boxes = { refresh, hud };
  });
  const problems = () => page.evaluate(() => {
    (window as unknown as { __boxes: { refresh(): void } }).__boxes.refresh();
    const controls = ['#mobileHeroCard', '.mh-buffs', '#mobileTargetBar', '#touchBar button', '#mobileAutoToggle', '.mh-minimap-body',
      '.mh-quest-tracker', '#mobileChatToggle', '#mobileSoundQuick', '#mobileMenuBtn', '#mobileRowFold', '#mobileHideAll', '.mh-stick', '.mh-chat', '#touchFight button', '.mh-arc'];
    const boxes = controls.flatMap((selector) => [...document.querySelectorAll<HTMLElement>(selector)]
      .map((element, at) => ({ name: `${selector}[${at}]`, element, box: element.getBoundingClientRect() })))
      .filter(({ element, box }) => box.width > 0 && box.height > 0 && element.checkVisibility({ visibilityProperty: true }));
    const found: string[] = [];
    boxes.forEach((a, i) => {
      if (a.box.left < -0.5 || a.box.top < -0.5 || a.box.right > innerWidth + 0.5 || a.box.bottom > innerHeight + 0.5) found.push(`${a.name} leaves the screen`);
      for (const b of boxes.slice(i + 1)) {
        const x = Math.min(a.box.right, b.box.right) - Math.max(a.box.left, b.box.left);
        const y = Math.min(a.box.bottom, b.box.bottom) - Math.max(a.box.top, b.box.top);
        if (x > 0.5 && y > 0.5) found.push(`${a.name} and ${b.name} (${x.toFixed(1)} x ${y.toFixed(1)})`);
      }
    });
    const chat = document.querySelector('.mh-chat')!.getBoundingClientRect();
    if (chat.width) for (const part of document.querySelectorAll('.mh-chat-tab, .mh-chat-input-row > *')) {
      if (part.getBoundingClientRect().right > chat.right + 0.5) found.push(`${part.textContent || part.tagName} sticks out of the chat box`);
    }
    for (const button of document.querySelectorAll<HTMLElement>('#mobileHud button, #touchBar button, #touchFight button')) {
      const box = button.getBoundingClientRect();
      if (!box.width || !button.checkVisibility({ visibilityProperty: true })) continue;
      if (box.width < 43.5 || box.height < 43.5) found.push(`${button.id || button.className || button.textContent} is only ${box.width.toFixed(1)} x ${box.height.toFixed(1)}`);
    }
    return { shown: boxes.map(({ name }) => name), found };
  });
  const look = (layout: number, state: string) => page.evaluate(([wanted, name]) => {
    type Hud = { layout: number; cycleLayout(): void; setFold(part: string, value: boolean): void; mapOpen: boolean; applyMapOpen(): void };
    const { hud } = (window as unknown as { __boxes: { hud: Hud } }).__boxes;
    if (hud.layout !== wanted) hud.cycleLayout();
    const open = name !== 'start';
    for (const part of ['questCollapsed', 'rowFolded']) hud.setFold(part, !open);
    hud.setFold('heroOpen', name === 'open, hero card');
    hud.setFold('chatOpen', name === 'open, chat');
    hud.mapOpen = open;
    hud.applyMapOpen();
    hud.setFold('clean', name === 'hidden');
  }, [layout, state] as const);
  for (const [width, height] of [[844, 390], [667, 375]]) {
    await page.setViewportSize({ width, height });
    for (const [layout, name] of [[0, 'row'], [1, 'arc']] as const) {
      for (const state of ['start', 'open, hero card', 'open, chat', 'hidden']) {
        await look(layout, state);
        const { shown, found } = await problems();
        expect(found, `${width} x ${height}, ${name}, ${state}`).toEqual([]);
        // 5 skills, 3 potions, the attack; hidden: besides them only the stick, the 3 small buttons, the hero card and "Show".
        expect(shown.filter((control) => control.startsWith('#touchFight')).length).toBe(9);
        if (state === 'hidden') expect(shown.length).toBe(15);
      }
    }
  }
  // The row is the start; the choice is remembered.
  expect(await page.evaluate(() => localStorage.getItem('hnmo.mobileButtonLayout'))).toBe('1');
});

test.describe('a phone held sideways', () => {
  test.use({ hasTouch: true, isMobile: true, viewport: { width: 844, height: 390 } });

  test('starts with little on the screen; folding, the layout and setting the places work with taps and are remembered', async ({ page }) => {
    const open = async () => {
      await page.goto('/index.html?devlogin=1');
      await page.evaluate(async () => {
        const jsBase = '/js';
        const { Chat } = await import(`${jsBase}/game/chat.js`);
        const { MobileHud } = await import(`${jsBase}/ui/mobileHud.js`);
        document.getElementById('login')!.hidden = true;
        document.body.classList.add('in-world');
        const chat = new Chat();
        chat.enable(() => undefined, false);
        const hud = new MobileHud(new Proxy({ chat }, { get: (target, key) => (key === 'chat' ? target.chat : () => null) }));
        hud.setMode('modern');
        hud.setInWorld(true);
        document.getElementById('touchBar')!.classList.add('shown');
        document.getElementById('touchFight')!.classList.add('shown');
        const asked: string[] = [];
        for (const kind of ['skill', 'potion']) {
          window.addEventListener(`hnmo-assign-${kind}`, (event) => asked.push(`${kind} ${(event as CustomEvent<{ slot: number }>).detail.slot}`));
        }
        hud.update({
          heroName: 'A', className: 'Dark Knight', classIndex: 1, level: 1, resets: 0, safeZone: true, hp: 1, maxHp: 1, sd: 0, maxSd: 0, mp: 1, maxMp: 1, ag: 1, maxAg: 1,
          expFraction: 0, expPercentText: '0%', mapNumber: 0, mapName: 'Lorencia', cell: { x: 130, y: 63 }, buffs: [], partyDots: [], targetName: '',
          skillHotkeys: ['1', '2', '3', '4', '5'].map((hotkey, at) => ({ hotkey, selected: false, cooldown: 0, usable: true, skillId: at === 0 ? 41 : 0 })),
          potionCounts: [0, 0, 0, 0],
        });
        (window as unknown as Record<string, unknown>).__asked = asked;
      });
    };
    const fight = page.locator('#touchFight button:visible');
    await open();
    await expect(page.locator('#mobileChatBox')).toBeHidden();
    await expect(page.locator('.mh-quest-open')).toBeHidden();
    await expect(page.locator('#touchBar')).toBeHidden();
    // The one skill, one "+" because no potion is set, and the attack.
    await expect(fight).toHaveCount(3);
    await page.locator('#mobileRowFold').tap();
    await expect(page.locator('#touchBar')).toBeVisible();
    await page.locator('#touchBar button.more').tap();
    await page.locator('.mh-menu-group[data-group="settings"]').tap();
    const layout = page.locator('.mh-menu-item', { hasText: 'Button layout' });
    await expect(layout).toContainText('One row');
    await layout.tap();
    await expect(layout).toContainText('Arc');
    await expect(page.locator('body')).toHaveClass(/hnmo-buttons-arc/);
    await page.locator('.mh-menu-item', { hasText: 'Set skills' }).tap();
    await expect(fight).toHaveCount(9);
    await fight.nth(2).tap();
    await fight.nth(6).tap();
    expect(await page.evaluate(() => (window as unknown as { __asked: string[] }).__asked)).toEqual(['skill 2', 'potion 1']);
    await page.locator('.mh-assign-hint button').tap();
    await expect(fight).toHaveCount(3);
    await page.locator('#mobileHideAll').tap();
    await expect(page.locator('#touchBar')).toBeHidden();
    await expect(page.locator('#mobileMiniMap')).toBeHidden();
    await open();
    await expect(page.locator('#mobileMiniMap')).toBeHidden();
    await expect(page.locator('body')).toHaveClass(/hnmo-buttons-arc/);
    await page.locator('#mobileHideAll').tap();
    await expect(page.locator('#touchBar')).toBeVisible();
  });
});

test.describe('a phone held upright', () => {
  test.use({ hasTouch: true, isMobile: true, viewport: { width: 390, height: 844 } });

  test('shows only the screen which says to turn it, until it is turned', async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem('hnmo.language', 'vi'));
    await page.goto('/index.html?devlogin=1');
    const turn = page.locator('#touchRotate');
    await expect(turn).toBeVisible();
    await expect(turn).toContainText('Xoay ngang điện thoại để chơi');
    // It fills the screen, and what lies behind takes no touch and no key.
    const behind = () => page.evaluate(() => {
      const box = document.getElementById('touchRotate')!.getBoundingClientRect();
      const points = [[5, 5], [innerWidth - 5, 5], [5, innerHeight - 5], [innerWidth - 5, innerHeight - 5], [innerWidth / 2, innerHeight / 4]];
      const input = document.getElementById('username') as HTMLInputElement;
      input.focus();
      return {
        fills: box.width >= innerWidth && box.height >= innerHeight,
        reached: points.map(([x, y]) => document.elementFromPoint(x, y)).filter((hit) => !hit?.closest('#touchRotate')).length,
        typed: document.activeElement === input,
      };
    });
    expect(await behind()).toEqual({ fills: true, reached: 0, typed: false });
    await page.keyboard.press('Escape');
    await page.keyboard.press('Escape');
    await expect(turn).toBeVisible();
    await page.setViewportSize({ width: 844, height: 390 });
    await expect(turn).toBeHidden();
    await page.locator('#username').focus();
    await expect(page.locator('#username')).toBeFocused();
  });

  test('leaves the website usable upright', async ({ page }) => {
    await page.goto('/home.html');
    await expect(page.locator('body')).toBeVisible();
    await expect(page.locator('#touchRotate')).toHaveCount(0);
  });
});
