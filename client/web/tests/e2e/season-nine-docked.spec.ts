// The windows docked at the right edge are drawn from the game's own Season 9 frames in a Season 9 world (the bag first):
// a click finds the slot which is drawn there, texts stay in their fields, the other seasons keep their look, and a frame
// or picture which can't be read leaves the whole window as it was.
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { test, expect, type Page } from '@playwright/test';

const FILES = fileURLToPath(new URL('../../../src/bin/Data_S9/Interface/GFx', import.meta.url));

/** Checks that no two visible texts in `panel` overlap and no text ends outside `panel`. */
const LAYOUT_CHECK_JS = `((panel) => {
  const faults = [];
  const pr = panel.getBoundingClientRect();
  const scrolls = panel.scrollHeight > panel.clientHeight + 2;
  const boxes = [];
  const walker = document.createTreeWalker(panel, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    if (!node.data.trim()) continue;
    const el = node.parentElement;
    if (!el || el.offsetParent === null) continue;
    const cs = getComputedStyle(el);
    if (parseFloat(cs.opacity) < 0.1 || cs.visibility === 'hidden') continue;
    const range = document.createRange();
    range.selectNodeContents(node);
    const r = range.getBoundingClientRect();
    if (r.width < 0.5 || r.height < 0.5) continue;
    const scroller = el.closest('#list_box, #shop_notice, .scroll-pane');
    if (scroller && scroller.scrollHeight > scroller.clientHeight + 2) {
      const sr = scroller.getBoundingClientRect();
      if (r.bottom <= sr.top + 1 || r.top >= sr.bottom - 1) continue;
    }
    if (r.left < pr.left - 2 || r.right > pr.right + 2 || (!scrolls && (r.top < pr.top - 2 || r.bottom > pr.bottom + 2))) {
      faults.push('outside:' + node.data.trim());
    }
    boxes.push({ text: node.data.trim(), r });
  }
  for (let i = 0; i < boxes.length; i++) {
    for (let j = i + 1; j < boxes.length; j++) {
      const a = boxes[i].r, b = boxes[j].r;
      if (a.right > b.left + 2 && b.right > a.left + 2 && a.bottom > b.top + 2 && b.bottom > a.top + 2) {
        faults.push('overlap:' + boxes[i].text + '|' + boxes[j].text);
      }
    }
  }
  return faults;
})`;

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

