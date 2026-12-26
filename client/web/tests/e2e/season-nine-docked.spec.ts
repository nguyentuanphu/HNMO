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
    inventory.storage(0).set(74, { ...item, number: 6, durability: 240 });
    const w = window as unknown as Shown;
    w.__inventory = inventory;
    w.__windows = new (await load('ui/itemWindows')).ItemWindows({ inventory, parent: document.body });
    // The windows which their own features make: the chaos machine and the two sides of a personal store.
    const nothing = (): void => undefined, windows = w.__windows;
    const options = { inventory, picked: windows.picked, onClose: nothing, onMix: nothing, onOpen: nothing, onCloseStore: nothing };
    const stores = await load('ui/personalShop');
    windows.mix = new (await load('ui/mixWindow')).MixWindow(options);
    windows.store = new stores.MyShopWindow(options);
    windows.otherStore = new stores.PurchaseShopWindow(options);
    for (const name of ['mix', 'store', 'otherStore']) windows.dock(windows[name], () => true);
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
  const counts = [...bag.panel.querySelectorAll('.item-count-text') as NodeListOf<HTMLElement>].filter((count) => count.textContent?.trim());
  if (!counts.some((count) => count.textContent!.trim() === '240')) faults.push('no number at the stack');
  for (const count of counts) if (count.scrollWidth > count.clientWidth + 1) faults.push(`cut number: ${count.textContent}`);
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

// Each window beside the bag: its grids by their id and first slot, as the window's own hit test names them.
const BESIDE = {
  vault: { storage: 2, grids: { item_grid: [120, 0] } },
  shop: { storage: 5, grids: { item_grid: [120, 0] } },
  trade: { storage: 1, grids: { item_grid: [32, 0] } },
  extension: { storage: 0, grids: { item_grid_1: [32, 76], item_grid_2: [32, 108] } },
  mix: { storage: 3, grids: { item_grid: [32, 0] } },
  store: { storage: 0, grids: { item_grid: [32, 204] } },
  otherStore: { storage: 4, grids: { item_grid: [32, 204] } },
} as const;

