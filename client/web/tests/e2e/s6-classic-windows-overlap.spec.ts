// Overlap and out-of-screen checks in three sizes (1024x768, 1366x768, 390x844) for Season 6.3 and Classic
// windows that do not have an overlap test yet.
import { test, expect, type Page } from '@playwright/test';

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
    if (parseFloat(cs.opacity) < 0.1 || cs.visibility === 'hidden' || (typeof el.checkVisibility === 'function' && !el.checkVisibility({ opacityProperty: true, visibilityProperty: true }))) continue;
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

type WinName =
  | 'character_info'
  | 'friend_shell'
  | 'gens_ranking'
  | 'option_window'
  | 'guild_make'
  | 'npc_dialogue'
  | 'quest_progress'
  | 'blood_castle_enter'
  | 'devil_square_enter'
  | 'empire_guardian_enter'
  | 'duel_watch'
  | 'mu_helper_config'
  | 'gateman'
  | 'main_frame'
  | 'chat_input'
  | 'generic_confirm_dialog';

async function openWindow(page: Page, docName: WinName, season: 's6' | 'classic', language = 'vi') {
  await page.goto('/index.html');
  return page.evaluate(async ({ docName, season, language, LAYOUT_CHECK_JS }) => {
    const load = (file: string): Promise<any> => import(`/js/${file}.js` as string);
    await load('dataRoot').then((root) => root.setSeason(root.parseSeason(season)));
    await (await load('i18n')).setLanguage(language);
    for (const element of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) element.style.display = 'none';
    const conn = { onPacket: () => () => undefined, send: () => undefined };
    let panel: HTMLElement | null = null;

    if (docName === 'character_info') {
      const { Inventory } = await load('game/inventory');
      const { CharacterWindow } = await load('ui/characterWindow');
      const inv = new Inventory(conn, { money: 1234567 });
      const stats = {
        level: 400, resets: 10, levelUpPoints: 100, experience: 1000, nextExperience: 2000,
        strength: 500, agility: 500, vitality: 500, energy: 500, leadership: 500,
        life: 1000, maxLife: 1000, mana: 500, maxMana: 500, attackSpeed: 50, magicSpeed: 50,
        usedFruitPoints: 0, maxFruitPoints: 100, usedNegativeFruitPoints: 0, maxNegativeFruitPoints: 100,
        onChange: () => () => undefined,
      };
      const win = new CharacterWindow({ connection: conn, stats, inventory: inv, classIndex: 4, classLevel: 3, name: 'Hero', serverName: 'S1', parent: document.body, onQuest: () => undefined, onPet: () => undefined });
      await win.open();
      panel = (win as any).panel as HTMLElement | null;
    } else if (docName === 'friend_shell') {
      const { Messenger } = await load('game/messenger');
      const messenger = new Messenger(conn, { message: () => undefined, sound: () => undefined });
      messenger.friends = [{ name: 'Alice', server: 0 }, { name: 'Bob', server: 254 }];
      const { FriendWindow } = await load('ui/friendWindows');
      const win = new FriendWindow({ messenger, heroName: 'LeaderHN' });
      await win.open();
    } else if (docName === 'gens_ranking') {
      const { GensRankingWindow } = await load('ui/gensWindow');
      const gens = { family: 1, familyName: 'Duprian', rank: 10, ranking: 5, contribution: 1200, nextContribution: 2000, onChange: () => () => undefined };
      const win = new GensRankingWindow({ gens, send: () => undefined, message: () => undefined, click: () => undefined, closeOthers: () => undefined });
      await win.open();
    } else if (docName === 'option_window') {
      const { SettingsWindow } = await load('ui/settingsWindow');
      const canvas = document.createElement('canvas');
      const win = new SettingsWindow({ renderer: { domElement: canvas, getPixelRatio: () => 1, setPixelRatio: () => undefined, getSize: () => ({ width: 800, height: 600 }), setSize: () => undefined, shadowMap: {} }, scene: { fog: null, traverse: () => undefined }, camera: { far: 1000, updateProjectionMatrix: () => undefined } });
      await win.open();
    } else if (docName === 'guild_make') {
      const { Guild } = await load('game/guild');
      const { GuildMakeWindow } = await load('ui/guildWindows');
      const guild = new Guild(conn);
      const win = new GuildMakeWindow({ connection: conn, guild, parent: document.body });
      await win.open();
    } else if (docName === 'npc_dialogue' || docName === 'quest_progress') {
      const { QuestWindows } = await load('ui/questWindows');
      const hero = { name: 'Hero', level: 400, classNumber: 0, gens: 0, gensRank: 0, contribution: 100, money: 1000000, bloodCastleTicket: 0, illusionTempleTicket: 0 };
      const qw = new QuestWindows({ connection: conn, hero, message: () => undefined });
      for (let i = 0; i < 40 && !qw.log; i++) await new Promise((resolve) => setTimeout(resolve, 100));
      qw.log.npcIndex = 257;
      if (docName === 'npc_dialogue') qw.openDialogue(100);
      else await qw.showProgress(0x00010001, false);
    } else if (docName === 'blood_castle_enter' || docName === 'devil_square_enter') {
      const { EventEntryWindow } = await load('ui/eventWindows');
      const win = new EventEntryWindow({ hero: () => ({ level: 400, masterLevel: 0, classIndex: 0 }), enter: () => undefined, click: () => undefined, onClose: () => undefined });
      await win.open(docName === 'blood_castle_enter' ? 'bloodCastle' : 'devilSquare');
    } else if (docName === 'empire_guardian_enter') {
      const { ItemEntryWindow } = await load('ui/instanceEventWindows');
      const win = new ItemEntryWindow({ document: 'empire_guardian_enter', item: { group: 14, number: 102 }, texts: () => [{ text: 'Enter Imperial Guardian?', width: 150 }], enterLocked: () => false, enter: () => undefined, onClose: () => undefined, click: () => undefined });
      await win.open();
    } else if (docName === 'duel_watch') {
      const { DuelWatchWindow } = await load('ui/duelWindows');
      const duel = { rooms: [{ index: 0, occupied: true, player1: 'HeroA', player2: 'HeroB', score1: 3, score2: 2 }], onChange: () => () => undefined, watch: () => undefined };
      const win = new DuelWatchWindow({ duel, click: () => undefined, closeOthers: () => undefined, closeNpc: () => undefined });
      await win.open();
    } else if (docName === 'mu_helper_config') {
      const { AutoPlaySettingsWindow } = await load('ui/autoPlayWindows');
      const { initialAutoPlayConfig } = await load('game/autoPlayConfig');
      const win = new AutoPlaySettingsWindow({ skills: { all: () => [], learned: () => [], onChange: () => () => undefined }, classIndex: 0, config: () => initialAutoPlayConfig(), onSave: () => undefined });
      await win.open();
    } else if (docName === 'gateman') {
      const { GatekeeperWindow } = await load('ui/castleSiegeWindows');
      const siege = { gatekeeper: { type: 1, isPublic: true, fee: 1000, maxFee: 10000 }, onChange: () => () => undefined, togglePublic: () => undefined, setFee: () => undefined, enter: () => undefined };
      const win = new GatekeeperWindow({ siege, click: () => undefined, closeOthers: () => undefined, closeNpc: () => undefined, message: () => undefined });
      win.open();
    } else if (docName === 'main_frame') {
      const { Hud } = await load('ui/hud');
      const stats = { life: 65535, maxLife: 65535, mana: 65535, maxMana: 65535, shield: 65535, maxShield: 65535, ability: 65535, maxAbility: 65535, level: 400, experience: 1000, nextExperience: 2000, onChange: () => () => undefined };
      const hud = new Hud(stats, { inventory: () => undefined }, { count: () => 0, item: () => null, itemAt: () => null, use: () => undefined });
      await hud.open(document.body);
      panel = (hud as any).doc?.$('#hud_layout') as HTMLElement | null;
    } else if (docName === 'chat_input') {
      const { Chat } = await load('game/chat');
      const chat = new Chat({ owner: () => 'Hero', heroName: () => 'Hero', heroId: () => 1, isHeroBusy: () => false, onAction: () => undefined, parent: document.body });
      chat.enable(() => undefined, true);
      await (chat as any).buildPromise;
      chat.openInput();
      panel = (chat as any).input?.$('#panel') as HTMLElement | null;
    } else if (docName === 'generic_confirm_dialog') {
      const { showConfirm } = await load('ui/gameDialogs');
      void showConfirm({ title: 'Notice', lines: ['Do you want to open a store?'], showCancel: true });
    }

    if (!panel) {
      for (let i = 0; i < 30; i++) {
        const host = document.querySelector(`.rml-${docName}`) as HTMLElement | null;
        panel = host?.shadowRoot?.querySelector('#panel') as HTMLElement | null;
        if (panel) break;
        await new Promise((resolve) => setTimeout(resolve, 100));
      }
    }
    await new Promise((resolve) => setTimeout(resolve, 150));
    if (!panel) return { found: false, outOfScreen: true, textFaults: ['panel-not-found'] };
    const r = panel.getBoundingClientRect();
    return {
      found: true,
      outOfScreen: r.left < -0.5 || r.top < -0.5 || r.right > innerWidth + 0.5 || r.bottom > innerHeight + 0.5,
      textFaults: eval(LAYOUT_CHECK_JS)(panel),
    };
  }, { docName, season, language, LAYOUT_CHECK_JS });
}

const WINDOWS: WinName[] = [
  'character_info',
  'friend_shell',
  'gens_ranking',
  'option_window',
  'guild_make',
  'npc_dialogue',
  'quest_progress',
  'blood_castle_enter',
  'devil_square_enter',
  'empire_guardian_enter',
  'duel_watch',
  'mu_helper_config',
  'gateman',
  'main_frame',
  'chat_input',
  'generic_confirm_dialog',
];

for (const season of ['s6', 'classic'] as const) {
  for (const docName of WINDOWS) {
    if (season === 'classic' && (docName === 'gens_ranking' || docName === 'empire_guardian_enter')) continue;
    for (const [label, vp] of [['1024x768', { width: 1024, height: 768 }], ['1366x768', { width: 1366, height: 768 }], ['390x844', { width: 390, height: 844 }]] as const) {
      test(`${season} ${docName} has no overlap (${label})`, async ({ page }) => {
        await page.setViewportSize(vp);
        const res = await openWindow(page, docName, season, 'vi');
        expect(res).toEqual({ found: true, outOfScreen: false, textFaults: [] });
      });
    }
  }
}
