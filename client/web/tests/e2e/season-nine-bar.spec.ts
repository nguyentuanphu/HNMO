// The Season 9 main bar and chat bar stand where that season's own frames put them, their gauges follow the hero, and the
// chat and the opened skill list are never open together; the other seasons keep their bars.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { test, expect, type Page } from '@playwright/test';

const PICTURES = fileURLToPath(new URL('../../../src/bin/Data_S9/Interface/GFx', import.meta.url));

async function open(page: Page, season: string, language: string): Promise<void> {
  await page.route('**/data/s9/Interface/GFx/*.ozd', (route) => {
    const file = path.join(PICTURES, path.basename(new URL(route.request().url()).pathname));
    return existsSync(file) ? route.fulfill({ body: readFileSync(file) }) : route.fulfill({ status: 404 });
  });
  await page.goto('/index.html');
  await page.waitForFunction(() => Boolean((window as unknown as { __game?: { debug?: { Hud?: unknown } } }).__game?.debug?.Hud), null, { timeout: 60_000 });
  await page.evaluate(async ({ season, language }) => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own bundle, without its types
    const debug = (window as unknown as { __game: { debug: Record<string, any> } }).__game.debug;
    debug.setSeason(season);
    await debug.setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const stats = { life: 50, maxLife: 100, mana: 25, maxMana: 100, shield: 100, maxShield: 100, ability: 10, maxAbility: 40, level: 100, masterLevel: 0, experience: 5, nextExperience: 10, onChange: () => () => undefined };
    const hud = new debug.Hud(stats, {}, { item: () => null, count: () => 0, use: () => undefined });
    await hud.open(document.body);
    const chat = new debug.Chat({ parent: document.body });
    chat.enable(() => undefined);
    await chat.ready;
    chat.add('hello', 'chat', 'Friend');
    chat.add('party up', 'party', 'Friend');
    Object.assign(window, { __hud: hud, __chat: chat });
    chat.openInput();
  }, { season, language });
}

const box = async (page: Page, selector: string) => (await page.locator(selector).boundingBox())!;

for (const [width, height] of [[1024, 768], [1920, 1080]] as const) {
  test(`the Season 9 bars stand at their places (${width}x${height})`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await open(page, 's9', 'vi');
    // The bar grows slower than a large screen (hudScale), docked to its lower centre.
    const unit = (await box(page, '.rml-main_frame #hud_layout')).width / 920.6, left = (width - 1024 * unit) / 2;
    const orb = await box(page, '.rml-main_frame #bar_hp');
    expect(Math.abs(orb.x - left - 208 * unit)).toBeLessThan(2);
    expect(Math.abs(orb.y - height + (768 - 663) * unit)).toBeLessThan(2);
    const fill = await box(page, '.rml-main_frame #bar_hp_fill');
    expect(Math.abs(fill.height / orb.height - 0.5)).toBeLessThan(0.03);
    expect(Math.abs(fill.y + fill.height - orb.y - orb.height)).toBeLessThan(1.5);

    const manaOrb = await box(page, '.rml-main_frame #bar_mp');
    const manaFill = await box(page, '.rml-main_frame #bar_mp .gauge-fill-vertical');
    expect(Math.abs(manaFill.height / manaOrb.height - 0.25)).toBeLessThan(0.03);
    expect(Math.abs(manaFill.y + manaFill.height - manaOrb.y - manaOrb.height)).toBeLessThan(1.5);

    const bar = await box(page, '.rml-chat_input #panel');
    expect(bar.y + bar.height).toBeLessThanOrEqual(orb.y);
    const words = page.locator('.rml-chat_input .cib-btn');
    await expect(words.nth(0)).toHaveText('Thường');
    await expect(words.nth(6)).toHaveText('Chat');
    const log = await box(page, '.rml-chat_log #panel');
    expect(log.y + log.height).toBeLessThanOrEqual(bar.y);

    // The tabs: one line each, right over the first line.
    const tabs = await box(page, '.rml-chat_log #hnmo_tabs'), first = await box(page, '.rml-chat_log .chat-line >> nth=0');
    expect(Math.abs(tabs.y + tabs.height - first.y)).toBeLessThan(4);
    expect(tabs.height).toBeLessThan(first.height * 1.8);
  });
}

