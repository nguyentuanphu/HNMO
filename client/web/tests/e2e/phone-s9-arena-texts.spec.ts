// Season 9 and Arena windows on a phone (844x390 and 390x844, EN and VI):
// checks that no visible text lies on another text or overflows its window/screen.
// Bag and Quest are excluded (owned by AM).
import { existsSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { test, expect, type Page } from '@playwright/test';

const GFX_DIR = fileURLToPath(new URL('../../../src/bin/Data_S9/Interface/GFx', import.meta.url));
const PHONES = [[360, 740], [390, 844], [740, 360], [844, 390]] as const;
const LANGS = ['en', 'vi'] as const;

type Open = () => Promise<void>;
type Win = Window & {
  __rmlWindows: Record<string, Open>;
  __s9Panels: Record<string, () => Promise<HTMLElement | null>>;
  __arenaSet: {
    openHome(): Promise<void>;
    openActive(): Promise<void>;
    openScoreboard(mode: 'ranked' | 'team' | 'royale'): Promise<void>;
  };
  __closeAll(): void;
};

const RML_WINDOWS: [string, string][] = [
  ['shop', 'npc_shop'],
  ['vault', 'storage'],
  ['trade', 'trade'],
  ['party', 'party_info'],
  ['guild', 'guild_info'],
  ['skills', 'master_level'],
  ['pet', 'pet_info'],
  ['command', 'command_window'],
  ['move', 'move_command'],
  ['character', 'character_info'],
  ['friend', 'friend_shell'],
  ['gens', 'gens_ranking'],
  ['option', 'option_window'],
  ['guildMake', 'guild_make'],
  ['mix', 'mix_inventory'],
  ['store', 'my_shop'],
  ['otherStore', 'purchase_shop'],
  ['muHelper', 'mu_helper_config'],
  ['duel', 'duel_watch'],
];

const S9_PANELS = ['muun', 'pentagram', 'gremory', 'rummy', 'matching', 'storeSearch'] as const;

async function routeS9(page: Page): Promise<void> {
  await page.route('**/data/s9/Interface/GFx/*', (route) => {
    const name = path.basename(new URL(route.request().url()).pathname);
    const file = path.join(GFX_DIR, name);
    return existsSync(file) ? route.fulfill({ body: readFileSync(file) }) : route.fulfill({ status: 404 });
  });
}

async function setUpS9(page: Page, language: 'en' | 'vi'): Promise<void> {
  await routeS9(page);
  await page.goto('/index.html');
  await page.evaluate(async (lang) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    const nothing = () => undefined;
    const connection = { onPacket: () => nothing, send: nothing };
    await load('dataRoot').then((root) => root.setSeason(root.parseSeason('s9')));
    await (await load('i18n')).setLanguage(lang);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) {
      element.style.display = 'none';
    }

    const { Inventory, NpcWindow, decodeItem } = await load('game/inventory');
    await (await load('game/items')).loadItemCatalog();
    const inventory = new Inventory(connection, { money: 1999999999 });
    for (let slot = 12; slot < 20; slot++) {
      const potion = decodeItem(Uint8Array.of(14 << 4, 3, 0, 255, 0));
      inventory.items.set(slot, { ...potion, group: 14, number: 3, durability: 255 });
    }
    const { CharacterStats } = await load('game/stats');
    const stats = new CharacterStats(connection, 400, {
      Strength: 32000,
      Agility: 32000,
      Vitality: 32000,
      Energy: 32000,
      Leadership: 32000,
    });
    const charStats = {
      level: 400, resets: 10, levelUpPoints: 100, experience: 1000, nextExperience: 2000,
      strength: 500, agility: 500, vitality: 500, energy: 500, leadership: 500,
      life: 1000, maxLife: 1000, mana: 500, maxMana: 500, attackSpeed: 50, magicSpeed: 50,
      usedFruitPoints: 0, maxFruitPoints: 100, usedNegativeFruitPoints: 0, maxNegativeFruitPoints: 100,
      onChange: () => () => undefined,
    };
    const items = new (await load('ui/itemWindows')).ItemWindows({ inventory, parent: document.body });
    const options = { inventory, picked: items.picked, onClose: nothing, onMix: nothing, onOpen: nothing, onCloseStore: nothing };
    const stores = await load('ui/personalShop');
    items.mix = new (await load('ui/mixWindow')).MixWindow(options);
    items.store = new stores.MyShopWindow(options);
    items.otherStore = new stores.PurchaseShopWindow(options);
    for (const name of ['mix', 'store', 'otherStore']) items.dock(items[name], () => true);

    const party = new (await load('game/party')).Party(connection, { confirm: async () => false, message: nothing, nameOf: () => '' });
    party.members = [0, 1, 2, 3, 4].map((i) => ({
      name: i % 2 ? 'DarkWizard' : `WWWWWWWWW${i}`,
      number: i,
      map: 7,
      x: 200,
      y: 200,
      life: 129000,
      maxLife: 142000,
      healthStep: 10,
    }));
    const partyWindow = new (await load('ui/partyWindow')).PartyWindow({
      connection,
      party,
      heroName: 'WWWWWWWWW0',
      mapName: () => 'Lost Tower',
    });

    const { Guild } = await load('game/guild');
    const guild = new Guild(connection, { confirm: async () => false, message: nothing, nameOf: () => '', heroId: () => 1 });
    Object.assign(guild, {
      status: 128,
      guildId: 1,
      memberCount: 80,
      totalScore: 99999,
      rivalName: 'WWWWWWWW',
      notices: ['WWWWWWWWWWWWWWWWWWWW'],
      members: Array.from({ length: 12 }, (_, i) => ({
        name: i % 2 ? 'DarkWizard' : `WWWWWWWWW${i % 10}`,
        number: i,
        server: i % 3 ? 1 : -1,
        status: [128, 64, 32, 0][Math.min(i, 3)],
      })),
    });
    guild.marks.set(1, { id: 1, name: 'WWWWWWWW', allianceName: '', cells: Array(64).fill(3) });
    const guildWindow = new (await load('ui/guildWindows')).GuildInfoWindow({
      guild,
      heroName: 'WWWWWWWWW0',
      heroId: () => 1,
      onMessage: nothing,
    });
    const guildMake = new (await load('ui/guildWindows')).GuildMakeWindow({
      connection,
      guild,
      parent: document.body,
    });

    const { MasterLevel } = await load('game/masterLevel');
    const master = new MasterLevel(connection, 3, { knowsSkill: () => false, weaponSkills: () => [] });
    Object.assign(master, { level: 200, points: 200, experience: 3512340000, nextExperience: 3640120000 });
    const masterWindow = new (await load('ui/masterLevelWindow')).MasterLevelWindow({ connection, master, classIndex: 1 });
    const pet = new (await load('ui/petInfoWindow')).PetInfoWindow({ connection, earlyPackets: [], inventory, stats });
    const command = new (await load('ui/commandWindow')).CommandWindow({ hero: () => null, playerAt: () => null, allowed: () => true, actions: {} });
    const move = new (await load('ui/moveWindow')).MoveWindow({
      check: () => ({ classIndex: 1, level: 400, money: 1999999999, outlaw: false, rings: [] }),
      warp: nothing,
    });
    const character = new (await load('ui/characterWindow')).CharacterWindow({
      connection,
      stats: charStats,
      inventory,
      classIndex: 4,
      classLevel: 3,
      name: 'WWWWWWWWW0',
      serverName: 'S9',
      parent: document.body,
      onQuest: nothing,
      onPet: nothing,
    });
    const { Messenger } = await load('game/messenger');
    const messenger = new Messenger(connection, { message: nothing, sound: nothing });
    messenger.friends = [{ name: 'Alice', server: 0 }, { name: 'Bob', server: 254 }];
    const friend = new (await load('ui/friendWindows')).FriendWindow({
      messenger,
      heroName: 'LeaderHN',
    });
    const gensState = { family: 1, familyName: 'Duprian', rank: 10, ranking: 5, contribution: 1200, nextContribution: 2000, onChange: () => () => undefined };
    const gens = new (await load('ui/gensWindow')).GensRankingWindow({ gens: gensState, send: nothing, message: nothing, click: nothing, closeOthers: nothing });
    const canvas = document.createElement('canvas');
    const option = new (await load('ui/settingsWindow')).SettingsWindow({
      renderer: { domElement: canvas, getPixelRatio: () => 1, setPixelRatio: nothing, getSize: () => ({ width: 800, height: 600 }), setSize: nothing, shadowMap: {} },
      scene: { fog: null, traverse: nothing },
      camera: { far: 1000, updateProjectionMatrix: nothing },
    });
    const { AutoPlaySettingsWindow } = await load('ui/autoPlayWindows');
    const { initialAutoPlayConfig } = await load('game/autoPlayConfig');
    const muHelper = new AutoPlaySettingsWindow({
      skills: { all: () => [], learned: () => [], onChange: () => nothing },
      classIndex: 0,
      config: () => initialAutoPlayConfig(),
      onSave: nothing,
    });
    const duelState = { rooms: [{ index: 0, occupied: true, player1: 'HeroA', player2: 'HeroB', score1: 3, score2: 2 }], onChange: () => nothing, watch: nothing };
    const duel = new (await load('ui/duelWindows')).DuelWatchWindow({ duel: duelState, click: nothing, closeOthers: nothing, closeNpc: nothing });

    // Season 9 extra windows
    const muun = new (await load('ui/muunWindow')).MuunWindow({ send: nothing, message: nothing });
    const pentagram = new (await load('ui/pentagramWindow')).PentagramWindow({
      sendBytes: nothing,
      message: nothing,
      elementalHit: nothing,
      inventory,
      itemWindows: items,
    });
    const s9Extra = await load('ui/s9ExtraWindows');
    const gremory = new s9Extra.GremoryCaseWindow({ message: nothing, send: nothing });
    const rummy = new s9Extra.EventInventoryRummyWindow({ message: nothing, send: nothing });
    const matching = new s9Extra.MatchingWindow({ level: () => 400, message: nothing, send: nothing });
    const storeSearch = new s9Extra.StoreSearchWindow({ message: nothing, send: nothing, openStore: nothing });

    const w = window as unknown as Win;
    w.__rmlWindows = {
      shop: async () => { inventory.openWindow = NpcWindow.MERCHANT; await items.syncVault(); },
      vault: async () => { inventory.openWindow = NpcWindow.VAULT; await items.syncVault(); },
      trade: async () => {
        Object.assign(items.trade.view, {
          partnerName: 'DarkWizard',
          partnerLevel: 350,
          partnerGold: 1999999999,
          myName: 'DarkKnight',
          myGold: 1999999999,
        });
        await items.openTrade();
      },
      party: () => partyWindow.open(),
      guild: () => guildWindow.open(),
      skills: () => masterWindow.open(),
      pet: () => pet.open(),
      command: () => command.open(),
      move: async () => { await (move.open ?? move.toggle).call(move); },
      character: () => character.open(),
      friend: () => friend.open(),
      gens: () => gens.open(),
      option: () => option.open(),
      guildMake: () => guildMake.open(),
      mix: async () => { await items.mix.open(document.body); items.placeAll(); },
      store: async () => { await items.store.open(document.body); items.placeAll(); },
      otherStore: async () => { await items.otherStore.open(document.body); items.placeAll(); },
      muHelper: () => muHelper.open(),
      duel: () => duel.open(),
    };
    w.__s9Panels = {
      muun: async () => { muun.open(); return (muun as any).panel?.root ?? document.querySelector('.hnmo-s9 .hnmo-panel'); },
      pentagram: async () => { pentagram.open(); return document.querySelector('.pentagram-window, [data-pentagram-window]') as HTMLElement | null; },
      gremory: async () => { gremory.open(); return (gremory as any).panel?.root ?? document.querySelector('.hnmo-s9 .hnmo-panel'); },
      rummy: async () => { rummy.open(); return (rummy as any).panel?.root ?? document.querySelector('.hnmo-s9 .hnmo-panel'); },
      matching: async () => { matching.open(); return (matching as any).panel?.root ?? document.querySelector('.hnmo-s9 .hnmo-panel'); },
      storeSearch: async () => { storeSearch.open(); return (storeSearch as any).panel?.root ?? document.querySelector('.hnmo-s9 .hnmo-panel'); },
    };
    w.__closeAll = () => {
      items.closeAll();
      inventory.openWindow = null;
      for (const one of [partyWindow, guildWindow, guildMake, masterWindow, pet, command, move, character, friend, gens, option, muHelper, duel, muun, pentagram, gremory, rummy, matching, storeSearch]) {
        if ((one as any).isOpen !== false && typeof (one as any).close === 'function') (one as any).close();
      }
    };
  }, language);
  await page.evaluate(async () => {
    const texts = await import('/js/ui/nativeText.js' as string);
    texts.loadThemeFonts();
    await texts.themeFontsReady();
  });
}