/** Opens a window beside the bag with long names, high amounts and items, and gives what is wrong with it. */
const beside = (page: Page, name: keyof typeof BESIDE) => page.evaluate(async ({ name, grids }) => {
  const { __windows: windows } = window as unknown as Shown, shown = windows[name];
  windows.shop.repairShop = true;
  windows.extension.extensions = () => 2;
  const item = { group: 14, number: 13, level: 0, durability: 1, width: 1, height: 1, sockets: [] };
  Object.assign(windows.trade.view, { partnerName: 'WWWWWWWWWW', partnerLevel: 400, partnerGold: 1999999999, myName: 'WWWWWWWWWW', myGold: 1999999999,
    partner: new Map([[0, item], [31, item]]) });
  if (!windows.bag.isOpen) await windows.bag.open(document.body);
  if (name === 'mix') { shown.mixType = 12; shown.taxRate = 3; } // a sphere into a socket: the list of sockets shows
  if (name === 'otherStore') shown.model.shop_owner_text = 'WWWWWWWWWW';
  await shown.open(document.body);
  if (name === 'store') shown.setStoreOpenState(true);
  windows.placeAll();
  await new Promise((resolve) => { requestAnimationFrame(() => { requestAnimationFrame(resolve); }); });
  const faults: string[] = [], panel = shown.panel as HTMLElement, frame = panel.getBoundingClientRect(), scale = frame.width / panel.offsetWidth;
  const middle = (element: Element) => {
    const box = element.getBoundingClientRect();
    return shown.pointOf({ clientX: box.left + box.width / 2, clientY: box.top + box.height / 2 });
  };
  if (frame.left < -0.5 || frame.top < -0.5 || frame.bottom > innerHeight + 0.5) faults.push('the window is larger than the screen');
  const picture = panel.querySelector('.bg-panel')?.getBoundingClientRect().bottom ?? 0;
  if (picture > innerHeight + 0.5 || (getComputedStyle(panel).overflowY !== 'visible' && picture > frame.bottom + 0.5)) faults.push('its picture is cut off below');
  if (Math.abs(windows.bag.panel.getBoundingClientRect().left - frame.right) > 1) faults.push('the window is not beside the bag');
  if (Math.abs(windows.bag.panel.getBoundingClientRect().top - frame.top) > 1) faults.push('the window and the bag are not in one line');
  if (name === 'vault' && panel.querySelector('#btn_insert.s9-button')) {
    const row = ['btn_insert', 'btn_take', 'btn_lock'].map((id) => panel.querySelector(`#${id}`)!.getBoundingClientRect());
    if (Math.abs((row[0]!.left + row[2]!.right) / 2 - (frame.left + frame.right) / 2) > 2) faults.push('the buttons are not in the middle');
    if (row.some((box, index) => index > 0 && box.left < row[index - 1]!.right)) faults.push('the buttons overlap');
  }
  if (name === 'store') {
    const row = ['hnmo_shop_currency', 'btn_open', 'btn_close', 'hnmo_offtrade_btn'].map((id) => panel.querySelector(`#${id}`)?.getBoundingClientRect());
    if (row.some((box) => !box?.width || box.left < frame.left || box.right > frame.right || box.bottom > frame.bottom)) faults.push('a button is outside the window');
    // The frame's own two buttons touch with their see-through edges; ours stand clear of them.
    if (shown.doc.seasonNine && (row[0]!.right > row[1]!.left || row[2]!.right > row[3]!.left)) faults.push('the buttons overlap');
  }
  if (name === 'mix' && shown.doc.seasonNine) {
    const list = panel.querySelector('#socket_list');
    if (!list || parseFloat(getComputedStyle(list).fontSize) < 10) faults.push('the sockets are too small to read');
  }
  for (const [id, [count, first]] of Object.entries(grids) as [string, readonly [number, number]][]) {
    const cells = [...panel.querySelectorAll(`#${id} .item-cell`)];
    if (cells.length !== count) faults.push(`${id}: ${cells.length} cells`);
    cells.forEach((cell, index) => {
      const slot = shown.gridSlotAt(middle(cell));
      if (slot !== first + index) faults.push(`${id} ${index}: ${slot}`);
    });
  }
  if (name === 'trade') {
    const cells = [...panel.querySelectorAll('#partner_grid .item-cell')];
    cells.forEach((cell, index) => {
      const slot = shown.partnerItemAt(middle(cell));
      if (slot !== (index === 0 || index === 31 ? index : null)) faults.push(`partner ${index}: ${slot}`);
    });
    const drawn = shown.screenBoxOf(1031), cell = cells[31]!.getBoundingClientRect();
    if (Math.abs(drawn.left - cell.left) > 1 || Math.abs(drawn.top - cell.top) > 1) faults.push('the partner item is not on its cell');
    if (!(panel.querySelector('#your_level_text') as HTMLElement).offsetWidth) faults.push('no level of the partner');
  }
  for (const field of panel.querySelectorAll<HTMLElement>('[data-s9-fit], .modern-wallet-px.s9-anchored')) {
    if (!field.textContent?.trim() || field.offsetParent === null) continue;
    const range = document.createRange();
    range.selectNodeContents(field);
    const words = range.getBoundingClientRect(), box = field.getBoundingClientRect();
    if (words.left < box.left - scale || words.right > box.right + scale) faults.push(`outside its field: ${field.textContent.trim()}`);
  }
  return { faults, seasonNine: Boolean(shown.doc.seasonNine) };
}, { name, grids: BESIDE[name].grids });

test.describe('touch', () => {
  test.use({ viewport: { width: 844, height: 390 }, hasTouch: true, isMobile: true });
  for (const name of Object.keys(BESIDE) as (keyof typeof BESIDE)[]) {
    test(`the ${name} is whole on a phone`, async ({ page }) => {
      await open(page, 's9');
      await expect.poll(() => beside(page, name)).toEqual({ faults: [], seasonNine: true });
    });
  }
});