// Each window beside the bag: its grids by their id and first slot, as the window's own hit test names them.
const BESIDE = {
  vault: { storage: 2, grids: { item_grid: [120, 0] } },
  shop: { storage: 5, grids: { item_grid: [120, 0] } },
  trade: { storage: 1, grids: { item_grid: [32, 0] } },
  extension: { storage: 0, grids: { item_grid_1: [32, 76], item_grid_2: [32, 108] } },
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
  await shown.open(document.body);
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

async function openCharacterAndBag(page: Page, season: string, language: string): Promise<{ isS9: boolean; overlap: boolean; outOfScreen: boolean; statBtns: number; labelSizes: number[]; text: string; textFaults: string[] }> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(FILES, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const connection = new Proxy({}, { get: () => () => undefined });
    const stats = new (await load('game/stats')).CharacterStats(connection, 400, {
      CurrentExperience: 1000n, ExperienceForNextLevel: 2000n, LevelUpPoints: 250, Resets: 12,
      Strength: 1200, Agility: 800, Vitality: 500, Energy: 300, Leadership: 100,
      CurrentHealth: 1500, MaximumHealth: 1500, CurrentMana: 600, MaximumMana: 600,
    });
    const inventory = new (await load('game/inventory')).Inventory(connection, { money: 1234567890 });
    const windows = new (await load('ui/itemWindows')).ItemWindows({ inventory, parent: document.body });
    const { CharacterWindow } = await load('ui/characterWindow');
    const charWin = new CharacterWindow({
      connection, stats, inventory, classIndex: 4, name: 'DarkLordHN', serverName: 'Season 9', parent: document.body,
      totalWidth: () => windows.columnsWidth,
      onToggle: (open: boolean) => {
        windows.dockedRight = open ? 1 : 0;
        windows.dockedRightWidth = open ? charWin.dockedWidth : 0;
        windows.placeAll();
      },
    });
    await windows.bag.open(document.body);
    await charWin.open();
    windows.dockedRight = 1;
    windows.dockedRightWidth = charWin.dockedWidth;
    windows.placeAll();
    charWin.place();
    await new Promise((resolve) => setTimeout(resolve, 150));
    const charPanel = (charWin as any).doc.$('#panel') as HTMLElement;
    const bagPanel = windows.bag.panel as HTMLElement;
    const cr = charPanel.getBoundingClientRect();
    const br = bagPanel.getBoundingClientRect();
    const scaleY = cr.height / charPanel.offsetHeight;
    return {
      isS9: charPanel.classList.contains('s9-frame') && charPanel.classList.contains('s9w-character_info'),
      overlap: br.right > cr.left + 0.5,
      outOfScreen: cr.left < -0.5 || cr.top < -0.5 || cr.right > innerWidth + 0.5 || cr.bottom > innerHeight + 0.5 || br.left < -0.5 || br.bottom > innerHeight + 0.5,
      statBtns: charPanel.querySelectorAll('.stat-btn:not(.hidden)').length,
      labelSizes: [...charPanel.querySelectorAll<HTMLElement>('.attr-label')].map((el) => parseFloat(getComputedStyle(el).fontSize) * scaleY),
      text: charPanel.textContent ?? '',
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(charPanel) : [],
    };
  }, { season, language, LAYOUT_CHECK_JS });
}

for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
  for (const language of ['en', 'vi'] as const) {
    test(`character_info stands in CharacterFrame beside open bag (${label}, ${language})`, async ({ page }) => {
      await page.setViewportSize(vp);
      const res = await openCharacterAndBag(page, 's9', language);
      expect({ isS9: res.isS9, overlap: res.overlap, outOfScreen: res.outOfScreen, statBtns: res.statBtns }).toEqual({
        isS9: true, overlap: false, outOfScreen: false, statBtns: 5,
      });
      expect(Math.max(...res.labelSizes) - Math.min(...res.labelSizes)).toBeLessThan(0.5);
      expect(res.textFaults).toEqual([]);
      if (vp.width === 1366 || vp.width === 844) {
        for (const px of res.labelSizes) expect(px).toBeGreaterThanOrEqual(10.8);
      }
      if (language === 'vi') {
        expect(res.text).not.toContain('Critical damage rate');
        expect(res.text).not.toContain('Kỹ năng Damage');
      }
    });
  }
}

for (const season of ['s6', 'arena', 'classic']) {
  test(`another season keeps its own character_info (${season})`, async ({ page }) => {
    await page.setViewportSize({ width: 1366, height: 768 });
    const res = await openCharacterAndBag(page, season, 'vi');
    expect({ isS9: res.isS9, overlap: res.overlap, outOfScreen: res.outOfScreen, statBtns: res.statBtns }).toEqual({
      isS9: false, overlap: false, outOfScreen: false, statBtns: 5,
    });
  });
}