const rmlFaults = (page: Page, document_: string) => page.evaluate((name) => {
  const host = document.querySelector(name.startsWith('.') ? name : `.rml-${name}`);
  if (!host?.shadowRoot) return { found: [`missing ${name}`], texts: 0 };
  const root = host.shadowRoot;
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
    context.textRendering = 'geometricPrecision';
    const glyphs = context.measureText(text);
    const drawn = range.getBoundingClientRect();
    if (drawn.width < 1) continue;
    let scrolledOut = false;
    for (let list: Element | null = element; list; list = list.parentElement) {
      if (/auto|scroll/.test(getComputedStyle(list).overflowY) && list.scrollHeight > list.clientHeight + 2) {
        const seen = list.getBoundingClientRect();
        if (drawn.top < seen.top - 0.5 || drawn.bottom > seen.bottom + 0.5) { scrolledOut = true; break; }
      }
    }
    if (scrolledOut) continue;
    if (text.endsWith('..') && !text.startsWith('WWW')) found.push(`cut: ${text}`);
    const lines = new Set([...range.getClientRects()].map((line) => Math.round(line.top))).size;
    const factor = lines === 1 && glyphs.width > 0 ? drawn.width / glyphs.width : 1;
    const middle = (glyphs.fontBoundingBoxAscent - glyphs.fontBoundingBoxDescent) / 2 * factor;
    const baseline = (drawn.top + drawn.bottom) / 2 + middle;
    if (lines > 1) {
      for (const line of range.getClientRects()) boxes.push({ text, left: line.left, right: line.right, top: line.top + line.height * 0.2, bottom: line.bottom - line.height * 0.2 });
    } else {
      boxes.push({ text, left: drawn.left, right: drawn.right, top: baseline - glyphs.actualBoundingBoxAscent * factor, bottom: baseline + glyphs.actualBoundingBoxDescent * factor });
    }
    if (drawn.left < frame.left - 0.5 || drawn.right > frame.right + 0.5) found.push(`outside the window: ${text}`);
    if (drawn.bottom > window.innerHeight + 1 || drawn.top < -1) found.push(`outside the screen: ${text}`);
  }
  boxes.forEach((a, i) => {
    for (const b of boxes.slice(i + 1)) {
      if (Math.min(a.right, b.right) - Math.max(a.left, b.left) > 0.5 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 0.5) {
        found.push(`"${a.text}" on "${b.text}"`);
      }
    }
  });
  return { found, texts: boxes.length };
}, document_);