for (const name of Object.keys(BESIDE) as (keyof typeof BESIDE)[]) {
  for (const [width, height] of [[1366, 768], [844, 390]] as const) {
    test(`the ${name} stands in its Season 9 frame beside the bag (${width})`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await open(page, 's9');
      await expect.poll(() => beside(page, name)).toEqual({ faults: [], seasonNine: true });
    });
  }
  for (const season of ['s6', 'classic']) {
    test(`another season keeps its own ${name} (${season})`, async ({ page }) => {
      await open(page, season);
      const result = await beside(page, name);
      expect(result.seasonNine).toBe(false);
      expect(result.faults.filter((fault) => !fault.startsWith('outside its field'))).toEqual([]);
    });
  }
}

/** Opens the character window with the highest numbers and the bag beside it, and gives what is wrong with them. */
const character = (page: Page, classIndex: number) => page.evaluate(async (classIndex) => {
  const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
  const { __windows: windows, __inventory: inventory } = window as unknown as Shown, sent: number[] = [], pressed: string[] = [];
  const stats = { level: 400, resets: 100, levelUpPoints: 12345, experience: 3822160000, nextExperience: 3892250000, strength: 32000, agility: 32000, vitality: 32000,
    energy: 32000, leadership: 32000, life: 65535, maxLife: 65535, mana: 65535, maxMana: 65535, attackSpeed: 288, magicSpeed: 288, usedFruitPoints: 120,
    maxFruitPoints: 127, usedNegativeFruitPoints: 10, maxNegativeFruitPoints: 127, onChange: () => () => undefined };
  const connection = { send: (_: string, __: string, values: { StatType: number }) => { sent.push(values.StatType); } };
  const shown = new (await load('ui/characterWindow')).CharacterWindow({ connection, stats, inventory, classIndex, classLevel: 3, name: 'WWWWWWWWWW', serverName: 'Server 1',
    parent: document.body, onQuest: () => { pressed.push('quest'); }, onPet: () => { pressed.push('pet'); } });
  await shown.open();
  windows.dockedRight = 1;
  windows.dockedRightWidth = () => shown.dockedWidth;
  windows.placeAll();
  shown.place();
  await new Promise((resolve) => { requestAnimationFrame(() => { requestAnimationFrame(resolve); }); });
  const faults: string[] = [], panel = shown.panel as HTMLElement, frame = panel.getBoundingClientRect(), scale = frame.width / panel.offsetWidth;
  if (Math.abs(frame.right - innerWidth) > 1 || frame.top < -0.5 || frame.bottom > innerHeight + 0.5) faults.push('not at the right edge, or larger than the screen');
  if (windows.bag.panel.getBoundingClientRect().right > frame.left + 1) faults.push('the bag lies over it');
  const inside = (element: Element, words = false) => {
    if (!element.textContent?.trim() || !(element as HTMLElement).offsetParent) return;
    const range = document.createRange();
    range.selectNodeContents(element);
    const text = range.getBoundingClientRect(), box = (words ? element : panel).getBoundingClientRect();
    if (text.left < box.left - scale || text.right > box.right + scale || text.bottom > box.bottom + 3 * scale) faults.push(`outside its field: ${element.textContent.trim()}`);
  };
  if (shown.doc.seasonNine) for (const field of panel.querySelectorAll('[data-s9-fit], .attr-lines')) inside(field, true);
  const buttons = ['btn_stat_str', 'btn_stat_agi', 'btn_stat_vit', 'btn_stat_ene', 'btn_quest', 'btn_pet'];
  if (classIndex === 4) buttons.push('btn_stat_cmd');
  for (const id of buttons) {
    const button = panel.querySelector<HTMLElement>(`#${id}`)!, box = button.getBoundingClientRect();
    if (!box.width || box.left < frame.left || box.right > frame.right || box.bottom > frame.bottom) faults.push(`${id} is outside`);
    const top = shown.doc.root.getRootNode().elementFromPoint(box.left + box.width / 2, box.top + box.height / 2) as Element | null;
    if (!top || !button.contains(top)) faults.push(`${id} can't be reached`);
    button.click();
  }
  const command = panel.querySelector<HTMLElement>('.attr-textbox-cmd')!;
  if (shown.doc.seasonNine && (command.offsetParent !== null) !== (classIndex === 4)) faults.push('the command row shows for the wrong class');
  const level = panel.querySelector<HTMLElement>('.level-value')?.textContent, seasonNine = Boolean(shown.doc.seasonNine);
  if (seasonNine && level !== '400') faults.push(`the level is ${level}`);
  shown.close();
  windows.dockedRight = 0;
  return { faults, seasonNine, sent, pressed };
}, classIndex);