async function openParty(page: Page, season: string, language: string): Promise<{ isS9: boolean; outOfScreen: boolean; rows: number; kickBtns: number; textSizes: number[]; textFaults: string[] }> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(FILES, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const connection = new Proxy({}, { get: () => () => undefined });
    const { Party } = await load('game/party');
    const party = new Party(connection);
    party.members = [
      { index: 0, number: 0, name: 'LeaderHN', map: 0, x: 130, y: 128, life: 900, maxLife: 1000 },
      { index: 1, number: 1, name: 'MemberTwo', map: 2, x: 210, y: 45, life: 450, maxLife: 800 },
    ];
    const { PartyWindow } = await load('ui/partyWindow');
    const win = new PartyWindow({ connection, party, heroName: 'LeaderHN', mapName: (m: number) => m === 0 ? 'Lorencia' : 'Devias', parent: document.body });
    await win.open();
    const panel = (win as any).doc.$('#panel') as HTMLElement;
    const r = panel.getBoundingClientRect();
    const scaleY = r.height / panel.offsetHeight;
    return {
      isS9: panel.classList.contains('s9-frame') && panel.classList.contains('s9w-party_info'),
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      rows: panel.querySelectorAll('.party-row').length,
      kickBtns: panel.querySelectorAll('.party-kick-btn').length,
      textSizes: [...panel.querySelectorAll<HTMLElement>('.party-name, .party-map, .party-coord, .party-hp-text')]
        .map((el) => parseFloat(getComputedStyle(el).fontSize) * scaleY),
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(panel) : [],
    };
  }, { season, language, LAYOUT_CHECK_JS });
}

for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
  for (const language of ['en', 'vi'] as const) {
    test(`party_info stands in PartyFrame (${label}, ${language})`, async ({ page }) => {
      await page.setViewportSize(vp);
      const res = await openParty(page, 's9', language);
      expect({ isS9: res.isS9, outOfScreen: res.outOfScreen, rows: res.rows, kickBtns: res.kickBtns }).toEqual({
        isS9: true, outOfScreen: false, rows: 2, kickBtns: 2,
      });
      if (vp.width === 844) {
        for (const px of res.textSizes) expect(px).toBeGreaterThanOrEqual(10.8);
      }
      expect(res.textFaults).toEqual([]);
    });
  }
}

for (const season of ['s6', 'arena', 'classic']) {
  test(`another season keeps its own party_info (${season})`, async ({ page }) => {
    await page.setViewportSize({ width: 1366, height: 768 });
    const res = await openParty(page, season, 'vi');
    expect({ isS9: res.isS9, outOfScreen: res.outOfScreen, rows: res.rows, kickBtns: res.kickBtns }).toEqual({
      isS9: false, outOfScreen: false, rows: 2, kickBtns: 2,
    });
  });
}

async function openGuild(page: Page, docName: 'guild_info' | 'guild_make', season: string, language: string): Promise<{ isS9: boolean; outOfScreen: boolean; textFaults: string[] }> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(FILES, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ docName, season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const connection = new Proxy({}, { get: () => () => undefined });
    const { Guild } = await load('game/guild');
    const guild = new Guild(connection);
    guild.inGuild = true;
    guild.name = 'HNMO';
    guild.score = 120;
    guild.notice = 'Welcome!';
    guild.members = [
      { name: 'MasterHN', number: 1, server: 0, status: 128 },
      { name: 'MemberHN', number: 2, server: 0, status: 0 },
    ];
    const gw = await load('ui/guildWindows');
    const win = docName === 'guild_info'
      ? new gw.GuildInfoWindow({ connection, guild, heroName: 'MasterHN', hero: () => ({ level: 400, leadership: 100, darkLord: true }), parent: document.body })
      : new gw.GuildMakeWindow({ connection, guild, parent: document.body });
    await win.open();
    const panel = (win as any).doc.$('#panel') as HTMLElement;
    const r = panel.getBoundingClientRect();
    return {
      isS9: panel.classList.contains('s9-frame') && panel.classList.contains(`s9w-${docName}`),
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(panel) : [],
    };
  }, { docName, season, language, LAYOUT_CHECK_JS });
}