test('Season 9: the chat and the skill list are not open together, and the tabs go with the chat', async ({ page }) => {
  await open(page, 's9', 'en');
  await page.evaluate(() => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own objects
    const { __hud: hud, __chat: chat } = window as any;
    hud.onSkillListOpen = () => { if (chat.seasonNine) chat.close(); };
    chat.onOpen = () => { if (chat.seasonNine) hud.closeSkillList(); };
  });
  const input = page.locator('.rml-chat_input #panel'), tabs = page.locator('.rml-chat_log #hnmo_tabs');
  await expect(input).toBeVisible();
  await tabs.getByText('Party').click();
  await page.locator('.rml-main_frame #current_skill_slot').click();
  await expect(input).toBeHidden();
  await expect(tabs).toBeHidden();
  await expect(page.locator('.rml-main_frame #skill_grid')).not.toHaveClass(/hidden/);
  await page.evaluate(() => (window as unknown as { __chat: { openInput(): void } }).__chat.openInput());
  await expect(input).toBeVisible();
  await expect(page.locator('.rml-main_frame #skill_grid')).toHaveClass(/hidden/);
});

test('Season 9: skill tooltips follow the bar size while Season 6.3 and Classic stay unchanged on desktop and phone', async ({ page }) => {
  await page.route('**/data/s9/Interface/GFx/*.ozd', (route) => {
    const file = path.join(PICTURES, path.basename(new URL(route.request().url()).pathname));
    return existsSync(file) ? route.fulfill({ body: readFileSync(file) }) : route.fulfill({ status: 404 });
  });

  async function setupHudWithSkills(season: string, themeName: string, vp: { width: number; height: number }): Promise<number> {
    await page.setViewportSize(vp);
    await page.goto('/index.html');
    await page.waitForFunction(() => Boolean((window as unknown as { __game?: { debug?: { Hud?: unknown } } }).__game?.debug?.Hud), null, { timeout: 60_000 });
    return page.evaluate(async ({ season, themeName }) => {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own bundle, without its types
      const debug = (window as unknown as { __game: { debug: Record<string, any> } }).__game.debug;
      debug.setTheme(themeName);
      debug.setSeason(season);
      await debug.setLanguage('en');
      await debug.loadSkillData();
      for (const el of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) el.style.display = 'none';
      const stats = { level: 400, strength: 1000, agility: 500, energy: 500, leadership: 0, life: 50, maxLife: 100, mana: 25, maxMana: 100, shield: 100, maxShield: 100, ability: 10, maxAbility: 40, masterLevel: 0, experience: 5, nextExperience: 10, onChange: () => () => undefined };
      const conn = { onPacket: () => () => undefined, send: () => undefined };
      const { SkillList, skillTooltipLines, ItemTooltipView, Hud, hudScale } = debug;
      const list = new SkillList(conn, 1, () => undefined);
      list.handle(new Uint8Array([0xc1, 14, 0xf3, 0x11, 2, 0, 0, 41, 0, 1, 1, 42, 0, 1]));
      const cfg = new Uint8Array(20).fill(0xff);
      cfg[2] = 0; cfg[3] = 41; cfg[4] = 0; cfg[5] = 42;
      list.applyKeyConfiguration(cfg);
      const hud = new Hud(stats, { inventory: () => undefined }, { item: () => null, count: () => 0, use: () => undefined });
      const tipView = new ItemTooltipView(document.body, () => null);
      const anchors: { index: number | null; anchor: { x: number; y: number } | null }[] = [];
      hud.setSkills({
        list,
        usable: () => true,
        hasPet: () => false,
        tooltip: (index: number | null, anchor: { x: number; y: number } | null) => {
          anchors.push({ index, anchor });
          if (index === null || !anchor) { tipView.hide(); return; }
          const skill = list.skillAt(index);
          void tipView.showLines(skillTooltipLines(skill, stats, 1), { left: anchor.x, top: anchor.y, width: 0, height: 0 }, { index }, { anchor });
        },
      });
      await hud.open(document.body);
      Object.assign(window, { __anchors: anchors });
      return hudScale() as number;
    }, { season, themeName });
  }

  async function lastAnchor(): Promise<{ x: number; y: number }> {
    const call = await page.evaluate(() => (window as unknown as { __anchors: { anchor: { x: number; y: number } | null }[] }).__anchors.at(-1));
    expect(call?.anchor).toBeTruthy();
    if (!call?.anchor) throw new Error('expected tooltip anchor');
    return call.anchor;
  }

  for (const vp of [{ width: 1024, height: 768 }, { width: 1920, height: 1080 }, { width: 390, height: 844 }]) {
    await setupHudWithSkills('s9', 'legacy', vp);
    const barBox = await box(page, '.rml-main_frame #hud_layout');
    const unit = barBox.width / 920.6;
    for (const sel of ['#current_skill_slot', '#skill_slot_0']) {
      const slotBox = await box(page, `.rml-main_frame ${sel}`);
      await page.locator(`.rml-main_frame ${sel}`).hover();
      const anchor = await lastAnchor();
      expect(Math.abs(anchor.x - (slotBox.x + slotBox.width / 2))).toBeLessThan(1.5);
      expect(Math.abs(anchor.y - (slotBox.y - 10 * unit))).toBeLessThan(1.5);
    }
    await page.locator('.rml-main_frame #current_skill_slot').click();
    const cellBox = await box(page, '.rml-main_frame #skill_grid .skill-cell >> nth=0');
    await page.locator('.rml-main_frame #skill_grid .skill-cell >> nth=0').hover();
    const gridAnchor = await lastAnchor();
    expect(Math.abs(gridAnchor.x - (cellBox.x + cellBox.width / 2))).toBeLessThan(1.5);
    expect(Math.abs(gridAnchor.y - (cellBox.y - 10 * unit))).toBeLessThan(1.5);
  }

  // Season 6.3 and Classic keep their exact existing anchors on desktop and phone width.
  for (const [season, themeName] of [['s6', 'legacy'], ['classic', 'classic']] as const) {
    for (const vp of [{ width: 1280, height: 720 }, { width: 390, height: 844 }]) {
      const scale = await setupHudWithSkills(season, themeName, vp);
      const curBox = await box(page, '.rml-main_frame #current_skill_slot');
      await page.locator('.rml-main_frame #current_skill_slot').hover();
      const curAnchor = await lastAnchor();
      expect(Math.abs(curAnchor.x - (curBox.x + 3 * scale))).toBeLessThan(1);
      expect(Math.abs(curAnchor.y - (curBox.y - 16 * scale))).toBeLessThan(1);
      if (season === 's6') {
        const slot0Box = await box(page, '.rml-main_frame #skill_slot_0');
        await page.locator('.rml-main_frame #skill_slot_0').hover();
        const slotAnchor = await lastAnchor();
        expect(Math.abs(slotAnchor.x - (slot0Box.x + 10 * scale))).toBeLessThan(1);
        expect(Math.abs(slotAnchor.y - (slot0Box.y - 10 * scale))).toBeLessThan(1);
      }
      await page.locator('.rml-main_frame #current_skill_slot').click();
      const cellBox = await box(page, '.rml-main_frame #skill_grid .skill-cell >> nth=0');
      await page.locator('.rml-main_frame #skill_grid .skill-cell >> nth=0').hover();
      const gridAnchor = await lastAnchor();
      expect(Math.abs(gridAnchor.x - (cellBox.x + 15 * scale))).toBeLessThan(1);
      expect(Math.abs(gridAnchor.y - (cellBox.y - 10 * scale))).toBeLessThan(1);
    }
  }
});

for (const season of ['s6', 'arena', 'classic']) {
  test(`another season keeps its own bars (${season})`, async ({ page }) => {
    await open(page, season, 'en');
    await expect(page.locator('.rml-chat_input #panel')).toBeVisible();
    await expect(page.locator('.rml-main_frame .s9-art, .rml-chat_input .s9-art')).toHaveCount(0);
  });
}
