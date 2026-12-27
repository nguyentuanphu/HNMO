// Real-Chromium browser checks for non-castle_window `itemWindows.dockedRight`, right-edge HUD clearance,
// mutual-close parity, and desktop/Season 9 docking layout without requiring a live game server.
import { existsSync, mkdirSync, readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { test, expect, type Page } from '@playwright/test';

const S9_GFX = fileURLToPath(new URL('../../../src/bin/Data_S9/Interface/GFx', import.meta.url));
const DATA_S9 = path.resolve(S9_GFX, '../..');
const DATA_BASE = path.resolve(DATA_S9, '../Data');
const SHOT_DIR = process.env.DOCKED_RIGHT_SCREENSHOT_DIR || 'test-results';

interface DockHarnessWin {
  __dock: {
    openCase(name: string): Promise<void>;
    closeCase(name: string): Promise<void>;
    openBag(): Promise<void>;
    closeBag(): void;
    openSecondary(kind: 'vault' | 'shop'): Promise<void>;
    closeNpcWindows(): void;
    pressEscape(): void;
    openMuHelperDetail(): void;
    closeMuHelperConfig(): void;
    setSeason(s: 's6' | 's9' | 'arena' | 'classic'): void;
    inspect(): {
      dockedRight: number;
      dockedRightWidth: number;
      columnsWidth: number;
      bagOpen: boolean;
      vaultOpen: boolean;
      shopOpen: boolean;
      bagRect: { left: number; right: number; top: number; bottom: number; width: number } | null;
      vaultRect: { left: number; right: number; top: number; bottom: number; width: number } | null;
      shopRect: { left: number; right: number; top: number; bottom: number; width: number } | null;
      rightPanels: { sel: string; left: number; right: number; top: number; bottom: number; width: number }[];
      buffWorldRight: number;
      partyWorldRight: number;
      uiWidth: number;
      scale: number;
    };
    runNegativeControlOverlap(): Promise<{
      dockedRight: number;
      bagLeft: number;
      bagRight: number;
      guardLeft: number;
      guardRight: number;
      overlaps: boolean;
    }>;
  };
}

async function mountHarness(page: Page, width = 1280, height = 720, season: 's6' | 's9' | 'arena' | 'classic' = 's6'): Promise<void> {
  await page.setViewportSize({ width, height });
  await page.unroute('**/data/s9/**');
  await page.route('**/data/s9/**', (route) => {
    const rel = new URL(route.request().url()).pathname.replace(/^\/data\/s9\//, '');
    const s9File = path.join(DATA_S9, rel);
    const baseFile = path.join(DATA_BASE, rel);
    const found = existsSync(s9File) ? s9File : existsSync(baseFile) ? baseFile : '';
    return found ? route.fulfill({ body: readFileSync(found) }) : route.fulfill({ status: 404 });
  });
  await page.goto('/index.html');
  await page.evaluate(async (initialSeason) => {
    const load = (m: string) => import(`/js/${m}.js` as string) as Promise<Record<string, any>>;
    const [
      { setSeason, parseSeason },
      { Inventory, NpcWindow },
      { CharacterStats },
      { ItemWindows },
      { RightDockCoordinator },
      { CharacterWindow },
      { PetInfoWindow },
      { PartyWindow },
      { Party },
      { Guild },
      { GuildInfoWindow, GuildMakeWindow },
      { PartyList },
      { BuffStrip },
      { QuestWindows },
      { QuestLog },
      { CastleSiege },
      { GuardWindow, GatekeeperWindow, GateSwitchWindow, CatapultWindow },
      { Gens },
      { GensRankingWindow },
      { Duel },
      { DuelWatchWindow },
      { EventEntryWindow },
      { ItemEntryWindow },
      { AutoPlaySettingsWindow },
      { initialAutoPlayConfig },
      { uiScale },
    ] = await Promise.all([
      load('dataRoot'),
      load('game/inventory'),
      load('game/stats'),
      load('ui/itemWindows'),
      load('ui/rightDockCoordinator'),
      load('ui/characterWindow'),
      load('ui/petInfoWindow'),
      load('ui/partyWindow'),
      load('game/party'),
      load('game/guild'),
      load('ui/guildWindows'),
      load('ui/partyList'),
      load('ui/buffStrip'),
      load('ui/questWindows'),
      load('game/quests'),
      load('game/castleSiege'),
      load('ui/castleSiegeWindows'),
      load('game/gens'),
      load('ui/gensWindow'),
      load('game/duel'),
      load('ui/duelWindows'),
      load('ui/eventWindows'),
      load('ui/instanceEventWindows'),
      load('ui/autoPlayWindows'),
      load('game/autoPlayConfig'),
      load('ui/nativeText'),
    ]);

    setSeason(parseSeason(initialSeason));
    for (const el of document.querySelectorAll<HTMLElement>('body > *:not(script):not(style)')) el.style.display = 'none';
    document.body.style.background = '#10141d';

    const nothing = () => undefined;
    const listeners = new Set<(bytes: Uint8Array) => void>();
    const conn = {
      onPacket: (fn: (b: Uint8Array) => void) => { listeners.add(fn); return () => listeners.delete(fn); },
      send: nothing,
    };
    const stats = new CharacterStats(conn, 400, {
      CurrentExperience: 1000, ExperienceForNextLevel: 5000, LevelUpPoints: 10,
      Strength: 500, Agility: 500, Vitality: 300, Energy: 200, Leadership: 0,
      CurrentHealth: 1500, MaximumHealth: 1500, CurrentMana: 600, MaximumMana: 600,
      CurrentShield: 400, MaximumShield: 400, CurrentAbility: 200, MaximumAbility: 200,
      Money: 1234567, AttackSpeed: 80, MagicSpeed: 80, MaximumAttackSpeed: 100, Resets: 5,
      UsedFruitPoints: 0, MaxFruitPoints: 10, UsedNegativeFruitPoints: 0, MaxNegativeFruitPoints: 10, InventoryExtensions: 0,
    });
    const inventory = new Inventory(conn, { money: 1234567 });
    const item = {
      group: 14, number: 13, level: 0, durability: 1, luck: false, skill: false, guardian: false,
      optionLevel: 0, optionType: 0, excellent: 0, ancientSet: 0, ancientBonus: 0, harmony: 0,
      sockets: [], socketBonus: 0, length: 12, width: 1, height: 1,
    };
    inventory.storage(0).set(12, { ...item });
    inventory.storage(0).set(14, { ...item, number: 14 });

    const itemWindows = new ItemWindows({ inventory, parent: document.body });
    const dockedRightPx = () => itemWindows.columnsWidth;

    const party = new Party(conn);
    party.members = [
      { index: 0, name: 'TestKnight', number: 0, map: 0, x: 125, y: 125, health: 10 },
      { index: 1, name: 'TestElf', number: 1, map: 0, x: 127, y: 126, health: 8 },
    ];
    const buffStrip = new BuffStrip({
      active: () => [1, 3, 28],
      secondsLeft: () => 45,
      tooltip: nothing,
      cancel: nothing,
      skillName: (id: number) => `Buff ${id}`,
      dockedRight: dockedRightPx,
    });
    await buffStrip.open(document.body);
    const partyList = new PartyList(party, { heroName: 'TestKnight', inSight: () => true, dockedRight: dockedRightPx });
    await partyList.refresh();

    const syncHudDocking = () => {
      buffStrip.place();
      partyList.place();
    };

    const coordinator = new RightDockCoordinator({
      applyToItemWindows: (dockedRight: number, widthPx: () => number) => {
        itemWindows.dockedRight = dockedRight;
        itemWindows.dockedRightWidth = widthPx;
        itemWindows.placeAll();
      },
      leftColumnsWidth: () => itemWindows.leftColumnsWidth,
    });
    itemWindows.dockedRightWidth = () => coordinator.rightOccupiedWidth();
    itemWindows.onWillOpen = (kind: 'bag' | 'extension' | 'secondary') => {
      coordinator.willOpen(kind === 'bag' ? 'inventory' : kind === 'extension' ? 'inventory_extension' : 'inventory_secondary');
    };
    itemWindows.onBagToggle = () => {
      coordinator.repositionRightDocked();
      syncHudDocking();
    };
    itemWindows.onPlaced = () => {
      coordinator.repositionRightDocked();
      syncHudDocking();
    };

    coordinator.register('inventory', { isOpen: () => itemWindows.bag.isOpen, close: () => itemWindows.closeAll() });
    coordinator.register('inventory_extension', { isOpen: () => itemWindows.extension.isOpen, close: () => { if (itemWindows.extension.isOpen) { itemWindows.extension.close(); itemWindows.placeAll(); } } });
    coordinator.register('inventory_secondary', {
      isOpen: () => itemWindows.vault.isOpen || itemWindows.shop.isOpen || itemWindows.trade.isOpen || itemWindows.docked.some((d: any) => d.window.isOpen),
      close: () => { itemWindows.closeSecondary(); },
    });

    const petInfoWindow = new PetInfoWindow({
      connection: conn, earlyPackets: [], inventory, stats,
      click: nothing,
      dockRight: () => coordinator.rightOffsetFor('pet'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onOpen: () => {
        coordinator.willOpen('pet');
        if (!characterWindow.isOpen) void characterWindow.open();
      },
      onToggle: (open: boolean) => coordinator.setOpen('pet', open, petInfoWindow.dockedWidth),
    });

    const characterWindow = new CharacterWindow({
      connection: conn, stats, inventory, classIndex: 1, classLevel: 2, name: 'TestKnight', serverName: 'Origin',
      dockRight: () => coordinator.rightOffsetFor('character'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onOpen: () => coordinator.willOpen('character'),
      onPet: () => { void petInfoWindow.toggle(); },
      onToggle: (open: boolean) => {
        if (!open) petInfoWindow.close();
        coordinator.setOpen('character', open, characterWindow.dockedWidth);
      },
    });
    coordinator.register('character', {
      slotOrder: 0,
      isOpen: () => characterWindow.isOpen,
      dockedWidth: () => characterWindow.dockedWidth,
      close: () => characterWindow.close(),
      place: () => characterWindow.place(),
    });
    coordinator.register('pet', {
      slotOrder: 10,
      isOpen: () => petInfoWindow.isOpen,
      dockedWidth: () => petInfoWindow.dockedWidth,
      close: () => petInfoWindow.close(),
      place: () => petInfoWindow.place(),
    });

    const partyWindow = new PartyWindow({
      connection: conn,
      party,
      heroName: 'TestKnight',
      mapName: () => 'Lorencia',
      click: nothing,
      onOpen: () => coordinator.willOpen('party'),
      onToggle: (open: boolean) => coordinator.setOpen('party', open, partyWindow.dockedWidth),
    });
    coordinator.register('party', {
      slotOrder: 1,
      isOpen: () => partyWindow.isOpen,
      dockedWidth: () => partyWindow.dockedWidth,
      close: () => partyWindow.close(),
      place: () => partyWindow.place(),
    });

    const guild = new Guild(conn, { confirm: async () => false, message: nothing, nameOf: () => '', heroId: () => 1 });
    const guildWindow = new GuildInfoWindow({
      guild, heroName: 'TestKnight', heroId: () => 1, onMessage: nothing,
      dockRight: () => coordinator.rightOffsetFor('guild_info'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onOpen: () => coordinator.willOpen('guild_info'),
      onToggle: (open: boolean) => coordinator.setOpen('guild_info', open, guildWindow.dockedWidth),
    });
    const guildMakeWindow = new GuildMakeWindow({
      guild,
      dockRight: () => coordinator.rightOffsetFor('guild_make'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onOpen: () => coordinator.willOpen('guild_make'),
      onToggle: (open: boolean) => coordinator.setOpen('guild_make', open, guildMakeWindow.dockedWidth),
    });
    coordinator.register('guild_info', {
      slotOrder: 1, isOpen: () => guildWindow.isOpen, dockedWidth: () => guildWindow.dockedWidth,
      close: () => guildWindow.close(), place: () => guildWindow.place(),
    });
    coordinator.register('guild_make', {
      slotOrder: 1, isOpen: () => guildMakeWindow.isOpen, dockedWidth: () => guildMakeWindow.dockedWidth,
      close: () => guildMakeWindow.close(), place: () => guildMakeWindow.place(),
    });

    const quests = new QuestWindows({
      connection: conn,
      hero: { name: 'TestKnight', baseClass: 1, level: () => 400, money: () => 1234567, bagItems: () => [] },
      message: nothing,
      closeOthers: (opening: string | undefined) => coordinator.willOpen((opening ?? 'npc_dialogue') as any),
      dockRight: (kind: string) => coordinator.rightOffsetFor(kind as any),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onDockedChange: (kind: string, open: boolean, w: number) => coordinator.setOpen(kind as any, open, w),
    });
    for (let i = 0; i < 60 && !quests.log; i++) await new Promise((r) => setTimeout(r, 50));
    quests.log ??= new QuestLog(conn, { words: new Map(), dialogues: new Map(), progress: new Map(), legacy: [] }, { baseClass: 1, level: () => 400, money: () => 0, bagItems: () => [] }, quests);
    for (const k of ['my_quest', 'npc_dialogue', 'quest_progress', 'quest_progress_etc', 'npc_quest'] as const) {
      coordinator.register(k, {
        slotOrder: k === 'my_quest' || k === 'quest_progress_etc' ? 10 : 1,
        isOpen: () => quests.isKindOpen(k),
        dockedWidth: () => quests.dockedWidthOf(k),
        close: () => quests.closeKind(k),
        place: () => quests.place(),
      });
    }

    const siege = new CastleSiege(conn, {
      mapNumber: () => 30, message: nothing, notice: nothing, ok: nothing, progress: nothing, clearProgress: nothing,
      object: () => null, setNoMove: nothing, gateMoved: nothing, catapultFired: nothing, battleTerrain: nothing,
      open: nothing, ownerMark: nothing, taxRate: nothing,
    });
    const siegeOpts = {
      siege, dialogs: { ok: async () => true, isOpen: false }, click: nothing, closeNpc: nothing, closeCrafting: nothing,
      closeOthers: () => coordinator.closeGroupA(),
      hero: () => ({ level: 400, classIndex: 1, money: 1000, guildStatus: 0, guildName: '', allianceName: '' }),
      bag: () => new Map(), openStore: () => false,
      dockRight: (w: string) => coordinator.rightOffsetFor(w === 'gateSwitch' ? 'gate_switch' : (w as any)),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onDockedToggle: (w: string, open: boolean, width: number) => coordinator.setOpen(w === 'gateSwitch' ? 'gate_switch' : (w as any), open, width),
    };
    const guardWindow = new GuardWindow(siegeOpts);
    const gatekeeperWindow = new GatekeeperWindow(siegeOpts);
    const gateSwitchWindow = new GateSwitchWindow(siegeOpts);
    const catapultWindow = new CatapultWindow(siegeOpts);
    coordinator.register('guard', { slotOrder: 1, isOpen: () => guardWindow.isOpen, dockedWidth: () => guardWindow.window.dockedWidth, close: () => guardWindow.window.close(false), place: () => guardWindow.window.refresh() });
    coordinator.register('gatekeeper', { slotOrder: 1, isOpen: () => gatekeeperWindow.isOpen, dockedWidth: () => gatekeeperWindow.window.dockedWidth, close: () => gatekeeperWindow.window.close(false), place: () => gatekeeperWindow.window.refresh() });
    coordinator.register('gate_switch', { slotOrder: 1, isOpen: () => gateSwitchWindow.isOpen, dockedWidth: () => gateSwitchWindow.window.dockedWidth, close: () => gateSwitchWindow.window.close(false), place: () => gateSwitchWindow.window.refresh() });
    coordinator.register('catapult', { slotOrder: 1, isOpen: () => catapultWindow.isOpen, dockedWidth: () => catapultWindow.window.dockedWidth, close: () => catapultWindow.window.close(false), place: () => catapultWindow.window.refresh() });

    const gens = new Gens(conn);
    const gensWindow = new GensRankingWindow({
      gens, send: nothing, message: nothing, click: nothing,
      closeOthers: () => coordinator.willOpen('gens_ranking'),
      dockRight: () => coordinator.rightOffsetFor('gens_ranking'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open: boolean, w: number) => coordinator.setOpen('gens_ranking', open, w),
    });
    coordinator.register('gens_ranking', { slotOrder: 1, isOpen: () => gensWindow.isOpen, dockedWidth: () => gensWindow.dockedWidth, close: () => gensWindow.close(), place: () => gensWindow.place() });

    const duel = new Duel(conn, { id: () => 1, name: 'TestKnight', level: () => 400, map: () => 0 });
    const duelWatch = new DuelWatchWindow({
      duel, closeNpc: nothing, click: nothing,
      closeOthers: () => coordinator.willOpen('duel_watch'),
      dockRight: () => coordinator.rightOffsetFor('duel_watch'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open: boolean, w: number) => coordinator.setOpen('duel_watch', open, w),
    });
    coordinator.register('duel_watch', { slotOrder: 1, isOpen: () => duelWatch.isOpen, dockedWidth: () => duelWatch.dockedWidth, close: () => duelWatch.hide(), place: () => duelWatch.place() });

    const eventEntry = new EventEntryWindow({
      hero: () => ({ level: 400, classIndex: 1, master: false }), enter: nothing, onClose: nothing, click: nothing,
      closeOthers: () => coordinator.willOpen('blood_castle_enter'),
      dockRight: () => coordinator.rightOffsetFor('blood_castle_enter'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open: boolean, w: number) => coordinator.setOpen('blood_castle_enter', open, w),
    });
    coordinator.register('blood_castle_enter', { slotOrder: 1, isOpen: () => eventEntry.isOpen, dockedWidth: () => eventEntry.dockedWidth, close: () => eventEntry.close(false), place: () => eventEntry.place() });

    const doppelgangerEntry = new ItemEntryWindow({
      document: 'doppelganger_enter', item: { group: 14, number: 111 }, texts: () => [], enterLocked: () => false,
      enter: nothing, onClose: nothing, click: nothing,
      closeOthers: () => coordinator.willOpen('doppelganger_enter'),
      dockRight: () => coordinator.rightOffsetFor('doppelganger_enter'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open: boolean, w: number) => coordinator.setOpen('doppelganger_enter', open, w),
    });
    coordinator.register('doppelganger_enter', { slotOrder: 1, isOpen: () => doppelgangerEntry.isOpen, dockedWidth: () => doppelgangerEntry.dockedWidth, close: () => doppelgangerEntry.close(false), place: () => doppelgangerEntry.place() });

    const imperialEntry = new ItemEntryWindow({
      document: 'empire_guardian_enter', item: { group: 14, number: 102 }, texts: () => [], enterLocked: () => false,
      enter: nothing, onClose: nothing, click: nothing,
      closeOthers: () => coordinator.willOpen('empire_guardian_enter'),
      dockRight: () => coordinator.rightOffsetFor('empire_guardian_enter'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onToggle: (open: boolean, w: number) => coordinator.setOpen('empire_guardian_enter', open, w),
    });
    coordinator.register('empire_guardian_enter', { slotOrder: 1, isOpen: () => imperialEntry.isOpen, dockedWidth: () => imperialEntry.dockedWidth, close: () => imperialEntry.close(false), place: () => imperialEntry.place() });

    const muHelper = new AutoPlaySettingsWindow({
      skills: { skillAt: () => 0, skills: new Map() }, classIndex: 1, config: () => initialAutoPlayConfig(), onSave: nothing,
      dockRight: () => coordinator.rightOffsetFor('mu_helper'),
      dockTotalWidth: () => coordinator.totalRowWidth(),
      onBeforeOpen: () => coordinator.willOpen('mu_helper'),
      onToggle: (open: boolean, w: number) => coordinator.setOpen('mu_helper', open, w),
    });
    coordinator.register('mu_helper', { slotOrder: 1, isOpen: () => muHelper.isOpen, dockedWidth: () => muHelper.dockedWidth, close: () => muHelper.close(), place: () => muHelper.place() });

    const waitDoc = async (pred: () => boolean) => {
      for (let i = 0; i < 400; i++) {
        if (pred()) { await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r))); return; }
        await new Promise((r) => setTimeout(r, 25));
      }
      throw new Error('Timed out waiting for docked window document');
    };

    const panelBox = (sel: string) => {
      const host = document.querySelector(sel);
      const panel = host?.shadowRoot?.querySelector<HTMLElement>('#panel');
      if (!panel) return null;
      const r = panel.getBoundingClientRect();
      return { sel, left: r.left, right: r.right, top: r.top, bottom: r.bottom, width: r.width };
    };

    (window as unknown as DockHarnessWin).__dock = {
      async openCase(name) {
        switch (name) {
          case 'my_quest_info': quests.toggleMyQuest(); await waitDoc(() => quests.isMyQuestOpen); break;
          case 'npc_dialogue': quests.openDialogue(0); await waitDoc(() => quests.isDialogueOpen); break;
          case 'quest_progress': await quests.showProgress(1, false); break;
          case 'quest_progress_etc': await quests.showProgress(1, true); break;
          case 'npc_quest': quests.showLegacyQuest(); await waitDoc(() => quests.isKindOpen('npc_quest')); break;
          case 'guard_window': guardWindow.open(); await waitDoc(() => Boolean(guardWindow.window.document)); break;
          case 'gateman': gatekeeperWindow.open(); await waitDoc(() => Boolean(gatekeeperWindow.window.document)); break;
          case 'gate_switch': gateSwitchWindow.open(); await waitDoc(() => Boolean(gateSwitchWindow.window.document)); break;
          case 'catapult': catapultWindow.open(); await waitDoc(() => Boolean(catapultWindow.window.document)); break;
          case 'gens_ranking': await gensWindow.open(); break;
          case 'duel_watch': await duelWatch.open(); break;
          case 'blood_castle_enter': await eventEntry.open('bloodCastle'); break;
          case 'devil_square_enter': await eventEntry.open('devilSquare'); break;
          case 'doppelganger_enter': await doppelgangerEntry.open(); break;
          case 'empire_guardian_enter': await imperialEntry.open(); break;
          case 'mu_helper': await muHelper.open(); break;
          case 'character_info': await characterWindow.open(); break;
          case 'pet_info': await petInfoWindow.open(); await waitDoc(() => characterWindow.isOpen && petInfoWindow.isOpen); break;
          case 'party_info': await partyWindow.open(); break;
          case 'guild_info': await guildWindow.open(); break;
          case 'guild_make': await guildMakeWindow.open(); break;
          default: throw new Error(`Unknown case: ${name}`);
        }
        await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
      },
      async closeCase(name) {
        switch (name) {
          case 'my_quest_info': case 'npc_dialogue': case 'quest_progress': case 'quest_progress_etc': case 'npc_quest': quests.closeAll(); break;
          case 'guard_window': guardWindow.window.close(); break;
          case 'gateman': gatekeeperWindow.window.close(); break;
          case 'gate_switch': gateSwitchWindow.window.close(); break;
          case 'catapult': catapultWindow.window.close(); break;
          case 'gens_ranking': gensWindow.close(); break;
          case 'duel_watch': duelWatch.hide(); break;
          case 'blood_castle_enter': case 'devil_square_enter': eventEntry.close(false); break;
          case 'doppelganger_enter': doppelgangerEntry.close(false); break;
          case 'empire_guardian_enter': imperialEntry.close(false); break;
          case 'mu_helper': muHelper.close(); break;
          case 'character_info': characterWindow.close(); break;
          case 'pet_info': petInfoWindow.close(); characterWindow.close(); break;
          case 'party_info': partyWindow.close(); break;
          case 'guild_info': guildWindow.close(); break;
          case 'guild_make': guildMakeWindow.close(); break;
        }
        await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
      },
      async openBag() {
        await itemWindows.toggle();
        await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
      },
      closeBag() { itemWindows.closeAll(); },
      async openSecondary(kind) {
        inventory.openWindow = kind === 'vault' ? NpcWindow.VAULT : NpcWindow.MERCHANT;
        await itemWindows.syncVault();
        await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
      },
      closeNpcWindows() { coordinator.closeNpcWindows(); },
      pressEscape() { window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' })); },
      openMuHelperDetail() { muHelper.configModel.muhelper_button('potion_setting'); },
      closeMuHelperConfig() { muHelper.close(); },
      setSeason(s) { setSeason(parseSeason(s)); },
      inspect() {
        const selectors = [
          '.rml-my_quest_info', '.rml-npc_dialogue', '.rml-quest_progress', '.rml-quest_progress_etc', '.rml-npc_quest',
          '.rml-guard_window', '.rml-gateman', '.rml-gate_switch', '.rml-catapult',
          '.rml-gens_ranking', '.rml-duel_watch', '.rml-blood_castle_enter', '.rml-devil_square_enter',
          '.rml-doppelganger_enter', '.rml-empire_guardian_enter', '.rml-mu_helper_config', '.rml-mu_helper_detail',
          '.rml-character_info', '.rml-pet_info', '.rml-party_info', '.rml-guild_info', '.rml-guild_make',
        ];
        const rightPanels = selectors.map(panelBox).filter((b): b is NonNullable<typeof b> => Boolean(b && b.width > 0));
        const bagRect = panelBox('.rml-my_inventory');
        const vaultRect = panelBox('.rml-storage');
        const shopRect = panelBox('.rml-npc_shop');
        const buffHost = document.querySelector('.rml-buff_strip')?.shadowRoot?.querySelector<HTMLElement>('.rml-body');
        const partyHost = document.querySelector('.rml-party_list')?.shadowRoot?.querySelector<HTMLElement>('.rml-body');
        const scale = uiScale();
        return {
          dockedRight: itemWindows.dockedRight,
          dockedRightWidth: itemWindows.dockedRightWidth(),
          columnsWidth: itemWindows.columnsWidth,
          bagOpen: itemWindows.bag.isOpen,
          vaultOpen: itemWindows.vault.isOpen,
          shopOpen: itemWindows.shop.isOpen,
          bagRect,
          vaultRect,
          shopRect,
          rightPanels,
          buffWorldRight: parseFloat(buffHost?.style.getPropertyValue('--world-right') || '0'),
          partyWorldRight: parseFloat(partyHost?.style.getPropertyValue('--world-right') || '0'),
          uiWidth: window.innerWidth / scale,
          scale,
        };
      },
      async runNegativeControlOverlap() {
        // Standalone unhooked window without RightDockCoordinator overlaps bag at the right edge!
        const rawGuard = new GuardWindow({ ...siegeOpts, closeOthers: nothing, dockRight: undefined, dockTotalWidth: undefined, onDockedToggle: undefined });
        rawGuard.open();
        await waitDoc(() => Boolean(rawGuard.window.document));
        await itemWindows.bag.open(document.body);
        itemWindows.placeAll();
        await new Promise((r) => requestAnimationFrame(() => requestAnimationFrame(r)));
        const bagBox = panelBox('.rml-my_inventory')!;
        const guardBox = panelBox('.rml-guard_window')!;
        const overlaps = bagBox.left < guardBox.right - 2 && guardBox.left < bagBox.right - 2;
        const dockedRight = itemWindows.dockedRight;
        rawGuard.window.close(false);
        itemWindows.closeAll();
        return { dockedRight, bagLeft: bagBox.left, bagRight: bagBox.right, guardLeft: guardBox.left, guardRight: guardBox.right, overlaps };
      },
    };
  }, season);
}

test('negative control in browser: unhooked guard_window overlaps my_inventory cleanly, while RightDockCoordinator prevents all overlap across seasons & viewports', async ({ page }) => {
  test.setTimeout(3 * 60_000);
  const errors: string[] = [];
  page.on('pageerror', (e) => errors.push(e.message));
  mkdirSync(SHOT_DIR, { recursive: true });

  await mountHarness(page, 1280, 720, 's6');

  // 1. Browser DOM negative control: without RightDockCoordinator, guard_window + bag overlap at the right edge!
  const neg = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.runNegativeControlOverlap());
  expect(neg.dockedRight).toBe(0);
  expect(neg.overlaps).toBe(true);

  // 2. All 7 non-castle_window groups + character + party in Chromium at 1280x720.
  const cases = [
    { name: 'my_quest_info', width: 190, coexistsBag: false },
    { name: 'npc_dialogue', width: 190, coexistsBag: true },
    { name: 'quest_progress', width: 190, coexistsBag: true },
    { name: 'quest_progress_etc', width: 190, coexistsBag: true },
    { name: 'npc_quest', width: 190, coexistsBag: true },
    { name: 'guard_window', width: 190, coexistsBag: true },
    { name: 'gateman', width: 190, coexistsBag: true },
    { name: 'gate_switch', width: 190, coexistsBag: true },
    { name: 'catapult', width: 190, coexistsBag: true },
    { name: 'gens_ranking', width: 190, coexistsBag: false },
    { name: 'duel_watch', width: 190, coexistsBag: true },
    { name: 'blood_castle_enter', width: 190, coexistsBag: false },
    { name: 'devil_square_enter', width: 190, coexistsBag: false },
    { name: 'doppelganger_enter', width: 190, coexistsBag: true },
    { name: 'empire_guardian_enter', width: 190, coexistsBag: true },
    { name: 'mu_helper', width: 280, coexistsBag: false },
    { name: 'character_info', width: 190, coexistsBag: true },
    { name: 'party_info', width: 190, coexistsBag: false },
    { name: 'guild_info', width: 190, coexistsBag: false },
    { name: 'guild_make', width: 190, coexistsBag: true },
  ] as const;

  for (const c of cases) {
    await page.evaluate((n) => (window as unknown as DockHarnessWin).__dock.openCase(n), c.name);
    let state = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
    expect(state.dockedRight, `${c.name} dockedRight`).toBe(1);
    expect(state.dockedRightWidth, `${c.name} width`).toBe(c.width);
    expect(state.rightPanels.length, `${c.name} visible right panel`).toBe(1);
    expect(Math.abs(state.buffWorldRight - (state.uiWidth - c.width))).toBeLessThan(0.5);
    expect(Math.abs(state.partyWorldRight - (state.uiWidth - c.width))).toBeLessThan(0.5);

    if (c.coexistsBag) {
      await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
      state = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
      expect(state.bagOpen, `${c.name} bag coexists`).toBe(true);
      expect(state.bagRect).not.toBeNull();
      expect(state.bagRect!.left).toBeGreaterThanOrEqual(-0.5);
      expect(state.bagRect!.right).toBeLessThanOrEqual(state.rightPanels[0]!.left + 2);
      if (c.name === 'guard_window') {
        await page.waitForTimeout(150);
        await page.screenshot({ path: path.join(SHOT_DIR, 's6-guard-inventory-1280.png') });
      }
      await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeBag());
    }
    await page.evaluate((n) => (window as unknown as DockHarnessWin).__dock.closeCase(n), c.name);
    state = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
    expect(state.dockedRight, `${c.name} restored dockedRight`).toBe(0);
    expect(state.columnsWidth, `${c.name} restored columnsWidth`).toBe(0);
  }

  // 3. MuHelper opens (closes inventory), detail pane expands 280->560 with zero panel overlap, screenshot + Escape cleanup.
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('mu_helper'));
  let mu = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(mu.bagOpen).toBe(false);
  expect(mu.dockedRightWidth).toBe(280);
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openMuHelperDetail());
  mu = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(mu.dockedRightWidth).toBe(560);
  expect(mu.rightPanels.length).toBe(2);
  const [pA, pB] = mu.rightPanels;
  expect(Math.min(pA!.right, pB!.right) - Math.max(pA!.left, pB!.left)).toBeLessThanOrEqual(2);
  await page.waitForTimeout(150);
  await page.screenshot({ path: path.join(SHOT_DIR, 's6-muhelper-detail-1280.png') });
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.pressEscape());
  mu = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(mu.dockedRightWidth).toBe(280);
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.pressEscape());
  mu = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(mu.dockedRight).toBe(0);

  // 4. 1024x768: character + my_quest_info side-by-side clearance + party mutual close -> Escape.
  await page.setViewportSize({ width: 1024, height: 768 });
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('character_info'));
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('my_quest_info'));
  let cq = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(cq.rightPanels.length).toBe(2);
  expect(cq.columnsWidth).toBe(380);
  const [rp1, rp2] = cq.rightPanels;
  expect(Math.min(rp1!.right, rp2!.right) - Math.max(rp1!.left, rp2!.left)).toBeLessThanOrEqual(2);
  await page.waitForTimeout(150);
  await page.screenshot({ path: path.join(SHOT_DIR, 's6-myquest-char-1024.png') });
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('party_info'));
  cq = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(cq.rightPanels.length).toBe(1);
  expect(cq.columnsWidth).toBe(190);
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.pressEscape());
  cq = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(cq.dockedRight).toBe(0);

  // 5. Season 9 frame check (real Data_S9 frames): gateman + inventory at 1280x720 + screenshot, then Arena & Classic check.
  await mountHarness(page, 1280, 720, 's9');
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('gateman'));
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
  const s9State = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(s9State.dockedRight).toBe(1);
  expect(s9State.bagOpen).toBe(true);
  expect(s9State.dockedRightWidth).toBeGreaterThan(200);
  expect(s9State.bagRect!.right).toBeLessThanOrEqual(s9State.rightPanels[0]!.left + 2);
  expect(s9State.bagRect!.left).toBeGreaterThanOrEqual(-0.5);
  await page.waitForTimeout(200);
  await page.screenshot({ path: path.join(SHOT_DIR, 's9-gatekeeper-inventory-1280.png') });
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeBag());
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeCase('gateman'));

  // 6. T10 #2 & workspace.rml:74,76-77: PetInfoWindow + CharacterWindow + Bag in S6, S9, and mobile (`390x844`, `844x390`).
  for (const [season, width, height] of [
    ['s6', 1280, 720],
    ['s9', 1280, 720],
    ['s9', 390, 844],
    ['s9', 844, 390],
  ] as const) {
    await mountHarness(page, width, height, season);
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('pet_info'));
    let st = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
    expect(st.bagOpen, `${season} ${width}x${height} opening pet closes bag`).toBe(false);
    expect(st.dockedRight, `${season} ${width}x${height} pet dockedRight`).toBe(1);
    expect(st.rightPanels.length, `${season} ${width}x${height} pet + char panels`).toBe(2);
    const charBox = st.rightPanels.find((p) => p.sel === '.rml-character_info')!;
    const petBox = st.rightPanels.find((p) => p.sel === '.rml-pet_info')!;
    expect(petBox.left, `${season} ${width}x${height} pet left on-screen`).toBeGreaterThanOrEqual(-0.5);
    expect(petBox.right, `${season} ${width}x${height} pet sits cleanly left of char`).toBeLessThanOrEqual(charBox.left + 2);
    if (season === 's9' && width === 1280) {
      await page.waitForTimeout(200);
      await page.screenshot({ path: path.join(SHOT_DIR, 's9-pet-char-1280.png') });
    }
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
    st = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
    expect(st.bagOpen, `${season} ${width}x${height} bag opens beside pet + char`).toBe(true);
    expect(st.rightPanels.length, `${season} ${width}x${height} pet + char stay open when bag opens`).toBe(2);
    const charBoxWithBag = st.rightPanels.find((p) => p.sel === '.rml-character_info')!;
    const petBoxWithBag = st.rightPanels.find((p) => p.sel === '.rml-pet_info')!;
    expect(st.bagRect!.left, `${season} ${width}x${height} bag on-screen beside pet + char`).toBeGreaterThanOrEqual(-0.5);
    expect(st.bagRect!.right, `${season} ${width}x${height} bag sits left of pet`).toBeLessThanOrEqual(petBoxWithBag.left + 2);
    expect(petBoxWithBag.right, `${season} ${width}x${height} pet sits left of char`).toBeLessThanOrEqual(charBoxWithBag.left + 2);
    if (width === 1280 && (season === 's6' || season === 's9')) {
      await page.waitForTimeout(200);
      await page.screenshot({ path: path.join(SHOT_DIR, `${season}-bag-pet-1280.png`) });
    }
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeBag());
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeCase('pet_info'));
  }

  // workspace.rml:76-77: opening bag closes guild_info while keeping guild_make open beside bag!
  await mountHarness(page, 1280, 720, 's6');
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('guild_info'));
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
  let guildBag = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(guildBag.rightPanels.length, 'opening bag closes guild_info').toBe(0);
  expect(guildBag.bagOpen).toBe(true);
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeBag());
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('guild_make'));
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
  guildBag = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(guildBag.rightPanels.length, 'opening bag keeps guild_make open').toBe(1);
  expect(guildBag.bagRect!.right).toBeLessThanOrEqual(guildBag.rightPanels[0]!.left + 2);
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeBag());
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeCase('guild_make'));

  // 7. T10 #1: vault + bag + Character coexistence (3 columns) & closeNpcWindows() closes vault while keeping bag + Character!
  await mountHarness(page, 1280, 720, 's6');
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openSecondary('vault'));
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('character_info'));
  let vc = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(vc.vaultOpen).toBe(true);
  expect(vc.bagOpen).toBe(true);
  expect(vc.rightPanels.length).toBe(1);
  expect(vc.columnsWidth).toBe(570);
  expect(vc.vaultRect!.left).toBeGreaterThanOrEqual(-0.5);
  expect(vc.vaultRect!.right).toBeLessThanOrEqual(vc.bagRect!.left + 2);
  expect(vc.bagRect!.right).toBeLessThanOrEqual(vc.rightPanels[0]!.left + 2);
  await page.waitForTimeout(150);
  await page.screenshot({ path: path.join(SHOT_DIR, 's6-vault-char-1280.png') });
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeNpcWindows());
  vc = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(vc.vaultOpen).toBe(false);
  expect(vc.bagOpen).toBe(true);
  expect(vc.rightPanels.length).toBe(1);
  expect(vc.columnsWidth).toBe(380);
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openSecondary('shop'));
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('party_info'));
  vc = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
  expect(vc.shopOpen).toBe(false);
  expect(vc.bagOpen).toBe(false);
  expect(vc.columnsWidth).toBe(190);
  await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.pressEscape());

  // 8. Mobile (`390x844` & `844x390`) guard + bag and mu_helper + detail checks.
  for (const [w, h] of [[390, 844], [844, 390]] as const) {
    await mountHarness(page, w, h, 's6');
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('guard_window'));
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
    const gb = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
    expect(gb.bagRect!.left).toBeGreaterThanOrEqual(-0.5);
    expect(gb.bagRect!.right).toBeLessThanOrEqual(gb.rightPanels[0]!.left + 2);
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('mu_helper'));
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openMuHelperDetail());
    const md = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
    expect(md.rightPanels.length).toBe(2);
    expect(Math.min(md.rightPanels[0]!.right, md.rightPanels[1]!.right) - Math.max(md.rightPanels[0]!.left, md.rightPanels[1]!.left)).toBeLessThanOrEqual(2);
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeMuHelperConfig());
  }

  for (const season of ['arena', 'classic'] as const) {
    await mountHarness(page, 1280, 720, season);
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('blood_castle_enter'));
    let st = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
    expect(st.dockedRight, `${season} blood_castle_enter dockedRight`).toBe(1);
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
    st = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
    expect(st.dockedRight, `${season} opening bag closes blood_castle_enter`).toBe(0);
    expect(st.bagOpen, `${season} bag open`).toBe(true);
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.closeBag());

    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openCase('guard_window'));
    await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.openBag());
    st = await page.evaluate(() => (window as unknown as DockHarnessWin).__dock.inspect());
    expect(st.dockedRight, `${season} guard_window dockedRight`).toBe(1);
    expect(st.bagRect!.right, `${season} non-overlap`).toBeLessThanOrEqual(st.rightPanels[0]!.left + 2);
  }

  expect(errors, `Unexpected page errors: ${errors.join('; ')}`).toEqual([]);
});