for (const docName of ['guild_info', 'guild_make'] as const) {
  for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
    for (const language of ['en', 'vi'] as const) {
      test(`${docName} stands in S9 frame (${label}, ${language})`, async ({ page }) => {
        await page.setViewportSize(vp);
        const res = await openGuild(page, docName, 's9', language);
        expect(res).toEqual({ isS9: true, outOfScreen: false, textFaults: [] });
      });
    }
  }
  for (const season of ['s6', 'arena', 'classic']) {
    test(`another season keeps its own ${docName} (${season})`, async ({ page }) => {
      await page.setViewportSize({ width: 1366, height: 768 });
      const res = await openGuild(page, docName, season, 'vi');
      expect({ isS9: res.isS9, outOfScreen: res.outOfScreen }).toEqual({ isS9: false, outOfScreen: false });
    });
  }
}

async function openFriendShell(page: Page, season: string, language: string): Promise<{ isS9: boolean; outOfScreen: boolean; canResize: boolean; rows: number; textFaults: string[]; btnSizes: number[] }> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(FILES, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const connection = new Proxy({}, { get: () => () => undefined });
    const { Messenger } = await load('game/messenger');
    const messenger = new Messenger(connection, { message: () => undefined, sound: () => undefined });
    messenger.friends = [{ name: 'AllyElf', server: 0 }, { name: 'WizardOld', server: 254 }];
    const { FriendWindow } = await load('ui/friendWindows');
    const win = new FriendWindow({ messenger, heroName: 'LeaderHN' });
    await win.open();
    await new Promise((resolve) => setTimeout(resolve, 150));
    const panel = (win as any).doc.$('#panel') as HTMLElement;
    const r = panel.getBoundingClientRect();
    const resize = panel.querySelector('#hnmo_shell_resize') ?? panel.querySelector('#resize');
    const scaleY = r.height / panel.offsetHeight;
    return {
      isS9: panel.classList.contains('s9-frame') && panel.classList.contains('s9w-friend_shell'),
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      canResize: resize !== null && getComputedStyle(resize).display !== 'none',
      rows: panel.querySelectorAll('.row').length,
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(panel) : [],
      btnSizes: [...panel.querySelectorAll<HTMLElement>('.actions .btn, #tabs .btn')]
        .filter((el) => el.offsetParent !== null)
        .map((el) => parseFloat(getComputedStyle(el).fontSize) * scaleY),
    };
  }, { season, language, LAYOUT_CHECK_JS });
}

for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
  for (const language of ['en', 'vi'] as const) {
    test(`friend_shell stands in SnsWindow (${label}, ${language})`, async ({ page }) => {
      await page.setViewportSize(vp);
      const res = await openFriendShell(page, 's9', language);
      expect({ isS9: res.isS9, outOfScreen: res.outOfScreen, canResize: res.canResize, rows: res.rows, textFaults: res.textFaults }).toEqual({
        isS9: true, outOfScreen: false, canResize: false, rows: 2, textFaults: [],
      });
      if (vp.width >= 844) {
        for (const px of res.btnSizes) expect(px).toBeGreaterThanOrEqual(10.8);
      }
    });
  }
}

for (const season of ['s6', 'arena', 'classic']) {
  test(`another season keeps its own friend_shell (${season})`, async ({ page }) => {
    await page.setViewportSize({ width: 1366, height: 768 });
    const res = await openFriendShell(page, season, 'vi');
    expect({ isS9: res.isS9, outOfScreen: res.outOfScreen, canResize: res.canResize, rows: res.rows }).toEqual({
      isS9: false, outOfScreen: false, canResize: true, rows: 2,
    });
  });
}

