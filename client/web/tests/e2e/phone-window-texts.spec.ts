// The game's docked windows on a phone: no text on another text, none outside its window. On a phone a window is drawn
// smaller than its layout; its texts must get smaller with it. The real windows are opened without a game server.
import { test, expect, type Page } from '@playwright/test';

type Open = () => Promise<void>;
type Win = Window & { __windows: Record<string, Open>; __closeAll(): void };

const SIZES = [[667, 375], [844, 390], [1280, 720]] as const;
const WINDOWS: [string, string][] = [['bag', 'my_inventory'], ['shop', 'npc_shop'], ['vault', 'storage'], ['trade', 'trade'], ['party', 'party_info'], ['guild', 'guild_info'],
  ['quest', 'my_quest_info'], ['skills', 'master_level'], ['pet', 'pet_info'], ['command', 'command_window'], ['move', 'move_command']];

async function setUp(page: Page, language: string): Promise<void> {
  await page.goto('/index.html');
  await page.evaluate(async (language) => {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any -- the page's own modules, without their types
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    const nothing = () => undefined;
    const connection = { onPacket: () => nothing, send: nothing };
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const { Inventory, NpcWindow, decodeItem } = await load('game/inventory');
    await (await load('game/items')).loadItemCatalog();
    const inventory = new Inventory(connection, { money: 1999999999 });
    for (let slot = 12; slot < 20; slot++) {
      const potion = decodeItem(Uint8Array.of(14 << 4, 3, 0, 255, 0));
      inventory.items.set(slot, { ...potion, group: 14, number: 3, durability: 255 });
    }
    const { CharacterStats } = await load('game/stats');
    const stats = new CharacterStats(connection, 400, { Strength: 32000, Agility: 32000, Vitality: 32000, Energy: 32000, Leadership: 32000 });
    const items = new (await load('ui/itemWindows')).ItemWindows({ inventory });
    const party = new (await load('game/party')).Party(connection, { confirm: async () => false, message: nothing, nameOf: () => '' });
    party.members = [0, 1, 2, 3, 4].map((i) => ({ name: i % 2 ? 'DarkWizard' : `WWWWWWWWW${i}`, number: i, map: 7, x: 200, y: 200, life: 129000, maxLife: 142000, healthStep: 10 }));
    const partyWindow = new (await load('ui/partyWindow')).PartyWindow({ connection, party, heroName: 'WWWWWWWWW0', mapName: () => 'Lost Tower' });
    const { Guild } = await load('game/guild');
    const guild = new Guild(connection, { confirm: async () => false, message: nothing, nameOf: () => '', heroId: () => 1 });
    Object.assign(guild, { status: 128, guildId: 1, memberCount: 80, totalScore: 99999, rivalName: 'WWWWWWWW', notices: ['WWWWWWWWWWWWWWWWWWWW'],
      members: Array.from({ length: 12 }, (_, i) => ({ name: i % 2 ? 'DarkWizard' : `WWWWWWWWW${i % 10}`, number: i, server: i % 3 ? 1 : -1, status: [128, 64, 32, 0][Math.min(i, 3)] })) });
    guild.marks.set(1, { id: 1, name: 'WWWWWWWW', allianceName: '', cells: Array(64).fill(3) });
    const guildWindow = new (await load('ui/guildWindows')).GuildInfoWindow({ guild, heroName: 'WWWWWWWWW0', hero: () => ({ level: 400, leadership: 32000, darkLord: true }), heroId: () => 1, onMessage: nothing });
    const quests = new (await load('ui/questWindows')).QuestWindows({ connection, message: nothing, sound: nothing, hero: { name: 'Hero', baseClass: 1, level: () => 400, money: () => 0, bagItems: () => [] } });
    const { MasterLevel } = await load('game/masterLevel');
    const master = new MasterLevel(connection, 3, { knowsSkill: () => false, weaponSkills: () => [] });
    Object.assign(master, { level: 200, points: 200, experience: 3512340000, nextExperience: 3640120000 });
    const masterWindow = new (await load('ui/masterLevelWindow')).MasterLevelWindow({ connection, master, classIndex: 1 });
    const pet = new (await load('ui/petInfoWindow')).PetInfoWindow({ connection, earlyPackets: [], inventory, stats });
    const command = new (await load('ui/commandWindow')).CommandWindow({ hero: () => null, playerAt: () => null, allowed: () => true, actions: {} });
    const move = new (await load('ui/moveWindow')).MoveWindow({ check: () => ({ classIndex: 1, level: 400, money: 1999999999, outlaw: false, rings: [] }), warp: nothing });
    const w = window as unknown as Win;
    w.__windows = {
      bag: () => items.toggle(),
      shop: async () => { inventory.openWindow = NpcWindow.MERCHANT; await items.syncVault(); },
      vault: async () => { inventory.openWindow = NpcWindow.VAULT; await items.syncVault(); },
      trade: async () => { Object.assign(items.trade.view, { partnerName: 'DarkWizard', partnerLevel: 350, partnerGold: 1999999999, myName: 'DarkKnight', myGold: 1999999999 }); await items.openTrade(); },
      party: () => partyWindow.open(), guild: () => guildWindow.open(), quest: async () => { while (!quests.log) await new Promise((done) => setTimeout(done, 50)); quests.toggleMyQuest(); }, skills: () => masterWindow.open(),
      pet: () => pet.open(), command: () => command.open(), move: async () => { await (move.open ?? move.toggle).call(move); },
    };
    w.__closeAll = () => {
      items.closeAll(); inventory.openWindow = null;
      for (const one of [partyWindow, guildWindow, masterWindow, pet, command, move]) if (one.isOpen !== false) one.close();
      if (quests.isMyQuestOpen) quests.toggleMyQuest();
    };
  }, language);
  // The windows measure their texts, which needs the game's font.
  await page.evaluate(async () => {
    const texts = await import('/js/ui/nativeText.js' as string);
    texts.loadThemeFonts();
    await texts.themeFontsReady();
  });
}

