// The skill bar like the desktop's: the learned skills from the server with their icons, the
// skill popup of the current-skill slot, Ctrl + a number over a skill puts it on that key, and the
// number keys pick the current skill.
import { test, expect, type Page } from '@playwright/test';
import { enterWorld, expectNoPageErrors } from './helpers.js';

interface SkillView { skills: { skills: Map<number, number>; hotkeys: number[]; current: number } }

const skillsOf = (page: Page) => page.evaluate(() => {
  const s = (window as unknown as { __game: SkillView }).__game.skills;
  return { skills: [...s.skills], hotkeys: [...s.hotkeys], current: s.current };
});

test('skill list, skill popup, hotkeys', async ({ page }) => {
  const errors: string[] = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await enterWorld(page, 'test400'); // test400's knight knows two skills
  await expect.poll(async () => (await skillsOf(page)).skills.length).toBeGreaterThanOrEqual(2);
  const hud = page.locator('.rml-main_frame');
  // The current skill's icon, a sprite of skill_icons.rcss.
  await expect(hud.locator('#current_skill_slot .skill-icon')).toHaveAttribute('data-decorator', /^image\(skill-icon-/);

  // Hovering the current skill shows its tooltip: the name, its mana cost (skill_eng.bmd).
  await hud.locator('#current_skill_slot').hover();
  const tooltip = page.locator('.rml-tooltip');
  await expect(tooltip).toContainText('Mana:');
  // Where the desktop puts it (CSkillList::QueueTooltip, MainFrameWindow's Tooltip::Show): centred 3 HUD units
  // right of the icon's left edge, its bottom 16 units above the icon less a tenth of a line per line, inside the window.
  const slot = (await hud.locator('#current_skill_slot').boundingBox())!;
  const unit = slot.width / 20; // the current skill's icon is 20 units wide
  await expect.poll(async () => {
    const panel = await tooltip.locator('#tooltip_panel').boundingBox();
    if (!panel) return 'no panel';
    const centre = panel.x + panel.width / 2, bottom = panel.y + panel.height;
    const wantX = Math.min(Math.max(slot.x + 3 * unit, panel.width / 2), 1280 - panel.width / 2);
    return Math.abs(centre - wantX) <= 2 && bottom <= slot.y - 6 * unit && bottom >= slot.y - 18 * unit ? 'placed' : `centre ${centre} (${wantX}), bottom ${bottom} (slot top ${slot.y})`;
  }).toBe('placed');
  await page.screenshot({ path: 'test-results/skill-tooltip.png' });
  await page.mouse.move(640, 200);
  await expect(tooltip).not.toContainText('Mana:');

  // The current-skill slot opens the popup with every learned skill.
  await hud.locator('#current_skill_slot').click();
  const cells = hud.locator('#skill_grid .skill-cell');
  const { skills } = await skillsOf(page);
  await expect(cells).toHaveCount(skills.length);

  // Ctrl + 2 over the second skill puts it on key 2; the row shows it.
  const [secondIndex] = skills[1];
  const second = cells.nth(1);
  await second.hover();
  await page.keyboard.press('Control+Digit2');
  await expect.poll(async () => (await skillsOf(page)).hotkeys[2]).toBe(secondIndex);
  await expect(hud.locator('#skill_slot_1 .skill-hotkey-label')).toHaveText('2');
  await expect(hud.locator('#skill_slot_1 .skill-icon')).toHaveAttribute('data-decorator', /^image\(skill-icon-/);
  await page.screenshot({ path: 'test-results/skills.png' });

  // A click on a popup skill makes it the current one and closes the popup.
  const [firstIndex] = skills[0];
  await hud.locator('#current_skill_slot').click(); // close
  await page.keyboard.press('Digit2');
  await expect.poll(async () => (await skillsOf(page)).current).toBe(secondIndex);
  await expect(hud.locator('#current_skill_slot .skill-hotkey-label')).toHaveText('2');
  await hud.locator('#current_skill_slot').click();
  await cells.first().click();
  await expect.poll(async () => (await skillsOf(page)).current).toBe(firstIndex);
  await expect(cells).toHaveCount(0);
  await expectNoPageErrors(errors);
});

test('skill bar redraws Drain Life, Chain Drive, and Dragon Slasher when skill data arrives after the bar opens', async ({ page }) => {
  await page.goto('/index.html');
  await page.evaluate(async () => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own modules
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason('s6');
    await (await load('i18n')).setLanguage('en');
    for (const el of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) el.style.display = 'none';
    const stats = { level: 400, strength: 1000, agility: 500, energy: 500, leadership: 0, life: 50, maxLife: 100, mana: 25, maxMana: 100, shield: 100, maxShield: 100, ability: 10, maxAbility: 40, masterLevel: 0, experience: 5, nextExperience: 10, onChange: () => () => undefined };
    const conn = { onPacket: () => () => undefined, send: () => undefined };
    const { SkillList, loadSkillData } = await load('game/skills');
    const { Hud } = await load('ui/hud');
    const list = new SkillList(conn, 5, () => undefined);
    // Strengthened master forms loaded before skill_eng.bmd arrives: 458 (Drain Life), 558 (Chain Drive), 564 (Dragon Slasher).
    list.handle(new Uint8Array([
      0xc1, 18, 0xf3, 0x11, 3, 0,
      0, 458 & 0xff, 458 >> 8, 1,
      1, 558 & 0xff, 558 >> 8, 1,
      2, 564 & 0xff, 564 >> 8, 1,
    ]));
    const cfg = new Uint8Array(20).fill(0xff);
    cfg[2] = 458 >> 8; cfg[3] = 458 & 0xff;
    cfg[4] = 558 >> 8; cfg[5] = 558 & 0xff;
    cfg[6] = 564 >> 8; cfg[7] = 564 & 0xff;
    list.applyKeyConfiguration(cfg);
    const hud = new Hud(stats, { inventory: () => undefined }, { item: () => null, count: () => 0, use: () => undefined });
    hud.setSkills({ list, usable: () => true, hasPet: () => false });
    await hud.open(document.body);
    Object.assign(window, { __loadLateSkills: loadSkillData });
  });

  const hud = page.locator('.rml-main_frame');
  for (const sel of ['#current_skill_slot', '#skill_slot_0', '#skill_slot_1', '#skill_slot_2']) {
    await expect(hud.locator(`${sel} .skill-icon`)).not.toHaveAttribute('data-decorator', /^image\(/);
  }

  await page.evaluate(() => (window as unknown as { __loadLateSkills: () => Promise<unknown> }).__loadLateSkills());
  for (const sel of ['#current_skill_slot', '#skill_slot_0', '#skill_slot_1', '#skill_slot_2']) {
    await expect(hud.locator(`${sel} .skill-icon`)).toHaveAttribute('data-decorator', /^image\(master-icon-lit-/);
  }
});