async function openPersonalShop(page: Page, kind: 'my_shop' | 'purchase_shop', season: string, language: string): Promise<{ isS9: boolean; outOfScreen: boolean; cells: number; textFaults: string[]; noticeVisible: boolean; hasCurrency: boolean; hasNameLabel: boolean }> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(FILES, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ kind, season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const connection = new Proxy({}, { get: () => () => undefined });
    const inventory = new (await load('game/inventory')).Inventory(connection, { money: 1234567890 });
    const { PickedItem } = await load('ui/itemWindows');
    const picked = new PickedItem(document.body);
    const { MyShopWindow, PurchaseShopWindow } = await load('ui/personalShop');
    const win = kind === 'my_shop'
      ? new MyShopWindow({ inventory, picked, onClose: () => undefined, onOpen: () => undefined, onCloseStore: () => undefined })
      : new PurchaseShopWindow({ inventory, picked, onClose: () => undefined });
    await win.open(document.body);
    win.place(0, 1);
    await new Promise((resolve) => setTimeout(resolve, 150));
    const panel = win.panel as HTMLElement;
    const r = panel.getBoundingClientRect();
    const notice = panel.querySelector('#shop_notice') as HTMLElement | null;
    const currency = panel.querySelector(kind === 'my_shop' ? '#hnmo_shop_currency' : '#hnmo_purchase_currency') as HTMLElement | null;
    return {
      isS9: panel.classList.contains('s9-frame') && panel.classList.contains(`s9w-${kind}`),
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      cells: panel.querySelectorAll('#item_grid .item-cell').length,
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(panel) : [],
      noticeVisible: Boolean(notice && notice.offsetParent !== null && notice.getBoundingClientRect().height > 20),
      hasCurrency: Boolean(currency && currency.offsetParent !== null),
      hasNameLabel: Boolean(panel.querySelector('.s9-shop-name-label')),
    };
  }, { kind, season, language, LAYOUT_CHECK_JS });
}

for (const kind of ['my_shop', 'purchase_shop'] as const) {
  for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
    for (const language of ['en', 'vi'] as const) {
      test(`${kind} stands in S9 frame (${label}, ${language})`, async ({ page }) => {
        await page.setViewportSize(vp);
        const res = await openPersonalShop(page, kind, 's9', language);
        expect(res).toEqual({ isS9: true, outOfScreen: false, cells: 32, textFaults: [], noticeVisible: true, hasCurrency: true, hasNameLabel: true });
      });
    }
  }
  for (const season of ['s6', 'arena', 'classic']) {
    test(`another season keeps its own ${kind} (${season})`, async ({ page }) => {
      await page.setViewportSize({ width: 1366, height: 768 });
      const res = await openPersonalShop(page, kind, season, 'vi');
      expect({ isS9: res.isS9, outOfScreen: res.outOfScreen, cells: res.cells }).toEqual({ isS9: false, outOfScreen: false, cells: 32 });
    });
  }
}

async function openMix(page: Page, season: string, language: string): Promise<{ isS9: boolean; outOfScreen: boolean; cells: number; text: string; textFaults: string[] }> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(FILES, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const connection = new Proxy({}, { get: () => () => undefined });
    const inventory = new (await load('game/inventory')).Inventory(connection, { money: 1234567890 });
    const { PickedItem } = await load('ui/itemWindows');
    const picked = new PickedItem(document.body);
    const { MixWindow } = await load('ui/mixWindow');
    const win = new MixWindow({ inventory, picked, onClose: () => undefined, onMix: () => undefined });
    await win.open(document.body);
    win.place(0, 1);
    await new Promise((resolve) => setTimeout(resolve, 150));
    const panel = win.panel as HTMLElement;
    const r = panel.getBoundingClientRect();
    return {
      isS9: panel.classList.contains('s9-frame') && panel.classList.contains('s9w-mix_inventory'),
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      cells: panel.querySelectorAll('#item_grid .item-cell').length,
      text: panel.textContent ?? '',
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(panel) : [],
    };
  }, { season, language, LAYOUT_CHECK_JS });
}

for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
  for (const language of ['en', 'vi'] as const) {
    test(`mix_inventory stands in MixInventoryFrame (${label}, ${language})`, async ({ page }) => {
      await page.setViewportSize(vp);
      const res = await openMix(page, 's9', language);
      expect({ isS9: res.isS9, outOfScreen: res.outOfScreen, cells: res.cells, textFaults: res.textFaults }).toEqual({
        isS9: true, outOfScreen: false, cells: 32, textFaults: [],
      });
      if (language === 'vi') {
        expect(res.text).toContain('Tỉ lệ ghép thành công');
        expect(res.text).not.toContain('Combining');
      }
    });
  }
}

