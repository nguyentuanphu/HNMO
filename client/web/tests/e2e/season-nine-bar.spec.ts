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
  await page.evaluate(async ({ season, language }) => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own modules, without their types
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const stats = { life: 50, maxLife: 100, mana: 25, maxMana: 100, shield: 100, maxShield: 100, ability: 10, maxAbility: 40, level: 100, masterLevel: 0, experience: 5, nextExperience: 10, onChange: () => () => undefined };
    const hud = new (await load('ui/hud')).Hud(stats, {}, { item: () => null, count: () => 0, use: () => undefined });
    await hud.open(document.body);
    const chat = new (await load('game/chat')).Chat({ parent: document.body });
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

for (const season of ['s6', 'arena', 'classic']) {
  test(`another season keeps its own bars (${season})`, async ({ page }) => {
    await open(page, season, 'en');
    await expect(page.locator('.rml-chat_input #panel')).toBeVisible();
    await expect(page.locator('.rml-main_frame .s9-art, .rml-chat_input .s9-art')).toHaveCount(0);
  });
}
