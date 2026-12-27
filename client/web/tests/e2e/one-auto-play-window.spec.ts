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

  // 0. Top HUD: collapsed cog (#hudToolsToggle) + hero name & FPS right beside Autoplay (.rml-mu_helper_bar).
  const helperBar = page.locator('.rml-mu_helper_bar #panel');
  const toolsToggle = page.locator('#hudToolsToggle');
  const hudStatus = page.locator('.hud-status');
  await expect(helperBar).toBeVisible(OPEN);
  await expect(toolsToggle).toBeVisible();
  await expect(toolsToggle).toHaveAttribute('aria-expanded', 'false');
  await expect(page.locator('#soundButton')).toBeHidden();
  await expect(page.locator('#guideButton')).toBeHidden();
  await expect(page.locator('#settingsButton')).toBeHidden();
  await expect(hudStatus).toBeVisible();
  await expect(page.locator('#heroName')).not.toHaveText('-');
  await expect(page.locator('#fps')).toBeVisible();

  const layoutBoxes = await page.evaluate(() => {
    const bar = document.querySelector('.rml-mu_helper_bar')?.shadowRoot?.querySelector('#panel')?.getBoundingClientRect();
    const tools = document.querySelector('#hudToolsToggle')?.getBoundingClientRect();
    const status = document.querySelector('.hud-status')?.getBoundingClientRect();
    return { bar, tools, status };
  });
  expect(layoutBoxes.bar).toBeTruthy();
  expect(layoutBoxes.tools).toBeTruthy();
  expect(layoutBoxes.status).toBeTruthy();
  expect(layoutBoxes.tools!.left).toBeGreaterThanOrEqual(layoutBoxes.bar!.right - 2);
  expect(layoutBoxes.status!.left).toBeGreaterThanOrEqual(layoutBoxes.tools!.right - 2);
  await page.screenshot({ path: 'test-results/hud-tools-collapsed.png' });

  // Expanding #hudToolsToggle reveals Sound, Guide, Language, Options without breaking outside tap collapse.
  await toolsToggle.click();
  await expect(toolsToggle).toHaveAttribute('aria-expanded', 'true');
  await expect(page.locator('#soundButton')).toBeVisible();
  await expect(page.locator('#guideButton')).toBeVisible();
  await expect(page.locator('#settingsButton')).toBeVisible();
  await page.screenshot({ path: 'test-results/hud-tools-expanded.png' });
  await toolsToggle.click();
  await expect(toolsToggle).toHaveAttribute('aria-expanded', 'false');
  await expect(page.locator('#soundButton')).toBeHidden();

  // 1. Z opens Window 1 with unified 1-page 6-section layout (no legacy tabs, no separate detail window).
  await page.keyboard.press('z');
  await expect(panel).toBeVisible(OPEN);
  const onePage = win.locator('#hnmo_autoplay_onepage');
  await expect(onePage).toBeVisible();
  await expect(win.locator('#tab_0')).toBeHidden();
  await expect(page.locator('.rml-mu_helper_detail')).toBeHidden();
  await expect(oldExtras).toHaveCount(0);
  await expect(oldUltimate).toHaveCount(0);

  for (const sec of ['combat', 'buffs', 'recovery', 'loot', 'patrol', 'stats']) {
    await expect(onePage.locator(`[data-ap-section="${sec}"]`)).toHaveCount(1);
  }
  await expect(onePage.locator('[data-uap-preset="balanced"]')).toBeDisabled();
  await expect(onePage.locator('#uap-autopick-skills')).toBeEnabled();
  await expect(onePage.locator('input[data-uap-key="sparkleGuide"]')).toBeEnabled();

  await onePage.locator('[data-ap-toggle-sec="loot"]').click();
  await expect(onePage.locator('[data-extras-toggle="returnWhenBagFull"]')).toHaveClass(/\bdisabled\b/);
  await expect(onePage.locator('input[data-extras-num="stopAfterMinutes"]')).toBeEnabled();

  await onePage.locator('[data-ap-toggle-sec="patrol"]').click();
  await expect(onePage.locator('#uap-add-spot')).toBeDisabled();

  await onePage.locator('[data-ap-toggle-sec="stats"]').click();
  await expect(onePage.locator('#uap-reset-stats')).toBeVisible();

  const ultOverflow = await page.evaluate(() => {
    const scroll = document.querySelector('.rml-mu_helper_config')?.shadowRoot?.querySelector<HTMLElement>('.hnmo-ap-scroll');
    if (!scroll) return -1;
    return scroll.scrollWidth - scroll.clientWidth;
  });
  expect(ultOverflow).toBeLessThanOrEqual(2);

  // Z closes Window 1 cleanly.
  await page.keyboard.press('z');
  await expect(win).toHaveCount(0);

  // 2. Shift+Z opens with Loot/Town expanded; Alt+Z opens with Recovery/Stats expanded.
  await page.keyboard.press('Shift+Z');
  await expect(panel).toBeVisible(OPEN);
  await expect(onePage.locator('[data-ap-section="loot"]')).not.toHaveClass(/\bcollapsed\b/);
  await page.keyboard.press('Alt+z');
  await expect(onePage.locator('[data-ap-section="stats"]')).not.toHaveClass(/\bcollapsed\b/);
  await page.keyboard.press('Alt+z');
  await expect(win).toHaveCount(0);

  // 4. EN / VI switch translates section titles & controls live.
  await page.keyboard.press('z');
  await expect(panel).toBeVisible(OPEN);
  await page.evaluate(async () => {
    const i18n = await import('/js/i18n.js' as string) as { setLanguage(lang: string): Promise<void> };
    await i18n.setLanguage('vi');
  });
  await expect(onePage.locator('[data-ap-toggle-sec="combat"]')).toContainText('1. Chiến đấu & Kỹ năng');
  await page.evaluate(async () => {
    const i18n = await import('/js/i18n.js' as string) as { setLanguage(lang: string): Promise<void> };
    await i18n.setLanguage('en');
  });
  await expect(onePage.locator('[data-ap-toggle-sec="combat"]')).toContainText('1. Combat & Skills');

  // 5. Save persists huntingRange + stopAfterMinutes/alertOnBagFull + sparkleGuide together.
  const initialRange = await page.evaluate(() => (window as unknown as GameAutoView).__game.autoPlay.config.huntingRange);
  await onePage.locator(initialRange > 0 ? '[data-cfg-step="hunting:-1"]' : '[data-cfg-step="hunting:1"]').click();
  const expectedRange = initialRange > 0 ? initialRange - 1 : initialRange + 1;

  await onePage.locator('[data-ap-toggle-sec="recovery"]').click();
  const initialAlertBag = await page.evaluate(() => (window as unknown as GameAutoView).__game.autoPlayExtras.settings.alertOnBagFull);
  await onePage.locator('[data-extras-toggle="alertOnBagFull"]').click();

  await onePage.locator('[data-ap-toggle-sec="loot"]').click();
  await onePage.locator('input[data-extras-num="stopAfterMinutes"]').fill('45');

  const initialSparkle = await page.evaluate(() => (window as unknown as GameAutoView).__game.autoPlayExtras.settings.sparkleGuide);
  await onePage.locator('input[data-uap-key="sparkleGuide"]').click();

  await win.locator('#btn_save').click();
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

  // If Buff 1 wasn't populated by Auto-Pick yet, open the buff picker and select one if available so buff boxes are tested too.
  const hasBuff = await onePage.evaluate((rootEl) => [...rootEl.querySelectorAll<HTMLElement>('[data-ap-section="buffs"] [data-ap-slot-ico]')].some((el) => Number(el.dataset.apSlotIco || 0) > 0));
  if (!hasBuff) {
    await onePage.locator('[data-ap-toggle-sec="buffs"]').click();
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

  // Expand Buffs & Party as well so all slot elements stay attached and measured.
  const buffsSection = onePage.locator('[data-ap-section="buffs"]');
  if (await buffsSection.evaluate((el) => el.classList.contains('collapsed'))) {
    await onePage.locator('[data-ap-toggle-sec="buffs"]').click();
  }
  await expect(buffsSection).not.toHaveClass(/\bcollapsed\b/);

  // Inspect every populated skill slot box: it must use the single cropped 20x28 sprite tile, never background-size: cover.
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
    await onePage.locator('[data-ap-toggle-sec="buffs"]').click();
    await expect(onePage.locator('[data-ap-section="buffs"]')).not.toHaveClass(/\bcollapsed\b/);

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

    const layout = await win.evaluate((hostEl) => {
      const shadow = hostEl.shadowRoot!;
      const title = shadow.querySelector<HTMLElement>('#title')!;
      const sticky = shadow.querySelector<HTMLElement>('.hnmo-ap-sticky')!;
      const onePageEl = shadow.querySelector<HTMLElement>('#hnmo_autoplay_onepage')!;
      const btnInit = shadow.querySelector<HTMLElement>('#btn_init')!;
      const btnSave = shadow.querySelector<HTMLElement>('#btn_save')!;
      const initLabel = shadow.querySelector<HTMLElement>('#btn_init_label')!;
      const saveLabel = shadow.querySelector<HTMLElement>('#btn_save_label')!;
      return {
        titleBottom: title.getBoundingClientRect().bottom,
        stickyTop: sticky.getBoundingClientRect().top,
        onePageBottom: onePageEl.getBoundingClientRect().bottom,
        initTop: btnInit.getBoundingClientRect().top,
        initRight: btnInit.getBoundingClientRect().right,
        saveLeft: btnSave.getBoundingClientRect().left,
        initBg: getComputedStyle(btnInit).backgroundImage,
        saveBg: getComputedStyle(btnSave).backgroundImage,
        initText: (initLabel.textContent ?? '').trim(),
        saveText: (saveLabel.textContent ?? '').trim(),
        initOverflow: initLabel.scrollWidth > initLabel.clientWidth + 2,
        saveOverflow: saveLabel.scrollWidth > saveLabel.clientWidth + 2,
      };
    });

    expect(layout.titleBottom).toBeLessThan(layout.stickyTop);
    expect(layout.onePageBottom).toBeLessThanOrEqual(layout.initTop + 1);
    expect(layout.initRight).toBeLessThan(layout.saveLeft);
    expect(layout.initBg).toMatch(/url\(/);
    expect(layout.saveBg).toMatch(/url\(/);
    expect(layout.initText).toBe(mode.language === 'vi' ? 'Khởi tạo' : 'Initialization');
    expect(layout.saveText).toBe(mode.language === 'vi' ? 'Lưu Thiết Lập' : 'Save Setting');
    expect(layout.initOverflow).toBe(false);
    expect(layout.saveOverflow).toBe(false);

    await expectNoPageErrors(errors);
  });
}