for (const season of ['s6', 'arena', 'classic']) {
  test(`another season keeps its own mix_inventory (${season})`, async ({ page }) => {
    await page.setViewportSize({ width: 1366, height: 768 });
    const res = await openMix(page, season, 'vi');
    expect({ isS9: res.isS9, outOfScreen: res.outOfScreen, cells: res.cells }).toEqual({ isS9: false, outOfScreen: false, cells: 32 });
  });
}

async function openMove(page: Page, season: string, language: string): Promise<{ isS9: boolean; outOfScreen: boolean; rows: number; textFaults: string[] }> {
  const DATA = path.resolve(FILES, '../..');
  await page.route('**/data/s9/**', (route) => {
    const rel = new URL(route.request().url()).pathname.replace(/^\/data\/s9\//, '');
    const s9File = path.join(FILES, '../..', rel);
    const baseFile = path.join(DATA, '..', 'Data', rel);
    const found = existsSync(s9File) ? s9File : existsSync(baseFile) ? baseFile : '';
    return found ? route.fulfill({ body: readFileSync(found) }) : route.fulfill({ status: 404 });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const { MoveWindow } = await load('ui/moveWindow');
    const win = new MoveWindow({
      check: () => ({ level: 400, zen: 10000000, classIndex: 0, outlaw: false, mountedDino: false, inChaosCastle: false }),
      warp: () => undefined,
    });
    await win.open();
    await new Promise((resolve) => setTimeout(resolve, 150));
    const panel = (win as any).doc.$('#panel') as HTMLElement;
    const r = panel.getBoundingClientRect();
    return {
      isS9: panel.classList.contains('s9-frame') && panel.classList.contains('s9w-move_command'),
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      rows: panel.querySelectorAll('.mc-row').length,
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(panel) : [],
    };
  }, { season, language, LAYOUT_CHECK_JS });
}

for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
  for (const language of ['en', 'vi'] as const) {
    test(`move_command stands in MoveCommand (${label}, ${language})`, async ({ page }) => {
      await page.setViewportSize(vp);
      const res = await openMove(page, 's9', language);
      expect(res.isS9).toBe(true);
      expect(res.outOfScreen).toBe(false);
      expect(res.rows).toBeGreaterThan(5);
      expect(res.textFaults).toEqual([]);
    });
  }
}

for (const season of ['s6', 'arena', 'classic']) {
  test(`another season keeps its own move_command (${season})`, async ({ page }) => {
    await page.setViewportSize({ width: 1366, height: 768 });
    const res = await openMove(page, season, 'vi');
    expect(res.isS9).toBe(false);
    expect(res.outOfScreen).toBe(false);
    expect(res.rows).toBeGreaterThan(5);
  });
}

async function openConfirmDialog(page: Page, season: string, language: string): Promise<{ isS9: boolean; outOfScreen: boolean; textFaults: string[] }> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(FILES, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const { showConfirm } = await load('ui/gameDialogs');
    void showConfirm({ title: 'Notice', lines: ['Do you want to open a store?'], showCancel: true });
    let panel: HTMLElement | null = null;
    for (let i = 0; i < 30; i++) {
      const host = document.querySelector('.rml-generic_confirm_dialog') as HTMLElement | null;
      panel = host?.shadowRoot?.querySelector('#panel') as HTMLElement | null;
      if (panel) break;
      await new Promise((resolve) => setTimeout(resolve, 100));
    }
    await new Promise((resolve) => setTimeout(resolve, 150));
    const r = panel!.getBoundingClientRect();
    return {
      isS9: panel!.classList.contains('s9-frame') && panel!.classList.contains('s9w-generic_confirm_dialog'),
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(panel!) : [],
    };
  }, { season, language, LAYOUT_CHECK_JS });
}