for (const [width, height] of [[1366, 768], [1024, 600], [844, 390]] as const) {
  for (const language of ['en', 'vi']) {
    test(`the character window stands in its Season 9 frame (${width}, ${language})`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await open(page, 's9', language);
      for (const classIndex of [0, 1, 2, 3, 4, 5, 6]) {
        await expect.poll(() => character(page, classIndex), `class ${classIndex}`)
          .toEqual({ faults: [], seasonNine: true, sent: classIndex === 4 ? [0, 1, 2, 3, 4] : [0, 1, 2, 3], pressed: ['quest', 'pet'] });
      }
    });
  }
}
for (const season of ['s6', 'classic']) {
  test(`another season keeps its own character window (${season})`, async ({ page }) => {
    await open(page, season);
    expect(await character(page, 4)).toEqual({ faults: [], seasonNine: false, sent: [0, 1, 2, 3, 4], pressed: ['quest', 'pet'] });
  });
}

test('a click on a button of a window never reaches the cells behind it', async ({ page }) => {
  await open(page, 's9');
  for (const name of Object.keys(BESIDE) as (keyof typeof BESIDE)[]) {
    await beside(page, name);
    const reached = await page.evaluate((name) => {
      const shown = (window as unknown as Shown).__windows[name], found: string[] = [];
      const own = shown.pointOf.bind(shown);
      for (const button of shown.panel.querySelectorAll('#btn_exit, #frame_corner_close, #my_confirm, .modern-icon-btn-px') as NodeListOf<HTMLElement>) {
        shown.pointOf = (event: MouseEvent) => { found.push(button.id); return own(event); };
        shown.click({ target: button, clientX: 0, clientY: 0 });
      }
      shown.pointOf = own;
      shown.close();
      return found;
    }, name);
    expect(reached, name).toEqual([]);
  }
});

for (const season of ['s9', 's6', 'classic']) {
  test(`the number of a stack stands above its item, at the item's right column (${season})`, async ({ page }) => {
    await open(page, season);
    const faults = await page.evaluate(async () => {
      const { __windows: windows, __inventory: inventory } = window as unknown as Shown, found: string[] = [];
      const stack = { ...inventory.storage(0).get(12), durability: 255 }, wide = { ...stack, width: 2 };
      for (const [storage, slot] of [[0, 12], [0, 76], ...['vault', 'shop', 'trade'].map((name) => [windows[name].storageKind, 0])]) inventory.storage(storage).set(slot, slot === 12 ? wide : stack);
      windows.extension.extensions = () => 1;
      windows.trade.view.partner = new Map([[0, stack]]);
      for (const name of ['bag', 'extension', 'vault', 'shop', 'trade']) {
        const shown = windows[name];
        await shown.open(document.body);
        shown.refresh();
        const counts = ([...shown.panel.querySelectorAll('.item-count-text')] as HTMLElement[]).filter((e) => e.textContent?.trim() === '255');
        if (counts.length !== (name === 'trade' ? 2 : 1)) found.push(`${name}: ${counts.length} numbers`);
        for (const count of counts) {
          if (!(shown.layer.compareDocumentPosition(count) & Node.DOCUMENT_POSITION_FOLLOWING)) found.push(`${name}: the item covers its number`);
        }
        if (name === 'bag' && [...shown.panel.querySelectorAll('.item-count')].findIndex((e) => e.textContent?.trim() === '255') !== 1) found.push('not at the right column');
        shown.close();
      }
      return found;
    });
    expect(faults).toEqual([]);
  });
}

test('a cell which holds an item is as dark as in the other seasons', async ({ page }) => {
  await open(page, 's9');
  const tint = await page.evaluate(() => getComputedStyle((window as unknown as Shown).__windows.bag.panel.querySelector('.item-cell.tint-normal')).backgroundColor);
  const [red = 255, green = 255, blue = 255, alpha = 1] = (tint.match(/[\d.]+/g) ?? []).map(Number);
  expect(Math.max(red, green, blue) * alpha).toBeLessThan(40);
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