const domFaults = (page: Page, rootSelector: string) => page.evaluate((sel) => {
  const panel = document.querySelector(sel) as HTMLElement | null;
  if (!panel) return { found: [`missing ${sel}`], texts: 0 };
  const pr = panel.getBoundingClientRect();
  const scrolls = panel.scrollHeight > panel.clientHeight + 2;
  const found: string[] = [];
  const boxes: { text: string; left: number; right: number; top: number; bottom: number }[] = [];
  const walker = document.createTreeWalker(panel, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    const el = node.parentElement, text = node.textContent?.trim() ?? '';
    if (!text || !el || el.closest('style') || !el.checkVisibility({ opacityProperty: true, visibilityProperty: true })) continue;
    const range = document.createRange();
    range.selectNodeContents(node);
    const r = range.getBoundingClientRect();
    if (r.width < 0.5 || r.height < 0.5) continue;
    let list: Element | null = el;
    while (list && list !== panel && !/auto|scroll/.test(getComputedStyle(list).overflowY)) list = list.parentElement;
    if (list && list !== panel) {
      const sr = list.getBoundingClientRect();
      if (r.bottom <= sr.top + 1 || r.top >= sr.bottom - 1) continue;
    }
    if (r.left < pr.left - 1 || r.right > pr.right + 1 || (!scrolls && (r.top < pr.top - 1 || r.bottom > pr.bottom + 1))) {
      found.push(`outside: ${text}`);
    }
    boxes.push({ text, left: r.left, right: r.right, top: r.top, bottom: r.bottom });
  }
  boxes.forEach((a, i) => {
    for (const b of boxes.slice(i + 1)) {
      if (Math.min(a.right, b.right) - Math.max(a.left, b.left) > 1 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 1) {
        found.push(`"${a.text}" on "${b.text}"`);
      }
    }
  });
  return { found, texts: boxes.length };
}, rootSelector);