for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
  for (const language of ['en', 'vi'] as const) {
    test(`generic_confirm_dialog stands in Caution (${label}, ${language})`, async ({ page }) => {
      await page.setViewportSize(vp);
      const res = await openConfirmDialog(page, 's9', language);
      expect(res).toEqual({ isS9: true, outOfScreen: false, textFaults: [] });
    });
  }
}

for (const season of ['s6', 'arena', 'classic']) {
  test(`another season keeps its own generic_confirm_dialog (${season})`, async ({ page }) => {
    await page.setViewportSize({ width: 1366, height: 768 });
    const res = await openConfirmDialog(page, season, 'vi');
    expect(res).toEqual({ isS9: false, outOfScreen: false, textFaults: [] });
  });
}

async function openQuestDoc(
  page: Page,
  docName: 'my_quest_info' | 'npc_dialogue' | 'quest_progress',
  season: string,
  language: string,
): Promise<{ isS9: boolean; outOfScreen: boolean; textFaults: string[] }> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(FILES, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ docName, season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const { QuestWindows } = await load('ui/questWindows');
    const conn = { onPacket: () => {}, send: () => {} };
    const hero = { name: 'Hero', level: 400, classNumber: 0, gens: 0, gensRank: 0, contribution: 100, money: 1000000, bloodCastleTicket: 0, illusionTempleTicket: 0 };
    const qw = new QuestWindows({ connection: conn, hero, message: () => {} });
    for (let i = 0; i < 40 && !qw.log; i++) await new Promise((resolve) => setTimeout(resolve, 100));
    if (docName === 'my_quest_info') {
      qw.toggleMyQuest();
    } else if (docName === 'npc_dialogue') {
      qw.log.npcIndex = 257;
      qw.openDialogue(100);
    } else {
      qw.log.npcIndex = 257;
      await qw.showProgress(0x00010001, false);
    }
    let panel: HTMLElement | null = null;
    for (let i = 0; i < 30; i++) {
      const host = document.querySelector(`.rml-${docName}`) as HTMLElement | null;
      panel = host?.shadowRoot?.querySelector('#panel') as HTMLElement | null;
      if (panel) break;
      await new Promise((resolve) => setTimeout(resolve, 100));
    }
    await new Promise((resolve) => setTimeout(resolve, 150));
    const r = panel!.getBoundingClientRect();
    return {
      isS9: panel!.classList.contains('s9-frame') && panel!.classList.contains(`s9w-${docName}`),
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(panel!) : [],
    };
  }, { docName, season, language, LAYOUT_CHECK_JS });
}

for (const [docName, frameName] of [['my_quest_info', 'MyQuestInfo'], ['npc_dialogue', 'NpcDialogue'], ['quest_progress', 'NpcQuestProgress']] as const) {
  for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
    for (const language of ['en', 'vi'] as const) {
      test(`${docName} stands in ${frameName} (${label}, ${language})`, async ({ page }) => {
        await page.setViewportSize(vp);
        const res = await openQuestDoc(page, docName, 's9', language);
        expect(res).toEqual({ isS9: true, outOfScreen: false, textFaults: [] });
      });
    }
  }
  for (const season of ['s6', 'arena', 'classic']) {
    test(`another season keeps its own ${docName} (${season})`, async ({ page }) => {
      await page.setViewportSize({ width: 1366, height: 768 });
      const res = await openQuestDoc(page, docName, season, 'vi');
      expect(res).toEqual({ isS9: false, outOfScreen: false, textFaults: [] });
    });
  }
}

