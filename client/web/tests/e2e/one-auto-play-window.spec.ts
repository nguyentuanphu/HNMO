// Unified Auto Play window (Part 6): Window 1 (mu_helper_config) merges the desktop helper
// settings (Hunting / Obtaining / Other Settings) with Extras (Shift+Z) and Ultimate (Alt+Z) as
// two new web-side tabs, fitted cleanly to Window 1, with unified Save, EN/VI localization,
// preserved Free/VIP locks, and the compact Ultimate HUD bar opening the Ultimate tab.
import { test, expect } from '@playwright/test';
import { dismissOnboarding, enterWorld, expectNoPageErrors } from './helpers.js';

interface GameAutoView {
  __game: {
    hero: { name: string };
    autoPlay: { config: { huntingRange: number; obtainingRange: number; maxSecondsAway: number } };
    autoPlayExtras: {
      settings: { returnWhenBagFull: boolean; potionsToBuy: number; stopAfterMinutes: number; alertOnBagFull: boolean; showUltimateHud: boolean; sparkleGuide: boolean; patrolIdleSeconds: number };
      policy: { enabled: boolean; isVip: boolean; vipLevel?: number };
    };
  };
}

const OPEN = { timeout: 90_000 };

test('Window 1 unifies five tabs, shortcuts, Save, switcher, EN/VI texts, and HUD bar', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  await enterWorld(page, 'test9');
  await dismissOnboarding(page);

  const win = page.locator('.rml-mu_helper_config');
  const panel = win.locator('#panel');
  const oldExtras = page.locator('.auto-play-extras');
  const oldUltimate = page.locator('#hnmo-ultimate-autoplay-panel');
  const hud = page.locator('#hnmo-ultimate-hud');
  await expect(hud).toBeHidden({ timeout: 30_000 });

  // 0. Top HUD: no #hudToolsToggle gear beside hero name; only hero name & FPS sit beside Autoplay (.rml-mu_helper_bar).
  const helperBar = page.locator('.rml-mu_helper_bar #panel');
  const hudStatus = page.locator('.hud-status');
  await expect(helperBar).toBeVisible(OPEN);
  await expect(page.locator('#hudToolsToggle')).toHaveCount(0);
  await expect(hudStatus).toBeVisible();
  await expect(page.locator('#heroName')).not.toHaveText('-');
  await expect(page.locator('#fps')).toBeVisible();

  const layoutBoxes = await page.evaluate(() => {
    const bar = document.querySelector('.rml-mu_helper_bar')?.shadowRoot?.querySelector('#panel')?.getBoundingClientRect();
    const status = document.querySelector('.hud-status')?.getBoundingClientRect();
    return { bar, status };
  });
  expect(layoutBoxes.bar).toBeTruthy();
  expect(layoutBoxes.status).toBeTruthy();
  expect(layoutBoxes.status!.left).toBeGreaterThanOrEqual(layoutBoxes.bar!.right - 2);
  await page.screenshot({ path: 'test-results/hud-tools-removed.png' });

  // System menu (Esc) now holds Switch Character, Language (EN/VN), Options, and Report a Bug.
  await page.keyboard.press('Escape');
  const sysMenu = page.locator('.rml-sys_menu');
  await expect(sysMenu.locator('#btn_switch_character')).toBeVisible();
  await expect(sysMenu.locator('#btn_language')).toBeVisible();
  await expect(sysMenu.locator('#btn_report_bug')).toBeVisible();
  await page.keyboard.press('Escape');

  // 1. Z opens Window 1 with unified 5-tab layout (no legacy tabs, no separate detail window).
  await page.keyboard.press('z');
  await expect(panel).toBeVisible(OPEN);
  const onePage = win.locator('#hnmo_autoplay_onepage');
  await expect(onePage).toBeVisible();
  await expect(win.locator('#tab_0')).toBeHidden();
  await expect(page.locator('.rml-mu_helper_detail')).toBeHidden();
  await expect(oldExtras).toHaveCount(0);
  await expect(oldUltimate).toHaveCount(0);

  for (let i = 0; i < 5; i++) {
    await expect(onePage.locator(`[data-ap-tab="${i}"]`)).toHaveCount(1);
  }
  await expect(onePage.locator('#uap-autopick-skills')).toBeEnabled();
  await expect(onePage.locator('input[data-uap-key="sparkleGuide"]')).toBeEnabled();

  await onePage.locator('[data-ap-tab="2"]').click();
  await expect(onePage.locator('[data-extras-toggle="returnWhenBagFull"]')).toHaveClass(/\bdisabled\b/);

  await onePage.locator('[data-ap-tab="3"]').click();
  await expect(onePage.locator('input[data-extras-num="stopAfterMinutes"]')).toBeEnabled();
  await expect(onePage.locator('#uap-add-spot')).toBeDisabled();
  await expect(onePage.locator('#uap-reset-stats')).toBeVisible();

  await onePage.locator('[data-ap-tab="4"]').click();
  await expect(onePage.locator('[data-uap-preset="balanced"]')).toBeDisabled();

  const ultOverflow = await page.evaluate(() => {
    const scroll = document.querySelector('.rml-mu_helper_config')?.shadowRoot?.querySelector<HTMLElement>('.hnmo-ap-scroll');
    if (!scroll) return -1;
    return scroll.scrollWidth - scroll.clientWidth;
  });
  expect(ultOverflow).toBeLessThanOrEqual(2);

  // Z closes Window 1 cleanly.
  await page.keyboard.press('z');
  await expect(win).toHaveCount(0);

  // 2. Shift+Z opens the Loot tab; Alt+Z goes on to the Advanced tab, and pressed there it closes the window.
  await page.keyboard.press('Shift+Z');
  await expect(panel).toBeVisible(OPEN);
  await expect(onePage.locator('[data-ap-tab="2"]')).toHaveClass(/\bactive\b/);
  await page.keyboard.press('Alt+z');
  await expect(onePage.locator('[data-ap-tab="3"]')).toHaveClass(/\bactive\b/);
  await page.keyboard.press('Alt+z');
  await expect(win).toHaveCount(0);

  // 4. EN / VI switch translates tabs & section titles live.
  await page.keyboard.press('z');
  await expect(panel).toBeVisible(OPEN);
  await page.evaluate(async () => {
    const i18n = await import('/js/i18n.js' as string) as { setLanguage(lang: string): Promise<void> };
    await i18n.setLanguage('vi');
  });
  await expect(onePage.locator('[data-ap-tab="0"]')).toContainText('Chiến đấu');
  await expect(onePage.locator('[data-ap-tab="3"]')).toContainText('Nâng cao');
  await page.evaluate(async () => {
    const i18n = await import('/js/i18n.js' as string) as { setLanguage(lang: string): Promise<void> };
    await i18n.setLanguage('en');
  });
  await expect(onePage.locator('[data-ap-tab="0"]')).toContainText('Combat');

  // 5. Save persists huntingRange + stopAfterMinutes/alertOnBagFull + sparkleGuide together.
  const initialRange = await page.evaluate(() => (window as unknown as GameAutoView).__game.autoPlay.config.huntingRange);
  await onePage.locator(initialRange > 0 ? '[data-cfg-step="hunting:-1"]' : '[data-cfg-step="hunting:1"]').click();
  const expectedRange = initialRange > 0 ? initialRange - 1 : initialRange + 1;

  const initialSparkle = await page.evaluate(() => (window as unknown as GameAutoView).__game.autoPlayExtras.settings.sparkleGuide);
  await onePage.locator('[data-ap-tab="0"] label:has(input[data-uap-key="sparkleGuide"]), label:has(input[data-uap-key="sparkleGuide"])').click();

  await onePage.locator('[data-ap-tab="3"]').click();
  const initialAlertBag = await page.evaluate(() => (window as unknown as GameAutoView).__game.autoPlayExtras.settings.alertOnBagFull);
  await onePage.locator('[data-extras-toggle="alertOnBagFull"]').click();
  await onePage.locator('input[data-extras-num="stopAfterMinutes"]').fill('45');

  await onePage.locator('#hnmo-ap-save').click();
  await expect(win).toHaveCount(0);

  const savedState = await page.evaluate(() => {
    const g = (window as unknown as GameAutoView).__game;
    const raw = localStorage.getItem(`hnmo.autoPlayExtras.${g.hero.name}`);
    return {
      huntingRange: g.autoPlay.config.huntingRange,
      settings: g.autoPlayExtras.settings,
      persisted: raw ? JSON.parse(raw) : null,
    };
  });
  expect(savedState.huntingRange).toBe(expectedRange);
  expect((savedState.settings as unknown as { alertOnBagFull: boolean }).alertOnBagFull).toBe(!initialAlertBag);
  expect(savedState.settings.stopAfterMinutes).toBe(45);
  expect(savedState.settings.sparkleGuide).toBe(!initialSparkle);
  expect(savedState.persisted?.stopAfterMinutes).toBe(45);
  expect(savedState.persisted?.sparkleGuide).toBe(!initialSparkle);

  await expectNoPageErrors(errors);
});

