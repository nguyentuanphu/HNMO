// The windows docked at the right edge are drawn from the game's own Season 9 frames in a Season 9 world (the bag first):
// a click finds the slot which is drawn there, texts stay in their fields, the other seasons keep their look, and a frame
// or picture which can't be read leaves the whole window as it was.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { test, expect, type Page } from '@playwright/test';

const FILES = fileURLToPath(new URL('../../../src/bin/Data_S9/Interface/GFx', import.meta.url));

/* eslint-disable @typescript-eslint/no-explicit-any -- the page's own modules, without their types */
type Shown = Window & { __windows: any; __inventory: any };

async function open(page: Page, season: string, language = 'vi', broken: () => string = () => ''): Promise<void> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const name = path.basename(new URL(route.request().url()).pathname), file = path.join(FILES, name);
    return name === broken() || !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  await page.evaluate(async ({ season, language }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const connection = new Proxy({}, { get: () => () => undefined });
    const inventory = new (await load('game/inventory')).Inventory(connection, { money: 1234567890 });
    const item = { group: 14, number: 13, level: 0, durability: 1, luck: false, skill: false, guardian: false, optionLevel: 0, optionType: 0, excellent: 0,
      ancientSet: 0, ancientBonus: 0, harmony: 0, sockets: [], socketBonus: 0, length: 12, width: 1, height: 1 };
    for (const slot of [0, 8, 12, 75]) inventory.storage(0).set(slot, { ...item });
    const w = window as unknown as Shown;
    w.__inventory = inventory;
    w.__windows = new (await load('ui/itemWindows')).ItemWindows({ inventory, parent: document.body });
  }, { season, language });
  await show(page);
}

const show = (page: Page) => page.evaluate(async () => {
  const windows = (window as unknown as Shown).__windows;
  await windows.bag.open(document.body);
  windows.placeAll();
});
const close = (page: Page) => page.evaluate(() => { (window as unknown as Shown).__windows.bag.close(); });
const size = (page: Page) => page.evaluate(() => (window as unknown as Shown).__windows.bag.doc.seasonNine as { width: number; height: number } | null);

/** The slot a click at the middle of each slot's drawn box takes up, and what lies outside the window or the screen. */
const check = (page: Page) => page.evaluate(() => {
  const { bag } = (window as unknown as Shown).__windows, faults: string[] = [];
  const frame = bag.panel.getBoundingClientRect() as DOMRect, scale = frame.width / bag.panel.offsetWidth;
  if (frame.left < -0.5 || frame.top < -0.5 || frame.right > innerWidth + 0.5 || frame.bottom > innerHeight + 0.5) faults.push('the window is larger than the screen');
  const at = (rect: DOMRect) => bag.pointOf({ clientX: rect.left + rect.width / 2, clientY: rect.top + rect.height / 2 });
  const cells = [...bag.panel.querySelectorAll('#item_grid .item-cell')] as HTMLElement[];
  if (cells.length !== 64) faults.push(`${cells.length} cells`);
  cells.forEach((cell, index) => {
    const slot = bag.gridSlotAt(at(cell.getBoundingClientRect()));
    if (slot !== 12 + index) faults.push(`cell ${index}: slot ${slot}`);
  });
  for (const [slot, box] of bag.slotBoxes) {
    const found = bag.equipmentSlotAt({ x: box.x + box.w / 2, y: box.y + box.h / 2 });
    if (found !== slot) faults.push(`equipment ${slot}: ${found}`);
    if (box.x < 0 || box.y < 0 || box.x + box.w > bag.panel.offsetWidth || box.y + box.h > bag.panel.offsetHeight) faults.push(`equipment ${slot} outside`);
  }
  for (const field of bag.panel.querySelectorAll('[data-s9-fit]') as NodeListOf<HTMLElement>) {
    if (!field.textContent?.trim() || field.offsetParent === null) continue;
    const range = document.createRange();
    range.selectNodeContents(field);
    const words = range.getBoundingClientRect(), box = field.getBoundingClientRect();
    if (words.left < box.left - scale || words.right > box.right + scale || words.bottom > box.bottom + 2 * scale) faults.push(`outside its field: ${field.textContent.trim()}`);
  }
  return faults;
});

for (const [name, width, height, touch] of [['desktop', 1366, 768, false], ['small', 1024, 600, false], ['phone', 844, 390, true]] as const) {
  test.describe(name, () => {
    test.use({ viewport: { width, height }, hasTouch: touch, isMobile: touch });
    for (const language of ['en', 'vi']) {
      test(`the bag stands in its Season 9 frame (${name}, ${language})`, async ({ page }) => {
        await open(page, 's9', language);
        expect(await size(page)).toMatchObject({ width: 327, height: 639 });
        await expect(page.locator('.s9-frame > .s9-art')).not.toHaveCount(0);
        await expect.poll(() => check(page)).toEqual([]);
      });
    }
  });
}

test('the window beside the bag stands clear of its wider frame', async ({ page }) => {
  await open(page, 's9');
  const gap = await page.evaluate(async () => {
    const { __windows: windows } = window as unknown as Shown;
    await windows.vault.open(document.body);
    windows.placeAll();
    return windows.bag.panel.getBoundingClientRect().left - windows.vault.panel.getBoundingClientRect().right;
  });
  expect(Math.abs(gap)).toBeLessThan(1);
});

for (const season of ['s6', 'classic']) {
  test(`another season keeps its own bag (${season})`, async ({ page }) => {
    await open(page, season);
    expect(await size(page)).toBeNull();
    await expect(page.locator('.s9-frame, .s9-art')).toHaveCount(0);
    await expect.poll(() => check(page)).toEqual([]);
  });
}

for (const missing of ['InventoryFrame.ozg', 'popup_bg03.ozd', 'btn_s02.ozd']) {
  test(`without ${missing} the bag keeps its older look whole, and the next opening tries again`, async ({ page }) => {
    let gone = missing;
    await open(page, 's9', 'vi', () => gone);
    expect(await size(page)).toBeNull();
    await expect(page.locator('.s9-frame, .s9-art, .s9-anchored')).toHaveCount(0);
    await expect.poll(() => check(page)).toEqual([]);
    gone = '';
    await close(page);
    await show(page);
    expect(await size(page)).toMatchObject({ width: 327 });
    await expect.poll(() => check(page)).toEqual([]);
  });
}