async function openMiscDoc(
  page: Page,
  docName: 'pet_info' | 'gens_ranking' | 'command_window' | 'option_window',
  season: string,
  language: string,
): Promise<{ isS9: boolean; outOfScreen: boolean; textFaults: string[] }> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const file = path.join(FILES, path.basename(new URL(route.request().url()).pathname));
    return !existsSync(file) ? route.fulfill({ status: 404 }) : route.fulfill({ body: readFileSync(file) });
  });
  await page.goto('/index.html');
  return page.evaluate(async ({ docName, season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    (await load('dataRoot')).setSeason(season);
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const conn = { onPacket: () => {}, send: () => {} };
    if (docName === 'pet_info') {
      const { PetInfoWindow } = await load('ui/petInfoWindow');
      const win = new PetInfoWindow({
        connection: conn,
        earlyPackets: [],
        inventory: { items: new Map(), onChange: () => {} },
        stats: { strength: 100, leadership: 100 },
      });
      await win.open();
    } else if (docName === 'gens_ranking') {
      const { GensRankingWindow } = await load('ui/gensWindow');
      const gens = {
        family: 1,
        familyName: 'Duprian',
        rank: 10,
        ranking: 5,
        contribution: 1200,
        nextContribution: 2000,
        onChange: () => {},
      };
      const win = new GensRankingWindow({ gens, send: () => {}, message: () => {}, click: () => {}, closeOthers: () => {} });
      await win.open();
    } else if (docName === 'command_window') {
      const { CommandWindow } = await load('ui/commandWindow');
      const win = new CommandWindow({
        connection: conn,
        hero: {},
        playerAt: () => null,
        allowed: () => true,
      });
      await win.open();
    } else {
      const { SettingsWindow } = await load('ui/settingsWindow');
      const canvas = document.createElement('canvas');
      const win = new SettingsWindow({ renderer: { domElement: canvas, getPixelRatio: () => 1, setPixelRatio: () => {}, getSize: () => ({ width: 800, height: 600 }), setSize: () => {}, shadowMap: {} }, scene: { fog: null, traverse: () => {} }, camera: { far: 1000, updateProjectionMatrix: () => {} } });
      await win.open();
    }
    let panel: HTMLElement | null = null;
    for (let i = 0; i < 30; i++) {
      const host = document.querySelector(`.rml-${docName}`) as HTMLElement | null;
      panel = (host?.shadowRoot?.querySelector('.s9-frame') ?? host?.shadowRoot?.querySelector('#panel')) as HTMLElement | null;
      if (panel) break;
      await new Promise((resolve) => setTimeout(resolve, 100));
    }
    await new Promise((resolve) => setTimeout(resolve, 150));
    const r = panel!.getBoundingClientRect();
    return {
      isS9: panel!.classList.contains('s9-frame') && panel!.classList.contains(`s9w-${docName}`),
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      textFaults: season === 's9' ? eval(LAYOUT_CHECK_JS)(panel!) : [],
    };
  }, { docName, season, language, LAYOUT_CHECK_JS });
}

for (const [docName, frameName] of [['pet_info', 'PetInfo'], ['gens_ranking', 'GensFrame'], ['command_window', 'CommandWindow'], ['option_window', 'SnsWindow']] as const) {
  for (const [label, vp] of [['390x844', { width: 390, height: 844 }], ['844x390', { width: 844, height: 390 }], ['1366x768', { width: 1366, height: 768 }]] as const) {
    for (const language of ['en', 'vi'] as const) {
      test(`${docName} stands in ${frameName} (${label}, ${language})`, async ({ page }) => {
        await page.setViewportSize(vp);
        const res = await openMiscDoc(page, docName, 's9', language);
        expect(res).toEqual({ isS9: true, outOfScreen: false, textFaults: [] });
      });
    }
  }
  for (const season of ['s6', 'arena', 'classic']) {
    test(`another season keeps its own ${docName} (${season})`, async ({ page }) => {
      await page.setViewportSize({ width: 1366, height: 768 });
      const res = await openMiscDoc(page, docName, season, 'vi');
      expect(res).toEqual({ isS9: false, outOfScreen: false, textFaults: [] });
    });
  }
}