test('Auto Play skill and buff boxes draw single 20x28 sprites without shrinking the whole sheet', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (err) => errors.push(err.message));

  await enterWorld(page, 'test400');
  await dismissOnboarding(page);

  await page.keyboard.press('z');
  const win = page.locator('.rml-mu_helper_config');
  const onePage = win.locator('#hnmo_autoplay_onepage');
  await expect(onePage).toBeVisible(OPEN);

  await onePage.locator('#uap-autopick-skills').click();

  // Wait until at least Basic and Skill 1 (or any attack skill slot) are populated with non-zero skill IDs and rendered.
  await expect.poll(async () => onePage.evaluate((rootEl) => {
    const filled = [...rootEl.querySelectorAll<HTMLElement>('[data-ap-slot-ico]')].filter((el) => Number(el.dataset.apSlotIco || 0) > 0);
    return filled.filter((el) => {
      const bg = getComputedStyle(el).backgroundImage;
      return Boolean(bg && bg !== 'none');
    }).length;
  })).toBeGreaterThanOrEqual(2);

  // Check Buff 1 slot in Combat tab (slot 3 is Support) and Recovery tab (Buff 1..3).
  const hasBuff = await onePage.evaluate((rootEl) => [...rootEl.querySelectorAll<HTMLElement>('[data-ap-slot="3"] [data-ap-slot-ico]')].some((el) => Number(el.dataset.apSlotIco || 0) > 0));
  if (!hasBuff) {
    await onePage.locator('[data-ap-slot="3"]').click();
    const firstBuffPick = page.locator('.rml-mu_helper_skill_picker .mhsp-entry').first();
    if (await firstBuffPick.count().catch(() => 0)) {
      await firstBuffPick.click();
    }
  }

  // Keep Basic / Skill 1 / Skill 2 in view at the top of the scroll area when capturing screenshots.
  await onePage.evaluate((rootEl) => {
    const sc = rootEl.querySelector<HTMLElement>('.hnmo-ap-scroll');
    if (sc) sc.scrollTop = 0;
  });

  if (process.env.AUTOPLAY_SCREENSHOT_OUT) {
    await page.screenshot({ path: process.env.AUTOPLAY_SCREENSHOT_OUT });
  }

  // Inspect every populated skill slot box: it must use the single cropped 20x28 sprite tile, never background-size: cover.
  const readSlots = () => onePage.evaluate((rootEl) => {
    const items = [...rootEl.querySelectorAll<HTMLElement>('[data-ap-slot-ico]')];
    return items.map((el) => {
      const cs = getComputedStyle(el);
      const rect = el.getBoundingClientRect();
      return {
        skillId: Number(el.dataset.apSlotIco || 0),
        decorator: el.dataset.decorator ?? '',
        backgroundImage: cs.backgroundImage,
        backgroundSize: cs.backgroundSize,
        width: rect.width,
        height: rect.height,
      };
    });
  });

  const slots = await readSlots();
  // The buffs have their own place on the Recovery tab, and only the open tab's slots are in the page.
  await onePage.locator('[data-ap-tab="1"]').click();
  const buffsSection = onePage.locator('[data-ap-section="buffs"]');
  await expect(buffsSection).toBeVisible();
  slots.push(...await readSlots());

  const populated = slots.filter((s) => s.skillId > 0);
  expect(populated.length).toBeGreaterThanOrEqual(2);
  for (const slot of populated) {
    expect(slot.backgroundImage).toMatch(/url\(/);
    expect(slot.backgroundSize).not.toBe('cover');
    expect(slot.backgroundSize).not.toBe('contain');
    // Cropping one 20x28 cell out of the multi-cell sheet yields > 150% background-size on both axes.
    const parts = slot.backgroundSize.trim().split(/\s+/);
    expect(parts.length).toBeGreaterThanOrEqual(2);
    for (const part of parts.slice(0, 2)) {
      if (part.endsWith('%')) {
        expect(parseFloat(part)).toBeGreaterThan(150);
      } else {
        expect(parseFloat(part)).toBeGreaterThan(slot.width * 2);
      }
    }
    // Box keeps the 20:28 native game skill icon aspect ratio (~0.714).
    const ratio = slot.width / slot.height;
    expect(Math.abs(ratio - (20 / 28))).toBeLessThan(0.06);
    expect(slot.decorator).toMatch(/^image\(skill-icon-/);
  }

  await expectNoPageErrors(errors);
});