const faults = (page: Page, document_: string) => page.evaluate((name) => {
  const root = document.querySelector(`.rml-${name}`)!.shadowRoot!;
  const frame = (root.querySelector('#panel') ?? root.querySelector('.rml-body') ?? root.firstElementChild!).getBoundingClientRect();
  const context = document.createElement('canvas').getContext('2d')!;
  const found: string[] = [];
  const boxes: { text: string; left: number; right: number; top: number; bottom: number }[] = [];
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    const element = node.parentElement, text = node.textContent?.trim() ?? '';
    if (!text || !element || element.closest('style') || !element.checkVisibility({ opacityProperty: true, visibilityProperty: true })) continue;
    const range = document.createRange();
    range.selectNodeContents(node);
    const style = getComputedStyle(element);
    context.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
    context.textRendering = 'geometricPrecision'; // as the windows draw their texts
    const glyphs = context.measureText(text);
    const drawn = range.getBoundingClientRect();
    if (drawn.width < 1) continue;
    // A row scrolled out of its list isn't seen.
    let list: Element | null = element;
    while (list && !/auto|scroll|hidden/.test(getComputedStyle(list).overflowY)) list = list.parentElement;
    if (list && list.id !== 'panel') {
      const seen = list.getBoundingClientRect();
      if (drawn.top < seen.top - 0.5 || drawn.bottom > seen.bottom + 0.5) continue;
    }
    if (text.endsWith('..') && !text.startsWith('WWW')) found.push(`cut: ${text}`);
    const lines = new Set([...range.getClientRects()].map((line) => Math.round(line.top))).size;
    // The text is counter-scaled, so its font's pixels are the screen's; a text drawn in the panel's units isn't.
    const factor = lines === 1 && glyphs.width > 0 ? drawn.width / glyphs.width : 1;
    const middle = (glyphs.fontBoundingBoxAscent - glyphs.fontBoundingBoxDescent) / 2 * factor;
    const baseline = (drawn.top + drawn.bottom) / 2 + middle;
    if (lines > 1) {
      // A text of several lines: each line for itself, without the space above and below its letters.
      for (const line of range.getClientRects()) boxes.push({ text, left: line.left, right: line.right, top: line.top + line.height * 0.2, bottom: line.bottom - line.height * 0.2 });
    } else {
      boxes.push({ text, left: drawn.left, right: drawn.right, top: baseline - glyphs.actualBoundingBoxAscent * factor, bottom: baseline + glyphs.actualBoundingBoxDescent * factor });
    }
    if (drawn.left < frame.left - 0.5 || drawn.right > frame.right + 0.5) found.push(`outside the window: ${text}`);
    if (drawn.bottom > window.innerHeight + 1 || drawn.top < -1) found.push(`outside the screen: ${text}`);
  }
  boxes.forEach((a, i) => {
    for (const b of boxes.slice(i + 1)) {
      if (Math.min(a.right, b.right) - Math.max(a.left, b.left) > 0.5 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 0.5) found.push(`"${a.text}" on "${b.text}"`);
    }
  });
  return { found, texts: boxes.length };
}, document_);

for (const language of ['en', 'vi']) {
  for (const [name, document_] of WINDOWS) {
    test(`no text lies on another in the window: ${name} (${language})`, async ({ page }) => {
      await setUp(page, language);
      for (const [width, height] of SIZES) {
        await page.setViewportSize({ width, height });
        await page.evaluate((name) => (window as unknown as Win).__windows[name](), name);
        await expect(page.locator(`.rml-${document_}`)).toHaveCount(1);
        await page.waitForTimeout(300);
        if (process.env.PICTURES) await page.screenshot({ path: `${process.env.PICTURES}/${name}-${language}-${height}.png` });
        const { found, texts } = await faults(page, document_);
        expect(texts, `${width}x${height}`).toBeGreaterThan(0);
        expect.soft(found, `${width}x${height}`).toEqual([]);
        await page.evaluate(() => (window as unknown as Win).__closeAll());
        await expect(page.locator(`.rml-${document_}`)).toHaveCount(0);
      }
    });
  }
}