for (const lang of LANGS) {
  for (const [name, doc] of RML_WINDOWS) {
    test(`S9 RML ${name} (${lang}) on phone`, async ({ page }) => {
      await setUpS9(page, lang);
      for (const [width, height] of PHONES) {
        await page.setViewportSize({ width, height });
        await page.evaluate((n) => (window as unknown as Win).__rmlWindows[n](), name);
        await expect(page.locator(`.rml-${doc}`)).toHaveCount(1, { timeout: 3000 });
        await page.waitForTimeout(200);
        const { found, texts } = await rmlFaults(page, doc);
        expect(texts, `${width}x${height}`).toBeGreaterThan(0);
        expect.soft(found, `${name} ${width}x${height}`).toEqual([]);
        await page.evaluate(() => (window as unknown as Win).__closeAll());
      }
    });
  }

  for (const name of S9_PANELS) {
    test(`S9 panel ${name} (${lang}) on phone`, async ({ page }) => {
      await setUpS9(page, lang);
      for (const [width, height] of PHONES) {
        await page.setViewportSize({ width, height });
        await page.evaluate((n) => (window as unknown as Win).__s9Panels[n](), name);
        await page.waitForTimeout(300);
        const idMap: Record<string, string> = {
          muun: '#hnmo-muun-panel .hnmo-panel',
          gremory: '#hnmo-gremory-panel .hnmo-panel',
          rummy: '#hnmo-rummy-panel .hnmo-panel',
          matching: '#hnmo-matching-panel .hnmo-panel',
          storeSearch: '#hnmo-store-search-panel .hnmo-panel',
        };
        const { found, texts } = name === 'pentagram'
          ? await domFaults(page, '.hnmo-pentagram-window')
          : await domFaults(page, idMap[name]!);
        expect(texts, `${width}x${height}`).toBeGreaterThan(0);
        expect.soft(found, `${name} ${width}x${height}`).toEqual([]);
        await page.evaluate(() => (window as unknown as Win).__closeAll());
      }
    });
  }
}