for (const mode of [
  { name: 's9', season: 's9', width: 1280, height: 720, phone: false, language: 'en' },
  { name: 'classic', season: 'classic', width: 1280, height: 720, phone: false, language: 'en' },
  { name: 'phone', season: 's6', width: 390, height: 844, phone: true, language: 'en' },
  { name: 'vi', season: 'classic', width: 1280, height: 720, phone: false, language: 'vi' },
  { name: 'phone-vi', season: 's6', width: 390, height: 844, phone: true, language: 'vi' },
] as const) {
  test(`Auto Play skill and buff boxes crop single 20x28 sprites (${mode.name})`, async ({ page }) => {
    const errors: string[] = [];
    page.on('pageerror', (err) => errors.push(err.message));

    await page.setViewportSize({ width: mode.width, height: mode.height });
    await page.goto('/index.html');

    await page.evaluate(async ({ season, phone, language }) => {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any -- page modules loaded dynamically
      const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
      (await load('dataRoot')).setSeason(season);
      if (language !== 'en') {
        await (await load('i18n')).setLanguage(language);
      }
      await (await load('game/skills')).loadSkillData();
      if (phone) {
        document.body.classList.add('hnmo-modern-hud');
      }
      for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) {
        element.style.display = 'none';
      }

      const { AutoPlaySettingsWindow } = await load('ui/autoPlayWindows');
      const { initialAutoPlayConfig } = await load('game/autoPlayConfig');
      const { AutoPlayExtras } = await load('game/autoPlayExtras');
      const { SkillList } = await load('game/skills');

      const fakeConn = { onPacket: () => () => undefined };
      const skillList = new SkillList(fakeConn, 1, () => undefined);
      skillList.skills.set(0, 41);
      skillList.skills.set(1, 42);
      skillList.skills.set(2, 43);
      skillList.skills.set(3, 48);

      let cfg = initialAutoPlayConfig();
      const extras = new AutoPlayExtras(
        'HeroDemo',
        {
          active: () => false,
          start: () => undefined,
          stop: () => undefined,
          hero: () => ({ cell: { x: 125, y: 125 }, dead: false } as any),
          mapNumber: () => 0,
          mapWarpName: () => 'Lorencia',
          say: () => undefined,
          walkTo: () => false,
          npcs: () => [],
          talkTo: () => undefined,
          shopOpen: () => false,
          shopItems: () => new Map(),
          buy: () => undefined,
          sell: () => false,
          selling: () => false,
          closeShop: () => undefined,
          bagItems: () => [],
          bagFull: () => false,
          healingPotions: () => 0,
          isHealingPotion: () => false,
          isKeeper: () => false,
          message: () => undefined,
          experience: () => 0,
          money: () => 0,
          hasJewels: () => false,
          depositAllJewels: () => false,
          monsters: () => [],
          huntingRange: () => cfg.huntingRange,
          setOrigin: () => undefined,
          applyUltimateHooks: () => undefined,
        },
        season,
      );

      const win = new AutoPlaySettingsWindow({
        skills: skillList,
        classIndex: 1, // Blade Knight
        config: () => cfg,
        onSave: (next: typeof cfg) => { cfg = next; },
      });

      win.attachExtras({
        extras,
        mapName: () => 'Lorencia',
        onAutoPickSkills: () => {
          const next = { ...cfg, skills: [41, 42, 43] as [number, number, number], buffs: [48, 0, 0] as [number, number, number] };
          cfg = next;
          win.load(next);
          return true;
        },
      });

      await win.open(0);
    }, { season: mode.season, phone: mode.phone, language: mode.language });

    const win = page.locator('.rml-mu_helper_config');
    const onePage = win.locator('#hnmo_autoplay_onepage');
    await expect(onePage).toBeVisible(OPEN);

    await onePage.locator('#uap-autopick-skills').click();

    await expect.poll(async () => onePage.evaluate((rootEl) => {
      const filled = [...rootEl.querySelectorAll<HTMLElement>('[data-ap-slot-ico]')].filter((el) => Number(el.dataset.apSlotIco || 0) > 0);
      return filled.filter((el) => {
        const bg = getComputedStyle(el).backgroundImage;
        return Boolean(bg && bg !== 'none');
      }).length;
    })).toBeGreaterThanOrEqual(4);

    // Keep Basic / Skill 1 / Skill 2 visible when capturing.
    await onePage.evaluate((rootEl) => {
      const sc = rootEl.querySelector<HTMLElement>('.hnmo-ap-scroll');
      if (sc) sc.scrollTop = 0;
    });

    if (process.env.AUTOPLAY_THEME_SHOT_DIR && process.env.AUTOPLAY_PHASE) {
      await page.screenshot({ path: `${process.env.AUTOPLAY_THEME_SHOT_DIR}/${mode.name}-${process.env.AUTOPLAY_PHASE}.png` });
    }

    const slots = await onePage.evaluate((rootEl) => {
      const items = [...rootEl.querySelectorAll<HTMLElement>('[data-ap-slot-ico]')];
      return items.map((el) => {
        const cs = getComputedStyle(el);
        const rect = el.getBoundingClientRect();
        return {
          skillId: Number(el.dataset.apSlotIco || 0),
          decorator: el.dataset.decorator ?? '',
          backgroundImage: cs.backgroundImage,
          backgroundSize: cs.backgroundSize,
          width: rect.width,
          height: rect.height,
        };
      });
    });

    const populated = slots.filter((s) => s.skillId > 0);
    expect(populated.length).toBeGreaterThanOrEqual(4);
    for (const slot of populated) {
      expect(slot.backgroundImage).toMatch(/url\(/);
      expect(slot.backgroundSize).not.toBe('cover');
      expect(slot.backgroundSize).not.toBe('contain');
      const parts = slot.backgroundSize.trim().split(/\s+/);
      expect(parts.length).toBeGreaterThanOrEqual(2);
      for (const part of parts.slice(0, 2)) {
        if (part.endsWith('%')) {
          expect(parseFloat(part)).toBeGreaterThan(150);
        } else {
          expect(parseFloat(part)).toBeGreaterThan(slot.width * 2);
        }
      }
      const ratio = slot.width / slot.height;
      expect(Math.abs(ratio - (20 / 28))).toBeLessThan(0.06);
      expect(slot.decorator).toMatch(/^image\(skill-icon-/);
    }

    const layout = await onePage.evaluate((rootEl) => {
      const header = rootEl.querySelector<HTMLElement>('.hnmo-ap-header')!;
      const tabsBar = rootEl.querySelector<HTMLElement>('.hnmo-ap-tabs')!;
      const scroll = rootEl.querySelector<HTMLElement>('.hnmo-ap-scroll')!;
      const foot = rootEl.querySelector<HTMLElement>('.hnmo-ap-foot')!;
      const btnInit = rootEl.querySelector<HTMLElement>('#hnmo-ap-reset')!;
      const btnSave = rootEl.querySelector<HTMLElement>('#hnmo-ap-save')!;
      return {
        headerBottom: header.getBoundingClientRect().bottom,
        tabsBottom: tabsBar.getBoundingClientRect().bottom,
        scrollBottom: scroll.getBoundingClientRect().bottom,
        footTop: foot.getBoundingClientRect().top,
        initRight: btnInit.getBoundingClientRect().right,
        saveLeft: btnSave.getBoundingClientRect().left,
        initText: (btnInit.textContent ?? '').trim(),
        saveText: (btnSave.textContent ?? '').trim(),
        scrollOverflowX: scroll.scrollWidth > scroll.clientWidth + 2,
        isRedTheme: rootEl.classList.contains('hnmo-theme-red'),
        isClassicTheme: rootEl.classList.contains('hnmo-theme-classic'),
      };
    });

    expect(layout.headerBottom).toBeLessThanOrEqual(layout.tabsBottom);
    expect(layout.tabsBottom).toBeLessThanOrEqual(layout.scrollBottom);
    expect(layout.scrollBottom).toBeLessThanOrEqual(layout.footTop + 1);
    expect(layout.initRight).toBeLessThan(layout.saveLeft);
    expect(layout.initText).toBe(mode.language === 'vi' ? 'Đặt lại' : 'Reset');
    expect(layout.saveText).toBe(mode.language === 'vi' ? 'Lưu' : 'Save');
    expect(layout.scrollOverflowX).toBe(false);
    expect(layout.isRedTheme).toBe(mode.season === 's9' || mode.season === 'classic');
    expect(layout.isClassicTheme).toBe(mode.season === 'classic');

    await expectNoPageErrors(errors);
  });
}

