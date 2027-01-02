// The web client: log in through the relay and play on the HNMO server. Left-click walks, right-drag turns the camera, the wheel zooms.

import { SpeechBalloons } from './game/speechBalloons.js';
import { getMissingAssetCount, getMissingAssets, type MissingAssetEntry } from './render/missingAssets.js';
import { setHostTimeZone } from './hostTimeZone.js';
import { currentLanguage, hasSavedLanguage, initLanguage, localText, onLanguageChange, savedLanguage, setLanguage, translate, welcomeMapMessage, type Language } from './i18n.js';
import { loadGameName } from './gameName.js';
import { applyBrandPackToDocument, loadVerifiedBrandPack } from './ui/hostMediaLoader.js';
import { CREDENTIAL_ASCII_MESSAGE, guardCredentialInput, hasRejectedCredentialInput } from './credentialInput.js';
import { appendSeasonToUrl, parseLaunchSeason, readLaunchParamsFromUrl, type LaunchSeasonKey } from './launchSeason.js';
import { installMobileBridge } from './mobileBridge.js';
import * as THREE from 'three';
import { TERRAIN_SCALE, TERRAIN_SIZE, TerrainFlag } from './formats.js';
import { sampleHeight, sampleLight, setTerrainLights } from './terrain.js';
import { drawsGround, objectMatrix, restingBones, skyColor, loadWorldData, createWorld, mapName, updateIndoorFade, type IndoorFade } from './world.js';
import { mapNameEn } from './mapNames.js';
import { objectFires, tickObjectFires, type ObjectFire } from './game/objectFires.js';
import { ObjectGlows, objectGlows, glowBoneTypes } from './game/objectGlows.js';
import { MarkerEffects, markerEmitters, FULL_BUDGET, REDUCED_BUDGET } from './game/markerEffects.js';
import { createPlayerCharacter, createMonsterCharacter, setPlayerAnimationSpeeds, cellCenter, createItemModel } from './game/characters.js';
import { GuildStatus } from './game/guild.js';
import { findPath } from './game/pathfinding.js';
import { loadMonsterCatalog } from './game/monsterData.js';
import { playSpawnEffects } from './game/spawnEffects.js';
import { prewarmMapMonsters, warmObject, type Warmer } from './game/prewarm.js';
import { EQUIPMENT_OF_SLOT, itemDefinition, itemName, loadItemCatalog } from './game/items.js';
import { OnlineWorld } from './game/online.js';
import { Chat } from './game/chat.js';
import { eventOfMap } from './game/events.js';
import { glowMaterialCount, loadGlowColors, prewarmItemGlow } from './game/itemGlow.js';
import { drawItem } from './ui/itemIcons.js';
import { BAG, Inventory, Storage } from './game/inventory.js';
import { ItemWindows } from './ui/itemWindows.js';
import { ItemTooltipView } from './ui/itemTooltipView.js';
import { CharacterStats, isOutlawHeroState } from './game/stats.js';
import { Hud } from './ui/hud.js';
import { hudScale } from './ui/nativeText.js';
import { setUpGuide, toggleGuideOverlay } from './ui/guide.js';
import { setUpBuildPlannerOverlay } from './ui/buildPlannerOverlay.js';
import { cameraLockedOn, loadSettings as loadGameSettings, mapWeatherOn, setUpSettings, type SettingsWindow } from './ui/settingsWindow.js';
import { buildPingEchoPacket, NetworkQualityTracker, parsePingEchoPacket } from './ui/networkQualityIndicator.js';
import { MapWeatherRenderer } from './ui/mapWeatherRenderer.js';
import { clearCustomVisualsSlice, fetchCustomVisualsSlice } from './ui/customTitlesAndShaderTint.js';
import { ensureGameArt, gameArtStyle, gameButtonLook } from './ui/gameArt.js';
import { initPwaSupport } from './ui/pwaInstall.js';
import { setKtx2Renderer, setDataBaseUrl, clearTextureCache, loopKeyCount } from './bmd.js';
import { FRAME_SECTIONS, PerfRecorder } from './game/perfRecorder.js';
import { MovementRecorder } from './game/movementRecorder.js';
import { PerfReportWindow } from './ui/perfReportWindow.js';
import { applyPixelRatio, frameDue, isBatterySaver, performanceFlags, type HudMode } from './render/quality.js';
import { Talismans } from './game/talismans.js';
import { collectSellJunkEntries, findItemReverse, HOTKEY_LETTERS, isHighValue, jewelApplies, isSellingBan, ItemHotkeys, ItemUser, itemTypesInUseOrder, rightClickBagItem, runSellJunkQueue } from './game/itemUse.js';
import { isCastleSiegeSkillAllowed, loadSkillData, masterSkillToBaseSkill, forgetServerSkillRequirements, parseServerCooldownsPacket, parseSiegeSkillAnywherePacket, readServerSkillRequirements, resetSiegeSkillAnywhere, setSiegeSkillAnywhereAllowed, skillCooldowns, skillEffectOf, SkillList, skillInfo, skillRequirementsMet, skillUsableWithEquipment } from './game/skills.js';
import { skillTooltipLines } from './game/skillTooltip.js';
import { isRepairedWithAll, loadItemValueData, repairAllCost } from './game/itemValue.js';
import { CharacterWindow } from './ui/characterWindow.js';
import { PetInfoWindow } from './ui/petInfoWindow.js';
import { setupMasterLevel } from './ui/masterLevelWindow.js';
import { AutoPlay, helperBuffOf } from './game/autoPlay.js';
import { AutoPlayBar } from './ui/autoPlayBar.js';
import { TopUpMilestonesWindow } from './ui/topUpMilestonesWindow.js';
import { AutoPlayExtras } from './game/autoPlayExtras.js';
import { AutoPlaySparkles } from './game/autoPlaySparkles.js';
import { resolveSparkleGoal } from './game/sparkleGoal.js';
import { UltimateAutoPlayWindow } from './ui/ultimateAutoPlayWindow.js';
import { MissionsWindow } from './ui/missionsWindow.js';
import { WorldBossWindow } from './ui/worldBossWindow.js';
import { TimetableWindow } from './ui/timetableWindow.js';
import { fetchAndApplyMapOverride } from './ui/mapOverrideRenderer.js';
import { EventAlertsWindow } from './ui/eventAlertsWidget.js';
import { EquipmentInspectWindow } from './ui/equipmentInspectWindow.js';
import { leavePageReload, leavePageTo, setLeaveGuardActive } from './ui/leaveGuard.js';
import { ItemExplanationOverlay } from './ui/itemExplanation.js';
import { parseInspectCommand } from './ui/equipmentInspectModal.js';
import { LuckyNumberWindow } from './ui/luckyNumberWindow.js';
import { MarriageWindow } from './ui/marriageWindow.js';
import { MarketWindow } from './ui/marketWindow.js';
import { ArenaWindow, savedArenaHome, type ArenaHome, type ArenaRealm } from './ui/arenaWindow.js';
import { setHomeOnlyWindows } from './ui/serverAnswer.js';
import { BugReportWindow, installErrorLog } from './ui/bugReportWindow.js';
import { autoErrorScope, installAutoErrorReports, reportAutoError, setAutoErrorSender, setPreAuthAutoErrorSender } from './autoErrors.js';
import { createWebGLRenderer, handleWebGLContextLost, isWebGLContextLostSuppressed, showWebGLUnavailable } from './webglGuard.js';
import { EscrowWindow } from './ui/escrowWindow.js';
import { VaultPages } from './ui/vaultPages.js';
import { ItemStacks } from './ui/itemStacks.js';
import { setStackCountRule } from './ui/itemWindows.js';
import { JewelBankWindow } from './ui/jewelBankWindow.js';
import { MuunWindow } from './ui/muunWindow.js';
import { PentagramWindow } from './ui/pentagramWindow.js';
import { EventInventoryRummyWindow, GremoryCaseWindow, MatchingWindow, StoreSearchWindow } from './ui/s9ExtraWindows.js';
import { bindPentagramInventory, elementColor, pentagramState } from './game/pentagram.js';
import { syncVipBodyClass, VipWindow, websiteSettingsUrlForSeason } from './ui/vipWindow.js';
import { GiftBoxWindow } from './ui/giftBoxWindow.js';
import { GuildLevelsWindow } from './ui/guildLevelsWindow.js';
import { CommunityWindow } from './ui/communityWindow.js';
import { TopRacesWindow } from './ui/topRacesWindow.js';
import { GiftCodesWindow } from './ui/giftCodesWindow.js';
import { CatchupBanner } from './ui/catchupBanner.js';
import { handleSeasonNineClientState, onRealmFeaturesChange, realmFeatures, realmHasWindow, requestSeasonNineClientState, resetRealmFeatures } from './game/seasonNineClient.js';
import { SeasonPlanWindow } from './ui/seasonPlanWindow.js';
import { DropGuideWindow } from './ui/dropGuideWindow.js';
import { LeftoversWindow } from './ui/leftoversWindow.js';
import { MountChainWindow } from './ui/mountChainWindow.js';
import { RankingWindow } from './ui/rankingWindow.js';
import { AddStatsWindow } from './ui/addStatsWindow.js';
import { TeleportNpcWindow } from './ui/teleportNpcWindow.js';
import { mountLoginNewsPanel, NewsChatHandler } from './ui/newsPanel.js';
import { NewsWindow } from './ui/newsWindow.js';
import { Resets } from './game/resets.js';
import { AccountSafety, text as safetyText } from './game/accountSafety.js';
import { Screenshots } from './ui/screenshot.js';
import { OnboardingWindow } from './ui/onboardingWindow.js';
import { buffName, buffStripOrder, BuffTracker, loadBuffData } from './game/buffs.js';
import { BuffStrip } from './ui/buffStrip.js';
import { MoveWindow } from './ui/moveWindow.js';
import { loadWarps } from './game/warps.js';
import { addWebStyle, deferBackgroundPrepare, prepareDocument, openDocument, setTheme, waitForUrgentUi, type RmlDocument, type RmlModel } from './ui/rml.js';
import { MapNameBanner } from './ui/mapNameBanner.js';
import { GameSounds } from './game/gameSounds.js';
import { Party, facingPlayer } from './game/party.js';
import { PartyList } from './ui/partyList.js';
import { PartyWindow } from './ui/partyWindow.js';
import { DEFAULT_PARTY_VOICE_HOST_CONFIG, PartyVoiceManager, type PartyVoiceHostConfig } from './game/partyVoice.js';
import { PartyOptionsWindow } from './ui/partyOptionsWindow.js';
import { CommandWindow } from './ui/commandWindow.js';
import { ChatCommandWindow } from './ui/chatCommandWindow.js';
import { hideLoadingScreen, loadingScreenProgress, showLoadingScreen } from './ui/loadingScreen.js';
import { setupSocial, decorateLabel, setCustomRankLookup, type Social } from './game/social.js';
import { createCustomRanks, type CustomRanksManager } from './game/customRanks.js';
import { levelAndClass } from './ui/characterLabel.js';
import { confirmInGame, messageInGame } from './ui/confirmDialog.js';
import { confirmOpen } from './ui/gameDialogs.js';
import { chooseInGame } from './ui/mixWindow.js';
import { installExtraNpcWindows, openClientNpcDialog } from './ui/npcWindows.js';
import { NpcBuyBackPanel } from './ui/npcBuyBack.js';
import { EventInventoryPanel } from './ui/eventInventory.js';
import { QuestWindows } from './ui/questWindows.js';
import { setUpEvents, type EventSystem } from './ui/eventWindows.js';
import { setUpInstanceEvents, type InstanceEventSystem } from './ui/instanceEventWindows.js';
import { KanturuGateway } from './ui/kanturuWindow.js';
import { setUpDuelAndGens, type DuelAndGens } from './ui/duelAndGens.js';
import { setUpFieldEvents, type FieldEvents } from './ui/fieldEventWindows.js';
import { RightDockCoordinator, type DockWindowId } from './ui/rightDockCoordinator.js';
import { QuickCommandWindow } from './ui/quickCommandWindow.js';
import { MiniMap } from './ui/miniMap.js';
import { SysMenu, WindowMenu } from './ui/menuWindows.js';
import { isNewSkill, playNewSkillEffect } from './game/newSkills.js';
import { BowType, equippedBowType, inChaosCastle, PlayerActions } from './game/combatLook.js';
import { installTouchControls, LOBBY_STATE_EVENT } from './ui/touchControls.js';
import { installWindowFold } from './ui/windowFold.js';
import { loadAutoLootFilter, MobileHud } from './ui/mobileHud.js';
import { syncBrowserLootFilterToServer } from './ui/savedLootFilterSync.js';
import { countJewels, PowerSaverOverlay, type PowerSaverSnapshot } from './ui/powerSaverOverlay.js';
import { GateWatcher } from './game/gates.js';
import { Trade } from './ui/tradeWindow.js';
import { ChaosMachine } from './ui/mixWindow.js';
import { LuckyItemMachine } from './ui/luckyItemWindow.js';
import { PersonalShop } from './ui/personalShop.js';
import { itemNameText, loadTooltipData } from './game/itemTooltip.js';
import { CashShop, NO_CASH_SHOP_CLASS, itemOfCode } from './ui/cashShop.js';
import { loginMusic } from './audio/index.js';
import { audioSystem } from './audio/audioSystem.js';
import { characterSelectedSound, interfaceClickSound } from './audio/soundEvents.js';
import { CharacterStage, type StageCharacter } from './scenes/characterStage.js';
import { AUTO_PLAY_DATA_LENGTH, decodeAutoPlayConfig, encodeAutoPlayConfig, initialAutoPlayConfig, type AutoPlayConfig } from './game/autoPlayConfig.js';
import { AutoPlaySettingsWindow } from './ui/autoPlayWindows.js';
import { AutoPlayPrefsClient } from './game/autoPlayPrefs.js';
import { maxDurability, repairCost } from './game/itemValue.js';
import { keepNextGradeSparkles } from './render/effects/nextGrade.js';
import { DarkSideDash } from './render/effects/darkSideDash.js';
import { DarkSideGhosts } from './game/darkSideGhosts.js';
import { EffectSystem, WeaponTrails, ownerFromCharacter as effectOwnerOf, playSkillEffect, playSkillHit, playBuffEffect, playChainLightning, playMasterActiveEffect, debuffTint, Buff } from './render/effects/index.js';
import { DarkRaven, helperVariant, setCompanionEffects, setZenCollector } from './game/pets.js';
import { Combat } from './game/combat.js';
import { mayAttack, pickOrder } from './game/attackRules.js';
import { CombatOverlay } from './ui/combatOverlay.js';
import { GroundItems } from './game/groundItems.js';
import { selectNearestDrop, shouldTriggerSpacePickup } from './game/nearestDrop.js';
import { ARROW_RELEASE_DELAY_SECONDS, DeathEffects, ProjectileLayer, arrowKindsForMonster, arrowKindsForWeapons, loadCombatEffectsData } from './game/combatEffects.js';
import { currentSeason, parseSeason, seasonBadge, setSeason, type SeasonKey } from './dataRoot.js';
import { groupBySeason, normalizeBaseServerSeason, realmNote, seasonColumnTexts, type ColumnKey } from './ui/seasonColumns.js';
import { mountRealmBar } from './ui/realmStatusBar.js';
import { RealmServers } from './net/realmServers.js';
import { DEFAULT_SERVER_GROUP_NAME, DEFAULT_SERVER_GROUP_NAME_VI, formatCharacterServerTitle, formatSharedChannelLabel, openServerSelect, type ServerSelectGroup, type ServerSelectWindow } from './ui/serverSelectWindow.js';
import { showConfirm } from './ui/gameDialogs.js';
import { type ServerListEntry, LoginRefusedError, fetchServerList, fetchGameServerAddress, withProbeAbort, login, loginWithTicket, fetchCharacters, enterWorld, createCharacter, deleteCharacter, creatableClasses, lastUnlockFlags, sanitizeCharacterNameInput, validateCharacterName, classDisplayName, classStepFromNumber, thirdClassNumber, CLASSES } from './net/session.js';
import type { WorldData } from './world.js';
import type { TerrainMesh } from './terrain.js';
import type { Character } from './game/characters.js';
import type { EquipmentAppearance } from './game/items.js';
import type { CharacterListEntry } from './net/session.js';
import { Connection, ConnectionError, connectWithRetry } from './net/connection.js';
import { effectiveSeasonSixConnect, hasOpenRealm, homeReturnRealm, movingDataText, realmDiscovery, refreshInitialDiscovery, routeOf, travelFallbackRealm, type RealmDiscovery, type RealmKey } from './net/realmDiscovery.js';
import { read } from './net/packets.js';
import { attemptAfterLoss, clearResumePlan, loadResumePlan, Reconnector, saveResumePlan, type ResumePlan } from './net/reconnect.js';
import { gaveUpLines, LOSS_TEXTS, refusalOf } from './net/connectionLoss.js';
import { ReconnectDialog, type ReconnectStep } from './ui/reconnectDialog.js';
import { LoadingProgress, loadingWord } from './ui/loadingProgress.js';
import { LoadMeter, trackLoad } from './loadProgress.js';
import { devLoginOn } from './devLogin.js';
import { TestModeSpeedController } from './game/testModeSpeed.js';
import { requestLoginTicket, signInWebsite } from './websiteSession.js';
import { HNMO_BUILD_STAMP, HNMO_PROJECT_ID } from './build.js';
import { installWindowKeys, isImeComposing, isPlainKey, isTyping, letterOf } from './game/windowKeys.js';
import { addFullscreenChangeListener } from './ui/fullscreen.js';
import { wheelZoomFactor } from './wheelZoom.js';

// Record the build stamp so it survives bundling/minification and can be read from a
// suspect build (window.__hnmoBuild / the console line). See tools/hnmo/PROTECTION.md.
(globalThis as { __hnmoBuild?: string }).__hnmoBuild = HNMO_BUILD_STAMP;
console.log(`HNMO build ${HNMO_BUILD_STAMP} (project ${HNMO_PROJECT_ID})`);

// The game's name players see (set in the admin panel): wait for /game-name.json before updating title or heading.
void loadGameName();

// The language (English by default): EN and VN buttons, on the login screen and in the top bar.
const languagePickers = [...document.querySelectorAll<HTMLElement>('.language-picker')];
const showLanguage = (language: Language) => {
  for (const picker of languagePickers) {
    for (const button of picker.querySelectorAll<HTMLButtonElement>('button[data-lang]')) button.setAttribute('aria-pressed', String(button.dataset.lang === language));
  }
  const vi = language === 'vi';
  const web = document.getElementById('hnmoStageWebsite');
  if (web) { const label = vi ? 'Trang web HNMO' : 'HNMO website'; web.title = label; web.setAttribute('aria-label', label); }
  const fb = document.getElementById('hnmoStageFacebook');
  if (fb) { const label = vi ? 'HNMO trên Facebook' : 'HNMO on Facebook'; fb.title = label; fb.setAttribute('aria-label', label); }
  const setLabel = (selector: string, en: string, vn: string) => {
    const el = document.querySelector<HTMLElement>(selector);
    if (el) el.textContent = vi ? vn : en;
  };
  setLabel('#websiteLoginButton', 'Log in on the website', 'Đăng nhập trên website');
  setLabel('#loginForm label[for="username"]', 'Account', 'Tài khoản');
  setLabel('#loginForm label[for="password"]', 'Password', 'Mật khẩu');
  setLabel('#loginForm label[for="host"]', 'Connect server', 'Server kết nối');
  setLabel('#loginForm label[for="port"]', 'Port', 'Cổng');
  setLabel('#loginForm button.primary[type="submit"]', 'Connect', 'Kết nối');
};
let activeLanguageConnection: Connection | null = null;
const sendAccountLanguage = (connection: Connection | null | undefined, language: Language) => {
  if (!connection || connection.closed) return;
  try { connection.send('ClientToServer', 'HnmoAccountLanguage', { Language: language }); } catch { /* closing */ }
};
const chooseLanguage = (language: Language, from: HTMLElement) => {
  void setLanguage(language)
    .then(() => { if (activeLanguageConnection) sendAccountLanguage(activeLanguageConnection, language); })
    .catch(() => showLanguage(currentLanguage()));
  if (!from.closest('#loginLanguage')) from.blur(); // the game's keys (I, C, …) go back to the game
};
for (const picker of languagePickers) {
  for (const button of picker.querySelectorAll<HTMLButtonElement>('button[data-lang]')) {
    button.addEventListener('click', () => chooseLanguage(button.dataset.lang ?? 'en', button));
  }
}
onLanguageChange(showLanguage);
showLanguage(savedLanguage());
// The server choice names its worlds in the player's language: it waits for the language (fetchServerMetadata).
const languageReady = initLanguage().catch(() => undefined);

// The map the hero is on: its data and the terrain mesh the pointer is cast against.
export type GameWorld = WorldData & { terrain: TerrainMesh };

/** Public metadata keys served uniformly at /website/data/{s6,s9,arena,classic}. */
export type RealmMetadataKey = 's6' | 's9' | 'arena' | 'classic';

export function parseWorldSeason(value: unknown): RealmMetadataKey {
  if (typeof value !== 'string') return 's6';
  const normalized = value.trim().toLowerCase();
  if (normalized === 's9' || normalized === 'arena' || normalized === 'classic') return normalized;
  return 's6';
}

export function worldSeasonBadge(key: RealmMetadataKey): string {
  if (key === 's9') return 'S9';
  if (key === 'arena') return 'Arena';
  if (key === 'classic') return 'Classic 0.97d';
  return 'S6.3';
}

/** Website data path for a realm's host-configured worlds and servers (S6.3 keeps /website/data alias). */
export function websiteDataUrlForRealm(key: RealmMetadataKey): string {
  return key === 's6' ? '/website/data' : `/website/data/${key}`;
}

// The app's state, also exposed as window.__game for automated tests and debugging.
interface WebsiteServerMeta {
  /** The world's id and its place in the worlds list: servers of one world stand together. */
  worldId?: string;
  worldOrder?: number;
  /** The asset season the world plays ('s6' or 's9'). */
  season?: SeasonKey;
  /** The display realm/season of the world ('s6', 's9', 'arena', 'classic'). */
  worldSeason?: RealmMetadataKey;
  worldLabel?: string;
  /** The host's text for the server choice under the worlds (admin panel, Worlds: "Server choice text"). */
  worldText?: string;
  description?: string;
  vipOnly?: boolean;
  pvpEnabled?: boolean;
  experienceRate?: number;
  dropRate?: number;
  zenRate?: number;
}

/** A game server of either season's connect server. */
interface SeasonServer extends ServerListEntry {
  connect: { host: string; port: number };
  season: SeasonKey;
  /** The start screen's column, when it isn't the season's (the Arena). */
  column?: 'arena';
  meta?: WebsiteServerMeta;
}

export interface GameState {
  world: GameWorld | null;
  worldGroup?: THREE.Group;
  /** The roofs that fade while the hero is inside a building (world.ts, updateIndoorFade). */
  indoorFade?: IndoorFade | null;
  /** The flames and smoke of the map's lamps, torches and bonfires (game/objectFires.ts). */
  objectFires?: ObjectFire[];
  /** The fog, smoke, fire and sparkles of the Season 9 maps' effect markers (game/markerEffects.ts). */
  markerEffects?: MarkerEffects;
  /** The lights on the map's lamps, crystals and machines (game/objectGlows.ts). */
  objectGlows?: ObjectGlows;
  hero: Character | null;
  online: OnlineWorld | null;
  /** The chat log, system log and input box (game/chat.ts). */
  chat?: Chat;
  mapNumber: number | null;
  camera: THREE.PerspectiveCamera;
  inventory?: Inventory;
  itemWindows?: ItemWindows;
  /** HNMO's vault pages above the vault window (ui/vaultPages.ts). */
  vaultPages?: VaultPages;
  /** HNMO's bigger stacks (ui/itemStacks.ts). */
  itemStacks?: ItemStacks;
  stats?: CharacterStats;
  hud?: Hud;
  hotkeys?: ItemHotkeys;
  skills?: SkillList;
  combat?: Combat;
  /** Dark Side's dash state and how many of its copies are drawn (for tests). */
  darkSide?: () => { dash: DarkSideDash | null; ghosts: number; made: number };
  overlay?: CombatOverlay;
  ground?: GroundItems;
  projectiles?: ProjectileLayer;
  deaths?: DeathEffects;
  effects?: EffectSystem;
  weaponTrails?: WeaponTrails;
  autoPlay?: AutoPlay;
  autoPlayBar?: AutoPlayBar;
  autoPlayExtras?: AutoPlayExtras;
  settingsWindow?: AutoPlaySettingsWindow;
  ultimateAutoPlay?: UltimateAutoPlayWindow;
  autoPlaySparkles?: AutoPlaySparkles;
  missions?: MissionsWindow;
  worldBosses?: WorldBossWindow;
  timetable?: TimetableWindow;
  equipmentInspect?: EquipmentInspectWindow;
  luckyNumber?: LuckyNumberWindow;
  marriage?: MarriageWindow;
  market?: MarketWindow;
  /** The HNMO Arena window (ui/arenaWindow.ts). */
  arena?: ArenaWindow;
  /** The bug report window (ui/bugReportWindow.ts). */
  bugReports?: BugReportWindow;
  /** The 3D character stage while the character choice shows (scenes/characterStage.ts). */
  characterStage?: CharacterStage | null;
  /** The server choice's window over the stage while it shows (ui/serverSelectWindow.ts). */
  serverSelect?: ServerSelectWindow<SeasonServer> | null;
  /** The reconnect box while a lost connection is being restored (ui/reconnectDialog.ts, net/reconnect.ts). */
  reconnect?: ReconnectDialog | null;
  escrow?: EscrowWindow;
  jewelBank?: JewelBankWindow;
  muun?: MuunWindow;
  vip?: VipWindow;
  giftBox?: GiftBoxWindow;
  guildLevels?: GuildLevelsWindow;
  customRanks?: CustomRanksManager;
  teleportNpc?: TeleportNpcWindow;
  community?: CommunityWindow;
  topRaces?: TopRacesWindow;
  giftCodes?: GiftCodesWindow;
  catchupCap?: CatchupBanner;
  seasonPlan?: SeasonPlanWindow;
  leftovers?: LeftoversWindow;
  mountChain?: MountChainWindow;
  ranking?: RankingWindow;
  addStats?: AddStatsWindow;
  resets?: Resets;
  accountSafety?: AccountSafety;
  screenshots?: Screenshots;
  onboarding?: OnboardingWindow;
  quests?: QuestWindows;
  buffs?: BuffTracker;
  party?: Party;
  trade?: Trade;
  chaosMachine?: ChaosMachine;
  personalShop?: PersonalShop;
  cashShop?: CashShop;
  miniMap?: MiniMap;
  windowMenu?: WindowMenu;
  sysMenu?: SysMenu;
  mobileHud?: MobileHud;
  powerSaver?: PowerSaverOverlay;
  pingMs?: number | null;
  connection?: Connection;
  cooldowns?: typeof skillCooldowns;
  /** The camera's turn and distance (the mouse and the touch controls change them). */
  view?: { yaw: number; distance: number };
  gates?: GateWatcher;
  partyWindow?: PartyWindow;
  partyOptions?: PartyOptionsWindow;
  commandWindow?: CommandWindow;
  quickCommand?: QuickCommandWindow;
  events?: EventSystem;
  instanceEvents?: InstanceEventSystem;
  social?: Social;
  duelAndGens?: DuelAndGens;
  fieldEvents?: FieldEvents;
  topUpMilestones?: TopUpMilestonesWindow;
  /** The performance report window (HNMO extra). */
  perfReport?: PerfReportWindow;
  /** What tests and the console reach in the dev build and the packaged bundle alike. */
  debug?: GameDebug;
  /** Actions to leave the current world (shared by PC tools/settings and phone menu). */
  switchCharacter?: () => void;
  switchServer?: () => void;
}

export interface GameDebug {
  renderer: THREE.WebGLRenderer;
  scene: THREE.Scene;
  camera: THREE.PerspectiveCamera;
  createPlayerCharacter: typeof createPlayerCharacter;
  createMonsterCharacter: typeof createMonsterCharacter;
  drawItem: typeof drawItem;
  glowMaterialCount: typeof glowMaterialCount;
  Hud: typeof Hud;
  Chat: typeof Chat;
  SkillList: typeof SkillList;
  ItemTooltipView: typeof ItemTooltipView;
  setTheme: typeof setTheme;
  setSeason: typeof setSeason;
  setLanguage: typeof setLanguage;
  loadSkillData: typeof loadSkillData;
  skillTooltipLines: typeof skillTooltipLines;
  hudScale: typeof hudScale;
  /**
   * Runs `count` frames of the game's work back to back (each `dt` seconds of play, drawn unless `draw` is
   * false) and returns the average milliseconds of each part of the frame (the frame loop's parts).
   */
  benchFrames(count: number, options?: { dt?: number; draw?: boolean }): Record<string, number>;
  /** Turns the culling of characters out of view on or off (to compare). */
  setCulling(on: boolean): void;
  /** Per-frame movement recorder for the hero and the 5 nearest monsters (off by default). */
  movementRecorder: MovementRecorder;
  /** Host-only test-mode speed controller (off by default). */
  testSpeed: TestModeSpeedController;
  /** The speech balloons now over characters (ObjectMessage, C1 01), for tests and probes. */
  speechBubbles(): { id: number; name: string; kind: string; lines: string[]; text: string; remainingMs: number }[];
  /** What the last canvas click picked (the game's own pick, monsters before NPCs), for probes: a click that hit nothing has a null id. */
  lastPick: { seq: number; x: number; y: number; id: number | null; kind: string | null; monsterNumber: number | null } | null;
}

declare global {
  interface Window {
    __game: GameState;
    __viewerReady?: boolean;
    __viewer?: {
      readonly missingAssetCount: number;
      readonly missingAssets: readonly MissingAssetEntry[];
    };
  }
}

// What the login form holds (its inputs' names).
interface LoginSettings { relay: string; host: string; port: string; username: string; password: string }

THREE.ColorManagement.enabled = false;

const FOG = { color: new THREE.Color(0x0a0d14), near: 2600, far: 4200 };
const BASE_FOG_NEAR = 2600;
const BASE_FOG_FAR = 4200;
const baseSkyColor = new THREE.Color(0x0a0d14);
const mapWeather = new MapWeatherRenderer();
const CAMERA = { distance: 1250, minDistance: 500, maxDistance: 2600, pitch: 48 * Math.PI / 180, yaw: -45 * Math.PI / 180 };
const LABEL_RANGE_CELLS = 18;
const MAX_FRAME_SECONDS = 0.5; // animations and effects don't jump minutes after a hidden tab
// Walks always catch up with the clock (up to a minute, longer than any walk part): the server walks the character
// in real time, so a slow or hidden page that walked less fell behind it, and its next walk was refused as a speed
// hack (seen in Arena battles with many slow pages; a player switching tabs while walking had it too).
const MAX_WALK_CATCH_UP_SECONDS = 60;
const SETTINGS_KEY = 'hnmo-login';

// The page's elements: all of them are always in index.html.
const $ = <E extends HTMLElement = HTMLElement>(id: string): E => document.getElementById(id) as E;
const ui = {
  canvas: $<HTMLCanvasElement>('view'), status: $('status'), bar: $('bar'), position: $('position'), fps: $('fps'),
  login: $('login'), loginForm: $<HTMLFormElement>('loginForm'), loginError: $('loginError'), characters: $('characters'),
  hud: $('hud'), heroName: $('heroName'), labels: $('labels'),
};


const escapeHtml = (text: unknown): string => String(text).replace(/[&<>"']/g, (c) => `&#${c.charCodeAt(0)};`);

let webglStarted = false;
installErrorLog();
installAutoErrorReports(() => {
  if (!webglStarted || isWebGLContextLostSuppressed()) return false;
  handleWebGLContextLost({ language: currentLanguage });
});
setPreAuthAutoErrorSender((json) => {
  void fetch('/api/auto-error', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: json,
    keepalive: true,
  }).catch(() => undefined);
});
const renderer = createWebGLRenderer(ui.canvas, () => new THREE.WebGLRenderer({ canvas: ui.canvas, antialias: true }));
if (!renderer) {
  reportAutoError('webgl', 'WebGL unavailable', '', 'main.js', 396);
  showWebGLUnavailable(savedLanguage());
} else {
  webglStarted = true;
  startGame(renderer);
}

function startGame(renderer: THREE.WebGLRenderer): void {
// A player in view by name (the chat's name menu).
const playerNamed = (name: string) => [...(state.online?.characters.values() ?? [])].find((c) => c.kind === 'player' && c.name === name) ?? null;
const notNearby = (name: string) => chat.add(`${name} is not nearby.`, 'system');
const chat = new Chat({
  click: () => sounds.click(),
  owner: () => state.online?.hero.name ?? '',
  realm: () => ({ season: playedServer?.column, account: playedAccount }),
  titlePrefix: (name) => state.customRanks?.chatPrefix(name) ?? null,
  nameActions: {
    party: (name) => { const p = playerNamed(name); if (p) state.party?.invite(p); else notNearby(name); },
    trade: (name) => { const p = playerNamed(name); if (p) state.trade?.requestTrade(p.id); else notNearby(name); },
    addFriend: (name) => state.social?.messenger.addFriend(name),
  },
});
setKtx2Renderer(renderer);
renderer.outputColorSpace = THREE.LinearSRGBColorSpace;
renderer.setPixelRatio(Math.min(window.devicePixelRatio, 2)); // then render/quality.ts's applyPixelRatio
const scene = new THREE.Scene();
scene.background = FOG.color;
const camera = new THREE.PerspectiveCamera(35, 1, 10, 9000);
const warmer: Warmer = { renderer, camera, scene };
const root = new THREE.Group(); // game coordinates: x east, y north, z up
root.rotation.x = -Math.PI / 2;
scene.add(root);

const state: GameState = { world: null, hero: null, online: null, mapNumber: null, camera };
state.cooldowns = skillCooldowns;
state.chat = chat;
window.__game = state; // for automated tests and debugging from the console
const mobileBridge = installMobileBridge({
  onNetworkRestored: () => {
    window.dispatchEvent(new Event('online'));
  },
});

// HNMO extra: the performance report (Settings, or Ctrl+Shift+P): what the frames cost on the player's computer.
let settingsWindow: SettingsWindow | null = null;
let gameOptionsWindow: SettingsWindow | null = null;
function syncMapWeather(enabled = gameOptionsWindow?.current.mapWeather ?? mapWeatherOn()): void {
  const q = gameOptionsWindow?.current.quality;
  const lowSpec = q ? (q.reducedEffects || q.renderScale <= 0.65) : false;
  mapWeather.setState({ enabled, mapNumber: state.mapNumber, lowSpec });
  mapWeather.applyToFog(FOG, baseSkyColor, BASE_FOG_NEAR, BASE_FOG_FAR);
}
let heroClassIndex = 0;
const perfRecorder = new PerfRecorder({
  renderer, canvas: ui.canvas,
  scene: () => {
    const counts = { players: 0, monsters: 0, npcs: 0 };
    for (const c of state.online?.characters.values() ?? []) {
      if (c.kind === 'player') counts.players++; else if (c.kind === 'monster') counts.monsters++; else counts.npcs++;
    }
    const fx = state.effects?.counts();
    return {
      map: state.mapNumber, characters: state.online?.characters.size ?? 0, ...counts,
      effects: fx?.effects ?? 0, particles: fx?.particles ?? 0, joints: fx?.joints ?? 0, sprites: fx?.sprites ?? 0,
      labels: ui.labels.childElementCount, chatLines: state.chat?.entries.length ?? 0,
    };
  },
  settings: () => ({ ...(settingsWindow?.current ?? {}), language: currentLanguage() }),
});
const movementRecorder = new MovementRecorder();
const testSpeed = new TestModeSpeedController();
state.debug = {
  renderer, scene, camera, createPlayerCharacter, createMonsterCharacter, drawItem, glowMaterialCount,
  Hud, Chat, SkillList, ItemTooltipView, setTheme, setSeason, setLanguage, loadSkillData, skillTooltipLines, hudScale,
  movementRecorder,
  testSpeed,
  lastPick: null,
  speechBubbles: () => speechBalloons.list(performance.now()).map((b) => {
    const who = b.speaker as Character;
    return { id: who.id, name: who.name, kind: who.kind, lines: b.lines, text: b.text, remainingMs: b.remainingMs };
  }),
  setCulling: (on) => { cullingOn = on; },
  benchFrames: (count, { dt = 1 / 60, draw = true } = {}) => {
    const sums = new Float64Array(FRAME_SECTIONS.length);
    const render = renderer.render.bind(renderer);
    if (!draw) renderer.render = () => undefined;
    try {
      for (let i = 0; i < count; i++) {
        step(dt, perfRecorder);
        perfRecorder.lastSections.forEach((ms, k) => { sums[k] += ms; });
      }
    } finally {
      renderer.render = render;
    }
    const out: Record<string, number> = {};
    FRAME_SECTIONS.forEach((name, k) => { out[name] = Math.round(sums[k] / count * 1000) / 1000; });
    out.total = Math.round(sums.reduce((a, b) => a + b, 0) / count * 1000) / 1000;
    return out;
  },
};
const perfWindow = new PerfReportWindow(perfRecorder, { click: () => sounds.click(), beforeRecord: () => settingsWindow?.close() });
state.perfReport = perfWindow;

const notifyLobbyState = (): void => { window.dispatchEvent(new Event(LOBBY_STATE_EVENT)); };

// The loading line; once something has finished loading (progress 1) it goes away after a few
// seconds, so nothing but the game's own interface stays on screen.
let statusTimer: ReturnType<typeof setTimeout> | undefined;
function setStatus(text: string, progress?: number): void {
  ui.status.textContent = text;
  if (progress !== undefined) ui.bar.style.width = `${Math.round(progress * 100)}%`;
  const box = ui.status.parentElement;
  if (!box) return;
  clearTimeout(statusTimer);
  box.style.transition = 'opacity .6s';
  box.style.opacity = text || progress !== undefined ? '1' : '0'; // nothing to say: no empty bar
  // The touch HUD's toast goes sooner.
  if (progress === 1) {
    statusTimer = setTimeout(() => {
      box.style.opacity = '0';
      notifyLobbyState();
    }, document.body.classList.contains('hnmo-modern-hud') ? 4000 : 6000);
  }
  notifyLobbyState();
}

function resize() {
  const { clientWidth: width, clientHeight: height } = ui.canvas.parentElement!;
  renderer.setSize(width, height, false);
  applyPixelRatio(); // the pixel budget follows the window's size (render/quality.ts)
  camera.aspect = width / height;
  camera.updateProjectionMatrix();
  mapWeather.resize();
}
window.addEventListener('resize', resize);

// The canvas's place on the page, read once per window size: reading it in the frame loop after the
// HUD's writes would make the browser lay the page out again every frame.
let canvasBox: DOMRect | null = null;
function canvasRect(): DOMRect {
  canvasBox ??= ui.canvas.getBoundingClientRect();
  return canvasBox;
}
window.addEventListener('resize', () => { canvasBox = null; });
addFullscreenChangeListener(() => { canvasBox = null; });

const toScene = (x: number, y: number, z: number): THREE.Vector3 => new THREE.Vector3(x, z, -y);

// ---------- world ----------

// Sounds and music (the desktop's PlayBuffer / PlayMp3 rules).
const sounds = new GameSounds();
// The map name banner (CUIMapName): shown on entering each map.
const mapBanner = new MapNameBanner();

async function loadMap(mapNumber: number): Promise<void> {
  if (state.mapNumber === mapNumber) return;
  mapsLoading++;
  try { await loadMapNow(mapNumber); } finally { mapsLoading--; }
}

/** Maps being loaded (LoadingWorld): gates wait for them. */
let mapsLoading = 0;

/** The loading bar's meter while the game world loads after the character choice (ui/loadingProgress.ts). */
let worldMeter: LoadMeter | null = null;

if (typeof document !== 'undefined') {
  void loadVerifiedBrandPack().then((pack) => applyBrandPackToDocument(pack));
}

async function loadMapNow(mapNumber: number): Promise<void> {
  if (state.online || ui.login.hidden) void mapBanner.show(mapNumber, mapName(mapNumber));
  if (state.worldGroup) root.remove(state.worldGroup);
  setStatus(`Loading ${mapName(mapNumber)}…`, 0.05);
  const data = await loadWorldData(mapNumber);
  await fetchAndApplyMapOverride(mapNumber, currentSeason(), data);
  void fetchCustomVisualsSlice(currentSeason());
  const world = await createWorld(data, FOG, (progress) => { setStatus('Loading world objects…', 0.1 + progress * 0.8); worldMeter?.progress(progress); });
  const glowBones = await restingBones(data, glowBoneTypes(mapNumber));
  state.world = { ...data, terrain: world.terrain };
  world.terrain.visible = drawsGround(mapNumber); // a hidden ground is still clicked on
  baseSkyColor.copy(skyColor(mapNumber));
  FOG.color.copy(baseSkyColor);
  state.mapNumber = mapNumber;
  mapWeather.attachTo(root);
  syncMapWeather();
  state.autoPlaySparkles?.dispose();
  state.autoPlaySparkles = new AutoPlaySparkles({
    scene: root,
    heights: data.heights,
    flags: data.flags,
    heroCell: () => state.hero?.cell ?? { x: 0, y: 0 },
    originCell: () => state.autoPlay?.getOrigin() ?? null,
    huntingRange: () => state.autoPlayExtras?.isFeatureAllowed('sparkleGuide') ? 6 : 0,
    autoPlayActive: () => state.autoPlay?.active ?? false,
    enabled: () => Boolean(state.autoPlayExtras?.settings.sparkleGuide && state.autoPlayExtras.isFeatureAllowed('sparkleGuide')),
    goal: () => {
      const extras = state.autoPlayExtras;
      const boss = extras?.settings.bossFocus && extras.isFeatureAllowed('bossFocus')
        ? [...(state.online?.characters.values() ?? [])].find((c) => !c.dead && c.kind === 'monster' && /boss|kundun|selupan|erochim|medusa|hell maine|golden/i.test(c.name))
        : undefined;
      return resolveSparkleGoal({
        autoPlayTarget: state.autoPlay?.getTargetCell(),
        bossCell: boss ? { ...boss.cell } : null,
        questCell: state.onboarding?.getTargetCell(state.mapNumber ?? null),
      });
    },
  });
  state.worldGroup = world.group;
  state.indoorFade = world.indoorFade;
  state.objectFires = objectFires(mapNumber, data.objects, (x, y) => {
    const { r, g, b } = sampleLight(data.light, x, y, new THREE.Color());
    return new THREE.Vector3(r, g, b);
  });
  state.markerEffects = new MarkerEffects(markerEmitters(mapNumber, data.objects));
  state.objectGlows = new ObjectGlows(objectGlows(mapNumber, data.objects, (type) => glowBones.get(type), objectMatrix));
  state.mapNumber = mapNumber;
  root.add(world.group);
}

async function placeHero({ id, name, bodySet, equipment, x, y }: {
  id: number; name: string; bodySet: number; equipment: EquipmentAppearance; x: number; y: number;
}): Promise<void> {
  setStatus('Loading character…', 0.95);
  const hero = await createPlayerCharacter({ id, name, bodySet, equipment, mapNumber: state.mapNumber, hero: true });
  if (state.hero) root.remove(state.hero.group);
  state.hero = hero;
  hero.placeAt(x, y);
  root.add(hero.group);
  ui.heroName.textContent = name;
}

// The first character of each class to come into view loads its models and textures; done while
// walking, that froze the game for a moment. So once the hero stands in the world, the classes'
// bodies are loaded in the background, one at a time between frames (each later one is then cached).
let charactersWarmed = false;
function warmCharacterModels(): void {
  if (charactersWarmed) return;
  charactersWarmed = true;
  const bodySets = [1, 2, 3, 4, 5, 6, 7];
  const next = () => {
    void waitForUrgentUi().then(() => {
      if (!state.connection || state.connection.closed) { charactersWarmed = false; return; }
      const bodySet = bodySets.shift();
      if (bodySet === undefined) return;
      void createPlayerCharacter({ id: -bodySet, name: '', bodySet }).catch(() => undefined).finally(() => {
        const idle = (window as { requestIdleCallback?: (callback: () => void, options?: { timeout: number }) => number }).requestIdleCallback;
        if (idle) idle(next, { timeout: 2000 }); else setTimeout(next, 200);
      });
    });
  };
  setTimeout(next, 1500);
}

// The hero wears what the inventory's equipment slots hold (the desktop client draws its own
// character from CharacterMachine->Equipment): put on again when that changes.
let wornSignature: string | null = null;
let wornEquipment: EquipmentAppearance = {};
/** Keeps the +15 weapons' sparkles ticking (set once the effect system exists). */
let keepSparkles: (() => void) | null = null;

async function wearInventory(character: CharacterListEntry): Promise<void> {
  const equipment: EquipmentAppearance = {};
  EQUIPMENT_OF_SLOT.forEach((name, slot) => {
    const item = state.inventory!.items.get(slot);
    equipment[name] = item ? { group: item.group, number: item.number, glowLevel: item.level, excellent: item.excellent > 0, ancient: item.ancientSet > 0, variant: helperVariant(item.group, item.number, item.excellent) } : null;
  });
  const signature = JSON.stringify(equipment);
  if (signature === wornSignature) return;
  const first = wornSignature === null;
  wornSignature = signature;
  wornEquipment = equipment;
  if (first || !state.hero) return; // the hero already wears what the character list showed
  await dressHero(character.classIndex);
}

/** Draws the hero again in what it wears on this map (in Chaos Castle everybody looks the same). */
async function dressHero(classIndex: number): Promise<void> {
  const old = state.hero;
  if (!old) return;
  const mapNumber = state.mapNumber, equipment = wornEquipment;
  const hero = await createPlayerCharacter({ id: old.id, name: old.name, bodySet: classIndex + 1, equipment, mapNumber, hero: true });
  if (state.hero !== old || state.mapNumber !== mapNumber || wornEquipment !== equipment) { hero.release(); return; } // a later change draws it
  hero.position.copy(old.position);
  hero.cell = { ...old.cell };
  hero.angle = old.angle;
  hero.path = old.path;
  hero.action = old.action;
  root.remove(old.group);
  root.add(hero.group);
  state.hero = hero;
  if (state.online) state.online.hero = hero;
}

// ---------- camera and input ----------

const view = { yaw: CAMERA.yaw, distance: CAMERA.distance, dragging: false, lastX: 0, rightDownX: 0, rightDownY: 0 };
let cameraLocked = cameraLockedOn();
function resetCameraView(): void {
  view.yaw = CAMERA.yaw;
  view.distance = CAMERA.distance;
}
state.view = view;

function updateCamera(): void {
  // Called by the frame loop once the hero (and so the world) is there.
  const { x, y } = state.hero!.position;
  const z = sampleHeight(state.world!.heights, x, y);
  const horizontal = Math.cos(CAMERA.pitch) * view.distance;
  camera.position.copy(toScene(x + Math.sin(view.yaw) * horizontal, y - Math.cos(view.yaw) * horizontal, z + Math.sin(CAMERA.pitch) * view.distance));
  camera.lookAt(toScene(x, y, z + 100));
  // The effects' camera shake (EarthQuake, added to the camera's pitch) and their light on the ground.
  const effects = state.effects;
  if (effects) {
    if (effects.earthQuake !== 0) camera.rotateX(effects.earthQuake * Math.PI / 180);
    setTerrainLights(state.world!.terrain, effects.terrainLights);
  }
}

const raycaster = new THREE.Raycaster();
const pointer = new THREE.Vector2();

function pickCell(event: MouseEvent): { x: number; y: number } | null {
  const rect = canvasRect();
  pointer.set(((event.clientX - rect.left) / rect.width) * 2 - 1, -((event.clientY - rect.top) / rect.height) * 2 + 1);
  raycaster.setFromCamera(pointer, camera);
  const hit = raycaster.intersectObject(state.world!.terrain, false)[0];
  if (!hit) return null;
  const local = root.worldToLocal(hit.point.clone());
  return { x: Math.floor(local.x / TERRAIN_SCALE), y: Math.floor(local.y / TERRAIN_SCALE) };
}

ui.canvas.addEventListener('contextmenu', (event) => event.preventDefault());
// The NPC under the pointer: the nearest one whose drawn body the pointer is on.
const npcBox = new THREE.Box3();
function pickCharacter(event: MouseEvent, kinds: string[]): Character | null {
  if (!state.online) return null;
  const rect = canvasRect();
  let best: { character: Character; distance: number } | null = null;
  for (const character of state.online.characters.values()) {
    if (!kinds.includes(character.kind) || character.dead) continue;
    // Its pick box (the desktop's OBB from BoundingBoxMin/Max). The drawn mesh's own bounds don't do: it is bent on
    // the GPU, so they shrink to a knot at the feet that a click on the body never hits.
    character.pickBounds(npcBox);
    // A box with NaN in it (a broken model matrix) would pass every bounds test below and take every click.
    if (npcBox.isEmpty() || ![npcBox.min.x, npcBox.min.y, npcBox.min.z, npcBox.max.x, npcBox.max.y, npcBox.max.z].every(Number.isFinite)) continue;
    // The screen rectangle around all eight corners of the box (two corners alone miss part of it when the camera turns).
    let left = Infinity, right = -Infinity, upper = Infinity, lower = -Infinity, behind = false;
    for (let corner = 0; corner < 8 && !behind; corner++) {
      const v = new THREE.Vector3(corner & 1 ? npcBox.max.x : npcBox.min.x, corner & 2 ? npcBox.max.y : npcBox.min.y, corner & 4 ? npcBox.max.z : npcBox.min.z).project(camera);
      if (v.z < -1 || v.z > 1) { behind = true; break; } // behind the camera or past the far plane: projects to nonsense
      const x = rect.left + (v.x + 1) / 2 * rect.width, y = rect.top + (1 - v.y) / 2 * rect.height;
      left = Math.min(left, x); right = Math.max(right, x); upper = Math.min(upper, y); lower = Math.max(lower, y);
    }
    if (behind) continue;
    const pad = 8;
    if (event.clientX < left - pad || event.clientX > right + pad || event.clientY < upper - pad || event.clientY > lower + pad) continue;
    const distance = Math.hypot(event.clientX - (left + right) / 2, event.clientY - (upper + lower) / 2);
    if (!best || distance < best.distance) best = { character, distance };
  }
  return best?.character ?? null;
}

// Ctrl attacks any player, Alt nobody on the Gens battle field (CheckAttack); a fight at a player stops when the key is up.
const attackKeys = { ctrl: false, alt: false };
const readAttackKeys = (event: MouseEvent | KeyboardEvent): void => { attackKeys.ctrl = event.ctrlKey; attackKeys.alt = event.altKey; };
window.addEventListener('keydown', readAttackKeys);
window.addEventListener('keyup', readAttackKeys);
window.addEventListener('blur', () => { attackKeys.ctrl = attackKeys.alt = false; });
const inHerosParty = (name: string): boolean => state.party?.members.some((m) => m.name === name) ?? false;
function mayAttackNow(target: Character): boolean {
  const heroId = state.online?.hero.id;
  if (heroId === undefined) return false;
  const guild = state.social?.guild, gens = state.duelAndGens?.gens;
  return mayAttack({
    heroId, map: state.mapNumber ?? null, ...attackKeys, buffs: state.buffs ?? null,
    heroState: (id) => state.online?.heroStates.get(id) ?? 0,
    gens: (id) => (id === null ? gens?.influence : gens?.members.get(id)?.gens) ?? 0,
    guild: (id) => { const player = guild?.players.get(id); return { guildId: player?.guildId ?? null, relationship: player?.relationship ?? 0 }; },
    heroGuildId: guild?.guildId ?? null,
    inParty: inHerosParty,
    guildWar: guild?.war ? { isEnemy: (id) => guild.isWarEnemy(id), soccer: guild.war.type !== 0 } : null,
    duel: state.duelAndGens?.duel ?? null,
    siegeStarted: state.fieldEvents?.siege.battleStarted ?? false,
  }, target);
}

/** The character a cast means: a monster, a player who may be attacked, or anybody for a skill cast at a friend. */
function pickCastTarget(event: MouseEvent): Character | null {
  const skill = state.combat?.skills?.current() ?? null;
  const order = pickOrder(state.hero?.classIndex ?? 0, skill);
  const friendly = order[0] === 'player';
  for (const kind of order) {
    const found = pickCharacter(event, [kind]);
    if (found && (kind === 'monster' || friendly || mayAttackNow(found))) return found;
  }
  return null;
}

// The monster under the mouse shows its name and health bar at the top (CNameWindow); otherwise the target's.
ui.canvas.addEventListener('pointermove', (event) => {
  if (!state.overlay) return;
  state.ground?.hover(event);
  if (state.mobileHud?.active) { state.overlay.showTarget(null); return; }
  const hovered = pickCharacter(event, ['monster']);
  state.overlay.showTarget(hovered ?? state.combat?.target ?? null);
});

function handleCanvasPrimaryDown(event: PointerEvent): void {
  const hero = state.hero;
  if (!hero) return;
  readAttackKeys(event);
  const enemy = pickCharacter(event, ['monster']) ?? pickCharacter(event, ['player']);
  const monster = enemy && (enemy.kind === 'monster' || mayAttackNow(enemy)) ? enemy : null;
  const npc = monster && state.combat ? null : pickCharacter(event, ['npc']);
  const picked = monster && state.combat ? monster : npc ?? monster;
  if (state.debug) state.debug.lastPick = { seq: (state.debug.lastPick?.seq ?? 0) + 1, x: event.clientX, y: event.clientY, id: picked?.id ?? null, kind: picked?.kind ?? null, monsterNumber: picked?.monsterNumber ?? null };
  if (monster && state.combat) { state.combat.attack(monster); return; }
  if (npc) {
    state.combat?.cancel();
    state.online!.talkTo(npc);
    return;
  } // an NPC is only found online
  const drop = state.ground?.pick(event);
  if (drop) { state.combat?.cancel(); state.ground!.pickUp(drop); return; }
  const cell = pickCell(event);
  if (!cell) return;
  state.combat?.cancel();
  state.ground?.cancel();
  if (state.online && testSpeed.effectiveFastClickToMove()) state.online.fastWalkTo(cell);
  else if (state.online) state.online.walkTo(cell);
  else hero.walk(findPath(state.world!.flags, hero.cell, cell));
}

let pendingTouch: { id: number; x: number; y: number; event: PointerEvent; moved: boolean; multi: boolean; heldWalk: boolean; holdTimer: number | null } | null = null;
const clearPendingTouchHold = () => {
  if (pendingTouch?.holdTimer !== null && pendingTouch?.holdTimer !== undefined) {
    window.clearTimeout(pendingTouch.holdTimer);
    pendingTouch.holdTimer = null;
  }
};

ui.canvas.addEventListener('pointerdown', (event) => {
  const hero = state.hero;
  if (!hero) return;
  if (event.button === 2) { view.dragging = true; view.lastX = event.clientX; view.rightDownX = event.clientX; view.rightDownY = event.clientY; return; }
  if (event.pointerType === 'touch') {
    if (pendingTouch && pendingTouch.id !== event.pointerId) {
      pendingTouch.multi = true;
      clearPendingTouchHold();
      return;
    }
    if (!event.isPrimary) return;
    clearPendingTouchHold();
    const entry: NonNullable<typeof pendingTouch> = {
      id: event.pointerId,
      x: event.clientX,
      y: event.clientY,
      event,
      moved: false,
      multi: false,
      heldWalk: false,
      holdTimer: window.setTimeout(() => {
        if (pendingTouch !== entry || entry.moved || entry.multi) return;
        entry.holdTimer = null;
        // Holding a finger on the ground keeps walking; NPCs/monsters/drops wait for tap release.
        const enemy = pickCharacter(entry.event, ['monster']) ?? pickCharacter(entry.event, ['player']);
        const npc = enemy && state.combat ? null : pickCharacter(entry.event, ['npc']);
        const drop = state.ground?.pick(entry.event);
        if (!enemy && !npc && !drop) {
          entry.heldWalk = true;
          handleCanvasPrimaryDown(entry.event);
        }
      }, 220),
    };
    pendingTouch = entry;
    return;
  }
  handleCanvasPrimaryDown(event);
});
window.addEventListener('pointermove', (event) => {
  if (event.pointerType !== 'touch' || !pendingTouch || event.pointerId !== pendingTouch.id) return;
  if (Math.hypot(event.clientX - pendingTouch.x, event.clientY - pendingTouch.y) > 10) {
    pendingTouch.moved = true;
    clearPendingTouchHold();
  }
});
window.addEventListener('pointercancel', (event) => {
  if (event.pointerType !== 'touch' || !pendingTouch || event.pointerId !== pendingTouch.id) return;
  clearPendingTouchHold();
  pendingTouch = null;
});
window.addEventListener('pointerup', (event) => {
  if (event.pointerType === 'touch' && pendingTouch && event.pointerId === pendingTouch.id) {
    const entry = pendingTouch;
    clearPendingTouchHold();
    pendingTouch = null;
    if (!entry.moved && !entry.multi && !entry.heldWalk) {
      handleCanvasPrimaryDown(entry.event);
    }
    return;
  }
  // A right click that didn't turn the camera casts the current skill (the desktop's right mouse
  // button): at the monster under the mouse, else at the ground there (area skills, buffs on the hero).
  if (event.button === 2 && view.dragging && state.combat && state.online && event.target === ui.canvas
    && Math.hypot(event.clientX - view.rightDownX, event.clientY - view.rightDownY) < 6) {
    // A command armed in the command window takes the right click (RunCommand).
    if (state.commandWindow?.rightClick(event)) { view.dragging = false; return; }
    readAttackKeys(event);
    const target = pickCastTarget(event);
    // Alt + Right-click on a player (outside Chaos Castle) opens Quick Command without casting.
    const player = target?.kind === 'monster' ? null : pickCharacter(event, ['player']);
    if (event.altKey && player && eventOfMap(state.mapNumber ?? null) !== 'chaosCastle') {
      if (state.quickCommand) void state.quickCommand.open(player, event.clientX, event.clientY);
      else void state.equipmentInspect?.inspect(player.name);
      view.dragging = false;
      return;
    }
    state.combat.cast(target, target ? { ...target.cell } : pickCell(event));
    // A right click on a player puts the name in the chat's whisper box (UpdateWhisperTargetFromRightClick; not in Chaos Castle).
    if (player && eventOfMap(state.mapNumber ?? null) !== 'chaosCastle') {
      chat.setWhisperTarget(player.name);
    }
  }
  view.dragging = false;
});
window.addEventListener('pointermove', (event) => {
  if (!view.dragging || cameraLocked) return;
  const dx = event.clientX - view.lastX;
  if (Number.isFinite(dx)) view.yaw -= dx * 0.006;
  view.lastX = event.clientX;
});
ui.canvas.addEventListener('wheel', (event) => {
  event.preventDefault();
  const factor = wheelZoomFactor({ deltaY: event.deltaY, deltaMode: event.deltaMode, ctrlKey: event.ctrlKey, pageHeight: window.innerHeight });
  if (factor === 1 || !Number.isFinite(factor)) return;
  view.distance = THREE.MathUtils.clamp(view.distance * factor, CAMERA.minDistance, CAMERA.maxDistance);
}, { passive: false });
// Prevent Safari macOS trackpad pinch-to-zoom from zooming the entire page over the game canvas.
let lastGestureScale = 1;
ui.canvas.addEventListener('gesturestart', (event) => {
  event.preventDefault();
  const scale = (event as Event & { scale?: number }).scale;
  lastGestureScale = typeof scale === 'number' && scale > 0 ? scale : 1;
});
ui.canvas.addEventListener('gesturechange', (event) => {
  event.preventDefault();
  const scale = (event as Event & { scale?: number }).scale;
  if (typeof scale === 'number' && Number.isFinite(scale) && scale > 0 && lastGestureScale > 0) {
    view.distance = THREE.MathUtils.clamp(view.distance * (lastGestureScale / scale), CAMERA.minDistance, CAMERA.maxDistance);
    lastGestureScale = scale;
  }
});
let lockedTarget: Character | null = null;
let stickVector = { nx: 0, ny: 0 };
let lastStickWalk = 0;
let lastMobileHudUpdate = 0;

function pickNearestMonster(maxCells = 9): Character | null {
  const online = state.online;
  if (!online) return null;
  if (lockedTarget && !lockedTarget.dead && online.characters.get(lockedTarget.id) === lockedTarget) {
    const d = Math.max(Math.abs(lockedTarget.cell.x - online.hero.cell.x), Math.abs(lockedTarget.cell.y - online.hero.cell.y));
    if (d <= maxCells) return lockedTarget;
  }
  const hero = online.hero.cell;
  let best: Character | null = null, distance = maxCells;
  for (const c of online.characters.values()) {
    if (c.kind !== 'monster' || c.dead) continue;
    const d = Math.max(Math.abs(c.cell.x - hero.x), Math.abs(c.cell.y - hero.y));
    if (d < distance) { best = c; distance = d; }
  }
  return best;
}

function stepThumbstickWalk(): void {
  if (!state.online || !state.hero || (stickVector.nx === 0 && stickVector.ny === 0)) return;
  const now = performance.now();
  if (now - lastStickWalk < 160) return;
  lastStickWalk = now;
  const mag = Math.hypot(stickVector.nx, stickVector.ny);
  if (mag < 0.15) return;
  const hx = state.hero.position.x, hy = state.hero.position.y;
  const hz = sampleHeight(state.world!.heights, hx, hy);
  const cos = Math.cos(view.yaw), sin = Math.sin(view.yaw);
  // Camera looks from (+sin*H, -cos*H) toward hero, so screen-up = (-sin, +cos) and screen-right = (+cos, +sin).
  const dirX = (-sin * (-stickVector.ny) + cos * stickVector.nx) / mag;
  const dirY = (cos * (-stickVector.ny) + sin * stickVector.nx) / mag;
  const stepCells = Math.max(2, Math.min(5, Math.round(mag * 5)));
  const tx = Math.max(0, Math.min(255, state.hero.cell.x + Math.round(dirX * stepCells)));
  const ty = Math.max(0, Math.min(255, state.hero.cell.y + Math.round(dirY * stepCells)));
  void hz;
  if (tx !== state.hero.cell.x || ty !== state.hero.cell.y) {
    state.combat?.cancel();
    state.ground?.cancel();
    state.online.walkTo({ x: tx, y: ty });
  }
}

// Phones and tablets (HNMO extra): long press casts, two fingers zoom and turn, buttons for the keys.
(installTouchControls as (a: Parameters<typeof installTouchControls>[0] & { onShow?: () => void }) => HTMLElement)({
  canvas: ui.canvas,
  zoom: (factor) => { view.distance = THREE.MathUtils.clamp(view.distance * factor, CAMERA.minDistance, CAMERA.maxDistance); },
  rotate: (dx) => { if (!cameraLocked) view.yaw -= dx * 0.006; },
  onShow: () => { state.mobileHud?.setTouchDetected(true); },
  cast: (x, y) => {
    if (!state.combat || !state.online) return;
    const at = new MouseEvent('pointermove', { clientX: x, clientY: y });
    const target = pickCastTarget(at);
    state.combat.cast(target, target ? { ...target.cell } : pickCell(at));
  },
  // The locked target or nearest live monster within 8 cells: the current skill at it, else a plain attack.
  fight: () => {
    const online = state.online, combat = state.combat;
    if (!online || !combat) return false;
    const best = pickNearestMonster(9);
    if (!best) { chat.add('No monster nearby.', 'system'); return false; }
    if (!combat.cast(best, { ...best.cell })) combat.attack(best);
    return true;
  },
});

// ---------- name labels ----------

// As the desktop's name window (CNameWindow::RefreshNameTags): only the player or NPC under the pointer
// has its name over its head (not in Chaos Castle); the pointer is looked at once a frame.
const labelElements = new Map<Character, HTMLSpanElement>();
let labelPointer: MouseEvent | null = null;
let alwaysShowNames = false;
let altPressedAlone = false;
ui.canvas.addEventListener('pointermove', (event) => { labelPointer = event; }, { passive: true });
ui.canvas.addEventListener('pointerleave', () => { labelPointer = null; });
window.addEventListener('keydown', (event) => {
  if (isTyping(event)) return;
  if (event.key === 'Home' && !event.repeat && !event.ctrlKey && !event.metaKey && !event.altKey) {
    event.preventDefault();
    resetCameraView();
    return;
  }
  if (event.key === 'Alt' && !event.repeat && !event.ctrlKey && !event.metaKey && !event.shiftKey) {
    altPressedAlone = true;
  } else if (event.key !== 'Alt') {
    altPressedAlone = false;
  }
});
window.addEventListener('keyup', (event) => {
  if (isTyping(event)) return;
  if (event.key === 'Alt' && altPressedAlone) {
    altPressedAlone = false;
    alwaysShowNames = !alwaysShowNames;
    event.preventDefault();
  }
});
window.addEventListener('blur', () => { altPressedAlone = false; });

const labelsShown = new Set<Character>();
const speechBalloons = new SpeechBalloons<Character>();
function showSpeechBalloon(speaker: Character | null, message: string): void {
  speechBalloons.show(speaker, message, performance.now());
  if (state.online && state.hero && state.world) updateLabels();
}
function updateLabels(): void {
  const visible = labelsShown;
  visible.clear();
  const hero = state.hero, world = state.world;
  const now = performance.now();
  speechBalloons.prune(now);
  const chaosCastle = eventOfMap(state.mapNumber ?? null) === 'chaosCastle';
  const pointed = labelPointer && !chaosCastle ? pickCharacter(labelPointer, ['npc']) : null;
  if (state.online && hero && world) {
    const rect = canvasRect();
    const hideOtherPlayers = performanceFlags().hideOtherPlayers;
    const candidates: Character[] = [...state.online.characters.values()];
    if (speechBalloons.has(hero)) candidates.push(hero);
    for (const character of candidates) {
      if (hideOtherPlayers && character.kind === 'player' && character !== hero) continue;
      const balloon = speechBalloons.get(character);
      // A pointed player's name box (with its Gens mark and guild line) is the Gens marks' (ui/gensWindow.ts).
      const showByAlt = alwaysShowNames && !chaosCastle;
      if (!balloon && !showByAlt && (character !== pointed || character.kind === 'player') && character.kind !== 'kalimaGate') continue; // a Kalima gate keeps its name box
      const dx = character.cell.x - hero.cell.x, dy = character.cell.y - hero.cell.y;
      if (Math.hypot(dx, dy) > LABEL_RANGE_CELLS) continue;
      const point = toScene(character.position.x, character.position.y, sampleHeight(world.heights, character.position.x, character.position.y) + 220).project(camera);
      if (point.z > 1) continue;
      let element = labelElements.get(character);
      if (!element) {
        element = document.createElement('span');
        element.className = `label ${character.kind}`;
        element.textContent = character.name;
        ui.labels.append(element);
        labelElements.set(character, element);
      }
      decorateLabel(character, element);
      if (balloon) {
        let speech = element.querySelector('.label-speech') as HTMLSpanElement | null;
        if (!speech) {
          speech = document.createElement('span');
          speech.className = 'label-speech';
          element.prepend(speech);
        }
        speech.textContent = balloon.lines.join('\n');
      } else {
        element.querySelector('.label-speech')?.remove();
      }
      element.style.transform = `translate(${(point.x + 1) / 2 * rect.width}px, ${(1 - point.y) / 2 * rect.height}px) translate(-50%, -100%)`;
      visible.add(character);
    }
  }
  for (const [character, element] of labelElements) {
    if (visible.has(character)) continue;
    element.remove();
    labelElements.delete(character);
  }
}

// ---------- frame loop ----------

// Characters out of the camera's view are not posed or drawn (Character.culled): the view of the last
// frame, in the map's coordinates, against a sphere around each one (wide enough for wings, mounts and
// big monsters; a scaled monster's grows with it).
const cullFrustum = new THREE.Frustum();
const cullMatrix = new THREE.Matrix4();
const cullSphere = new THREE.Sphere();
const CULL_RADIUS = 450;
let cullingOn = true;
function cullCharacters(online: OnlineWorld): void {
  const perf = performanceFlags();
  cullMatrix.multiplyMatrices(camera.projectionMatrix, camera.matrixWorldInverse).multiply(root.matrixWorld);
  cullFrustum.setFromProjectionMatrix(cullMatrix);
  for (const character of online.characters.values()) {
    if (perf.hideOtherPlayers && character.kind === 'player') {
      character.culled = true;
      for (const companion of character.companions) companion.group.visible = false;
      continue;
    }
    const group = character.group;
    if (group.parent !== root || !cullingOn) { character.culled = false; continue; }
    cullSphere.center.copy(group.position);
    cullSphere.center.z += 120 * group.scale.z;
    cullSphere.radius = CULL_RADIUS * Math.max(1, group.scale.x);
    character.culled = !cullFrustum.intersectsSphere(cullSphere);
  }
}

let last = performance.now();
let frames = 0, fpsTime = 0, currentFps = 0;
/** The walk time the last frame's cap left out (see frame()): the movement recorder counts it, or a long frame's walk looks like a jump. */
let lastWalkCatchUp = 0;
const BACKGROUND_FRAME_MS = 200; // 5 FPS cap when tab is hidden

document.addEventListener('visibilitychange', () => {
  if (!document.hidden) last = performance.now();
});

function frame(now: number): void {
  if (document.hidden && now - last < BACKGROUND_FRAME_MS) { requestAnimationFrame(frame); return; }
  if (!frameDue(now)) { requestAnimationFrame(frame); return; } // the settings' FPS limit
  const elapsedRaw = (now - last) / 1000;
  const elapsed = Number.isFinite(elapsedRaw) && elapsedRaw > 0 ? elapsedRaw : 0;
  const rawDt = Math.min(elapsed, MAX_FRAME_SECONDS);
  last = now;
  const dt = testSpeed.scaleDelta(rawDt);
  // The time the frame cap left out: the walks still move on by it.
  const rawWalkCatchUp = Math.max(0, Math.min(elapsed, MAX_WALK_CATCH_UP_SECONDS) - rawDt);
  const walkCatchUp = testSpeed.scaleDelta(rawWalkCatchUp);
  lastWalkCatchUp = walkCatchUp;
  if (walkCatchUp > 0 && state.hero && state.world) {
    state.hero.advance(walkCatchUp, state.world);
    for (const character of state.online?.characters.values() ?? []) character.advance(walkCatchUp, state.world);
  }
  frames++; fpsTime += rawDt;
  if (fpsTime >= 1) { currentFps = Math.round(frames / fpsTime); ui.fps.textContent = `${currentFps} fps`; frames = 0; fpsTime = 0; }
  // The performance report measures the frame's parts while it records (game/perfRecorder.ts).
  const rec = perfRecorder.recording ? perfRecorder : null;
  step(dt, rec, rawDt, now);
  if (rec) rec.endFrame(now);
  requestAnimationFrame(frame);
}

function powerSaverSnapshot(): PowerSaverSnapshot {
  const s = state.stats;
  const nextExp = Math.max(1, s?.nextExperience ?? 1);
  const expPercent = s ? Math.max(0, Math.min(100, (s.experience / nextExp) * 100)) : 0;
  return {
    realmKey: currentSeason(),
    locale: currentLanguage() === 'vi' ? 'vi' : 'en',
    autoPlayActive: state.autoPlay?.active ?? false,
    heroDead: state.hero?.dead ?? false,
    level: s?.level ?? 1,
    expPercent,
    zen: state.inventory?.money ?? 0,
    jewels: state.inventory ? countJewels(state.inventory.items.values()) : 0,
    freeBagCells: state.inventory ? state.inventory.countFreeBagCells() : 1,
  };
}

/** One frame's work: the world moves on by `dt` seconds and is drawn. The interface keeps the real time (`uiDt`) while a test speed runs. */
function step(dt: number, rec: PerfRecorder | null, uiDt = dt, now = performance.now()): void {
  rec?.beginFrame();
  if (state.hero) {
    state.hero.update(dt, state.world!);
    if (state.online) cullCharacters(state.online);
    state.online?.update(dt);
    if (movementRecorder.enabled) movementRecorder.recordFrame(dt, state.hero, state.online?.characters.values(), { now: performance.now(), walkCatchUp: lastWalkCatchUp, map: state.mapNumber, teleports: state.online?.teleports ?? 0 });
    rec?.lap('characters');
    state.combat?.update();
    if (state.ground && state.world) state.ground.update(state.world);
    rec?.lap('combat');
    state.deaths?.update(dt);
    state.projectiles?.update(dt);
    state.effects?.update(dt);
    const wHeight = (x: number, y: number) => (state.world ? sampleHeight(state.world.heights, x, y) : 0);
    mapWeather.update(uiDt, {
      heroPosition: state.hero ? { x: state.hero.position.x, y: state.hero.position.y, z: wHeight(state.hero.position.x, state.hero.position.y) } : null,
      heightAt: wHeight,
      cameraQuaternion: camera.quaternion,
    });
    keepSparkles?.();
    rec?.lap('effects');
    state.autoPlay?.update();
    mapBanner.update(uiDt);
    if (state.online && state.hero && state.world) {
      const hero = state.hero, world = state.world;
      const index = hero.cell.y * TERRAIN_SIZE + hero.cell.x;
      if (state.indoorFade) updateIndoorFade(state.indoorFade, world.mapping.layer1[index] ?? 0, uiDt);
      // The keys the walk loops over (one less for a locked walk), so the footsteps keep time with the feet.
      const numKeys = hero.model.skeleton.actions[hero.action] ? loopKeyCount(hero.model.skeleton, hero.action) : 0;
      sounds.frame(state.mapNumber, hero, world.mapping.layer1[index] ?? 0, (world.flags[index] & TerrainFlag.SAFEZONE) !== 0, numKeys);
    }
    state.autoPlayExtras?.update();
    state.ultimateAutoPlay?.refresh();
    state.settingsWindow?.refreshStats();
    state.autoPlaySparkles?.update();
    if (state.autoPlayBar && state.hero && state.mapNumber !== null) state.autoPlayBar.set(mapName(state.mapNumber), state.hero.cell, state.autoPlay?.active ?? false);
    state.overlay?.update(uiDt);
    state.miniMap?.update();
    state.gates?.update();
    state.hud?.updateCooldowns();
    stepThumbstickWalk();
    if (state.mobileHud && performance.now() - lastMobileHudUpdate >= 110) {
      lastMobileHudUpdate = performance.now();
      const s = state.stats;
      const hero = state.hero;
      const world = state.world;
      const pid = state.connection?.playerId ?? 0;
      const inSafe = !!(world && ((world.flags[hero.cell.y * TERRAIN_SIZE + hero.cell.x] & TerrainFlag.SAFEZONE) !== 0));
      const nextExp = Math.max(1, s?.nextExperience ?? 1);
      const expRatio = s ? Math.max(0, Math.min(1, s.experience / nextExp)) : 0;
      const activeBuffs = buffStripOrder([...(state.buffs?.of(pid) ?? [])]).slice(0, 6).map((b) => ({
        buff: b,
        label: buffName(b, currentLanguage()) ?? `B${b}`,
        secondsLeft: state.buffs?.secondsLeft(b) ?? 0,
      }));
      const partyDots = (state.party?.members ?? []).flatMap((member) => {
        const ch = [...(state.online?.characters.values() ?? [])].find((c) => c.kind === 'player' && c.name === member.name);
        return ch ? [{ name: member.name, cell: { ...ch.cell } }] : [];
      });
      // The modern HUD's skill page (1/2): keys 1-5 or 6-0 on the five skill buttons.
      const page2 = state.mobileHud.skillPageIndex === 1;
      const skillHotkeys = [0, 1, 2, 3, 4].map((slot) => {
        const pageKey = page2 ? (slot + 6) % 10 : slot + 1;
        const hk = page2 ? (state.skills && state.skills.hotkeys[pageKey] !== -1 ? pageKey : -1) : (state.skills?.slotHotkey(slot, false) ?? -1);
        const idx = hk >= 0 ? (state.skills?.hotkeys[hk] ?? -1) : -1;
        const skill = idx >= 0 ? (state.skills?.skillAt(idx) ?? 0) : 0;
        return {
          hotkey: hk >= 0 ? String(hk) : String(slot + 1),
          selected: idx >= 0 && idx === state.skills?.current,
          cooldown: skill > 0 ? skillCooldowns.fraction(skill) : 0,
          usable: skill > 0 && (!s || skillRequirementsMet(skill, s, heroClassIndex)),
          skillId: skill,
          cooldownRemainingSec: skill > 0 ? skillCooldowns.remaining(skill) / 1000 : 0,
        };
      });
      const potionCounts = [0, 1, 2, 3].map((slot) => (state.inventory && state.hotkeys ? state.hotkeys.count(slot, state.inventory.items) : 0));
      const potionItems = [0, 1, 2, 3].map((slot) => {
        const bagSlot = state.inventory && state.hotkeys ? state.hotkeys.slotOf(slot, state.inventory.items) : null;
        return bagSlot !== null ? (state.inventory!.items.get(bagSlot) ?? null) : null;
      });
      const ob = state.onboarding?.current;
      const obStep = ob?.status === 'active' && ob.current ? ob.steps.find((st) => st.id === ob.current!.id) : null;
      const viHud = currentLanguage() === 'vi';
      const questSummary = obStep && ob?.current
        ? {
            title: (viHud ? obStep.titleVi : obStep.titleEn) || obStep.titleEn,
            detail: ob.current.target > 1
              ? `${ob.current.value}/${ob.current.target}`
              : ((viHud ? obStep.hintVi : obStep.hintEn) || obStep.hintEn),
          }
        : null;
      const cfg = gameOptionsWindow?.current;
      state.mobileHud.update({
        heroName: hero.name,
        className: CLASSES[heroClassIndex] ?? '',
        classIndex: heroClassIndex,
        level: s?.level ?? 1,
        resets: s?.resets ?? 0,
        safeZone: inSafe,
        fps: currentFps,
        batterySaver: cfg ? isBatterySaver(cfg.quality) : false,
        wakeLock: cfg?.wakeLock ?? false,
        hideOtherPlayers: cfg?.quality.hideOtherPlayers ?? false,
        autoPlayActive: state.autoPlay?.active ?? false,
        hp: s?.life ?? 0,
        maxHp: s?.maxLife ?? 1,
        sd: s?.shield ?? 0,
        maxSd: s?.maxShield ?? 1,
        mp: s?.mana ?? 0,
        maxMp: s?.maxMana ?? 1,
        ag: s?.ability ?? 0,
        maxAg: s?.maxAbility ?? 1,
        expFraction: expRatio,
        expPercentText: `${(expRatio * 100).toFixed(2)}%`,
        mapNumber: state.mapNumber,
        mapName: state.mapNumber !== null ? mapName(state.mapNumber) : '',
        cell: { ...hero.cell },
        buffs: activeBuffs,
        partyDots,
        targetName: lockedTarget && !lockedTarget.dead ? lockedTarget.name : null,
        targetHealth: lockedTarget && !lockedTarget.dead ? lockedTarget.healthStatus : null,
        targetIsBoss: !!(lockedTarget && !lockedTarget.dead && /\b(boss|kundun|selupan|medusa|erochim|balgass|nightmare|maya|gorgon|hydra|zaikan|phoenix|hell\s*maine|red\s*dragon|golden\s+dragon|golden\s+tantallos|golden\s+wheel)\b/i.test(lockedTarget.name)),
        muted: sounds.audio.getSettings().muted,
        quest: questSummary,
        zen: state.inventory?.money,
        pingMs: state.pingMs,
        skillHotkeys,
        potionCounts,
        potionItems,
      });
      state.powerSaver?.update(powerSaverSnapshot());
    }
    const position = `${state.hero.cell.x}, ${state.hero.cell.y}`;
    if (position !== shownPosition) { ui.position.textContent = position; shownPosition = position; }
    rec?.lap('interface');
    updateCamera();
    updateLabels();
    rec?.lap('camera');
  } else {
    characterStage?.update(uiDt);
  }
  if (!state.powerSaver || state.powerSaver.shouldRender(now)) {
    renderer.render(scene, camera);
    rec?.lap('render');
  }
}
let shownPosition = '';
/** The character named in screenshots' captions. */
let screenshotHero = '';

// ---------- login screens ----------

function loadSettings(): Record<string, unknown> {
  try { return JSON.parse(localStorage.getItem(SETTINGS_KEY) ?? 'null') ?? {}; } catch { return {}; }
}

function saveSettings(settings: Record<string, string>): void {
  try { localStorage.setItem(SETTINGS_KEY, JSON.stringify(settings)); } catch { /* private window */ }
}

function showError(error: unknown): void {
  worldMeter?.dispose();
  worldMeter = null;
  hideLoadingScreen();
  setStatus('');
  // A lost connection is said in plain words; its technical text is in the console.
  ui.loginError.textContent = error instanceof ConnectionError ? LOSS_TEXTS.unreachable : error instanceof Error ? error.message : String(error);
  ui.loginError.hidden = false;
}

function chooseFrom<T>(container: HTMLElement, items: T[], describe: (item: T) => string): Promise<T> {
  container.replaceChildren();
  container.hidden = false;
  return new Promise<T>((resolve) => {
    for (const item of items) {
      const button = document.createElement('button');
      button.type = 'button';
      button.className = 'choice';
      button.innerHTML = describe(item);
      button.addEventListener('click', () => resolve(item), { once: true });
      container.append(button);
    }
  });
}


/** The character a lost connection comes back to, picked without showing the choice (once). */
let resumeCharacter: string | null = null;

/** A random valid name: 4 to 10 letters and digits. */
function randomCharacterName(): string {
  const starts = ['Kal', 'Ver', 'Mor', 'Ael', 'Dra', 'Zen', 'Lor', 'Tar', 'Ny', 'Rho', 'Sel', 'Vex', 'Ori', 'Bra', 'Fen'];
  const ends = ['dor', 'ion', 'ara', 'ix', 'en', 'is', 'ok', 'yn', 'eth', 'us', 'ia', 'ar'];
  const pick = <T>(list: readonly T[]) => list[Math.floor(Math.random() * list.length)];
  let name = pick(starts) + pick(ends);
  if (Math.random() < 0.5) name += String(Math.floor(Math.random() * 90) + 10);
  return name.slice(0, 10).padEnd(4, '7');
}

/** Four skills each class is known for, shown under the class picker. */
const CLASS_SIGNATURE_SKILLS: readonly (readonly string[])[] = [
  ['Meteorite', 'Evil Spirit', 'Hellfire', 'Ice Storm'],
  ['Twisting Slash', 'Death Stab', 'Rageful Blow', 'Swell Life'],
  ['Triple Shot', 'Heal', 'Greater Damage', 'Ice Arrow'],
  ['Power Slash', 'Fire Slash', 'Flame Strike', 'Gigantic Storm'],
  ['Fire Burst', 'Earthshake', 'Fire Scream', 'Critical Damage'],
  ['Chain Lightning', 'Drain Life', 'Sleep', 'Red Storm'],
  ['Dragon Roar', 'Chain Drive', 'Dark Side', 'Phoenix Shot'],
];
const NEW_CHARACTER = { create: true } as const;
const MAX_CHARACTERS = 5;

// The character list, with a form to create one (the client's CharacterScene).
// The server sends the list once; a created character is added from the server's answer,
// as the client's CharacterScene does.
async function chooseCharacter(connection: Connection): Promise<CharacterListEntry> {
  const characters = await fetchCharacters(connection);
  const back = resumeCharacter ? characters.find((c) => c.name === resumeCharacter) : undefined;
  resumeCharacter = null;
  // Nothing to choose: a stage that is up goes before the world loads.
  if (back) { releaseStage(); return back; }
  // Coming back after a lost connection to a character that isn't there any more: the list, as usual.
  if (resuming) endResume();
  // The 3D stage (the desktop's CharacterScene) behind the list; the list's buttons stay the way in.
  // Always the stage of now (characterStage): a Retry after a failed load puts a new one in its place.
  openCharacterStage(characters);
  let lastCreatedSlot: number | null = null;
  try {
    for (;;) {
      const choices: (CharacterListEntry | typeof NEW_CHARACTER)[] = characters.length < MAX_CHARACTERS ? [...characters, NEW_CHARACTER] : characters;
      const picked = chooseFrom(ui.characters, choices, (c) => ('create' in c ? '+ Create a character <small>Dark Wizard, Dark Knight, Fairy Elf, …</small>' : `${escapeHtml(c.name)} <small>${levelAndClass(c.level, classDisplayName(c.classNumber, c.classIndex, currentLanguage()))}</small>`));
      // The buttons know their characters' places: a pick on the stage marks one, a double click or Enter presses it.
      ui.characters.querySelectorAll<HTMLButtonElement>('button.choice').forEach((button, index) => {
        const choice = choices[index];
        if (choice && !('create' in choice)) {
          button.dataset.slot = String(choice.slot);
          button.dataset.name = choice.name;
          button.addEventListener('mouseenter', () => characterStage?.selectByName(choice.name));
        } else if (choice) {
          button.dataset.create = '1';
        }
      });
      document.body.classList.remove('stage-dialog');
      notifyLobbyState();
      // Delete (char_sel_main's btn_delete): for the picked character, after a yes/no and the account's code.
      let deleteRequested: (name: string) => void = () => {};
      const deleting = new Promise<{ delete: string }>((resolve) => { deleteRequested = (name) => resolve({ delete: name }); });
      const deleteRow = document.createElement('div');
      deleteRow.className = 'buttons character-actions';
      const connectButton = document.createElement('button');
      connectButton.type = 'button';
      connectButton.id = 'connectCharacter';
      connectButton.className = 'primary';
      connectButton.textContent = currentLanguage() === 'vi' ? 'Vào game' : 'Connect';
      connectButton.addEventListener('click', () => {
        ui.characters.querySelector<HTMLButtonElement>('button.choice.selected')?.click();
      });
      const deleteButton = document.createElement('button');
      deleteButton.type = 'button';
      deleteButton.id = 'deleteCharacter';
      deleteButton.textContent = currentLanguage() === 'vi' ? 'Xóa nhân vật' : 'Delete character';
      deleteButton.addEventListener('click', () => {
        const selectedBtn = ui.characters.querySelector<HTMLButtonElement>('button.choice.selected');
        const name = selectedBtn?.dataset.name;
        const slot = Number(selectedBtn?.dataset.slot ?? NaN);
        const target = (name ? characters.find((c) => c.name === name) : undefined) ?? characters.find((c) => c.slot === slot);
        if (target) deleteRequested(target.name);
      });
      const refreshDelete = () => {
        const hasSelected = !!ui.characters.querySelector('button.choice.selected');
        connectButton.disabled = !hasSelected;
        deleteButton.disabled = !hasSelected;
      };
      refreshDelete();
      const deleteWatch = new MutationObserver(refreshDelete);
      deleteWatch.observe(ui.characters, { subtree: true, attributes: true, attributeFilter: ['class'] });
      deleteRow.append(connectButton, deleteButton);
      ui.characters.append(deleteRow);
      const pickedSlot = lastCreatedSlot ?? characterStage?.selectedSlot ?? null;
      lastCreatedSlot = null;
      if (pickedSlot !== null) characterButton(pickedSlot)?.classList.add('selected');
      refreshDelete();
      stageRefresh?.();
      const choice = await Promise.race([picked, deleting]);
      deleteWatch.disconnect();
      if ('delete' in choice) {
        const code = await askDeleteCharacter(choice.delete);
        if (code === null) continue;
        try {
          const outcome = await deleteCharacter(connection, choice.delete, code);
          const vi = currentLanguage() === 'vi';
          if (outcome === 'deleted') {
            characters.splice(characters.findIndex((c) => c.name === choice.delete), 1);
            void characterStage?.setCharacters(stageList(characters));
            setStatus(vi ? `Đã xóa ${choice.delete}.` : `${choice.delete} was deleted.`, 1);
          } else {
            showError(new Error(outcome === 'wrongCode'
              ? (vi ? 'Mã bảo vệ (hoặc mật khẩu) không đúng.' : 'The security code (or password) is wrong.')
              : (vi ? `Không xóa được ${choice.delete} (ví dụ: đang ở trong bang hội).` : `${choice.delete} can't be deleted (for example while in a guild).`)));
          }
        } catch (error) {
          showError(error);
        }
        continue;
      }
      if (!('create' in choice)) return choice;
      const created = await askNewCharacter();
      if (!created) continue;
      try {
        const result = await createCharacter(connection, created.name, created.classIndex);
        characters.push({ slot: result.CharacterSlot, name: result.CharacterName || created.name, level: result.Level ?? 1, classIndex: created.classIndex, equipment: {} });
        lastCreatedSlot = result.CharacterSlot;
        void characterStage?.setCharacters(stageList(characters)).then(() => {
          characterStage?.select(result.CharacterSlot);
          stageRefresh?.();
        });
      } catch (error) {
        showError(error);
      }
    }
  } finally {
    // Released before the world loads (the stage's world, models and listeners).
    releaseStage();
  }
}

/** The list as the stage shows it: with the classes' names for the labels. */
function stageList(characters: readonly CharacterListEntry[]): StageCharacter[] {
  return characters.map((c) => ({ ...c, className: classDisplayName(c.classNumber, c.classIndex, currentLanguage()) }));
}

/** The character stage while the character choice shows (main loop: update). */
let characterStage: CharacterStage | null = null;

/** The button of a character on the list. */
function characterButton(slot: number): HTMLButtonElement | null {
  return ui.characters.querySelector<HTMLButtonElement>(`button.choice[data-slot="${slot}"]`);
}

/** The button of a character on the list by unique name, falling back to slot. */
function characterButtonByName(name: string | null, slot: number | null): HTMLButtonElement | null {
  if (name) {
    const matches = ui.characters.querySelectorAll<HTMLButtonElement>('button.choice[data-name]');
    for (const btn of matches) {
      if (btn.dataset.name === name) return btn;
    }
  }
  return slot !== null ? characterButton(slot) : null;
}

/** What the stage tells the character choice (set while it shows; the stage itself may be older, from the server choice). */
const stageHooks: { onSelectionChange: ((slot: number | null, name?: string | null) => void) | null; onEnter: ((slot: number, name?: string) => void) | null } = { onSelectionChange: null, onEnter: null };
/** World 74 is up (true) or couldn't load (false); null while no stage runs. */
let stageLoaded: Promise<boolean> | null = null;
/** Takes the stage's labels and mark away. */
let stageLabelsClose: (() => void) | null = null;

/** Removes the plain 3D stage load error banner, if shown. */
function clearStageLoadError(): void {
  document.getElementById('stageError')?.remove();
  document.body.classList.remove('stage-failed');
}

/** Returns true when this browser can create a WebGL context for the 3D stage. */
function browserHasWebGL(): boolean {
  try {
    const probe = document.createElement('canvas');
    return Boolean(probe.getContext('webgl2') || probe.getContext('webgl'));
  } catch {
    return false;
  }
}

/** Shows a plain bilingual message + Retry button (or browser/device advice if WebGL is unavailable) when the 3D stage fails. */
function showStageLoadError(onRetry: () => void, customMessage?: { en: string; vi: string }): void {
  clearStageLoadError();
  const vi = currentLanguage() === 'vi';
  const webglOk = browserHasWebGL();
  const box = document.createElement('div');
  box.id = 'stageError';
  box.setAttribute('role', 'alert');
  ensureGameArt();
  box.append(gameArtStyle(gameButtonLook('#stageRetry')));
  const msg = document.createElement('p');
  if (!webglOk) {
    msg.textContent = vi
      ? 'Trình duyệt hoặc thiết bị này không hỗ trợ WebGL để tải cảnh 3D. Vui lòng mở game bằng trình duyệt hoặc thiết bị khác.'
      : 'This browser or device does not support WebGL to load the 3D scene. Please open the game in another browser or device.';
    box.append(msg);
  } else {
    msg.textContent = customMessage
      ? (vi ? customMessage.vi : customMessage.en)
      : (vi ? 'Không thể tải cảnh 3D.' : 'Could not load the 3D scene.');
    const retry = document.createElement('button');
    retry.type = 'button';
    retry.id = 'stageRetry';
    retry.className = 'hnmo-btn';
    retry.textContent = vi ? 'Thử lại' : 'Retry';
    retry.addEventListener('click', () => {
      clearStageLoadError();
      onRetry();
    });
    box.append(msg, retry);
  }
  document.body.append(box);
  document.body.classList.add('stage-failed');
}

/**
 * Starts the 3D stage of `season` (world 74; in a Season 9 realm that season's own scene): the world of the server
 * choice and of the character choice (the desktop draws its login and character scenes over it). While it loads
 * only the background and the loading bar show (body.stage-pending); when it can't load, a message with Retry shows
 * (#stageError). One stage serves both choices: the world isn't loaded again between them.
 */
function startStage(season: SeasonKey): CharacterStage {
  clearStageLoadError();
  const normalizedSeason: SeasonKey = season === 's9' ? 's9' : 's6';
  if (characterStage) {
    if (characterStage.season === normalizedSeason) return characterStage;
    releaseStage();
  }
  // The labels over the characters and the discreet HNMO mark at the top (owner 2026-11-28).
  const labels = document.createElement('div');
  labels.id = 'stageLabels';
  const brand = document.createElement('div');
  brand.id = 'stageBrand';
  brand.textContent = 'HNMO';
  labels.append(brand);
  document.body.append(labels);
  const stage = new CharacterStage({
    root,
    camera,
    canvas: ui.canvas,
    labelParent: labels,
    season: normalizedSeason,
    playSound: () => { const sound = characterSelectedSound(); if (sound) audioSystem().play(sound); },
    onSelectionChange: (slot, name) => stageHooks.onSelectionChange?.(slot, name),
    onEnter: (slot, name) => stageHooks.onEnter?.(slot, name),
  });
  characterStage = stage;
  state.characterStage = stage;
  // Until world 74 is drawn the page's list stays out of sight: the background and the loading bar only (index.html).
  document.body.classList.add('stage-pending');
  notifyLobbyState();
  // The loading bar while world 74 comes (its data, its objects, the rings).
  const bar = new LoadingProgress(loadingWord(), 25);
  const meter = new LoadMeter((reading) => bar.set(reading));
  const STAGE_SHARES = { data: 0.1, objects: 0.85, rings: 0.05 } as const;
  stageLabelsClose = () => { meter.dispose(); bar.close(); labels.remove(); };
  stageLoaded = stage.load((step) => meter.stage(STAGE_SHARES[step]), (fraction) => meter.progress(fraction))
    .then(() => {
      meter.finish();
      // The full bar a moment, then away.
      window.setTimeout(() => bar.close(), 400);
      if (characterStage !== stage) return false;
      // The world is drawn: the login screen's art and boxes give way to it (index.html, body.stage-world).
      clearStageLoadError();
      document.body.classList.add('stage-world');
      document.body.classList.remove('stage-pending');
      notifyLobbyState();
      resize();
      return true;
    })
    .catch((error: unknown) => {
      meter.dispose();
      bar.close();
      console.warn('The character stage could not load.', error);
      if (characterStage === stage) {
        const retryHook = stageRetryHook;
        releaseStage({ keepChoice: true });
        stageRetryHook = retryHook;
        showStageLoadError(() => { if (stageRetryHook) stageRetryHook(); else startStage(season); });
      }
      return false;
    });
  return stage;
}

/**
 * Puts the stage away: its world, models, listeners, windows and labels (before the game world loads, or on an error).
 * `keepChoice`: the stage goes but the server choice under it stays open for a Retry (the stage couldn't load).
 */
function releaseStage(options: { keepChoice?: boolean } = {}): void {
  if (!options.keepChoice) {
    serverSelectClose?.();
    stageRetryHook = null;
    clearStageLoadError();
  } else {
    serverSelectStageGone?.();
  }
  characterStage?.dispose();
  stageClose?.();
  stageClose = null;
  stageRefresh = null;
  stageLabelsClose?.();
  stageLabelsClose = null;
  stageHooks.onSelectionChange = null;
  stageHooks.onEnter = null;
  characterStage = null;
  state.characterStage = null;
  stageLoaded = null;
  document.body.classList.remove('stage-world', 'stage-pending', 'character-stage', 'stage-dialog', 'stage-create');
  notifyLobbyState();
}

/**
 * The character choice on the stage (started by the server choice already, or now): the characters stand on their
 * places, the desktop's char_sel_main window under them.
 */
function openCharacterStage(characters: CharacterListEntry[]): CharacterStage | null {
  // The desktop's char_sel_main window: Create, and Delete / OK once a character is picked (CharSelMainWin::UpdateDisplay).
  let plates: RmlDocument | null = null;
  const click = (kind: string) => { const sound = interfaceClickSound(kind); if (sound) audioSystem().play(sound); };
  const model: RmlModel = {
    create_disabled: false,
    delete_disabled: true,
    connect_disabled: true,
    account_block_hidden: true,
    create_label: currentLanguage() === 'vi' ? 'Tạo' : 'Create',
    connect_label: currentLanguage() === 'vi' ? 'Vào game' : 'Connect',
    delete_label: currentLanguage() === 'vi' ? 'Xóa' : 'Delete',
    menu_label: 'Menu',
    account_block_line1: '',
    account_block_line2: '',
    charsel_create_click: () => { if (model.create_disabled) return; click('menu'); ui.characters.querySelector<HTMLButtonElement>('button.choice[data-create]')?.click(); },
    charsel_delete_click: () => { if (model.delete_disabled) return; click('menu'); document.querySelector<HTMLButtonElement>('#deleteCharacter')?.click(); },
    charsel_connect_click: () => {
      const btn = characterButtonByName(stage.selectedName, stage.selectedSlot);
      if (!btn) return;
      click('confirm');
      btn.click();
    },
    // The desktop opens its system menu (SysMenuWin: options, back, exit); the web game's is the settings window.
    charsel_menu_click: () => { click('menu'); void gameOptionsWindow?.open(); },
  };
  const refreshPlates = () => {
    const picked = stage.selectedSlot !== null && !ui.characters.hidden && !!ui.characters.querySelector('button.choice[data-slot]');
    model.create_disabled = characters.length >= MAX_CHARACTERS;
    model.delete_disabled = !picked;
    model.connect_disabled = !picked;
    plates?.update();
  };
  const mark = (slot: number | null, name: string | null = null) => {
    ui.characters.querySelectorAll('button.choice.selected').forEach((b) => b.classList.remove('selected'));
    if (slot !== null || name !== null) characterButtonByName(name, slot)?.classList.add('selected');
    refreshPlates();
  };
  const stage = startStage(currentSeason());
  stageHooks.onSelectionChange = (slot, name) => mark(slot, name ?? null);
  stageHooks.onEnter = (slot, name) => characterButtonByName(name ?? null, slot)?.click();
  // A new window size lays the plates out again (their rem follows the screen, ui/rml.ts sceneRemPx).
  const onResize = () => { plates?.update(); fitStagePlateButtons(plates); };
  window.addEventListener('resize', onResize);
  const retryCharacters = () => { openCharacterStage(characters); };
  stageRetryHook = retryCharacters;
  stageClose = () => {
    window.removeEventListener('resize', onResize);
    plates?.close();
    plates = null;
  };
  stageRefresh = refreshPlates;
  const loaded = stageLoaded ?? Promise.resolve(false);
  loaded
    .then(async (ok) => {
      if (!ok || characterStage !== stage) return;
      await stage.setCharacters(stageList(characters));
      if (characterStage !== stage) return;
      document.body.classList.add('character-stage');
      resize();
      const first = characters[0];
      if (first) stage.selectByName(first.name);
      // On a phone held upright the plates grow to the screen's width: the four buttons need 280 original pixels.
      plates = await openDocument('char_sel_main', model, { parent: document.body, sceneWidth: () => 280 });
      if (characterStage !== stage) { plates.close(); plates = null; return; }
      plates.host.id = 'stagePlates';
      // Fit translated button labels (e.g. VI "Thực đơn") inside their plate widths on all screen sizes.
      addWebStyle(plates, `#panel .btn, #panel button, #panel [data-event-click] { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; box-sizing: border-box; }`);
      // The desktop's CharSelMainWin lays the bar out across the window (its #panel spans it; Connect and Delete anchor
      // to the right edge): here the panel gets the window's width.
      const panel = plates.$('#panel');
      if (panel) Object.assign(panel.style, {
        position: 'fixed',
        left: '0',
        right: '0',
        top: '0',
        bottom: 'max(8px, env(safe-area-inset-bottom, 0px))',
        width: '100vw',
        height: 'auto',
      });
      refreshPlates();
      fitStagePlateButtons(plates);
    })
    .catch((error: unknown) => {
      console.warn('The character choice could not open.', error);
      if (characterStage !== stage) return;
      releaseStage({ keepChoice: true });
      showStageLoadError(retryCharacters);
    });
  return stage;
}

/** Puts the stage's window, labels and mark away (set while the stage is up). */
let stageClose: (() => void) | null = null;
/** The window's buttons follow the list (after a create or a delete). */
let stageRefresh: (() => void) | null = null;

function fitStagePlateButtons(plates: RmlDocument | null): void {
  const panel = plates?.$('#panel');
  if (!panel) return;
  for (const btn of panel.querySelectorAll<HTMLElement>('.btn, button, #btn_create, #btn_connect, #btn_delete, #btn_menu')) {
    btn.style.fontSize = '';
    const maxW = Math.max(0, btn.clientWidth - 8);
    if (maxW <= 0 || btn.scrollWidth <= btn.clientWidth) continue;
    const base = parseFloat(window.getComputedStyle(btn).fontSize) || 12;
    const ratio = maxW / Math.max(1, btn.scrollWidth);
    const next = Math.max(7, Math.floor(base * ratio * 10) / 10);
    btn.style.fontSize = `${next}px`;
  }
}

// Enter on the character choice enters with the picked character (the desktop's CharacterScene).
window.addEventListener('keydown', (event) => {
  if (isImeComposing(event) || event.key !== 'Enter' || !characterStage || ui.characters.hidden) return;
  if (isTyping(event)) return;
  const btn = characterButtonByName(characterStage.selectedName, characterStage.selectedSlot);
  if (!btn) return;
  event.preventDefault();
  btn.click();
});

/**
 * The desktop's two delete boxes (MESSAGE_DELETE_CHARACTER_CONFIRM, then MESSAGE_DELETE_CHARACTER_RESIDENT): a yes/no,
 * then the account's security code (or its password when it has none). Null when cancelled.
 */
function askDeleteCharacter(name: string): Promise<string | null> {
  document.body.classList.add('stage-dialog');
  notifyLobbyState();
  const vi = currentLanguage() === 'vi';
  ui.characters.replaceChildren();
  const form = document.createElement('div');
  form.className = 'choices delete-character';
  form.innerHTML = `
    <p id="deleteQuestion" style="margin:0">${vi ? `Xóa <b>${escapeHtml(name)}</b>? Không thể hoàn tác.` : `Delete <b>${escapeHtml(name)}</b>? This can't be undone.`}</p>
    <div class="buttons" id="deleteConfirmRow"><button type="button" class="primary" id="deleteYes">${vi ? 'Xóa' : 'Delete'}</button><button type="button" id="deleteNo">${vi ? 'Hủy' : 'Cancel'}</button></div>
    <label class="row" id="deleteCodeRow" hidden><span>${vi ? 'Mã bảo vệ (hoặc mật khẩu tài khoản)' : 'Security code (or the account password)'}</span><input id="deleteCode" type="password" maxlength="20" autocomplete="off"></label>
    <div class="buttons" id="deleteCodeButtons" hidden><button type="button" class="primary" id="deleteOk">OK</button><button type="button" id="deleteCancel">${vi ? 'Hủy' : 'Cancel'}</button></div>`;
  ui.characters.append(form);
  const $ = <T extends HTMLElement>(id: string) => form.querySelector<T>(`#${id}`)!;
  return new Promise((resolve) => {
    $('deleteNo').addEventListener('click', () => resolve(null), { once: true });
    $('deleteCancel').addEventListener('click', () => resolve(null), { once: true });
    $('deleteYes').addEventListener('click', () => {
      $('deleteConfirmRow').hidden = true;
      $('deleteCodeRow').hidden = false;
      $('deleteCodeButtons').hidden = false;
      $<HTMLInputElement>('deleteCode').focus();
    }, { once: true });
    const submit = () => {
      const code = $<HTMLInputElement>('deleteCode').value;
      if (code.length > 0) resolve(code);
    };
    $('deleteOk').addEventListener('click', submit);
    $<HTMLInputElement>('deleteCode').addEventListener('keydown', (event) => { if (!isImeComposing(event) && event.key === 'Enter') { event.preventDefault(); event.stopPropagation(); submit(); } });
  });
}

function askNewCharacter(): Promise<{ name: string; classIndex: number } | null> {
  document.body.classList.add('stage-dialog', 'stage-create');
  notifyLobbyState();
  ui.characters.replaceChildren();
  // The classes this account may create (the character list's unlock flags, as the desktop's CharMakeWin).
  const activeSeason = currentSeason();
  const isClassicRealm = activeSeason === 'classic';
  const creatable = creatableClasses(lastUnlockFlags, activeSeason);
  const classIndices = isClassicRealm ? [0, 1, 2, 3] : CLASSES.map((_, index) => index);
  const locked = currentLanguage() === 'vi' ? 'chưa mở' : 'locked';
  const form = document.createElement('div');
  form.className = 'choices';
  form.innerHTML = `
    <label class="row"><span>Character name</span><input id="newName" maxlength="10" required autocomplete="off"><button type="button" id="randomName" title="Random name" style="min-width:40px">🎲</button></label>
    <label class="row"><span>Class</span><select id="newClass">${classIndices.map((index) => `<option value="${index}"${creatable[index] ? '' : ' disabled'}>${CLASSES[index]}${creatable[index] ? '' : ` (${locked})`}</option>`).join('')}</select></label>
    <div id="newClassSkills" class="row" style="font-size:12px;opacity:.85;flex-wrap:wrap;gap:4px"></div>
    <div class="buttons"><button type="button" class="primary" id="createIt">Create</button><button type="button" id="cancelIt">Back</button></div>`;
  ui.characters.append(form);
  // The form's fields were just written above.
  const nameInput = form.querySelector<HTMLInputElement>('#newName')!;
  const classSelect = form.querySelector<HTMLSelectElement>('#newClass')!;
  const skillsRow = form.querySelector<HTMLDivElement>('#newClassSkills')!;
  classSelect.value = String(Math.max(0, creatable.indexOf(true)));
  // The class shows in 3D where the new character will stand (the stage's preview), and its signature skills.
  const showClass = () => {
    const index = Number(classSelect.value);
    skillsRow.textContent = `✦ ${(CLASS_SIGNATURE_SKILLS[index] ?? []).join(' · ')}`;
    void characterStage?.showPreview(index, CLASSES[index]);
  };
  classSelect.addEventListener('change', showClass);
  showClass();
  form.querySelector('#randomName')!.addEventListener('click', () => { nameInput.value = randomCharacterName(); });
  nameInput.addEventListener('input', () => {
    const cleaned = sanitizeCharacterNameInput(nameInput.value);
    if (nameInput.value !== cleaned) nameInput.value = cleaned;
  });
  nameInput.focus();
  const done = (value: { name: string; classIndex: number } | null, resolve: (v: { name: string; classIndex: number } | null) => void) => {
    void characterStage?.showPreview(null);
    document.body.classList.remove('stage-create');
    notifyLobbyState();
    resolve(value);
  };
  return new Promise((resolve) => {
    let submitted = false;
    const cleanup = () => {
      window.removeEventListener('keydown', onKey);
      nameInput.removeEventListener('keydown', onNameKey);
    };
    const cancel = () => {
      if (submitted) return;
      submitted = true;
      cleanup();
      done(null, resolve);
    };
    const submit = () => {
      if (submitted) return;
      const name = nameInput.value.trim();
      const invalid = validateCharacterName(name, currentLanguage());
      if (invalid) { showError(new Error(invalid)); return; }
      if (!creatable[Number(classSelect.value)]) return;
      submitted = true;
      ui.loginError.hidden = true;
      cleanup();
      done({ name, classIndex: Number(classSelect.value) }, resolve);
    };
    const onKey = (event: KeyboardEvent) => {
      if (isImeComposing(event)) return;
      if (event.key === 'Escape') { event.preventDefault(); cancel(); }
    };
    const onNameKey = (event: KeyboardEvent) => {
      if (isImeComposing(event)) return;
      if (event.key === 'Enter') { event.preventDefault(); event.stopPropagation(); submit(); }
    };
    window.addEventListener('keydown', onKey);
    nameInput.addEventListener('keydown', onNameKey);
    form.querySelector('#cancelIt')!.addEventListener('click', cancel, { once: true });
    form.querySelector('#createIt')!.addEventListener('click', submit);
  });
}


/** The worlds and servers of a server program's website data: /website/data (S6.3), /website/data/s9, /website/data/arena, or /website/data/classic. */
async function fetchServerMetadata(url = '/website/data'): Promise<Map<number, WebsiteServerMeta>> {
  const meta = new Map<number, WebsiteServerMeta>();
  try {
    const response = await fetch(url, {
      cache: 'no-store',
      signal: AbortSignal.timeout(1200),
    });
    if (!response.ok) return meta;
    const raw: unknown = await response.json();
    if (typeof raw !== 'object' || raw === null) {
      return meta;
    }

    const vi = currentLanguage() === 'vi';
    if ('worlds' in raw && Array.isArray(raw.worlds)) {
      for (const world of raw.worlds as unknown[]) {
        if (typeof world !== 'object' || world === null) continue;
        const entry = world as { worldId?: unknown; season?: unknown; nameEn?: unknown; nameVi?: unknown; isOpen?: unknown; openingDateSydney?: unknown; servers?: unknown; serverChoiceTextEn?: unknown; serverChoiceTextVi?: unknown };
        // The host's text for the server choice (Vietnamese, else English; empty: the game's own).
        const textEn = typeof entry.serverChoiceTextEn === 'string' ? entry.serverChoiceTextEn.trim() : '';
        const textVi = typeof entry.serverChoiceTextVi === 'string' ? entry.serverChoiceTextVi.trim() : '';
        const worldText = vi ? textVi || textEn : textEn;
        const worldOrder = (raw.worlds as unknown[]).indexOf(world);
        const name = vi
          ? (typeof entry.nameVi === 'string' && entry.nameVi ? entry.nameVi : typeof entry.nameEn === 'string' ? entry.nameEn : '')
          : (typeof entry.nameEn === 'string' ? entry.nameEn : '');
        const status = entry.isOpen === false && typeof entry.openingDateSydney === 'string' && entry.openingDateSydney
          ? (vi ? `Mở ${entry.openingDateSydney}` : `Opens ${entry.openingDateSydney}`)
          : '';
        const serverList = Array.isArray(entry.servers) ? (entry.servers as unknown[]) : [];
        for (const srv of serverList) {
          if (typeof srv === 'object' && srv !== null && 'id' in srv && typeof (srv as { id: unknown }).id === 'number') {
            const id = (srv as { id: number }).id;
            const full = status ? `${name} (${status})` : name;
            const existing = meta.get(id) ?? {};
            if (full) existing.worldLabel = full;
            if (worldText) existing.worldText = worldText;
            if (typeof entry.worldId === 'string') existing.worldId = entry.worldId;
            existing.worldOrder = worldOrder;
            existing.season = parseSeason(entry.season);
            existing.worldSeason = parseWorldSeason(entry.season);
            meta.set(id, existing);
          }
        }
      }
    }

    if ('servers' in raw && Array.isArray(raw.servers)) {
      for (const srv of raw.servers as unknown[]) {
        if (typeof srv !== 'object' || srv === null) continue;
        const s = srv as {
          id?: unknown;
          description?: unknown;
          vipOnly?: unknown;
          pvpEnabled?: unknown;
          experienceRate?: unknown;
          dropRate?: unknown;
          zenRate?: unknown;
        };
        if (typeof s.id !== 'number') continue;
        const existing = meta.get(s.id) ?? {};
        if (typeof s.description === 'string' && s.description) existing.description = s.description;
        if (typeof s.vipOnly === 'boolean') existing.vipOnly = s.vipOnly;
        if (typeof s.pvpEnabled === 'boolean') existing.pvpEnabled = s.pvpEnabled;
        if (typeof s.experienceRate === 'number') existing.experienceRate = s.experienceRate;
        if (typeof s.dropRate === 'number') existing.dropRate = s.dropRate;
        if (typeof s.zenRate === 'number') existing.zenRate = s.zenRate;
        meta.set(s.id, existing);
      }
    }
  } catch {
    /* Optional grouped world & VIP server metadata when offline or standalone relay. */
  }
  return meta;
}



/** A destination the page was asked to go to is not there (any more): the login screen comes back with the message. */
class DestinationGoneError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'DestinationGoneError';
  }
}

class StartupAbortedError extends Error {
  constructor(message: string) {
    super(message);
    this.name = 'StartupAbortedError';
  }
}

const destinationGone = (): string => (currentLanguage() === 'vi'
  ? 'Server cần vào hiện không còn hoặc không xác nhận được. Hãy đăng nhập lại để chọn server.'
  : 'The server to enter is not available any more, or could not be confirmed. Log in again to choose a server.');

/** The server being played (its start screen column and id): where "Leave the Arena" comes back to. */
let playedServer: ArenaHome | null = null;
/** The account which plays. */
let playedAccount = '';

/** The Arena as the Arena window sees it: the shared discovery of the web server's seasons.json (net/realmDiscovery.ts). */
const arenaRealm: ArenaRealm = {
  view: () => realmDiscovery().view('arena'),
  subscribe: (listener) => realmDiscovery().subscribe(listener),
  watch: () => realmDiscovery().watch(),
  retry: () => { void realmDiscovery().refresh({ force: true }); },
  // Before Action 1: fresh metadata only (a stale view is never enough), with a valid route of its own.
  confirm: async () => {
    const fresh = await realmDiscovery().requireFresh();
    if (!fresh.fresh) return fresh.reason;
    const observation = fresh.realms.arena;
    if (!observation) return { kind: 'bad-schema' };
    if (observation.kind === 'disabled') return 'closed';
    if (observation.kind === 'unknown') return observation.reason;
    return seasonSixConnect && routeOf(observation, seasonSixConnect) ? 'open' : { kind: 'bad-port' };
  },
};

/** The connect server this page logs in with (Season 6.3's): the Arena's route must differ from it. */
let seasonSixConnect: { host: string; port: number } | null = null;

/** The servers of an optional realm: its connect server's list paired with its own /website/data/<realm> snapshot. */
async function loadRealmServers(settings: LoginSettings, key: RealmKey, route: { host: string; port: number }, seasonSixMeta: Map<number, WebsiteServerMeta>): Promise<SeasonServer[]> {
  if (key === 'classic') {
    const [list, meta] = await Promise.all([
      fetchServerList(settings.relay, route),
      fetchServerMetadata('/website/data/classic'),
    ]);
    return list.map((s): SeasonServer => ({
      ...s,
      connect: route,
      season: 'classic',
      meta: { ...(meta.get(s.id) ?? {}), season: 'classic', worldSeason: 'classic' },
    }));
  }

  const [list, meta] = await Promise.all([
    fetchServerList(settings.relay, route),
    fetchServerMetadata(websiteDataUrlForRealm(key)),
  ]);
  // Secondary realm server ids start at 0 again: each realm's own /website/data/{s9,arena,classic} snapshot names them,
  // falling back to matching-season worlds of Season 6.3's data only when its own snapshot has none.
  return list.map((s): SeasonServer => ({
    ...s,
    connect: route,
    season: key === 's9' ? 's9' : 's6',
    ...(key === 'arena' ? { column: 'arena' as const } : {}),
    meta: realmServerMeta(s.id, key, meta, seasonSixMeta),
  }));
}

/** The start screen's column of a server. */
const columnOfServer = (s: SeasonServer): ColumnKey => s.column ?? s.season;

/**
 * The destination of a ticket aimed at somewhere (a reconnect, the Arena, the way home): Season 6.3's own servers
 * as they are, another realm's only through FRESH metadata of that realm and a valid route of its own; else a
 * DestinationGoneError. Never the single server or another realm.
 */
async function travelDestination(settings: LoginSettings, connectServer: { host: string; port: number }, base: SeasonServer[], seasonSixMeta: Map<number, WebsiteServerMeta>,
  want: { column: string; serverId?: number; port?: number; realm?: RealmKey }): Promise<SeasonServer> {
  const matches = (s: SeasonServer): boolean => columnOfServer(s) === want.column && (want.serverId === undefined || s.id === want.serverId);
  if (!want.realm) {
    const inBase = base.find((s) => matches(s) && (want.port === undefined || s.connect.port === want.port));
    if (inBase) return inBase;
  }
  const realm = travelFallbackRealm(want.column, want.realm);
  if (!realm) throw new DestinationGoneError(destinationGone());
  const maxAttempts = 3;
  for (let attempt = 1; attempt <= maxAttempts; attempt++) {
    const fresh = await realmDiscovery().requireFresh();
    const route = fresh.fresh ? routeOf(fresh.realms[realm], connectServer) : null;
    if (route && (want.port === undefined || route.port === want.port)) {
      const servers = await loadRealmServers(settings, realm, route, seasonSixMeta).catch(() => [] as SeasonServer[]);
      const found = servers.find(matches);
      if (found) return found;
    }
    if (attempt < maxAttempts) {
      await new Promise((r) => setTimeout(r, 1500));
    }
  }
  throw new DestinationGoneError(destinationGone());
}

async function playOnline(settings: LoginSettings, ticket?: string, go?: 'arena' | 'home', resume?: ResumePlan, preferredSeason?: LaunchSeasonKey): Promise<void> {
  state.connection?.close();
  state.connection = undefined;
  // A password login keeps the password in this page only, for a reconnect without a website session (net/reconnect.ts).
  if (settings.password) reconnectPassword = { account: settings.username, password: settings.password };
  const connectServer = { host: settings.host, port: Number(settings.port) };
  seasonSixConnect = connectServer;
  setStatus('Asking the connect server for game servers…');
  // Season 9, Classic and the Arena run as their own programs with their own connect servers (seasons.json says their ports);
  // check seasons discovery first so we never dial 44406 when Season 6.3 is disabled.
  const discovery = realmDiscovery();
  await refreshInitialDiscovery(discovery);
  await languageReady;
  // The host's first start after an update may move the game data: every game opens when that's done.
  if (discovery.movingData() !== null) {
    await discovery.whenDataMoved((percent) => { setStatus(movingDataText(percent, currentLanguage() === 'vi'), percent / 100); });
    setStatus('Asking the connect server for game servers…');
  }
  const s6View = discovery.seasonSixView();
  const s6Disabled = s6View.state === 'disabled';
  const effectiveConnect = effectiveSeasonSixConnect(s6View, connectServer);
  seasonSixConnect = effectiveConnect;
  const [seasonSixServers, serverMeta] = s6Disabled
    ? [[] as Awaited<ReturnType<typeof fetchServerList>>, new Map<number, WebsiteServerMeta>()]
    : await Promise.all([
      // Season 6.3 doesn't answer: a visitor still gets in where another season is open.
      fetchServerList(settings.relay, effectiveConnect).catch(async (error: unknown): Promise<Awaited<ReturnType<typeof fetchServerList>>> => {
        const mayGoOn = !resume && !go && preferredSeason !== 's6';
        if (mayGoOn) await whenSettled(discovery, 8_600);
        if (!mayGoOn || !hasOpenRealm(discovery)) throw error;
        return [];
      }),
      fetchServerMetadata(),
    ]);
  const base: SeasonServer[] = seasonSixServers.map((s) => ({
    ...s,
    connect: effectiveConnect,
    season: 's6',
    meta: normalizeBaseServerSeason(serverMeta.get(s.id)),
  }));
  // A ticket aimed at somewhere: that place or an error, never another server.
  if (resume) {
    // Coming back after a lost connection: the same server (confirmed afresh when it is another realm's), then the same character.
    const otherRealm = s6Disabled || resume.connect.port !== effectiveConnect.port;
    const resumeRealm: RealmKey | undefined = otherRealm
      ? (resume.column === 'arena' ? 'arena' : resume.column === 'classic' ? 'classic' : 's9')
      : undefined;
    const back = await travelDestination(settings, effectiveConnect, base, serverMeta, {
      column: resume.column, serverId: resume.serverId, port: resume.connect.port, realm: resumeRealm,
    });
    resumeCharacter = resume.character;
    await enterChosenServer(settings, back, ticket);
    return;
  }
  if (go) {
    // The way to the Arena is the Arena's own fresh route; the way home is the saved home server (Season 6.3's needs no
    // discovery at all, so leaving the Arena works even when the Arena's metadata can't be read).
    const home = go === 'home' ? savedArenaHome() : null;
    if (go === 'home' && !home) throw new DestinationGoneError(destinationGone());
    const target = go === 'arena'
      ? await travelDestination(settings, effectiveConnect, base, serverMeta, { column: 'arena', realm: 'arena' })
      : await travelDestination(settings, effectiveConnect, base, serverMeta, { column: home!.column, serverId: home!.serverId, realm: homeReturnRealm(home!.column, s6Disabled) });
    try {
      await enterChosenServer(settings, target, ticket);
    } catch (error) {
      releaseStage();
      throw error;
    }
    return;
  }
  // Season 6.3 lists nothing, or visitor picked a secondary realm via ?season=/#season=: wait for realm discovery.
  if (!base.length || (preferredSeason && preferredSeason !== 's6')) await whenSettled(discovery, 8_600);
  const source = new RealmServers<SeasonServer>({
    discovery,
    seasonSix: effectiveConnect,
    base,
    loadRealm: (key, route) => loadRealmServers(settings, key, route, serverMeta),
  });
  // A moment for the answer (it is usually there at once): with one Season 6.3 server and every other realm closed there
  // is nothing to choose and no list flashes by; otherwise the list shows now and the realms fill in place.
  const secondaryPreferred: RealmKey | null = preferredSeason === 's9' || preferredSeason === 'classic' || preferredSeason === 'arena'
    ? preferredSeason
    : null;
  await Promise.race([
    source.choice,
    secondaryPreferred ? source.waitForRealm(secondaryPreferred, 5_000) : whenSettled(discovery, 500),
  ]);
  if (!source.decided && preferredSeason) {
    const preferredServers = source.servers().filter((s) => (columnOfServer(s) as string) === preferredSeason);
    if (preferredServers.length === 1) {
      source.pick(preferredServers[0]);
    }
  }
  if (!source.decided && !source.servers().length && source.allClosed()) { source.dispose(); throw new Error('The connect server lists no game servers.'); }
  // The list is there: the status line says what to do next and fades, instead of covering the servers.
  setStatus(currentLanguage() === 'vi' ? 'Chọn server.' : 'Choose a server.', 1);
  // Servers of one world stand together, in the order of the worlds list.
  base.sort((a, b) => (a.meta?.worldOrder ?? 0) - (b.meta?.worldOrder ?? 0) || a.id - b.id);
  const server = source.decided
    ? await source.choice
    : await chooseServerOnStage(source, preferredSeason);
  serverSelectClose?.();
  source.dispose();
  try {
    await enterChosenServer(settings, server, ticket);
  } catch (error) {
    // The stage of the server choice goes with the error: the login screen comes back.
    releaseStage();
    throw error;
  }
}

/** Resolves when the discovery has an answer (good or failed), or after `ms`. */
function whenSettled(discovery: RealmDiscovery, ms: number): Promise<void> {
  if (discovery.settled) return Promise.resolve();
  return new Promise<void>((resolve) => {
    let stop: () => void = () => undefined;
    const timer = setTimeout(() => { stop(); resolve(); }, ms);
    stop = discovery.subscribe(() => { if (discovery.settled) { clearTimeout(timer); stop(); resolve(); } });
  });
}

/**
 * The server choice over world 74 (the desktop's login scene: CServerSelWin over the scene's world), the stage that the
 * character choice goes on with. Season and server are chosen only here; when the scene can't load, a message with Retry
 * shows. The window follows `source` in place (a realm answering later adds its group without rebuilding what is there),
 * and a status bar says what an optional realm is doing.
 */
function chooseServerOnStage(source: RealmServers<SeasonServer>, preferredSeason?: LaunchSeasonKey): Promise<SeasonServer> {
  const vi = currentLanguage() === 'vi';
  const unmountBar = mountRealmBar(source, vi);
  const openStageServerWindow = () => {
    const stage = startStage(currentSeason());
    stageRetryHook = openStageServerWindow;
    void (stageLoaded ?? Promise.resolve(false)).then(async (ok) => {
      if (!ok || done || characterStage !== stage) return;
      const opened = await openServerSelect<SeasonServer>({
        groups: serverSelectGroups(source, vi, preferredSeason),
        vi,
        onPick: (server) => { source.pick(server); },
        // The desktop's MESSAGE_SERVER_BUSY box (MsgWin: "The server is full"), as the game's OK box.
        onBusy: () => { void showConfirm({ lines: [vi ? 'Season này hiện đang đầy. Vui lòng thử lại sau.' : 'This season is full right now. Please try again later.'], tag: 'server-busy' }); },
        playClick: (kind) => { const sound = interfaceClickSound(kind); if (sound) audioSystem().play(sound); },
      });
      if (done || characterStage !== stage) { opened.close(); return; }
      opened.document.host.id = 'stageServers';
      selectWindow = opened;
      state.serverSelect = opened;
    }).catch((error: unknown) => {
      console.warn('The server choice window could not open.', error);
      if (!done && characterStage === stage) {
        showStageLoadError(openStageServerWindow, {
          en: 'Could not open the server selection window.',
          vi: 'Không thể mở cửa sổ chọn server.',
        });
      }
    });
  };
  let selectWindow: ServerSelectWindow<SeasonServer> | null = null;
  let done = false;
  openStageServerWindow();
  const stopUpdates = source.subscribe(() => {
    selectWindow?.update(serverSelectGroups(source, vi, preferredSeason));
    const list = source.servers();
    if (!done && list.length === 1 && source.realm('s9').state !== 'loading' && source.realm('classic').state !== 'loading' && source.realm('arena').state !== 'loading') {
      source.pick(list[0]);
    }
  });
  // If only one server is already open and other realms aren't loading, skip the choice immediately.
  const initialServers = source.servers();
  if (initialServers.length === 1 && source.realm('s9').state !== 'loading' && source.realm('classic').state !== 'loading' && source.realm('arena').state !== 'loading') {
    queueMicrotask(() => { if (!done) source.pick(initialServers[0]); });
  }
  // The stage went (it could not load): its window goes, the choice stays open for a Retry.
  const stageGone = () => {
    selectWindow?.close();
    selectWindow = null;
    state.serverSelect = null;
  };
  const close = () => {
    done = true;
    stopUpdates();
    unmountBar();
    stageGone();
    if (stageRetryHook === openStageServerWindow) stageRetryHook = null;
    if (serverSelectClose === close) serverSelectClose = null;
    if (serverSelectStageGone === stageGone) serverSelectStageGone = null;
  };
  serverSelectClose = close;
  serverSelectStageGone = stageGone;
  return source.choice.finally(close);
}

/** Closes the server choice's window. */
let serverSelectClose: (() => void) | null = null;
/** Closes only the server choice's window over the 3D stage. */
let serverSelectStageGone: (() => void) | null = null;
/** Retries opening the 3D stage and its active window after a stage load failure. */
let stageRetryHook: (() => void) | null = null;

/**
 * The groups of the server choice: the worlds of the website's data, each season's (and the Arena's) in its column's
 * order; a season's column is one group when the website names no worlds. With more than one season, a world's name
 * says its season. A realm still being checked, or unknown, is a group of its own without servers, whose text says so
 * (it is not "closed").
 */
function serverSelectGroups(source: RealmServers<SeasonServer>, vi: boolean, preferredSeason?: LaunchSeasonKey): ServerSelectGroup<SeasonServer>[] {
  const servers = source.servers();
  const texts = seasonColumnTexts(vi);
  const columns = groupBySeason(servers, columnOfServer);
  const pending = (key: RealmKey): boolean => { const realmState = source.realm(key).state; return realmState === 'loading' || realmState === 'unknown'; };
  const manySeasons = (['s6', 's9', 'classic', 'arena'] as const).filter((key) => columns[key].length || (key !== 's6' && pending(key))).length > 1;
  const order: LaunchSeasonKey[] = preferredSeason
    ? [preferredSeason, ...(['s6', 's9', 'classic', 'arena'] as const).filter((k) => k !== preferredSeason)]
    : ['s6', 's9', 'classic', 'arena'];
  const groups: ServerSelectGroup<SeasonServer>[] = [];
  for (const key of order) {
    const byWorld = new Map<string, ServerSelectGroup<SeasonServer>>();
    const preferred = key === preferredSeason;
    if (key !== 's6' && !columns[key].length && pending(key)) {
      groups.push({ label: texts.heading[key], description: `${texts.heading[key]}: ${realmNote(source.realm(key), vi).text}`, servers: [], preferred });
      continue;
    }
    for (const server of columns[key]) {
      const world = server.meta?.worldLabel ?? '';
      const groupName = world || (vi ? DEFAULT_SERVER_GROUP_NAME_VI : DEFAULT_SERVER_GROUP_NAME);
      let group = byWorld.get(world);
      if (!group) {
        const displaySeason = server.meta?.worldSeason ?? (key === 'arena' ? 'arena' : server.season);
        // Without a name the seasons would all be "World 1": their buttons say the season then.
        const label = !world ? (manySeasons ? texts.heading[key] : vi ? DEFAULT_SERVER_GROUP_NAME_VI : DEFAULT_SERVER_GROUP_NAME) : manySeasons ? `${world} (${worldSeasonBadge(displaySeason)})` : world;
        const rates: string[] = [];
        if (typeof server.meta?.experienceRate === 'number') rates.push(`EXP ${server.meta.experienceRate}×`);
        if (typeof server.meta?.dropRate === 'number' && server.meta.dropRate !== 1) rates.push(`Drop ${server.meta.dropRate}×`);
        if (typeof server.meta?.zenRate === 'number' && server.meta.zenRate !== 1) rates.push(`Zen ${server.meta.zenRate}×`);
        // The host's text for the world (admin panel), else the season and the rates.
        const description = server.meta?.worldText || [`${texts.heading[key]}: ${texts.hint[key]}`, ...rates].join(' · ');
        group = { label, description, servers: [], preferred };
        byWorld.set(world, group);
        groups.push(group);
      }
      const channel = (server.id % 20) + 1;
      group.servers.push({
        server,
        name: server.meta?.description || `${groupName}-${channel}`,
        groupName,
        channel,
        description: server.meta?.description,
        load: server.load,
        vip: server.meta?.vipOnly,
        nonPvp: server.meta?.pvpEnabled === undefined ? undefined : !server.meta.pvpEnabled,
      });
    }
  }
  return groups;
}

/** Logs in to the picked server and plays: the character choice, then the world. */
async function enterChosenServer(settings: LoginSettings, server: SeasonServer, ticket?: string): Promise<void> {
  const columnOf = (s: SeasonServer) => s.column ?? s.season;
  const col = columnOf(server);
  playedServer = { column: col, serverId: server.id };
  playedAccount = settings.username;
  setHomeOnlyWindows(col === 'arena', (text) => { chat.add(text, 'system'); });
  // The game data of the picked world's season, before anything of the world is loaded.
  setSeason(server.season);
  resetRealmFeatures(server.season);
  const connectAttempt = async () => {
    const address = await fetchGameServerAddress(settings.relay, server.connect, server.id);
    setStatus(currentLanguage() === 'vi'
      ? `Đang đăng nhập vào ${address.host}:${address.port}…`
      : `Logging in to ${address.host}:${address.port}…`);
    resumeStep('loggingIn');
    const conn = ticket
      ? await loginWithTicket(settings.relay, address, settings.username, ticket)
      : await login(settings.relay, address, settings.username, settings.password);
    return { address, connection: conn };
  };
  const { address, connection } = resuming
    ? await connectAttempt()
    : await connectWithRetry(connectAttempt, {
      onRetry: () => setStatus(currentLanguage() === 'vi' ? 'Đang kết nối…' : 'Connecting…'),
    });
  document.body.classList.remove('hnmo-offline');
  if (!ticket && settings.username) {
    const { password: _pw, ...remembered } = settings;
    saveSettings(remembered);
    rememberSavedAccount(remembered);
    renderSavedAccounts();
  }
  state.connection = connection; // tests feed recorded packets through it (dispatch)
  activeLanguageConnection = connection;
  if (hasSavedLanguage() || currentLanguage() !== 'en') sendAccountLanguage(connection, currentLanguage());
  resumeStep('characters');
  // A logout the server answers, or a ban notice, closes the connection on purpose: no reconnect after it.
  let closedByServer = false;
  let kickMessage: string | null = null;
  connection.onPacket((bytes) => {
    if ((bytes[0] === 0xc1 || bytes[0] === 0xc3) && bytes[2] === 0xf1 && bytes[3] === 0x02) closedByServer = true; // LogoutResponse
    if (bytes[0] === 0xc2 && bytes[3] === 0xf5 && bytes[4] === 0x29) closedByServer = true; // HnmoBanNotice
    if (bytes[0] === 0xc2 && bytes[3] === 0xf5 && bytes[4] === 0x2b) {
      closedByServer = true; // HnmoKickNotice: never auto-reconnect after host kick
      clearResumePlan();
      const isVi = currentLanguage() === 'vi';
      kickMessage = isVi ? 'Bạn đã bị chủ server ngắt kết nối.' : 'You were disconnected by the host.';
      try {
        const parsed = read<{ Json: string }>('ServerToClient', 'HnmoKickNotice', bytes);
        const data = JSON.parse(parsed.Json) as { reasonEn?: string; reasonVi?: string };
        const msg = isVi ? data.reasonVi : data.reasonEn;
        if (msg && msg.trim()) kickMessage = msg.trim();
      } catch { /* keep default bilingual kick message */ }
    }
  });
  // Automatic error reports (autoErrors.ts) go to the server's owner through this connection from now on.
  const scope = await autoErrorScope(address.host, address.port, settings.username);
  connection.onUnexpectedDisconnect = setAutoErrorSender((json) => {
    if (connection.socket?.readyState !== WebSocket.OPEN) throw new Error('closed');
    connection.send('ClientToServer', 'HnmoAutoErrorReport', { Json: json });
  }, scope);
  // What a reconnect comes back to (net/reconnect.ts): this server and, once one is picked, this character.
  const comeBack: Omit<ResumePlan, 'attempt' | 'lostAt'> = {
    account: settings.username, relay: settings.relay, connect: server.connect, column: columnOf(server), serverId: server.id, character: '',
  };
  /** The connection ended: the tries to come back, or (it was ended on purpose) the question how to go on. */
  const connectionEnded = (): void => {
    setLeaveGuardActive(false);
    if (leavingPage) return;
    const again = resuming; // lost again on the way back: the next try, not the first
    resuming = null;
    const plan: ResumePlan = { ...comeBack, character: comeBack.character || again?.character || '', attempt: attemptAfterLoss(again, cameBack, performance.now()), lostAt: Date.now(), autoPlay: again ? again.autoPlay : state.autoPlay?.active ?? false };
    if (!connection.closedByGame && !closedByServer) { startReconnect(plan); return; }
    setStatus('');
    void askHowToGoOn(plan, [kickMessage ?? LOSS_TEXTS.disconnected]);
  };
  // Lost while the characters show: nothing answers there any more, so the choice ends and the character list comes back.
  const choiceLost = new Promise<never>((_, reject) => {
    connection.onClose = () => {
      if (state.connection !== connection) return;
      reject(new StartupAbortedError('Connection closed at the character choice'));
      ui.characters.hidden = true;
      releaseStage();
      connectionEnded();
    };
  });
  choiceLost.catch(() => undefined);
  const character = await Promise.race([chooseCharacter(connection), choiceLost]);
  comeBack.character = character.name;
  ui.characters.hidden = true;
  resumeStep('joining');
  let startupActive = true;
  let abortStartup: ((reason: unknown) => void) | null = null;
  let cleanupStartupUi: (() => void) | null = null;
  let onCloseExtras: (() => void) | null = null;
  let dockCoordinator: RightDockCoordinator | null = null;
  let pingTimerId = 0;
  const cleanupAttempt = () => {
    startupActive = false;
    if (pingTimerId) { clearInterval(pingTimerId); pingTimerId = 0; }
    deferBackgroundPrepare(false);
    worldMeter?.dispose();
    worldMeter = null;
    hideLoadingScreen();
    cleanupStartupUi?.();
  };
  connection.onClose = () => {
    const stale = state.connection !== connection;
    if (startupActive) {
      cleanupAttempt();
      abortStartup?.(new StartupAbortedError('Connection closed during startup'));
    }
    if (stale) return;
    testSpeed.resetSession();
    window.dispatchEvent(new Event('hnmo-connection-closed'));
    document.body.classList.add('hnmo-offline');
    onCloseExtras?.();
    // The server or the network dropped it while playing: the reconnect box, and tries to come back to this server and
    // this character; after the server's logout answer, a ban or a kick the player is asked.
    connectionEnded();
  };
  showLoadingScreen(); // until the world is ready (CLoadingScene)
  deferBackgroundPrepare(true);
  // The loading bar follows the loads by stage: the catalogs, entering, the map, the hero, the windows.
  const loadingBar = loadingScreenProgress();
  worldMeter?.dispose();
  const meter = worldMeter = new LoadMeter((reading) => loadingBar?.set(reading));
  meter.stage(0.1);
  await Promise.all([loadMonsterCatalog(), loadItemCatalog(), loadGlowColors(), loadSkillData(), loadBuffData()].map((load: Promise<unknown>) => trackLoad(load)));
  meter.stage(0.05);
  // Scope skill cooldowns by (realm, account, character) before enterWorld and hydrate any server snapshot (C2 F5 62).
  skillCooldowns.setScope(`${columnOf(server)}:${server.id}`, settings.username, character.name);
  if (devLoginOn()) testSpeed.watch(settings.username, columnOf(server));
  forgetServerSkillRequirements();
  connection.onPacket((bytes) => {
    if (readServerSkillRequirements(bytes)) state.hud?.refreshSkills();
    const snapshot = parseServerCooldownsPacket(bytes);
    if (snapshot !== null) {
      skillCooldowns.applyServerSnapshot(snapshot);
      state.hud?.refreshSkills();
    }
  });
  // The server sends who is in view right after the character information, while
  // the map is still loading: keep those packets and replay them once it's ready.
  const earlyPackets: Uint8Array[] = [];
  const stopBuffering = connection.onPacket((bytes) => earlyPackets.push(bytes));
  // The inventory follows the server from the start: it sends the items right after the character.
  const inventory = new Inventory(connection);
  state.inventory = inventory;
  // The potion hotkeys come with the key configuration, when the character enters the world.
  const hotkeys = new ItemHotkeys(connection);
  state.hotkeys = hotkeys;
  // The skills come right after the character too; their hotkeys with the key configuration.
  const skills = new SkillList(connection, character.classIndex, (numbers) => hotkeys.saveSkillHotkeys(numbers));
  state.skills = skills;
  hotkeys.onConfiguration = (configuration) => skills.applyKeyConfiguration(configuration);
  // The key the server wants with warp requests (C1 8E 01, ReceiveMoveMapChecksum); it comes early.
  let moveCommandKey = 0;
  connection.onPacket((bytes) => {
    if (bytes[0] === 0xc1 && bytes[2] === 0x8e && bytes[3] === 0x01 && bytes.length >= 8) {
      moveCommandKey = (bytes[4] | (bytes[5] << 8) | (bytes[6] << 16) | (bytes[7] << 24)) >>> 0;
    }
  });
  // Buffs come as they're switched on, from the start too.
  const buffs = new BuffTracker(connection, () => connection.playerId ?? 0);
  state.buffs = buffs;
  const info = await enterWorld(connection, character.name);
  inventory.money = typeof info.Money === 'number' ? info.Money : 0;
  // Level, experience, life, mana and stats from here on (the HUD and the tooltips read them).
  const stats = new CharacterStats(connection, character.level, info, () => connection.playerId ?? null);
  state.stats = stats;
  state.itemWindows = new ItemWindows({
    inventory,
    groundCell: (event) => (event.target === ui.canvas ? pickCell(event) : null),
    extensions: () => stats.inventoryExtensions,
    character: () => ({
      classIndex: character.classIndex, level: stats.level, strength: stats.strength, agility: stats.agility,
      vitality: stats.vitality, energy: stats.energy, leadership: stats.leadership, maxLife: stats.maxLife, maxMana: stats.maxMana,
    }),
  });
  const dropGuide = new DropGuideWindow({
    parent: document.body,
    realmLabel: () => {
      const label = playedServer && 'name' in playedServer ? playedServer.name : playedServer?.column;
      return typeof label === 'string' ? label : null;
    },
  });
  void dropGuide.checkEnabled();
  state.itemWindows.dropGuideEnabled = () => dropGuide.isEnabled;
  state.itemWindows.onInspectDrops = (item) => {
    if (!dropGuide.isEnabled) return false;
    void dropGuide.openForItem(item.group, item.number);
    return true;
  };
  inventory.onChange((what) => { if (what === 'inventory') wearInventory(character); });
  wearInventory(character); // what the hero wears now, from the inventory the server sent with the character
  ui.login.hidden = true;
  const playerId = connection.playerId!; // known since login()
  meter.stage(0.7);
  loadingBar?.setLabel(`${loadingWord()} ${mapName(info.MapId)}`);
  await loadMap(info.MapId);
  meter.stage(0.1);
  await placeHero({ id: playerId, name: character.name, bodySet: character.classIndex + 1, equipment: character.equipment, x: info.X, y: info.Y });
  meter.stage(0.05);
  stopBuffering();
  // The world and the hero are there now; the map changes only come once state.online is set.
  state.online = new OnlineWorld({
    connection, root, world: state.world!, hero: state.hero!, playerId,
    onMessage: (text, kind, sender) => chat.add(text, kind, sender),
    onMapChanged: async (map, x, y) => {
      state.autoPlay?.requestStop();
      state.autoPlay?.stop();
      dockCoordinator?.closeNpcWindows();
      state.ground?.clear(); // the server sends the new map's drops
      await loadMap(map);
      state.online!.world = state.world!;
      if (inChaosCastle(map) !== state.hero!.chaosCastle) await dressHero(character.classIndex);
      state.hero!.placeAt(x, y);
      void prewarmMapMonsters(warmer, map, () => state.mapNumber === map);
      const place = mapName(map);
      if (currentLanguage() === 'vi') {
        chat.add(`Chào mừng đến ${place}.`, 'system');
        setStatus(`${place}. Nhấn Enter để mở khung chat; /move <bản đồ> để dịch chuyển.`, 1);
      } else {
        chat.add(`Welcome to ${place}.`, 'system');
        setStatus(`${place}. Enter opens the chat; /move <map> warps.`, 1);
      }
    },
  });
  const online = state.online;
  online.onMovementPacket = (event) => { if (movementRecorder.enabled) movementRecorder.recordPacket(event); };
  // A monster or player is drawn first with its textures uploaded and programs ready (no stall the frame it shows).
  online.prepare = (character) => warmObject(warmer, character.group);
  const initialMap = state.mapNumber;
  // Players coming into view bring their buffs; leaving it forgets them.
  online.onEffects = (id, effects) => { if (effects) buffs.replace(id, effects); else buffs.forget(id); };
  const itemWindows = state.itemWindows;
  const num = (name: string) => (typeof info[name] === 'number' ? info[name] as number : 0);
  setPlayerAnimationSpeeds(num('AttackSpeed'), num('MagicSpeed'));
  const overlay = new CombatOverlay(camera, ui.canvas, root);
  state.overlay = overlay;
  state.ground = new GroundItems(connection, root, camera, ui.canvas, {
    hero: () => online.hero,
    walkTo: (cell) => { online.walkTo(cell); },
    send: (id) => connection.send('ClientToServer', 'PickupItemRequest', { ItemId: id }),
  });
  state.ground.setNamesToggled(loadGameSettings().groundNames); // the settings window's checkbox, kept in the browser
  // The Dark Raven's attacks the server reports (ReceivePetAttack, C1 A8): a rush at the target or a missile.
  connection.onPacket((bytes) => {
    if (bytes[0] !== 0xc1 || bytes[2] !== 0xa8 || bytes.length < 9) return;
    const packet = read<{ Pet: number; SkillType: number; OwnerId: number; TargetId: number }>('ServerToClient', 'PetAttack', bytes);
    const ownerId = packet.OwnerId & 0x7fff; // the high bit marks a new object
    const owner = ownerId === online.playerId ? online.hero : online.characters.get(ownerId);
    const target = online.characters.get(packet.TargetId & 0x7fff);
    const raven = owner?.companions.find((c): c is DarkRaven => c instanceof DarkRaven);
    if (!raven || !target) return;
    raven.attack({
      target: () => (target.group.parent ? new THREE.Vector3(target.position.x, target.position.y, target.group.position.z) : null),
      magic: packet.SkillType === 1,
      sound: (id) => sounds.audio.play(id),
    });
  });
  // Rudolph, the Panda, the Unicorn and the Skeleton pick up the hero's zen nearby (PetActionCollecter).
  setZenCollector({
    heroPosition: () => online.hero.position,
    find: (x, y, radius) => {
      for (const drop of state.ground?.drops.values() ?? []) {
        if (drop.item) continue;
        const p = drop.group.position;
        if (Math.hypot(p.x - x, p.y - y) < radius) return { id: drop.id, x: p.x, y: p.y, z: p.z };
      }
      return null;
    },
    exists: (id) => state.ground?.drops.has(id) ?? false,
    pickup: (id) => { if (!state.ground?.pickingUp) connection.send('ClientToServer', 'PickupItemRequest', { ItemId: id }); },
  });
  const heightAt = (x: number, y: number) => (state.world ? sampleHeight(state.world.heights, x, y) : 0);
  void loadCombatEffectsData();
  const projectiles = new ProjectileLayer(root, { heightAt, characters: () => online.characters.values(), hero: () => online.hero });
  const deaths = new DeathEffects(root, {
    heightAt,
    map: () => state.mapNumber ?? 0,
    onDespawn: (id, character) => { online.removeDead(id, character); },
  });
  state.projectiles = projectiles;
  state.deaths = deaths;
  // Skill effects (the desktop's effect system): played when anyone casts.
  const effects = new EffectSystem(root, { camera, heightAt, heroPosition: () => (state.hero ? state.hero.position : null) });
  state.effects = effects;
  // The map's lamps, torches and bonfires burn every tick near the hero (CreateFire in the objects' animation).
  effects.schedule((tick) => {
    if (state.objectFires?.length && state.hero) tickObjectFires(effects, state.objectFires, state.hero.position.x, state.hero.position.y);
    // The maps' fog, smoke, fire and water boxes give off theirs near the hero, within the effects budget.
    if (state.markerEffects && state.hero) {
      state.markerEffects.tick(effects, state.hero.position.x, state.hero.position.y, tick,
        performanceFlags().reducedEffects ? REDUCED_BUDGET : FULL_BUDGET);
    }
    if (state.objectGlows && state.hero) {
      state.objectGlows.tick(effects, state.hero.position.x, state.hero.position.y, tick,
        performanceFlags().reducedEffects ? REDUCED_BUDGET : FULL_BUDGET);
    }
    return true;
  });
  setCompanionEffects(effects); // pets' and mounts' glows
  // The weapon trails of swinging players (CreateWeaponBlur).
  const weaponTrails = new WeaponTrails(() => (performanceFlags().reducedEffects ? [] : [online.hero, ...online.characters.values()]));
  effects.addLayer(weaponTrails);
  state.weaponTrails = weaponTrails;
  // A character as the effects see it; its aura joints live while it has eBuff_Attack, _Defense or _HelpNpc.
  const ownerFromCharacter = (who: Character) => {
    const has = (buff: number) => buffs.has(who === online.hero ? online.playerId : who.id, buff);
    return effectOwnerOf(who, { hasAura: () => [1, 2, 3].some(has), hasBuff: has });
  };
  // What appears with a monster (its setup's spawnEffects).
  online.onAdded = (who) => { if (who.look?.setup.spawnEffects) void playSpawnEffects(effects, who, ownerFromCharacter(who)); };
  // The +15 weapons' sparkles in the hands of every player shown (not in Chaos Castle).
  keepSparkles = () => keepNextGradeSparkles(effects, function* () {
    if (performanceFlags().reducedEffects) return;
    for (const who of [online.hero, ...online.characters.values()]) {
      if (who !== online.hero && who.kind !== 'player') continue;
      const weapons = who.attachments.filter((a) => (a.slot === 'rightHand' || a.slot === 'leftHand') && (a.item.glowLevel ?? 0) >= 15)
        .map((a) => ({ hand: a.slot === 'rightHand' ? 0 as const : 1 as const, level: a.item.glowLevel ?? 0, bow: a.item.group === 4 }));
      if (weapons.length) yield { owner: ownerFromCharacter(who), weapons };
    }
  }, () => { const map = state.mapNumber ?? -1; return !((map >= 18 && map <= 23) || map === 53); });
  // The buffs' looks (InsertBuffPhysicalEffect / ClearBuffLogicalEffect): Soul Barrier's lights.
  const knownBuffs = new Map<number, number[]>();
  buffs.onChange((id) => {
    const who = id === online.playerId ? online.hero : online.characters.get(id);
    const now = buffs.of(id), before = knownBuffs.get(id) ?? [];
    knownBuffs.set(id, [...now]);
    if (!who) return;
    const player = who.kind === 'player' || who === online.hero;
    // The body's colour while a debuff lasts (poisoned, frozen, stunned...).
    const tint = debuffTint((buff) => now.includes(buff), player);
    who.bodyTint = tint ? new THREE.Color(tint[0], tint[1], tint[2]) : null;
    // Frozen it walks at half the speed, under Blow of Destruction at a third (CharacterMoveSpeed), as the server times it.
    who.slowedBy = now.includes(Buff.FREEZE) ? 'freeze' : now.includes(Buff.BLOW_OF_DESTRUCTION) ? 'blowOfDestruction' : null;
    // Debuffed, the items lose their level's glow; hardened or cloaked also their excellent / ancient glow; cloaked
    // the character is a chrome shell (RenderPartObjectEffect, players' parts).
    const has = (buff: number) => now.includes(buff);
    // A frozen monster (or one under Blow of Destruction) is drawn a second time, glowing in its colour.
    const glowing = !player && tint !== null && (has(Buff.FREEZE) || has(Buff.BLOW_OF_DESTRUCTION));
    who.setBodyGlow(glowing ? new THREE.Color(...(has(Buff.FREEZE) ? tint : [0.3, 0.5, 1] as const)) : null);
    who.setItemLooks({
      debuffed: player && tint !== null, hardened: player && has(Buff.HARDEN), cloaked: player && has(Buff.CLOAKING),
    });
    for (const buff of now) if (!before.includes(buff)) playBuffEffect(effects, buff, ownerFromCharacter(who), true, player);
    for (const buff of before) if (!now.includes(buff)) playBuffEffect(effects, buff, ownerFromCharacter(who), false, player);
    if (who === online.hero) state.hud?.setPoisoned(has(Buff.POISON));
  });
  // Dark Side's dash (the desktop keeps one, the hero's): its state ticks with the effects, its copies are drawn here.
  const darkSideGhosts = new DarkSideGhosts(root);
  let darkSide: DarkSideDash | null = null;
  let darkSideTicking = false;
  const heroDarkSide = (): DarkSideDash => {
    const owner = ownerFromCharacter(online.hero);
    if (!darkSide || darkSide.caster !== owner) darkSide = new DarkSideDash(effects, owner);
    if (!darkSideTicking) {
      darkSideTicking = true;
      effects.schedule(() => {
        const dash = heroDarkSide();
        dash.tick();
        if (dash.drawing) online.hero.angle = 45 * (Math.PI / 180); // readying turns the fighter (UpdateDrawnCharacterEffects)
        darkSideGhosts.show(online.hero, dash.placements);
        if (dash.drawing || dash.attackTime > 0) return true;
        darkSideGhosts.hide();
        darkSideTicking = false;
        return false;
      });
    }
    return darkSide;
  };
  state.darkSide = () => ({ dash: darkSide, ghosts: darkSideGhosts.shown, made: darkSideGhosts.made });
  state.combat = new Combat(connection, online, inventory, character.classIndex, {
    onDamage: (target, texts) => {
      overlay.addNumbers(() => Combat.anchorOf(target, 0), texts);
      if (texts.some((t) => t.text !== 'MISS')) {
        if (target !== online.hero && texts.some((t) => t.scale >= 50)) mobileBridge.haptic('crit');
        else if (target === online.hero) mobileBridge.haptic('hit');
      }
      if (target.dead) return;
      if (target.kind === 'player' || target === online.hero) sounds.playerHurt(target === online.hero ? character.classIndex : target.classIndex ?? 0, false);
      else {
        // SetPlayerShock: a player-shaped monster screams as a player, a skeleton rattles; the set plays for all.
        if (target.skeletonShape) sounds.play('SOUND_BONE1');
        else if (target.playerShaped) sounds.playerHurt(target.classIndex ?? 0, false);
        sounds.monster(target, { moment: 'hit', animation: 'shock' }, online.hero);
      }
    },
    onMessage: (text) => chat.add(text, 'system'),
    onTargetChanged: (target) => overlay.showTarget(target),
    // Arrows leave the bow a moment into the swing (CreateArrow); archers among the monsters shoot theirs.
    onSwing: (actor, target, look) => {
      if (actor.skeletonShape) sounds.play(Math.random() < 0.5 ? 'SOUND_BRANDISH_SWORD01' : 'SOUND_BRANDISH_SWORD02');
      else if (actor.playerShaped) sounds.swing(actor.equipment?.rightHand ?? null, actor.equipment?.leftHand ?? null);
      if (actor.kind === 'monster' || actor.playerShaped) sounds.monster(actor, { moment: 'attack', animation: 'attack1' }, online.hero);
      else if (look) sounds.swing(look.rightHand, look.leftHand);
      else sounds.swing(actor.equipment?.rightHand ?? null, actor.equipment?.leftHand ?? null);
      const hand = (item: { group: number; number: number } | null | undefined) => (item ? { group: item.group, number: item.number } : null);
      const kinds = look ? arrowKindsForWeapons(look.rightHand, look.leftHand)
        : actor.kind === 'player' ? arrowKindsForWeapons(hand(actor.equipment?.rightHand), hand(actor.equipment?.leftHand))
        : actor.monsterNumber !== null ? arrowKindsForMonster(actor.monsterNumber, target !== null) : [];
      if (!kinds.length || !target) return;
      setTimeout(() => { for (const kind of kinds) void projectiles.shoot(actor, target, kind, { fenrir: look?.mount === 'fenrir' }); }, ARROW_RELEASE_DELAY_SECONDS * 1000);
    },
    onKilled: (dead) => {
      deaths.died(dead, dead.kind === 'player' && !dead.transformed ? null : dead.monsterNumber);
      if (dead === online.hero) {
        talismans.heroDied();
        state.powerSaver?.exit('dead');
      }
      if (dead.kind === 'player' || dead === online.hero) sounds.playerHurt(dead === online.hero ? character.classIndex : dead.classIndex ?? 0, true);
      else {
        // SetPlayerDie: a skeleton (and the Death Cow) bursts into bones; another player-shaped one screams.
        if (dead.skeletonShape || dead.monsterModel === 'MONSTER_MODEL_DEATH_COW') {
          dead.group.visible = false;
          const at = dead.group.position.clone();
          effects.createEffect('bone1', at, new THREE.Vector3(0, 0, THREE.MathUtils.radToDeg(dead.angle)), new THREE.Vector3(dead.light.r, dead.light.g, dead.light.b));
          for (let j = 0; j < 10; j++) effects.createEffect('bone2', at, new THREE.Vector3(0, 0, THREE.MathUtils.radToDeg(dead.angle)), new THREE.Vector3(dead.light.r, dead.light.g, dead.light.b));
          sounds.play('SOUND_BONE2');
        } else if (dead.playerShaped) sounds.playerHurt(dead.classIndex ?? 0, true);
        sounds.monster(dead, { moment: 'death', animation: 'die' }, online.hero);
      }
    },
    onHeroAttacked: (attacker) => state.autoPlay?.attackedBy(attacker),
    onSkill: (caster, castSkill, target, cell) => {
      sounds.skill(castSkill);
      if (caster === online.hero) mobileBridge.haptic('skill');
      const skill = skillEffectOf(castSkill);
      // Triple Shot's fan of arrows goes through the arrows' own layer (CreateArrows).
      const hands = caster === online.hero
        ? { right: inventory.items.get(0), left: inventory.items.get(1) }
        : { right: caster.equipment?.rightHand ?? undefined, left: caster.equipment?.leftHand ?? undefined };
      const kinds = arrowKindsForWeapons(hands.right ? { group: hands.right.group, number: hands.right.number } : null, hands.left ? { group: hands.left.group, number: hands.left.number } : null);
      if (caster === online.hero && (castSkill === 263 || castSkill === 559)) {
        // UseSkillRagefighter: m_sTargetIndex is the selected target (or none); RageCreateEffect starts the afterimages anew.
        const dash = heroDarkSide();
        dash.mainTarget = target ? ownerFromCharacter(target) : null;
        dash.clearDummies();
        darkSideGhosts.prepare(online.hero);
      }
      const perf = performanceFlags();
      if (caster !== online.hero && caster.kind === 'player' && (perf.hideOtherPlayers || perf.reducedEffects)) return;
      // The rank 6-9 master skills with Season 9 effects of their own.
      if (playMasterActiveEffect(effects, castSkill, ownerFromCharacter(caster), target ? ownerFromCharacter(target) : null, cell)) return;
      if (isNewSkill(skill)) { playNewSkillEffect(effects, skill, ownerFromCharacter(caster), target ? ownerFromCharacter(target) : null); return; }
      playSkillEffect(effects, skill, ownerFromCharacter(caster), target ? ownerFromCharacter(target) : null, {
        shootArrow: (angleOffsetDegrees) => { if (target) for (const kind of kinds) void projectiles.shoot(caster, target, kind, { angleOffsetDegrees }); },
        bowNumbers: { rightHand: hands.right?.number, leftHand: hands.left?.number },
        cell,
        casterIsHero: caster === online.hero,
        summonBookLevel: caster === online.hero ? inventory.items.get(1)?.level ?? 0 : caster.equipment?.leftHand?.glowLevel ?? 0,
        // GetFenrirType: the horn's look (helperVariant 1 black, 2 blue, 3 gold; else red).
        fenrirColor: [1, 0, 2, 3][caster.equipment?.pet?.variant ?? 0] ?? 1,
      });
    },
    onDarkSideTargets: (_skill, ids) => {
      const named = heroDarkSide().setTargets(ids, (id) => {
        const found = id === online.playerId ? online.hero : online.characters.get(id & 0x7fff);
        return found ? ownerFromCharacter(found) : null;
      });
      if (named) sounds.play('SOUND_RAGESKILL_DARKSIDE_ATTACK');
      return named;
    },
    onRageAttack: (caster, castSkill, target) => {
      if (caster !== online.hero || (castSkill !== 263 && castSkill !== 559)) return;
      const dash = heroDarkSide();
      dash.attackTime = 1; // ReceiveStraightAttack: sc->AttackTime = 1
      dash.mainTarget = target ? ownerFromCharacter(target) : null;
      darkSideGhosts.prepare(online.hero);
    },
    onSkillHit: (caster, castSkill, target) => {
      const perf = performanceFlags();
      if (caster !== online.hero && caster.kind === 'player' && (perf.hideOtherPlayers || perf.reducedEffects)) return;
      playSkillHit(effects, masterSkillToBaseSkill(castSkill), ownerFromCharacter(caster), ownerFromCharacter(target));
    },
    onChainLightning: (caster, _skill, targets) => {
      const perf = performanceFlags();
      if (caster !== online.hero && caster.kind === 'player' && (perf.hideOtherPlayers || perf.reducedEffects)) return;
      playChainLightning(effects, ownerFromCharacter(caster), targets.map(ownerFromCharacter));
    },
    onHeroDied: () => {
      chat.add('You died.', 'system');
      itemWindows.heroDied();
      state.cashShop?.close();
      quests?.closeAll();
      mobileBridge.haptic('death');
    },
    onRespawn: async (map, x, y) => {
      deaths.revived(online.hero);
      online.goal = null;
      online.followId = null;
      online.clearCharacters();
      state.ground?.clear();
      if (map !== state.mapNumber) { dockCoordinator?.closeNpcWindows(); await loadMap(map); online.world = state.world!; }
      if (inChaosCastle(map) !== state.hero!.chaosCastle) await dressHero(character.classIndex);
      state.hero!.placeAt(x, y);
    },
  });
  // Using items: Q W E R and the HUD's potion slots, a right click in the bag.
  const itemUser = new ItemUser(connection, inventory, (text) => chat.add(text, 'system'));
  itemUser.onUsed = (item) => {
    sounds.used(item);
    mobileBridge.haptic(item.group === 14 ? 'potion' : 'click');
  };
  stats.onChange((change) => { if (change === 'levelUp') sounds.levelUp(); });
  sounds.audio.stopMusic(loginMusic(false)); // the login theme stops on entering the world
  const useHotkey = (slot: number) => {
    if (online.hero.dead) return;
    const bagSlot = hotkeys.slotOf(slot, inventory.items);
    if (bagSlot !== null) itemUser.use(bagSlot);
  };
  const inSafeZone = () => {
    const { x, y } = online.hero.cell;
    return state.world ? (state.world.flags[y * TERRAIN_SIZE + x] & TerrainFlag.SAFEZONE) !== 0 : false;
  };
  const talismans = new Talismans(connection, {
    place: () => ({ map: state.mapNumber ?? 0, x: online.hero.cell.x, y: online.hero.cell.y }),
    confirm: (text) => confirmInGame(text),
    message: (text) => { void messageInGame(text); },
    use: (slot, item) => { if (!online.hero.dead && inventory.items.get(slot) === item) itemUser.use(slot); },
  });
  const onBagRightClick = (slot: number, item: Parameters<typeof rightClickBagItem>[1]) => rightClickBagItem(slot, item, {
    inventory, user: itemUser, classIndex: character.classIndex, level: stats.level, strength: stats.strength, energy: stats.energy,
    safeZone: inSafeZone(), message: (text) => chat.add(text, 'system'),
    heroCell: () => (online.hero.dead ? null : { ...online.hero.cell }),
    sell: (slot, item) => itemWindows.sell(slot, item),
    talisman: (slot, item) => !online.hero.dead && talismans.tryUse(slot, item),
    confirm: (text) => confirmInGame(text),
    choose: (title, options, cancelLabel) => chooseInGame(title, options, cancelLabel ?? 'Cancel'),
  });
  itemWindows.bag.onRightClick = onBagRightClick;
  itemWindows.extension.onRightClick = onBagRightClick;
  itemWindows.message = (text) => chat.add(text, 'system');
  // Trading with other players (CTrade): requests, the trade window, its packets.
  state.trade = new Trade({
    connection, inventory, itemWindows,
    message: (text) => chat.add(text, 'system'),
    confirm: (text) => confirmInGame(text),
    level: () => stats.level, heroName: () => character.name,
    playerName: (id) => online.characters.get(id)?.name,
  });
  // The chaos machine and the other mix NPCs (CMixInventory).
  state.chaosMachine = new ChaosMachine({ connection, inventory, itemWindows, message: (text) => chat.add(text, 'system'),
    confirm: (text) => confirmInGame(text), level: () => stats.level, play: (id) => sounds.audio.play(id),
    beforeOpen: () => dockCoordinator?.willOpen('inventory_secondary', false),
    character: () => ({ classIndex: character.classIndex, level: stats.level, strength: stats.strength, agility: stats.agility, vitality: stats.vitality, energy: stats.energy, leadership: stats.leadership, maxLife: stats.maxLife, maxMana: stats.maxMana }) });
  // David's exchange of tickets and refining of lucky armors (CLuckyItemWnd).
  new LuckyItemMachine({ connection, inventory, itemWindows, message: (text) => chat.add(text, 'system'),
    confirm: (text) => confirmInGame(text), play: (id) => sounds.audio.play(id),
    beforeOpen: () => dockCoordinator?.willOpen('inventory_secondary', false) });
  installExtraNpcWindows({
    inventory,
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    onPacket: (listener) => connection.onPacket(listener),
    message: (text) => chat.add(text, 'system'),
    loadItemNames: loadTooltipData,
    mapNumber: () => state.mapNumber ?? null,
    click: () => sounds.click(),
    itemName: (group, number) => { const item = itemOfCode(group * 512 + number); return item ? itemNameText(item) : ''; },
  });
  // The personal store: the own store (S, /personalshop), others' stores (/purchase), the titles over the heads.
  state.personalShop = new PersonalShop({ connection, inventory, itemWindows, message: (text) => chat.add(text, 'system'), confirm: confirmInGame, level: () => stats.level, heroName: character.name, heroId: () => online.playerId, characters: () => online.characters, hero: () => online.hero, mapNumber: () => state.mapNumber ?? 0, camera, canvas: ui.canvas, root, tooltipCharacter: () => ({ classIndex: character.classIndex, level: stats.level, strength: stats.strength, agility: stats.agility, vitality: stats.vitality, energy: stats.energy, leadership: stats.leadership, maxLife: stats.maxLife, maxMana: stats.maxMana }) });
  earlyPackets.forEach((bytes) => state.personalShop?.handle(bytes));
  const coordinator = new RightDockCoordinator({
    applyToItemWindows: (dockedRight, widthPx) => {
      itemWindows.dockedRight = dockedRight;
      itemWindows.dockedRightWidth = widthPx;
      itemWindows.placeAll();
    },
    leftColumnsWidth: () => itemWindows.leftColumnsWidth,
    closeOnboarding: () => { if (state.onboarding?.isOpen) state.onboarding.close(); },
    closeExternal: (fromPlayer) => state.fieldEvents?.senior.window.close(fromPlayer),
  });
  dockCoordinator = coordinator;
  coordinator.register('inventory', { isOpen: () => itemWindows.bag.isOpen, close: () => itemWindows.closeAll() });
  coordinator.register('inventory_extension', { isOpen: () => itemWindows.extension.isOpen, close: () => { if (itemWindows.extension.isOpen) { itemWindows.extension.close(); itemWindows.placeAll(); } } });
  coordinator.register('inventory_secondary', {
    isOpen: () => itemWindows.vault.isOpen || itemWindows.shop.isOpen || itemWindows.trade.isOpen || itemWindows.docked.some((d) => d.window.isOpen),
    close: () => { itemWindows.closeSecondary(); },
  });
  itemWindows.onWillOpen = (kind) => {
    coordinator.willOpen(kind === 'bag' ? 'inventory' : kind === 'extension' ? 'inventory_extension' : 'inventory_secondary', kind !== 'secondary');
  };
  const closeGroupA = (except?: 'cashShop' | 'quests', fromPlayer = false) => {
    if (except === 'cashShop') coordinator.closeGroupA('cash_shop', fromPlayer);
    else if (except === 'quests') coordinator.closeGroupA(['my_quest', 'npc_dialogue', 'quest_progress', 'quest_progress_etc', 'npc_quest'], fromPlayer);
    else coordinator.closeGroupA(undefined, fromPlayer);
  };
  // The cash shop (X or the HUD's shop button), with HNMO's free coins.
  state.cashShop = new CashShop({ connection, heroName: character.name, safeZone: inSafeZone, walking: () => online.hero.isWalking, realm: () => parseLaunchSeason(playedServer?.column), closeOthers: () => closeGroupA('cashShop', true), onToggle: (open) => state.hud?.setCashShopOpen(open), onAvailable: () => state.hud?.setCashShopShown(true), click: () => sounds.click() });
  coordinator.register('cash_shop', { isOpen: () => state.cashShop?.isOpen ?? false, close: () => state.cashShop?.close() });
  earlyPackets.forEach((bytes) => state.cashShop?.handle(bytes));
  // Jewels: a jewel dropped on an item is used on it (ConsumeItemRequest with the target slot).
  const onBagDropOnItem: typeof itemWindows.bag.onDropOnItem = (from, slot, target) => {
    if (from.storage !== 0 || from.slot < 12) return false;
    const applies = jewelApplies(from.item, target);
    if (!applies) return false;
    if (applies === 'confirm' && !window.confirm(translate("Would you like to repair Fenrir's horn?") ?? "Would you like to repair Fenrir's horn?")) return true;
    itemUser.use(from.slot, slot);
    return true;
  };
  itemWindows.bag.onDropOnItem = onBagDropOnItem;
  itemWindows.extension.onDropOnItem = onBagDropOnItem;
  // What "repair all" costs at a repair shop (RepairAllGold, the NPC's price).
  void loadItemValueData().then(() => { itemWindows.shop.repairAllCost = () => repairAllCost(inventory.items, false); itemWindows.refresh(); })
    .catch((error: unknown) => console.warn('Item prices', error));
  // The smiths and weapon merchants also repair (SetRepairShop: Eo, Zienna, Hanzo, Rhea, Bolo).
  online.onCharactersCleared = () => {
    speechBalloons.clear();
    updateLabels();
  };
  online.onObjectMessage = (speaker, _id, message) => showSpeechBalloon(speaker, message);
  online.onTalk = (npc) => { itemWindows.shop.repairShop = [243, 246, 251, 416, 578].includes(npc.monsterNumber ?? -1); };
  inventory.onChange((what) => { if (what === 'buyFailed') chat.add(localText('You cannot buy this item.'), 'system'); });
  window.addEventListener('keydown', (event) => {
    if (isTyping(event)) return;
    const slot = HOTKEY_LETTERS.indexOf(event.key.toUpperCase() as typeof HOTKEY_LETTERS[number]);
    if (slot < 0 || event.altKey || event.metaKey) return; // with Shift too: players hold it to stand still
    event.preventDefault();
    if (event.ctrlKey) {
      // Ctrl + Q/W/E/R over a bag item binds the key to it (CMyInventory::UpdateKeyEvent).
      const hovered = (itemWindows.bag.isOpen ? itemWindows.bag.hoverSlot : null)
        ?? (itemWindows.extension.isOpen ? itemWindows.extension.hoverSlot : null);
      const item = hovered !== null && hovered >= 12 ? inventory.items.get(hovered) : undefined;
      if (item) hotkeys.bind(slot, item);
      return;
    }
    if (!event.repeat) useHotkey(slot);
  });
  // The character window (C): the rightmost docked window; the inventory moves left of it while it's open.
  const petInfoWindow = new PetInfoWindow({
    connection,
    earlyPackets,
    inventory,
    stats,
    click: () => sounds.click(),
    dockRight: () => coordinator.rightOffsetFor('pet'),
    dockTotalWidth: () => coordinator.totalRowWidth(),
    onOpen: () => {
      coordinator.willOpen('pet', true);
      if (!characterWindow.isOpen) void characterWindow.open();
    },
    onToggle: (open) => coordinator.setOpen('pet', open, petInfoWindow.dockedWidth),
  });
  const dockedRightPx = () => itemWindows.columnsWidth;
  let buffStrip: BuffStrip | null = null;
  let partyList: PartyList | null = null;
  const syncHudDocking = () => {
    buffStrip?.place();
    partyList?.place();
    state.addStats?.place();
  };
  const prevPlaced = itemWindows.onPlaced;
  itemWindows.onPlaced = () => {
    prevPlaced();
    coordinator.repositionRightDocked();
    syncHudDocking();
  };
  const isVi = currentLanguage() === 'vi';
  const activeServerName = formatCharacterServerTitle({
    groupName: server.meta?.worldLabel || (isVi ? DEFAULT_SERVER_GROUP_NAME_VI : DEFAULT_SERVER_GROUP_NAME),
    channel: (server.id % 20) + 1,
    description: server.meta?.description,
    vip: !!server.meta?.vipOnly,
    pvp: server.meta?.pvpEnabled,
  }, isVi);
  const characterWindow = new CharacterWindow({
    connection, stats, inventory, classIndex: character.classIndex, classNumber: character.classNumber, classLevel: classStepFromNumber(character.classNumber) + 1, name: character.name, serverName: activeServerName,
    currentSkill: () => skills.skillAt(skills.current),
    pkLevel: () => stats.heroState,
    dockRight: () => coordinator.rightOffsetFor('character'),
    dockTotalWidth: () => coordinator.totalRowWidth(),
    dockMetrics: () => (itemWindows.bag.isOpen ? { totalWidth: itemWindows.columnsWidth, height: itemWindows.dockedRowHeight } : null),
    onPlaced: () => state.addStats?.place(),
    onOpen: () => coordinator.willOpen('character', true),
    onQuest: () => quests.toggleMyQuest(),
    onPet: () => { void petInfoWindow.toggle(); },
    onToggle: (open) => {
      if (!open) petInfoWindow.close();
      state.addStats?.setCharacterWindowOpen(open);
      state.hud?.setOpenStates({ character: open });
      state.hud?.setAlertStates({ character: stats.levelUpPoints > 0 && !open });
      state.hud?.syncQuestBlink();
      coordinator.setOpen('character', open, characterWindow.dockedWidth);
    },
  });
  coordinator.register('character', {
    slotOrder: 0,
    isOpen: () => characterWindow.isOpen,
    dockedWidth: () => characterWindow.dockedWidth,
    dockedHeight: () => characterWindow.dockedHeight,
    close: () => characterWindow.close(),
    place: () => characterWindow.place(),
  });
  coordinator.register('pet', {
    slotOrder: 10,
    isOpen: () => petInfoWindow.isOpen,
    dockedWidth: () => petInfoWindow.dockedWidth,
    dockedHeight: () => petInfoWindow.dockedHeight,
    close: () => petInfoWindow.close(),
    place: () => petInfoWindow.place(),
  });
  itemWindows.dockedRightWidth = () => coordinator.rightOccupiedWidth();
  itemWindows.dockedRightHeight = () => coordinator.rightMaxHeight();
  window.addEventListener('keydown', (event) => {
    if (isTyping(event)) return;
    if (isPlainKey(event, 'C')) { event.preventDefault(); void characterWindow.toggle(); }
  });
  const toggleFriends = () => {
    if (eventOfMap(state.mapNumber ?? null) === 'chaosCastle') return;
    if (stats.level < 6) {
      chat.add("You must be at least level 6 to use the 'My Friend' function.", 'system');
      sounds.click();
      return;
    }
    void state.social?.friendWindow.toggle();
  };
  itemWindows.onBagToggle = (open) => {
    state.hud?.setOpenStates({ inventory: open });
    coordinator.repositionRightDocked();
    syncHudDocking();
  };
  state.hud = new Hud(stats, {
    inventory: () => { void itemWindows.toggle(); },
    character: () => { void characterWindow.toggle(); },
    menu: () => { void state.windowMenu?.toggle(); },
    friends: toggleFriends,
    cashShop: () => { void state.cashShop?.toggle(); },
    party: () => { void state.partyWindow?.toggle(); },
    guild: () => { void state.social?.guildWindow.toggle(); },
    command: () => { void state.commandWindow?.toggle(); },
  }, {
    item: (slot) => { const bagSlot = hotkeys.slotOf(slot, inventory.items); return bagSlot === null ? null : inventory.items.get(bagSlot) ?? null; },
    count: (slot) => hotkeys.count(slot, inventory.items),
    use: useHotkey,
  });
  const hud = state.hud;
  let lastHeartMs = 0;
  stats.onChange(() => {
    hud.setAlertStates({ character: stats.levelUpPoints > 0 && !characterWindow.isOpen });
    const now = performance.now();
    if (!online.hero.dead && stats.life > 0 && stats.maxLife > 0 && (stats.life / stats.maxLife) < 0.2 && now - lastHeartMs >= 1200) {
      lastHeartMs = now;
      sounds.play('SOUND_HEART');
    }
  });
  // The buff strip: the hero's buffs; hover for what they do, right-click to cancel a skill's buff.
  buffStrip = new BuffStrip({
    active: () => [...buffs.of(playerId), ...(state.guildLevels?.activeBuffs() ?? [])],
    secondsLeft: (buff) => buffs.secondsLeft(buff),
    tooltip: (lines, box) => {
      if (!lines || !box) { itemWindows.tooltip.hide(); return; }
      void itemWindows.tooltip.showLines(lines, { left: box.left, top: box.top, width: box.width, height: box.height });
    },
    cancel: (skill, name) => {
      if (window.confirm(translate(`Do you want to cancel the ${name} skill?`) ?? `Do you want to cancel the ${name} skill?`)) connection.send('ClientToServer', 'MagicEffectCancelRequest', { SkillId: skill, PlayerId: playerId });
    },
    skillName: (skill) => skillInfo(skill)?.name ?? `Skill ${skill}`,
    dockedRight: dockedRightPx,
  });
  buffs.onChange((id) => { if (id === playerId) buffStrip?.refresh(); });
  const buffStripReady = buffStrip.open();
  // Auto play (the desktop's helper): Home starts and stops it, the bar shows where the hero is.
  const autoPlay = new AutoPlay(connection, {
    hero: () => online.hero,
    inSafeZone,
    monsters: () => online.characters.values(),
    cast: (skill, target) => state.combat?.cast(target, { ...target.cell }, skill) ?? false,
    attack: (target) => state.combat?.attack(target),
    busy: () => (state.combat?.busy ?? false) || online.hero.isPlayingOnce,
    skillUsable: (skill) => [...skills.skills.values()].includes(skill) && skillRequirementsMet(skill, stats, character.classIndex) && isCastleSiegeSkillAllowed(skill, Boolean(state.fieldEvents?.siege.battleStarted)),
    knowsSkill: (skill) => [...skills.skills.values()].includes(skill),
    // The helper picks its next action itself after a support cast (CastSkill's Attacking = -1).
    castSupport: (skill, target) => {
      const combat = state.combat;
      if (!combat?.castable(skill)) return false;
      combat.cancel();
      return combat.cast(target, { ...target.cell }, skill);
    },
    actionBusy: () => online.hero.isWalking || online.hero.isPlayingOnce || (state.combat?.casting ?? false),
    hasBuff: (who, buff) => buffs.has(who === online.hero ? playerId : who.id, buff),
    party: () => (state.party?.members ?? []).map((member) => ({
      healthStep: member.healthStep,
      character: member.name === character.name ? online.hero : [...online.characters.values()].find((c) => c.kind === 'player' && c.name === member.name) ?? null,
    })),
    life: () => stats.life, maxLife: () => stats.maxLife, money: () => inventory.money,
    drinkHealingPotion: () => {
      for (const type of itemTypesInUseOrder('healingPotion')) {
        const slot = findItemReverse(inventory.items, type, -1);
        if (slot !== null) return itemUser.use(slot);
      }
      return false;
    },
    drops: () => [...(state.ground?.drops.values() ?? [])],
    pickUp: (id) => { const drop = state.ground?.drops.get(id); if (drop) state.ground!.pickUp(drop); },
    pickingUp: () => state.ground?.pickingUp ?? false,
    walkTo: (cell) => online.walkTo(cell),
    worn: () => {
      const result: { slot: number; percent: number; cost: number }[] = [];
      for (let slot = 0; slot < 12; slot++) {
        if (!isRepairedWithAll(slot)) continue; // the pet cannot be self-repaired away from an NPC
        const item = inventory.items.get(slot);
        if (!item) continue;
        try {
          const max = maxDurability(item);
          if (max > 0) result.push({ slot, percent: Math.ceil((item.durability * 100) / max), cost: repairCost(item, true) });
        } catch { /* prices not loaded yet */ }
      }
      return result;
    },
    repair: (slot) => inventory.repair(slot, true),
    itemName: (item) => itemName(item.group, item.number),
    isJewel: (item) => itemDefinition(item.group, item.number)?.tags?.includes('jewel') ?? false,
    message: (text) => chat.add(text, 'system'),
    lootFilter: () => loadAutoLootFilter(),
    allowAncient: () => currentSeason() !== 'classic',
    isBlocked: (x, y) => {
      const flags = state.world?.flags;
      if (!flags || x < 0 || y < 0 || x >= TERRAIN_SIZE || y >= TERRAIN_SIZE) return true;
      return (flags[y * TERRAIN_SIZE + x] & (TerrainFlag.NOMOVE | TerrainFlag.NOGROUND)) !== 0;
    },
    isWall: (x, y) => {
      const flags = state.world?.flags;
      if (!flags || x < 0 || y < 0 || x >= TERRAIN_SIZE || y >= TERRAIN_SIZE) return true;
      return (flags[y * TERRAIN_SIZE + x] & TerrainFlag.NOMOVE) !== 0;
    },
    isRanged: () => {
      const bow = equippedBowType({ rightHand: inventory.items.get(0) ?? null, leftHand: inventory.items.get(1) ?? null });
      if (bow !== BowType.NONE) return true;
      const attackSkill = autoPlayConfig.skills.find((s) => s > 0 && helperBuffOf(s) === null);
      return attackSkill ? (skillInfo(attackSkill)?.distance ?? 0) > 2 : false;
    },
  });
  // The settings: the desktop's defaults until the server's copy arrives (MuHelperConfigurationData).
  let autoPlayConfig: AutoPlayConfig = initialAutoPlayConfig();
  autoPlay.setConfig(autoPlayConfig);
  state.autoPlay = autoPlay;
  const autoPlayPrefs = new AutoPlayPrefsClient(
    (frame) => { connection.sendBytes(frame); },
    (msg) => { chat.add(msg, 'system'); },
  );
  const settingsWindow = new AutoPlaySettingsWindow({
    skills, classIndex: character.classIndex, config: () => autoPlayConfig,
    prefs: autoPlayPrefs,
    onSave: (config) => {
      autoPlayConfig = config;
      autoPlay.setConfig(config);
      connection.send('ClientToServer', 'MuHelperSaveDataRequest', { HelperData: encodeAutoPlayConfig(config) });
    },
    onSendOffLevel: () => {
      const vi = currentLanguage() === 'vi';
      if (inSafeZone()) {
        chat.add(
          vi
            ? 'Không thể bật /offlevel trong vùng an toàn. Hãy ra ngoài thành rồi thử lại.'
            : 'Cannot start /offlevel inside a safe zone. Leave town and try again.',
          'system',
        );
        return;
      }
      const question = vi
        ? 'Bắt đầu Tự động chơi khi đã thoát game (/offlevel)?'
        : 'Start Auto Play after you leave the game (/offlevel)?';
      void confirmInGame(question).then((yes) => {
        if (!yes) return;
        // Always save the staged window settings first (even if Auto Play is already running),
        // matching desktop MuHelperConfigWindow.cpp:688-692.
        settingsWindow.save();
        if (!autoPlay.active) {
          autoPlay.requestStart();
        }
        connection.send('ClientToServer', 'PublicChatMessage', { Character: character.name, Message: '/offlevel' });
        chat.add(vi ? 'Đã gửi lệnh /offlevel an toàn.' : 'Sent /offlevel command cleanly.', 'system');
      });
    },
    onApply: (config) => autoPlay.setConfig(config),
    onMessage: (text) => chat.add(text, 'system'),
    dockRight: () => coordinator.rightOffsetFor('mu_helper'),
    dockTotalWidth: () => coordinator.totalRowWidth(),
    onBeforeOpen: () => coordinator.willOpen('mu_helper', true),
    onToggle: (open, width) => coordinator.setOpen('mu_helper', open, width),
  });
  coordinator.register('mu_helper', {
    slotOrder: 1,
    isOpen: () => settingsWindow.isOpen,
    dockedWidth: () => settingsWindow.dockedWidth,
    close: () => settingsWindow.close(),
    place: () => settingsWindow.place(),
  });
  state.settingsWindow = settingsWindow;
  const applyServerConfig = (bytes: Uint8Array) => {
    if (bytes[0] !== 0xc2 || bytes[3] !== 0xae || bytes.length < 4 + AUTO_PLAY_DATA_LENGTH) return;
    autoPlayConfig = decodeAutoPlayConfig(bytes.subarray(4, 4 + AUTO_PLAY_DATA_LENGTH));
    autoPlay.setConfig(autoPlayConfig);
    settingsWindow.load(autoPlayConfig);
  };
  connection.onPacket(applyServerConfig);
  earlyPackets.forEach(applyServerConfig);
  const applyAutoPlayPrefs = (bytes: Uint8Array) => { autoPlayPrefs.handlePacket(bytes); };
  connection.onPacket(applyAutoPlayPrefs);
  earlyPackets.forEach(applyAutoPlayPrefs);
  autoPlayPrefs.query();
  const autoPlayBar = new AutoPlayBar({ settings: () => { void settingsWindow.toggle(); }, toggle: () => autoPlay.toggle() });
  state.autoPlayBar = autoPlayBar;
  const autoPlayBarReady = autoPlayBar.open();
  // The move window (M): the warp list; a click warps (WarpCommandRequest).
  const moveWindow = new MoveWindow({
    check: () => ({
      classIndex: character.classIndex, level: stats.level, money: inventory.money, outlaw: isOutlawHeroState(stats.heroState),
      wings: inventory.items.get(7), helper: inventory.items.get(8), rings: [inventory.items.get(10), inventory.items.get(11)],
    }),
    warp: (warp) => connection.send('ClientToServer', 'WarpCommandRequest', { CommandKey: moveCommandKey, WarpInfoIndex: warp.index }),
  });
  window.addEventListener('keydown', (event) => {
    if (isTyping(event)) return;
    if (isPlainKey(event, 'M')) { event.preventDefault(); void moveWindow.toggle(); }
  });
  inventory.onChange(() => moveWindow.refresh());
  stats.onChange(() => moveWindow.refresh());
  // Gates you walk into (CheckGate): the server takes the hero through (EnterGateRequest).
  state.gates = new GateWatcher({
    hero: () => state.hero && state.mapNumber !== null ? {
      map: state.mapNumber, x: state.hero.cell.x, y: state.hero.cell.y, level: stats.level, classIndex: character.classIndex,
      helper: inventory.items.get(8), wings: inventory.items.get(7),
    } : null,
    busy: () => mapsLoading > 0,
    enter: (gate) => connection.send('ClientToServer', 'EnterGateRequest', { GateNumber: gate, TeleportTargetX: 0, TeleportTargetY: 0 }),
    message: (text) => chat.add(text, 'system'),
    realm: columnOf(server),
  });
  // The mini map (Tab): the whole map with its NPCs and gates, the hero's arrow in the middle.
  const miniMap = new MiniMap({
    hero: () => state.hero ?? null,
    mapNumber: () => state.mapNumber,
    closed: () => connection.send('ClientToServer', 'CloseNpcRequest', {}),
  });
  state.miniMap = miniMap;
  window.addEventListener('keydown', (event) => {
    if (isTyping(event)) return;
    if (event.key === 'Tab' && !event.ctrlKey && !event.altKey && !event.metaKey) { event.preventDefault(); void miniMap.toggle(); }
  });
  // Ready in the background, so M opens at once (compiling a window's stylesheets takes a while).
  void loadWarps().then(() => prepareDocument('move_command')).then(() => prepareDocument('map_name')).catch((error: unknown) => console.warn('Move window', error));
  // HNMO extras: trips to town, selling junk, the stop timer, alerts.
  const healingCount = () => {
    let count = 0;
    for (const [slot, item] of inventory.items) if (slot >= 12 && itemDefinition(item.group, item.number)?.tags?.includes('healingPotion')) count += item.durability;
    return count;
  };
  const autoPlayExtras = new AutoPlayExtras(character.name, {
    active: () => autoPlay.active, start: () => autoPlay.requestStart(), stop: () => { autoPlay.requestStop(); autoPlay.stop(); },
    hero: () => online.hero, mapNumber: () => state.mapNumber, mapWarpName: (map) => mapNameEn(map).toLowerCase(),
    say: (text) => online.say(text), walkTo: (cell) => online.walkTo(cell),
    npcs: () => [...online.characters.values()].filter((c) => c.kind === 'npc'), talkTo: (npc) => online.talkTo(npc),
    shopOpen: () => itemWindows.shop.isOpen && inventory.shop.size > 0, shopItems: () => inventory.shop,
    buy: (slot) => inventory.buy(slot), sell: (slot) => inventory.sell(slot), selling: () => inventory.sellingSlot !== null,
    closeShop: () => itemWindows.closeAll(),
    bagItems: () => [...inventory.items].filter(([slot]) => slot >= 12),
    // "Full": fewer than four free cells left (across main bag + unlocked extensions).
    bagFull: () => inventory.countFreeBagCells(stats.inventoryExtensions) < 4,
    healingPotions: healingCount,
    isHealingPotion: (item) => itemDefinition(item.group, item.number)?.tags?.includes('healingPotion') ?? false,
    // Kept: everything but plain weapons and armour (groups 0-11) that aren't expensive or unsellable.
    isKeeper: (item) => item.group > 11 || isHighValue(item) || isSellingBan(item),
    message: (text) => chat.add(text, 'system'),
    life: () => stats.life,
    maxLife: () => stats.maxLife,
    mana: () => stats.mana,
    maxMana: () => stats.maxMana,
    drinkManaPotion: () => {
      for (const type of itemTypesInUseOrder('manaPotion')) {
        const slot = findItemReverse(inventory.items, type, -1);
        if (slot !== null) return itemUser.use(slot);
      }
      return false;
    },
    isManaPotion: (item) => itemDefinition(item.group, item.number)?.tags?.includes('manaPotion') ?? false,
    manaPotions: () => {
      let count = 0;
      for (const [slot, item] of inventory.items) if (slot >= 12 && (itemDefinition(item.group, item.number)?.tags?.includes('manaPotion') ?? false)) count += Math.max(1, item.durability);
      return count;
    },
    shield: () => stats.shield,
    maxShield: () => stats.maxShield,
    drinkSdPotion: () => {
      for (const number of [133, 37, 36, 35]) {
        const slot = findItemReverse(inventory.items, 14 * 512 + number, -1);
        if (slot !== null) return itemUser.use(slot);
      }
      return false;
    },
    experience: () => stats.experience,
    money: () => inventory.money,
    hasJewels: () => [...inventory.items].some(([slot, item]) => slot >= 12 && (itemDefinition(item.group, item.number)?.tags?.includes('jewel') ?? false)),
    depositAllJewels: () => {
      connection.send('ClientToServer', 'HnmoJewelBankCommand', { Action: 3, Slot: 0, Amount: 0, Key: '' });
      return true;
    },
    monsters: () => online.characters.values(),
    huntingRange: () => autoPlayConfig.huntingRange,
    setOrigin: (cell) => autoPlay.setOrigin(cell),
    applyUltimateHooks: (hooks) => autoPlay.setUltimateHooks(hooks),
  }, playedServer?.column);
  state.autoPlayExtras = autoPlayExtras;
  const onAutoPickSkills = () => {
    if (!autoPlayExtras.isFeatureAllowed('autoPickSkills')) {
      chat.add(currentLanguage() === 'vi' ? 'Autoplay: Tự chọn Skill hiện đang tắt hoặc yêu cầu VIP.' : 'Autoplay: Auto-Pick Skills is disabled or requires VIP.', 'system');
      return false;
    }
    const learned = [...skills.skills.values()];
    if (learned.length === 0) { chat.add('No learned skills to auto-pick yet.', 'system'); return false; }
    const next = { ...autoPlayConfig, skills: [...autoPlayConfig.skills] as [number, number, number], buffs: [...autoPlayConfig.buffs] as [number, number, number] };
    const buffList = learned.filter((s) => helperBuffOf(s) !== null);
    const attackList = learned.filter((s) => helperBuffOf(s) === null);
    if (next.skills[0] <= 0 && attackList.length > 0) next.skills[0] = attackList[0];
    if (next.skills[1] <= 0 && attackList.length > 1) next.skills[1] = attackList[1];
    let bi = 0;
    for (let i = 0; i < 3 && bi < buffList.length; i++) {
      if (next.buffs[i] <= 0) next.buffs[i] = buffList[bi++];
    }
    autoPlayConfig = next;
    autoPlay.setConfig(next);
    settingsWindow.load(next);
    connection.send('ClientToServer', 'MuHelperSaveDataRequest', { HelperData: encodeAutoPlayConfig(next) });
    chat.add(currentLanguage() === 'vi' ? 'Autoplay: đã tự chọn skill và buff đã học.' : 'Autoplay: picked the learned skills and buffs.', 'system');
    return true;
  };
  const ultimateAutoPlay = new UltimateAutoPlayWindow({
    extras: autoPlayExtras,
    isActive: () => autoPlay.active,
    toggleActive: () => autoPlay.toggle(),
    mapName,
    currentMap: () => state.mapNumber,
    message: (text) => chat.add(text, 'system'),
    onRequestPolicy: () => connection.send('ClientToServer', 'HnmoUltimateAutoPlayRequest', {}),
    onAutoPickSkills,
    onOpenSettings: () => { void settingsWindow.toggleTab(3); },
  });
  settingsWindow.attachExtras({
    extras: autoPlayExtras,
    isActive: () => autoPlay.active,
    onToggleActive: () => autoPlay.toggle(),
    mapName,
    onRequestPolicy: () => connection.send('ClientToServer', 'HnmoUltimateAutoPlayRequest', {}),
    onAutoPickSkills,
    onExtrasSaved: () => { ultimateAutoPlay.refreshPolicy(); },
  });
  state.ultimateAutoPlay = ultimateAutoPlay;
  const applyUltimatePolicy = (bytes: Uint8Array) => {
    // Only F5 57: every packet comes here, and other JSON packets (world bosses, the timetable…) aren't the policy.
    if (bytes.length < 5 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x57) return;
    const pkt = read('ServerToClient', 'HnmoUltimateAutoPlayPolicy', bytes);
    autoPlayExtras.setPolicy(String(pkt.Json ?? ''));
    ultimateAutoPlay.refreshPolicy();
    settingsWindow.refreshPolicy();
  };
  connection.onPacket(applyUltimatePolicy);
  earlyPackets.forEach(applyUltimatePolicy);
  connection.send('ClientToServer', 'HnmoUltimateAutoPlayRequest', {});
  // HNMO's missions window (J): daily and weekly missions, the streak, the login calendar, earned coins.
  const missions = new MissionsWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    itemName: (group, number) => itemName(group, number),
  });
  state.missions = missions;
  connection.onPacket((bytes) => { missions.handle(bytes); });
  // HNMO's world bosses (N): the line on the screen while a boss is alive, the window, the announcements in the chat.
  const worldBosses = new WorldBossWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    itemName: (group, number) => itemName(group, number),
    mapName: (map) => mapName(map),
  });
  state.worldBosses = worldBosses;
  connection.onPacket((bytes) => { worldBosses.handle(bytes); });
  worldBosses.start();
  const catchupCap = new CatchupBanner((name, fields) => connection.send('ClientToServer', name, fields));
  state.catchupCap = catchupCap;
  connection.onPacket((bytes) => { catchupCap.handle(bytes); });
  window.addEventListener('hnmo-catchup-open', () => { catchupCap.open(); });
  connection.onPacket((bytes) => { handleSeasonNineClientState(bytes); });
  requestSeasonNineClientState((name, fields) => connection.send('ClientToServer', name, fields));
  const seasonPlan = new SeasonPlanWindow((name, fields) => connection.send('ClientToServer', name, fields));
  state.seasonPlan = seasonPlan;
  connection.onPacket((bytes) => { seasonPlan.handle(bytes); });
  window.addEventListener('hnmo-season-plan-open', () => { if (!realmFeatures().isClassic) seasonPlan.open(); });
  const leftovers = new LeftoversWindow((name, fields) => connection.send('ClientToServer', name, fields));
  state.leftovers = leftovers;
  connection.onPacket((bytes) => { leftovers.handle(bytes); });
  window.addEventListener('hnmo-leftovers-open', () => { if (!realmFeatures().isClassic) leftovers.open(); });
  const mountChain = new MountChainWindow((name, fields) => connection.send('ClientToServer', name, fields));
  state.mountChain = mountChain;
  connection.onPacket((bytes) => { mountChain.handle(bytes); });
  window.addEventListener('hnmo-mount-chain-open', () => { if (!realmFeatures().isClassic) mountChain.open(); });
  // HNMO's event & boss timetable (H): every event, invasion and world boss with Sydney/local times, maps and drops.
  const eventAlerts = new EventAlertsWindow();
  const timetable = new TimetableWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    onOpenAlerts: () => eventAlerts.open(),
    isAudioMuted: () => sounds.audio.getSettings().muted,
    onReminderAlert: (alert) => {
      if (alert.playChime) sounds.click();
      chat.add(`${alert.title} — ${alert.message}`, 'system');
    },
  });
  window.addEventListener('hnmo-event-alerts-open', () => eventAlerts.open());
  state.timetable = timetable;
  connection.onPacket((bytes) => { timetable.handle(bytes); });
  timetable.start();
  window.addEventListener('hnmo-timetable-open', () => timetable.open());

  // Equipment Inspect (/inspect <Name>, Alt+Right-Click on a player, or target bar Inspect button).
  const equipmentInspect = new EquipmentInspectWindow({
    heroName: () => character.name,
    click: () => sounds.click(),
    onUnavailable: () => {
      overlay.setInspectHandler(undefined);
    },
  });
  const itemExplanation = new ItemExplanationOverlay(document.body, () => ({
    level: stats.level,
    strength: stats.strength,
    dexterity: stats.agility,
    energy: stats.energy,
    vitality: stats.vitality,
    leadership: stats.leadership,
    classIndex: character.classIndex,
    classLevel: classStepFromNumber(character.classNumber) + 1,
  }));
  state.equipmentInspect = equipmentInspect;
  overlay.setInspectHandler(
    (playerName) => { void equipmentInspect.inspect(playerName); },
    currentLanguage() === 'vi' ? 'Xem trang bị' : 'Inspect',
  );
  onLanguageChange(() => {
    if (state.equipmentInspect) {
      overlay.setInspectHandler(
        (playerName) => { void equipmentInspect.inspect(playerName); },
        currentLanguage() === 'vi' ? 'Xem trang bị' : 'Inspect',
      );
    }
  });
  // HNMO's daily lucky number (L): pick a number, view draw odds/prizes and claim waiting jewels.
  const luckyNumber = new LuckyNumberWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
  });
  state.luckyNumber = luckyNumber;
  connection.onPacket((bytes) => { luckyNumber.handle(bytes); });
  luckyNumber.start();
  // HNMO's marriage system (Shift+M, /marry): proposals, Devias Church ceremonies, couple title, hunting bonus.
  const marriage = new MarriageWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
  });
  state.marriage = marriage;
  connection.onPacket((bytes) => { marriage.handle(bytes); });
  marriage.start();
  window.addEventListener('hnmo-marriage-open', () => { if (!realmFeatures().isClassic) marriage.open(); });
  // HNMO's item market (Shift+T, or the NPC the host chose): escrow listings for Zen or CashShop coins.
  const market = new MarketWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
  });
  state.market = market;
  connection.onPacket((bytes) => { market.handle(bytes); });
  window.addEventListener('hnmo-market-open', () => { if (!realmFeatures().isClassic && realmHasWindow('market')) market.open(); });
  // HNMO's bigger stacks (F5 50 / 51): counts on every stack kind, Shift + click splits, unlocks from the vault.
  const itemStacks = new ItemStacks({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
  });
  state.itemStacks = itemStacks;
  connection.onPacket((bytes) => { itemStacks.handle(bytes); });
  setStackCountRule((item) => item.group === 14 || itemStacks.isStackKind(item));
  itemStacks.onChange = () => itemWindows.refresh();
  const splittable = (item: Parameters<typeof itemStacks.isStackKind>[0]): boolean => item.durability > 1 && (item.group === 14 || itemStacks.isStackKind(item));
  const onBagShiftClick: typeof itemWindows.bag.onShiftClick = (slot, item) => { if (!splittable(item)) return false; void itemStacks.split(0, slot, item); return true; };
  itemWindows.bag.onShiftClick = onBagShiftClick;
  itemWindows.extension.onShiftClick = onBagShiftClick;
  itemWindows.vault.onShiftClick = (slot, item) => { if (!splittable(item)) return false; void itemStacks.split(1, slot, item); return true; };
  itemStacks.request();
  // HNMO's vault pages: page buttons above the open vault window (F5 4E / 4F).
  const vaultPages = new VaultPages({
    extra: itemStacks.button,
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    anchor: () => (itemWindows.vault.isOpen && itemWindows.vault.panel ? itemWindows.vault.panel.getBoundingClientRect() : null),
    pageChanged: () => itemWindows.vaultPageChanged(),
    onPlaced: () => state.addStats?.place(),
  });
  state.vaultPages = vaultPages;
  connection.onPacket((bytes) => { vaultPages.handle(bytes); });
  itemWindows.onVaultShown = (shown) => { if (shown) vaultPages.show(); else { vaultPages.hide(); itemStacks.hidePanel(); } };
  const prevVaultPlaced = itemWindows.onPlaced;
  itemWindows.onPlaced = () => {
    prevVaultPlaced();
    vaultPages.place();
  };
  // HNMO's Escrow Contracts (Shift+C, /contract, CommandWindow Contract -> right-click player).
  const escrow = new EscrowWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
  });
  state.escrow = escrow;
  connection.onPacket((bytes) => { escrow.handlePacket(bytes); });
  for (const bytes of earlyPackets) escrow.handlePacket(bytes);
  let escrowEnabled = true;
  window.addEventListener('hnmo-escrow-open', () => {
    if (!escrowEnabled || realmFeatures().isClassic || !realmHasWindow('escrow')) return;
    escrow.open();
  });
  state.powerSaver?.dispose();
  state.powerSaver = new PowerSaverOverlay();
  window.addEventListener('hnmo-power-saver-toggle', () => {
    state.powerSaver?.toggle(powerSaverSnapshot());
  });
  // HNMO Arena (Alt+A, 🏟 in the phone menu): travel to the Arena and back with a one-time ticket (ui/arenaWindow.ts).
  const arena = new ArenaWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    realm: arenaRealm,
    home: () => playedServer,
    heroCell: () => (state.online ? { ...state.online.hero.cell } : null),
    travel: (account, ticket, to) => {
      leavingPage = true;
      setLeaveGuardActive(false);
      const params = new URLSearchParams({ account, ticket, go: to });
      location.hash = params.toString();
      leavePageReload();
    },
  });
  state.arena = arena;
  connection.onPacket((bytes) => { arena.handle(bytes); });
  window.addEventListener('hnmo-arena-open', () => { arena.open(); });
  // Bug reports (Alt/Option+B, the 🐞 button under the top bar's ⚙ on PCs and Macs, 🐞 in the phone menu): to the server's owner, who may send them on to the HNMO developer.
  const bugReports = new BugReportWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    details: () => ({ map: state.mapNumber, server: playedServer ? `${playedServer.column} ${playedServer.serverId}` : null }),
  });
  state.bugReports = bugReports;
  connection.onPacket((bytes) => { bugReports.handle(bytes); });
  window.addEventListener('hnmo-bug-report-open', () => { bugReports.open(); });
  // VIP shares the website's reviewed offers and stable retry identifier, using the authenticated game session.
  const vip = new VipWindow({ send: (name, fields) => connection.send('ClientToServer', name, fields), message: (text) => chat.add(text, 'system') });
  state.vip = vip;
  connection.onPacket((bytes) => { vip.handle(bytes); });
  let vipEnabledOverride: boolean | null = null;
  let vipEnabled = !realmFeatures().isClassic;
  const applyVipEnabled = () => {
    vipEnabled = vipEnabledOverride ?? !realmFeatures().isClassic;
    syncVipBodyClass(vipEnabled);
    if (!vipEnabled && vip.isOpen()) vip.close();
  };
  applyVipEnabled();
  const vipSeason = playedServer?.column && playedServer.column !== 's6'
    ? playedServer.column
    : (currentSeason() !== 's6' ? currentSeason() : null);
  const vipSettingsFetch = vipSeason
    ? fetch(websiteSettingsUrlForSeason(vipSeason))
    : fetch('/website/settings');
  void vipSettingsFetch.then((r) => (r.ok ? r.json() : null)).then((d: { vipEnabled?: boolean; escrowEnabled?: boolean; hostTimeZoneId?: string } | null) => {
    if (d && typeof d.vipEnabled === 'boolean') {
      vipEnabledOverride = d.vipEnabled;
      applyVipEnabled();
    }
    if (d && typeof d.escrowEnabled === 'boolean') {
      escrowEnabled = d.escrowEnabled;
      document.body.classList.toggle('hnmo-no-escrow', !escrowEnabled || !realmHasWindow('escrow'));
    }
    if (d && typeof d.hostTimeZoneId === 'string') setHostTimeZone(d.hostTimeZoneId);
  }).catch(() => {});
  window.addEventListener('hnmo-vip-open', () => {
    if (!vipEnabled) return;
    vip.open();
  });
  // Account & event mailbox (Alt+G): works even while in-world via F5 27 / F5 28 under persistence lock.
  const giftBox = new GiftBoxWindow({ send: (name, fields) => connection.send('ClientToServer', name, fields), message: (text) => chat.add(text, 'system') });
  state.giftBox = giftBox;
  connection.onPacket((bytes) => { giftBox.handle(bytes); });
  window.addEventListener('hnmo-giftbox-open', () => { giftBox.open(); });
  // HNMO's Jewel Bank & master skill clear (Shift+B).
  const jewelBank = new JewelBankWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
  });
  state.jewelBank = jewelBank;
  connection.onPacket((bytes) => { jewelBank.handle(bytes); });
  window.addEventListener('hnmo-jewel-bank-open', () => { if (!realmFeatures().isClassic) jewelBank.open(); });
  // HNMO's Season 9 Muun companions (Alt+N): the active Muun, its bonus and its condition; the server decides.
  const muun = new MuunWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    sendBytes: (bytes) => connection.sendBytes(bytes),
    message: (text) => chat.add(text, 'system'),
  });
  state.muun = muun;
  connection.onPacket((bytes) => { muun.handle(bytes); });
  window.addEventListener('hnmo-muun-open', () => { if (currentSeason() === 's9') muun.open(); });
  // Season 9 pentagram and errtels (Ctrl+P); the server sends their state only in a Season 9 realm.
  bindPentagramInventory(inventory.items);
  const pentagram = new PentagramWindow({
    sendBytes: (bytes) => connection.sendBytes(bytes),
    message: (text) => chat.add(text, 'system'),
    elementalHit: (targetId, damage, element) => state.combat?.showElementalHit(targetId, damage, elementColor(element)),
    inventory, itemWindows,
  });
  connection.onPacket((bytes) => { pentagram.handle(bytes); });
  window.addEventListener('hnmo-pentagram-open', () => { if (currentSeason() === 's9') pentagram.open(); });
  // Season 9 extra system windows (Gremory Case [K], Event Inventory/MU Rummy, Party/Guild Matching, Store Search).
  const gremoryCase = new GremoryCaseWindow({
    message: (text) => chat.add(text, 'system'),
    send: (name, fields) => connection.send('ClientToServer', name, fields),
  });
  connection.onPacket((bytes) => { gremoryCase.handle(bytes); });
  const rummyWindow = new EventInventoryRummyWindow({
    message: (text) => chat.add(text, 'system'),
    send: (name, fields) => connection.send('ClientToServer', name, fields),
  });
  const matchingWindow = new MatchingWindow({
    level: () => stats.level,
    message: (text) => chat.add(text, 'system'),
    send: (name, fields) => connection.send('ClientToServer', name, fields),
  });
  const storeSearch = new StoreSearchWindow({
    nearbyStores: () => state.personalShop?.nearbyOpenStores() ?? [],
    openStore: (playerId) => state.personalShop?.requestList(playerId),
    send: (name, fields) => connection.send('ClientToServer', name, fields),
  });
  connection.onPacket((bytes) => { rummyWindow.handle(bytes); matchingWindow.handle(bytes); storeSearch.handle(bytes); });
  window.addEventListener('hnmo-gremory-open', () => { if (currentSeason() === 's9' || gremoryCase.hasItems()) gremoryCase.open(); });
  window.addEventListener('hnmo-rummy-open', () => { if (currentSeason() === 's9') rummyWindow.open(); });
  window.addEventListener('hnmo-matching-open', () => { if (currentSeason() === 's9') matchingWindow.open(); });
  window.addEventListener('hnmo-store-search-open', () => { if (currentSeason() === 's9') storeSearch.open(); });
  // HNMO's guild levels: a panel next to the guild window (G) with the level, the experience, this week's ladder rank and
  // the buff (also on the buff strip); level-ups and ladder rewards are told in the chat.
  const guildLevels = new GuildLevelsWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    itemName: (group, number) => itemName(group, number),
    buffsChanged: () => buffStrip.refresh(),
  });
  state.guildLevels = guildLevels;
  connection.onPacket((bytes) => { guildLevels.handle(bytes); });
  for (const bytes of earlyPackets) guildLevels.handle(bytes);
  guildLevels.start();
  const customRanks = createCustomRanks(connection);
  state.customRanks = customRanks;
  setCustomRankLookup((name) => customRanks.nameplateBadge(name));
  connection.onPacket((bytes) => { customRanks.handle(bytes); });
  for (const bytes of earlyPackets) customRanks.handle(bytes);
  customRanks.start();
  const teleportNpc = new TeleportNpcWindow((name, fields) => connection.send('ClientToServer', name, fields));
  state.teleportNpc = teleportNpc;
  connection.onPacket((bytes) => { teleportNpc.handle(bytes); });
  // Screenshots (Print Screen, as the desktop) and HNMO's share panel; the community window (K, when the inventory
  // isn't open): the Discord and Zalo coins, community events and their codes.
  screenshotHero = character.name;
  const screenshots = state.screenshots ?? new Screenshots({
    capture: () => {
      renderer.render(scene, camera);
      const source = renderer.domElement;
      const copy = document.createElement('canvas');
      copy.width = source.width;
      copy.height = source.height;
      copy.getContext('2d')?.drawImage(source, 0, 0);
      return copy;
    },
    message: (text) => state.chat?.add(text, 'system'),
    where: () => ({ character: screenshotHero, map: state.mapNumber !== null ? mapName(state.mapNumber) : '' }),
  });
  if (!state.screenshots) onLanguageChange(() => screenshots.texts());
  state.screenshots = screenshots;
  const community = new CommunityWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    itemName: (group, number) => itemName(group, number),
    share: () => screenshots.open(),
  });
  state.community = community;
  connection.onPacket((bytes) => { community.handle(bytes); });
  for (const bytes of earlyPackets) community.handle(bytes);
  community.start();
  // HNMO's top races (Shift+D; also the touch "more" menu): the running races, the player's
  // rank, the top 10, the prizes, the time left, the past winners; starts, ends and prizes are told in the chat.
  const topRaces = new TopRacesWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    itemName: (group, number) => itemName(group, number),
  });
  state.topRaces = topRaces;
  connection.onPacket((bytes) => { topRaces.handle(bytes); });
  for (const bytes of earlyPackets) topRaces.handle(bytes);
  topRaces.start();
  window.addEventListener('hnmo-top-races-open', () => topRaces.toggle());
  // HNMO's gift codes: a window (the community window's button, the touch "more" menu, /code without a code) with a field
  // for a code, the result, the rewards waiting for room in the bag and the account's last codes. /code CODE goes to the
  // server's chat command, which answers in the chat.
  const giftCodes = new GiftCodesWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
  });
  state.giftCodes = giftCodes;
  connection.onPacket((bytes) => { giftCodes.handle(bytes); });
  for (const bytes of earlyPackets) giftCodes.handle(bytes);
  giftCodes.start();
  window.addEventListener('hnmo-gift-codes-open', () => giftCodes.open());
  // HNMO's top-up milestones ("thưởng mốc nạp", Alt+T; U is the menu's, as on the desktop): cumulative VND rewards claimed once per step.
  const topUpMilestones = new TopUpMilestonesWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
  });
  state.topUpMilestones = topUpMilestones;
  connection.onPacket((bytes) => { topUpMilestones.handlePacket(bytes); });
  for (const bytes of earlyPackets) topUpMilestones.handlePacket(bytes);
  topUpMilestones.requestState();
  // HNMO's reset options (/reset, /reset info, /relife, /autoreset): the server answers in the chat; the reset state keeps the
  // character window's reset count right and adds a notice with today's count after a reset, a relife or delegated resets.
  const resets = new Resets({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    setResets: (count) => stats.setResets(count),
  });
  state.resets = resets;
  connection.onPacket((bytes) => { resets.handle(bytes); });
  for (const bytes of earlyPackets) resets.handle(bytes);
  resets.start();
  // HNMO's account safety and the vault's lock (as the desktop's CStorageInventory): the lock button sets or removes the
  // vault PIN (the second password), a locked vault asks it before an item leaves it, the server asks for it when a trade
  // or the store needs it; locked items get a tooltip line; Alt + right click locks an item or asks its unlock.
  const accountSafety = new AccountSafety({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => { void confirmInGame(text, true); },
    changed: () => itemWindows.refresh(),
    itemName: (storage, slot) => {
      const item = storage === Storage.VAULT ? inventory.vault.get(slot) : inventory.items.get(slot);
      return item ? itemName(item.group, item.number) : null;
    },
  });
  state.accountSafety = accountSafety;
  itemWindows.vault.isProtected = () => accountSafety.vaultProtected;
  itemWindows.vault.titleText = (locked) => `${safetyText('Storage')} (${safetyText(locked ? 'Close' : 'Open')})`;
  itemWindows.vault.model.storage_lock_click = () => { void accountSafety.lockButton(); };
  itemWindows.vault.model.lock_tooltip = safetyText('Warehouse Lock/Unlock');
  onLanguageChange(() => { itemWindows.vault.model.lock_tooltip = safetyText('Warehouse Lock/Unlock'); });
  itemWindows.vault.onItemClick = () => {
    if (!accountSafety.vaultNeedsPin) return false;
    void accountSafety.verifyVaultPin();
    return true;
  };
  const takeZen = itemWindows.vault.model.storage_take_click;
  itemWindows.vault.model.storage_take_click = () => {
    if (accountSafety.vaultNeedsPin) void accountSafety.verifyVaultPin();
    else takeZen();
  };
  itemWindows.extraTooltipLines = (storage, slot) => accountSafety.tooltipLines(storage, slot);
  for (const window of [itemWindows.bag, itemWindows.extension, itemWindows.vault]) {
    window.onAltRightClick = (slot) => { void accountSafety.toggleLock(window.storageKind, slot); return true; };
  }
  connection.onPacket((bytes) => { accountSafety.handle(bytes); });
  for (const bytes of earlyPackets) accountSafety.handle(bytes);
  accountSafety.start();
  const npcBuyBack = new NpcBuyBackPanel({
    sendBytes: (bytes) => connection.sendBytes(bytes),
    message: (text) => chat.add(text, 'system'),
    itemName: (group, number) => itemName(group, number),
  });
  connection.onPacket((bytes) => { npcBuyBack.handlePacket(bytes); });
  for (const bytes of earlyPackets) npcBuyBack.handlePacket(bytes);
  itemWindows.shop.onOpenChange = (open) => { if (open) npcBuyBack.onShopOpen(); else npcBuyBack.onShopClose(); };
  const eventInventory = new EventInventoryPanel({
    language: () => (currentLanguage() === 'vi' ? 'vi' : 'en'),
    send: (bytes) => connection.sendBytes(bytes),
    getPickedItem: () => itemWindows.picked.source
      ? { storage: itemWindows.picked.source.storage, slot: itemWindows.picked.source.slot }
      : null,
    clearPickedItem: () => itemWindows.picked.drop(),
    inventoryStorageId: 0,
    getBagRect: () => itemWindows.bag.panelRect,
    onAvailabilityChange: () => { itemWindows.refreshEventInventoryButton(); },
  });
  itemWindows.eventInventoryAvailable = () => eventInventory.isAvailable();
  itemWindows.onOpenEventInventory = () => eventInventory.toggle();
  connection.onPacket((bytes) => { eventInventory.handlePacket(bytes); });
  for (const bytes of earlyPackets) eventInventory.handlePacket(bytes);
  eventInventory.requestList();
  const onEventInventoryOpen = () => eventInventory.toggle();
  window.addEventListener('hnmo-event-inventory-open', onEventInventoryOpen);
  const prevOnCloseForBuyBack = connection.onClose;
  connection.onClose = () => {
    window.removeEventListener('hnmo-event-inventory-open', onEventInventoryOpen);
    eventInventory.dispose();
    npcBuyBack.dispose();
    prevOnCloseForBuyBack?.();
  };
  // HNMO's new-player guide (Y): the current step, where to go (an arrow on the screen), the rewards; it opens by itself
  // for a character whose guide runs. The (i) guide and the touch "more" menu open it too.
  const onboarding = new OnboardingWindow({
    send: (name, fields) => connection.send('ClientToServer', name, fields),
    message: (text) => chat.add(text, 'system'),
    itemName: (group, number) => itemName(group, number),
    mapName: (map) => mapName(map),
    mapNumber: () => state.mapNumber,
    characterName: () => character.name,
    confirm: (text) => confirmInGame(text),
    direction: (x, y) => {
      const hero = online.hero, world = state.world;
      if (!hero || !world) return null;
      const rect = canvasRect();
      const from = toScene(hero.position.x, hero.position.y, sampleHeight(world.heights, hero.position.x, hero.position.y)).project(camera);
      const tx = cellCenter(x), ty = cellCenter(y);
      const to = toScene(tx, ty, sampleHeight(world.heights, tx, ty)).project(camera);
      const dx = (to.x - from.x) * rect.width, dy = (to.y - from.y) * rect.height;
      return { angle: Math.atan2(dx, dy), steps: Math.max(Math.abs(x - hero.cell.x), Math.abs(y - hero.cell.y)) };
    },
  });
  state.onboarding = onboarding;
  connection.onPacket((bytes) => { onboarding.handle(bytes); });
  onboarding.start();
  // An NPC's window opens on the right, where the guide panel is, and the guide drew over its buttons: the guide gives
  // way when the hero talks to an NPC, as the desktop closes its side windows for an NPC's (Y opens it again).
  const talkBeforeGuide = online.onTalk;
  online.onTalk = (npc) => { talkBeforeGuide?.(npc); if (onboarding.isOpen) onboarding.close(); };
  window.addEventListener('hnmo-onboarding-open', () => onboarding.open());
  window.addEventListener('hnmo-guide-open', () => { toggleGuide(); });
  window.addEventListener('hnmo-language-toggle', () => { void setLanguage(currentLanguage() === 'vi' ? 'en' : 'vi'); });
  window.addEventListener('hnmo-sound-toggle', () => { sounds.audio.setMuted(!sounds.audio.getSettings().muted); });
  window.addEventListener('keydown', (event) => {
    if (isImeComposing(event) || isTyping(event)) return;
    if (!realmFeatures().muHelper) return;
    if (event.key === 'Home') { event.preventDefault(); autoPlay.toggle(); }
    const pressedLetter = letterOf(event);
    if (pressedLetter === 'Z' && event.altKey && !event.ctrlKey && !event.metaKey) { event.preventDefault(); void settingsWindow.toggleTab(3); }
    else if (pressedLetter === 'Z' && event.shiftKey && !event.altKey && !event.ctrlKey && !event.metaKey) { event.preventDefault(); void settingsWindow.toggleTab(2); }
    else if (isPlainKey(event, 'Z')) { event.preventDefault(); void settingsWindow.toggle(); }
  });
  resetSiegeSkillAnywhere();
  connection.onPacket((bytes) => {
    const allowed = parseSiegeSkillAnywherePacket(bytes);
    if (allowed !== null) {
      setSiegeSkillAnywhereAllowed(allowed);
      hud.refreshSkills();
    }
  });
  hud.setSkills({
    list: skills,
    usable: (skill) => skillRequirementsMet(skill, stats, character.classIndex)
      && isCastleSiegeSkillAllowed(skill, Boolean(state.fieldEvents?.siege.battleStarted))
      && skillUsableWithEquipment(skill, {
      right: inventory.items.get(0) ?? null, left: inventory.items.get(1) ?? null, helper: inventory.items.get(8) ?? null,
      strength: stats.strength, agility: stats.agility,
    }, (item) => itemDefinition(item.group, item.number)?.weaponKind),
    hasPet: () => false, // the Dark Lord's raven comes with the pets
    tooltip: (index, anchor) => {
      const view = itemWindows.tooltip;
      if (index === null || !anchor) { view.hide(); return; }
      const skill = index >= 120 && index < 124 ? index : skills.skillAt(index);
      void view.showLines(skillTooltipLines(skill, stats, character.classIndex), { left: anchor.x, top: anchor.y, width: 0, height: 0 }, { index }, { anchor });
    },
  });
  stats.onChange(() => hud.refreshSkills());
  // Casting: the right mouse button uses the current skill (its number from the skill list).
  state.combat.mayAttack = mayAttackNow;
  state.combat.inParty = (target) => inHerosParty(target.name);
  if (state.combat) state.combat.skills = {
    current: () => { const skill = skills.skillAt(skills.current); return skill > 0 ? skill : null; },
    mana: () => stats.mana, ability: () => stats.ability,
    requirementsMet: (skill) => skillRequirementsMet(skill, stats, character.classIndex) && isCastleSiegeSkillAllowed(skill, Boolean(state.fieldEvents?.siege.battleStarted)),
    outOfMana: () => {
      // FindManaItemIndex: drink the best mana potion there is.
      for (const type of itemTypesInUseOrder('manaPotion')) {
        const slot = findItemReverse(inventory.items, type, -1);
        if (slot !== null) { itemUser.use(slot); return; }
      }
    },
  };
  // The number keys pick the current skill (CSkillList::UpdateKeyEvent); Ctrl + a number over a skill
  // of the popup puts it on that key.
  window.addEventListener('keydown', (event) => {
    if (isTyping(event)) return;
    if (!/^Digit[0-9]$/.test(event.code) || event.altKey || event.metaKey) return;
    const hotkey = Number(event.code.slice(5));
    event.preventDefault();
    if (event.ctrlKey) { if (hud.hoveredSkill >= 0) skills.setHotkey(hotkey, hud.hoveredSkill); return; }
    skills.useHotkey(hotkey);
  });
  inventory.onChange(() => { hud.refreshItemSlots(); hud.refreshSkills(); });
  hotkeys.onChange(() => hud.refreshItemSlots());
  // The cash shop button shows only on a season with a cash shop (the server named its script, maybe already).
  hud.setCashShopShown(state.cashShop?.available ?? false);
  // A season without a cash shop is known only now: the world is in and the server named no shop script (it does so
  // on entering, before the world loads). Until then the page assumes a shop, so windows opened before entering a
  // world (and their tests) keep their coin rewards; the script arriving later clears it (ui/cashShop.ts).
  document.body.classList.toggle(NO_CASH_SHOP_CLASS, !(state.cashShop?.available ?? false));
  const hudReady = hud.open();
  let onHeroClassChanged: ((classNumber: number) => void) | null = null;
  // ReceiveQuestPrize (LegacyQuestReward, C1 A3): the class change quests' rewards — level-up
  // points (200, 202) for the hero; a class change (201-203) salutes; all of them light up the player.
  connection.onPacket((bytes) => {
    if (bytes[0] !== 0xc1 || bytes[2] !== 0xa3 || bytes.length < 7) return;
    const id = ((bytes[3] << 8) | bytes[4]) & 0x7fff, reward = bytes[5], count = bytes[6];
    if (reward < 200 || reward > 203) return;
    const who = id === online.playerId ? online.hero : online.characters.get(id);
    if (!who) return;
    if (who === online.hero && (reward === 200 || reward === 202)) stats.addLevelUpPoints(count);
    if (who === online.hero && (reward === 201 || reward === 203)) {
      const nextClassNumber = reward === 203 ? thirdClassNumber(character.classIndex) : (character.classIndex << 2) | 2;
      character.classNumber = nextClassNumber;
      onHeroClassChanged?.(nextClassNumber);
    }
    if (reward !== 200) who.playOnce(PlayerActions.SALUTE1);
    const owner = ownerFromCharacter(who);
    const up = owner.position.clone();
    up.z += 200;
    for (let i = 0; i < 15; i++) {
      effects.createSprite('light', owner.position.clone().setZ(owner.position.z + 40 + i * 12), 1.5, new THREE.Vector3(1, 0.9, 0.6));
      if (reward !== 200) effects.createSprite('shiny2', up, 1.2, new THREE.Vector3(1, 0.9, 0.6));
    }
    effects.createEffect('magicGround2', owner.position, owner.angle, new THREE.Vector3(1, 1, 1), 0, owner);
    sounds.audio.play('SOUND_CHANGE_UP');
  });
  // The party: invitations, the member list, /party.
  const party = new Party(connection, {
    confirm: (text) => confirmInGame(text),
    message: (text) => chat.add(text, 'system'),
    nameOf: (id) => online.characters.get(id)?.name ?? 'Someone',
  });
  state.party = party;
  // A party kept while the hero was away comes back with its list on entering (the server's auto rejoin).
  earlyPackets.forEach((bytes) => party.handle(bytes));
  const partyOptions = new PartyOptionsWindow((name, fields) => connection.send('ClientToServer', name, fields));
  state.partyOptions = partyOptions;
  connection.onPacket((bytes) => { partyOptions.handle(bytes); });
  window.addEventListener('hnmo-party-options-open', () => { partyOptions.open(); });
  // HNMO's bulk Add Stats window (Shift+A) & Player Rankings panel (Shift+H / /rank).
  const addStats = new AddStatsWindow(
    stats,
    character.classIndex,
    (name, fields) => connection.send('ClientToServer', name, fields),
    (text) => chat.add(text, 'system'),
  );
  state.addStats = addStats;
  const ranking = new RankingWindow(
    (name, fields) => connection.send('ClientToServer', name, fields),
    () => addStats.open(),
  );
  state.ranking = ranking;
  connection.onPacket((bytes) => { ranking.handle(bytes); });
  for (const bytes of earlyPackets) ranking.handle(bytes);
  const newsChat = new NewsChatHandler((text) => chat.add(text, 'system'));
  const news = new NewsWindow();
  connection.onPacket((bytes) => { newsChat.handle(bytes); news.handle(bytes); });
  for (const bytes of earlyPackets) { newsChat.handle(bytes); news.handle(bytes); }

  // Live F5 86 RTT echo tracker matching desktop PingDisplayTracker.
  const pingTracker = new NetworkQualityTracker(20);
  let pingEnabled = loadGameSettings().showPing;
  let pingInFlightAt = 0;
  let pingEl = document.getElementById('hnmo_ping');
  if (!pingEl) {
    pingEl = document.createElement('div');
    pingEl.id = 'hnmo_ping';
    pingEl.style.cssText = 'position:fixed;top:6px;right:12px;z-index:20;pointer-events:none;font:12px/1.3 sans-serif;padding:2px 6px;border-radius:3px;background:rgba(12,18,28,0.75);color:#d2dceb;';
    document.body.appendChild(pingEl);
  }
  const renderPingHud = (): void => {
    if (!pingEl) return;
    pingEl.hidden = !pingEnabled;
    if (!pingEnabled) return;
    const snap = pingTracker.getSnapshot();
    const vi = currentLanguage() === 'vi';
    if (!snap.connected) {
      pingEl.textContent = vi ? 'Mất kết nối' : 'Disconnected';
      pingEl.style.color = '#d2dceb';
    } else if (snap.medianRttMs === null) {
      pingEl.textContent = 'Ping --';
      pingEl.style.color = '#d2dceb';
    } else {
      const label = snap.tier === 'good' ? (vi ? 'Tốt' : 'Good') : (snap.tier === 'fair' ? (vi ? 'Trung bình' : 'Fair') : (vi ? 'Kém' : 'Poor'));
      pingEl.textContent = `${label} · Ping ${snap.medianRttMs}ms`;
      pingEl.title = vi ? snap.tooltipVi : snap.tooltipEn;
      pingEl.style.color = snap.tier === 'good' ? '#78ffa0' : (snap.tier === 'fair' ? '#ffdc78' : '#ff7878');
    }
  };
  renderPingHud();
  const onPingToggle = (ev: Event): void => {
    pingEnabled = Boolean((ev as CustomEvent<boolean>).detail);
    if (!pingEnabled) { pingTracker.reset(); pingInFlightAt = 0; }
    renderPingHud();
  };
  const cleanupPing = (): void => {
    window.clearInterval(pingTimer);
    window.removeEventListener('hnmo-ping-toggle', onPingToggle);
    pingInFlightAt = 0;
    pingTracker.reset();
    renderPingHud();
  };
  window.addEventListener('hnmo-ping-toggle', onPingToggle);
  connection.onPacket((bytes) => {
    const rtt = parsePingEchoPacket(bytes, performance.now());
    if (rtt === null) return;
    pingInFlightAt = 0;
    pingTracker.recordPing(rtt);
    renderPingHud();
  });
  const pingTimer = window.setInterval(() => {
    if (!pingEnabled) return;
    const now = performance.now();
    if (pingInFlightAt > 0 && now - pingInFlightAt >= 10000) {
      pingInFlightAt = 0;
      pingTracker.recordLoss();
      renderPingHud();
    }
    if (pingInFlightAt === 0) {
      pingInFlightAt = now;
      connection.sendBytes(buildPingEchoPacket(now));
    }
  }, 5000);
  const prevOnCloseForPing = connection.onClose;
  connection.onClose = () => {
    cleanupPing();
    prevOnCloseForPing?.();
  };
  window.addEventListener('hnmo-ranking-open', () => { ranking.open(); });
  window.addEventListener('hnmo-add-stats-open', () => { addStats.open(); });
  // The party window (P): docked at the right; opening it closes the inventory and the character window.
  const sendPartyVoiceFrame = (payload: unknown): void => {
    const json = new TextEncoder().encode(JSON.stringify(payload));
    const total = 5 + json.length + 1;
    if (total > 0xffff) return;
    const frame = new Uint8Array(total);
    frame[0] = 0xc2;
    frame[1] = (total >> 8) & 0xff;
    frame[2] = total & 0xff;
    frame[3] = 0xf5;
    frame[4] = 0x82;
    frame.set(json, 5);
    frame[total - 1] = 0;
    connection.sendBytes(frame);
  };
  const partyVoiceHostConfig: PartyVoiceHostConfig = { ...DEFAULT_PARTY_VOICE_HOST_CONFIG };
  const partyVoice = new PartyVoiceManager({
    selfName: character.name,
    hostConfig: () => partyVoiceHostConfig,
    sendSignal: (signal) => sendPartyVoiceFrame(signal),
  });
  connection.onPacket((bytes) => {
    if (bytes.length < 6 || bytes[0] !== 0xc2 || bytes[3] !== 0xf5 || bytes[4] !== 0x83) return;
    const end = bytes[bytes.length - 1] === 0 ? bytes.length - 1 : bytes.length;
    try {
      const parsed: unknown = JSON.parse(new TextDecoder().decode(bytes.subarray(5, end)));
      if (parsed && typeof parsed === 'object' && (parsed as { kind?: unknown }).kind === 'config') {
        const cfg = parsed as { enabled?: unknown; stunUrls?: unknown };
        partyVoiceHostConfig.enabled = cfg.enabled === true;
        partyVoiceHostConfig.stunUrls = Array.isArray(cfg.stunUrls)
          ? cfg.stunUrls.filter((u): u is string => typeof u === 'string' && u.toLowerCase().startsWith('stun:'))
          : [];
        partyVoice.syncHostConfig();
        return;
      }
      void partyVoice.handleSignal(parsed);
    } catch {
      /* ignore malformed signaling frame */
    }
  });
  // Ask the game server for the current host switch & STUN list (default stays OFF until answered).
  sendPartyVoiceFrame({ kind: 'config-request' });
  const partyWindow = new PartyWindow({
    connection, party, heroName: character.name, mapName, voice: partyVoice,
    click: () => sounds.click(),
    onOpen: () => coordinator.willOpen('party', true),
    onToggle: (open) => { coordinator.setOpen('party', open, partyWindow.dockedWidth); partyOptions.setPartyWindowOpen(open); state.hud?.setOpenStates({ party: open }); },
  });
  coordinator.register('party', {
    slotOrder: 1,
    isOpen: () => partyWindow.isOpen,
    dockedWidth: () => partyWindow.dockedWidth,
    close: () => partyWindow.close(),
    place: () => partyWindow.place(),
  });
  state.partyWindow = partyWindow;
  window.addEventListener('keydown', (event) => {
    if (isTyping(event)) return;
    if (isPlainKey(event, 'P')) { event.preventDefault(); void partyWindow.toggle(); }
  });
  // The command window (D): a button arms a command for the next right click on a player (ui/commandWindow.ts).
  const say = (text: string, kind: 'system' | 'error' = 'system') => chat.add(text, kind);
  const guildStatus = () => state.social?.guild.status ?? GuildStatus.NONE;
  const statusOf = (player: Character) => state.social?.guild.guildOf(player.id)?.player.status ?? GuildStatus.NONE;
  const masterChecked = (player: Character, run: () => void) => {
    if (guildStatus() !== GuildStatus.MASTER) { say('Not a guild master'); return; }
    if (statusOf(player) !== GuildStatus.MASTER) { say('The user is not a guild master.'); return; }
    run();
  };
  state.commandWindow = new CommandWindow({
    click: () => sounds.click(),
    hero: () => online.hero,
    playerAt: (event) => pickCharacter(event, ['player']),
    allowed: () => eventOfMap(state.mapNumber ?? null) !== 'chaosCastle',
    onOpen: () => coordinator.willOpen('command', true),
    onToggle: (open) => { coordinator.setOpen('command', open, state.commandWindow?.dockedWidth ?? 190); state.hud?.setOpenStates({ command: open }); },
    onSpecial: () => { void chatCommandWindow.open(); },
    actions: {
      trade: (player) => state.trade?.requestTrade(player.id),
      purchase: (player) => state.personalShop?.requestList(player.id),
      party: (player) => {
        if (party.members.length > 0 && party.members[0].name !== character.name) { say(translate('You are already in a party') ?? 'You are already in a party', 'error'); return; }
        party.invite(player);
      },
      whisper: (player) => chat.setWhisperTarget(player.name),
      guild: (player) => {
        if (guildStatus() !== GuildStatus.NONE) { say('You are already in a guild'); return; }
        if (!state.social?.guild.guildOf(player.id) || statusOf(player) !== GuildStatus.MASTER) { say('The user is not a guild master.'); return; }
        state.social.guild.requestJoin(player);
      },
      alliance: (player) => {
        if (guildStatus() !== GuildStatus.MASTER) { say('Not a guild master'); return; }
        if (!state.social?.guild.guildOf(player.id)) { say('This does not belong to the guild.'); return; }
        masterChecked(player, () => state.social?.guild.changeRelationship(1, 1, player.id));
      },
      rival: (player) => masterChecked(player, () => state.social?.guild.changeRelationship(2, 1, player.id)),
      rivalOff: (player) => masterChecked(player, () => state.social?.guild.changeRelationship(2, 2, player.id)),
      addFriend: (player) => { if (state.social?.messenger.serverEnabled) state.social.messenger.addFriend(player.name); },
      follow: (player) => { online.followId = player.id; },
      duel: (player) => state.duelAndGens?.duel.challenge(player),
    },
  });
  state.quickCommand = new QuickCommandWindow({
    heroCell: () => online.hero.cell,
    click: () => sounds.click(),
    onDistanceError: (text) => say(text, 'error'),
    canInspect: () => Boolean(state.equipmentInspect),
    actions: {
      trade: (target) => state.trade?.requestTrade(target.id),
      buy: (target) => state.personalShop?.requestList(target.id),
      party: (target) => {
        const player = online.characters.get(target.id);
        if (!player) return;
        if (party.members.length > 0 && party.members[0].name !== character.name) { say(translate('You are already in a party') ?? 'You are already in a party', 'error'); return; }
        party.invite(player);
      },
      follow: (target) => { online.followId = target.id; },
      duel: (target) => {
        const player = online.characters.get(target.id);
        if (player) state.duelAndGens?.duel.challenge(player);
      },
      inspect: (target) => { void state.equipmentInspect?.inspect(target.name); },
    },
  });
  coordinator.register('command', {
    slotOrder: 1,
    isOpen: () => state.commandWindow?.isOpen ?? false,
    dockedWidth: () => state.commandWindow?.dockedWidth ?? 190,
    close: () => state.commandWindow?.close(),
    place: () => state.commandWindow?.place(),
  });
  const chatCommandWindow = new ChatCommandWindow({
    connection,
    earlyPackets,
    heroName: character.name,
    heroCell: () => online.hero.cell,
    mapNumber: () => state.mapNumber,
    click: () => sounds.click(),
    onExecute: (line) => online.say(line),
    message: (text) => chat.add(text, 'system'),
    onOpen: () => coordinator.willOpen('command_list', true),
    onToggle: (open) => coordinator.setOpen('command_list', open, chatCommandWindow.dockedWidth),
  });
  coordinator.register('command_list', {
    slotOrder: 1,
    isOpen: () => chatCommandWindow.isOpen,
    dockedWidth: () => chatCommandWindow.dockedWidth,
    close: () => chatCommandWindow.close(),
    place: () => chatCommandWindow.place(),
  });
  window.addEventListener('keydown', (event) => {
    if (isTyping(event)) return;
    if (isPlainKey(event, 'D') && !event.repeat) { event.preventDefault(); void state.commandWindow?.toggle(); }
  });
  // NPC dialogues and quests (npc_dialogue, quest_progress, my_quest_info on T, npc_quest; ui/questWindows.ts).
  const quests = new QuestWindows({
    connection, message: (text) => chat.add(text, 'system'), sound: (name) => sounds.audio.play(name),
    hero: { name: character.name, baseClass: character.classIndex, level: () => stats.level, money: () => inventory.money, bagItems: () => [...inventory.items].filter(([slot]) => slot >= 12).map(([, item]) => item) },
    closeOthers: (opening, fromPlayer = false) => coordinator.willOpen(opening ?? 'npc_dialogue', fromPlayer),
    dockRight: (kind) => coordinator.rightOffsetFor(kind),
    dockTotalWidth: () => coordinator.totalRowWidth(),
    onDockedChange: (kind, open, width) => coordinator.setOpen(kind, open, width),
    showItem: (item, box) => void itemWindows.tooltip.show(item, box), hideItem: () => itemWindows.tooltip.hide(),
  });
  for (const kind of ['my_quest', 'npc_dialogue', 'quest_progress', 'quest_progress_etc', 'npc_quest'] as const) {
    coordinator.register(kind, {
      slotOrder: kind === 'my_quest' || kind === 'quest_progress_etc' ? 10 : 1,
      isOpen: () => quests.isKindOpen(kind),
      dockedWidth: () => quests.dockedWidthOf(kind),
      close: (fromPlayer = false) => quests.closeKind(kind, fromPlayer),
      place: () => quests.place(),
    });
  }
  state.quests = quests;
  // The Character button blinks while a quest waits to be taken (legacy RenderCharInfoButton: the quest
  // manager's etc list), held off while the character or quest progress (etc) window is open.
  // The Season 9 chat bar and the opened skill list stand at the same place: only one of them is open.
  hud.onSkillListOpen = () => { if (chat.seasonNine) chat.close(); };
  chat.onOpen = () => { if (chat.seasonNine) hud.closeSkillList(); };
  hud.questBlinkSuppressed = () => characterWindow.isOpen || quests.isProgressEtcOpen;
  quests.onQuestAlert = () => hud.setQuestAvailable(quests.questAvailable);
  earlyPackets.forEach((bytes) => quests.handle(bytes));
  // Blood Castle, Devil Square, Chaos Castle: entry windows, tickets, time, countdowns, results (ui/eventWindows.ts).
  state.events = setUpEvents({
    connection, heroName: character.name, hero: () => ({ level: stats.level, classIndex: character.classIndex, master: character.master ?? false }),
    mapNumber: () => state.mapNumber, flags: () => state.world?.flags ?? null, safeZone: inSafeZone, message: (text) => chat.add(text, 'system'), audio: sounds.audio,
    closeOthers: () => coordinator.willOpen('blood_castle_enter', false),
    dockRight: () => coordinator.rightOffsetFor('blood_castle_enter'),
    dockTotalWidth: () => coordinator.totalRowWidth(),
    onEntryToggle: (open, width) => coordinator.setOpen('blood_castle_enter', open, width),
    bag: itemWindows.bag, inventory,
  });
  coordinator.register('blood_castle_enter', {
    slotOrder: 1,
    isOpen: () => state.events?.entry.isOpen ?? false,
    dockedWidth: () => state.events?.entry.dockedWidth ?? 190,
    // eventWindows.openEntry already sends CloseNpcRequest on open; closing on Group A keeps it silent.
    close: () => state.events?.close(false),
    place: () => state.events?.entry.place(),
  });
  // Illusion Temple, Doppelganger, Imperial Guardian (ui/instanceEventWindows.ts).
  state.instanceEvents = setUpInstanceEvents({
    connection, events: state.events, heroName: character.name, hero: () => ({ level: stats.level, classIndex: character.classIndex, master: character.master ?? false }), heroCharacter: () => online.hero, heroId: () => online.playerId, characters: () => online.characters.values(), mapNumber: () => state.mapNumber, message: (text, kind) => chat.add(text, kind), audio: sounds.audio, sounds,
    closeOthers: (opening) => coordinator.willOpen(opening === 'doppelganger' ? 'doppelganger_enter' : opening === 'imperialGuardian' ? 'empire_guardian_enter' : 'cursed_temple_entry', false),
    dockRight: (which) => coordinator.rightOffsetFor(which === 'doppelganger' ? 'doppelganger_enter' : 'empire_guardian_enter'),
    dockTotalWidth: () => coordinator.totalRowWidth(),
    onEntryToggle: (which, open, width) => coordinator.setOpen(which === 'doppelganger' ? 'doppelganger_enter' : 'empire_guardian_enter', open, width),
    bag: itemWindows.bag, inventory, online, pickPlayer: (event) => pickCharacter(event, ['player']),
  });
  coordinator.register('cursed_temple_entry', {
    isOpen: () => state.instanceEvents?.templeEntry.isOpen ?? false,
    close: (fromPlayer = false) => state.instanceEvents?.templeEntry.close(fromPlayer),
  });
  coordinator.register('doppelganger_enter', {
    slotOrder: 1,
    isOpen: () => state.instanceEvents?.doppelgangerEntry.isOpen ?? false,
    dockedWidth: () => state.instanceEvents?.doppelgangerEntry.dockedWidth ?? 190,
    close: (fromPlayer = false) => state.instanceEvents?.doppelgangerEntry.close(fromPlayer),
    place: () => state.instanceEvents?.doppelgangerEntry.place(),
  });
  coordinator.register('empire_guardian_enter', {
    slotOrder: 1,
    isOpen: () => state.instanceEvents?.imperialEntry.isOpen ?? false,
    dockedWidth: () => state.instanceEvents?.imperialEntry.dockedWidth ?? 190,
    close: (fromPlayer = false) => state.instanceEvents?.imperialEntry.close(fromPlayer),
    place: () => state.instanceEvents?.imperialEntry.place(),
  });
  // The Kanturu gateway machine's dialog (D1 00 state answer, Enter D1 01; ui/kanturuWindow.ts).
  const kanturuGateway = new KanturuGateway({
    connection, ok: (text) => state.events?.dialogs.ok(text), messageBoxOpen: () => state.events?.dialogs.isOpen ?? false,
    equipment: () => inventory.items, tagsOf: (item) => itemDefinition(item.group, item.number)?.tags ?? [],
    hero: () => online.hero, heroAlive: () => !(online.hero?.dead ?? true), click: () => sounds.audio.play('SOUND_CLICK01'),
    closeOthers: () => coordinator.willOpen('kanturu_enter', false),
  });
  coordinator.register('kanturu_enter', { isOpen: () => kanturuGateway.isOpen, close: (fromPlayer = false) => kanturuGateway.close(fromPlayer) });
  const talkBeforeKanturu = online.onTalk;
  online.onTalk = (npc) => {
    talkBeforeKanturu?.(npc);
    kanturuGateway.talkedTo(npc);
    if (npc.monsterNumber !== null) {
      void openClientNpcDialog(npc.monsterNumber, {
        inventory,
        send: (name, fields) => connection.send('ClientToServer', name, fields),
        message: (text) => chat.add(text, 'system'),
        heroMoney: () => inventory.money,
      });
    }
  };
  // The master level and skill tree (A, the character window's button; ui/masterLevelWindow.ts).
  const masterLevel = setupMasterLevel({ connection, classNumber: character.classNumber ?? character.classIndex * 4, classIndex: character.classIndex, stats, skills, inventory, hud, characterWindow, earlyPackets, click: () => sounds.click(), closeOthers: () => coordinator.willOpen('master_level', true) });
  onHeroClassChanged = (nextClassNumber) => {
    characterWindow.setClass(nextClassNumber, classStepFromNumber(nextClassNumber) + 1);
    masterLevel.master.setClassNumber(nextClassNumber);
    if (masterLevel.window.isOpen) masterLevel.window.refresh();
  };
  coordinator.register('master_level', { isOpen: () => masterLevel.window.isOpen, close: () => masterLevel.window.close() });
  partyList = new PartyList(party, {
    heroName: character.name,
    inSight: (name) => name === character.name || [...online.characters.values()].some((c) => c.kind === 'player' && c.name === name),
    dockedRight: dockedRightPx,
  });
  chat.enable((text) => {
    const command = text.trim().toLowerCase();
    if (state.giftCodes?.command(text)) return;
    if (itemExplanation.command(text)) { sounds.click(); return; }
    if (command === '/party' || command === '/pt') { party.command(online.hero, online.characters.values(), character.name); return; }
    if (state.personalShop?.command(text, () => facingPlayer(online.hero, online.characters.values()))) return;
    if (command === '/trade') {
      const partner = facingPlayer(online.hero, online.characters.values());
      if (partner) state.trade?.requestTrade(partner.id);
      else chat.add('Type /trade with the mouse cursor on a player to trade with them.', 'system');
      return;
    }
    if (command === '/inspect' || command.startsWith('/inspect ')) {
      const targetName = parseInspectCommand(text) ?? (lockedTarget?.kind === 'player' ? lockedTarget.name : facingPlayer(online.hero, online.characters.values())?.name ?? null);
      if (targetName) {
        void equipmentInspect.inspect(targetName);
      } else {
        chat.add(
          currentLanguage() === 'vi'
            ? 'Dùng: /inspect <TênNhânVật> hoặc Alt+Chuột phải vào người chơi.'
            : 'Usage: /inspect <CharacterName> or Alt+Right-click a player.',
          'system',
        );
      }
      return;
    }
    online.say(text);
  });
  // Guild, friends, letters and whispers (game/social.ts): G, F, /guild, the guild master NPC.
  const syncFriendAlert = () => {
    const messenger = state.social?.messenger;
    if (!messenger) return;
    const unread = messenger.newMailAlert || messenger.letters.some((letter) => !letter.read);
    hud.setAlertStates({ friends: unread && !state.social?.friendWindow.isOpen });
  };
  state.social = setupSocial({
    connection, chat, heroName: character.name, earlyPackets, click: () => sounds.click(),
    heroCharacter: () => online.hero, players: () => online.characters.values(), hero: () => ({ level: stats.level, leadership: stats.leadership, classIndex: character.classIndex }),
    closeDocked: (opening) => coordinator.willOpen(opening === 'guildMake' ? 'guild_make' : 'guild_info', opening !== 'guildMake'),
    dockedChanged: () => { /* handled per-window via dockedWindowChanged */ },
    dockRight: (which) => coordinator.rightOffsetFor(which === 'guildMake' ? 'guild_make' : 'guild_info'),
    dockTotalWidth: () => coordinator.totalRowWidth(),
    dockedWindowChanged: (which, open, width) => coordinator.setOpen(which === 'guildMake' ? 'guild_make' : 'guild_info', open, width),
    guildWindowToggled: (open) => { state.hud?.setOpenStates({ guild: open }); if (open) state.guildLevels?.open(); else state.guildLevels?.close(); },
    friendWindowToggled: (open) => { state.hud?.setOpenStates({ friends: open }); syncFriendAlert(); },
  });
  coordinator.register('guild_info', {
    slotOrder: 1,
    isOpen: () => state.social?.guildWindow.isOpen ?? false,
    dockedWidth: () => state.social?.guildWindow.dockedWidth ?? 190,
    close: () => state.social?.guildWindow.close(),
    place: () => state.social?.guildWindow.place(),
  });
  coordinator.register('guild_make', {
    slotOrder: 1,
    isOpen: () => state.social?.guildMakeWindow.isOpen ?? false,
    dockedWidth: () => state.social?.guildMakeWindow.dockedWidth ?? 190,
    close: () => state.social?.guildMakeWindow.close(),
    place: () => state.social?.guildMakeWindow.place(),
  });
  state.social.messenger.onChange(() => syncFriendAlert());
  syncFriendAlert();
  // Duels (/DuelChallenge, the score window, Doorkeeper Titus) and Gens (the stewards, B); ui/duelAndGens.ts.
  state.duelAndGens = setUpDuelAndGens({
    connection, heroName: character.name, hero: () => online.hero, players: () => online.characters.values(), level: () => stats.level, mapNumber: () => state.mapNumber, chat, buffs, quests, camera, canvas: ui.canvas, click: () => sounds.click(), sound: (id) => sounds.audio.play(id),
    duelBlocked: () => !!state.chaosMachine?.isOpen || itemWindows.vault.isOpen,
    closeOthers: (opening, fromPlayer = false) => coordinator.willOpen(opening === 'gens' ? 'gens_ranking' : 'duel_watch', fromPlayer),
    dockRight: (which) => coordinator.rightOffsetFor(which === 'gens' ? 'gens_ranking' : 'duel_watch'),
    dockTotalWidth: () => coordinator.totalRowWidth(),
    onDockedToggle: (which, open, width) => coordinator.setOpen(which === 'gens' ? 'gens_ranking' : 'duel_watch', open, width),
    earlyPackets,
  });
  coordinator.register('duel_watch', {
    slotOrder: 1,
    isOpen: () => state.duelAndGens?.watchList.isOpen ?? false,
    dockedWidth: () => state.duelAndGens?.watchList.dockedWidth ?? 190,
    close: (fromPlayer = false) => {
      if (fromPlayer) state.duelAndGens?.watchList.close();
      else state.duelAndGens?.watchList.hide();
    },
    place: () => state.duelAndGens?.watchList.place(),
  });
  coordinator.register('gens_ranking', {
    slotOrder: 1,
    isOpen: () => state.duelAndGens?.gensWindow.isOpen ?? false,
    dockedWidth: () => state.duelAndGens?.gensWindow.dockedWidth ?? 190,
    close: () => state.duelAndGens?.gensWindow.close(),
    place: () => state.duelAndGens?.gensWindow.place(),
  });
  const toggleGuide = () => {
    sounds.click();
    toggleGuideOverlay();
  };
  const leaveWorld = (logOutType: number, question: string) => {
    void confirmInGame(question).then((yes) => {
      if (!yes) return;
      leavingPage = true; // the server closes the connection after the logout: no reconnect
      setLeaveGuardActive(false);
      cleanupPing();
      try { connection.send('ClientToServer', 'LogOut', { Type: logOutType }); } catch { /* closing */ }
      if (logOutType === 2) {
        clearResumePlan();
        const controller = new AbortController();
        void reconnectTicket({ ...comeBack, character: '', attempt: 0, lostAt: Date.now() }, controller.signal)
          .then((entry) => {
            if (entry !== 'signed-out') {
              location.hash = new URLSearchParams({ ticket: entry.ticket, account: entry.loginName }).toString();
              leavePageReload();
              return;
            }
            if (reconnectPassword) {
              savePasswordSwitch(reconnectPassword, false);
              leavePageReload();
              return;
            }
            leavePageTo('/index.html?session=ended');
          })
          .catch(() => {
            if (reconnectPassword) savePasswordSwitch(reconnectPassword, false);
            leavePageReload();
          });
        return;
      }
      window.setTimeout(() => leavePageReload(), 120);
    });
  };
  const doSwitchServer = () => leaveWorld(2, currentLanguage() === 'vi' ? 'Quay lại màn hình chọn server?' : 'Return to the server selection screen?');
  state.switchServer = doSwitchServer;
  const sysMenu = new SysMenu({
    click: () => sounds.click(),
    onExitGame: () => leaveWorld(0, currentLanguage() === 'vi' ? 'Bạn có chắc muốn thoát game?' : 'Are you sure you want to exit the game?'),
    onSelectServer: doSwitchServer,
    onSwitchCharacter: () => { state.switchCharacter?.(); },
    onOptions: () => { void gameOptionsWindow?.open(); },
    onToggleLanguage: () => { void setLanguage(currentLanguage() === 'vi' ? 'en' : 'vi'); },
    onReportBug: () => { bugReports.open(); },
    onEventInventory: () => eventInventory.toggle(),
    isEventInventoryAvailable: () => eventInventory.isAvailable(),
  });
  state.sysMenu = sysMenu;
  const windowMenu = new WindowMenu({
    click: () => sounds.click(),
    onToggle: (open) => { state.hud?.setOpenStates({ menu: open }); },
    onSystem: () => { void sysMenu.open(); },
    onHelp: toggleGuide,
    onGuild: () => { void state.social?.guildWindow.toggle(); },
    onMove: () => { void moveWindow.toggle(); },
    onMap: () => { void miniMap.toggle(); },
    onGens: () => { void state.duelAndGens?.gensWindow.toggle(); },
  });
  state.windowMenu = windowMenu;
  // The keys of all HNMO and Season 9 windows, the same as on the desktop (game/windowKeys.ts).
  installWindowKeys({
    toggle: {
      missions: () => missions.toggle(),
      chatCommands: () => { if (chatCommandWindow.commandCount > 0 || chatCommandWindow.isOpen) void chatCommandWindow.toggle(); },
      timetable: () => timetable.toggle(),
      worldBosses: () => worldBosses.toggle(),
      onboarding: () => onboarding.toggle(),
      community: () => community.toggle(),
      luckyNumber: () => luckyNumber.toggle(),
      market: () => market.toggle(),
      escrow: () => escrow.toggle(),
      jewelBank: () => jewelBank.toggle(),
      seasonPlan: () => seasonPlan.toggle(),
      topRaces: () => topRaces.toggle(),
      leftovers: () => leftovers.toggle(),
      rankings: () => ranking.toggle(),
      giftCodes: () => giftCodes.toggle(),
      guildLevels: () => guildLevels.toggle(),
      partyOptions: () => partyOptions.toggle(),
      mountChain: () => mountChain.toggle(),
      marriage: () => marriage.toggle(),
      giftBox: () => giftBox.toggle(),
      vip: () => vip.toggle(),
      arena: () => arena.toggle(),
      bugReport: () => bugReports.toggle(),
      addStats: () => addStats.toggle(),
      news: () => news.toggle(),
      topUpMilestones: () => topUpMilestones.toggle(),
      pentagram: () => pentagram.toggle(),
      muun: () => muun.toggle(),
      gremoryCase: () => gremoryCase.toggle(),
      matching: () => matchingWindow.toggle(),
      storeSearch: () => storeSearch.toggle(),
      eventInventory: () => rummyWindow.toggle(),
    },
    offered: ({ name, classic, season9 }) => {
      if (name === 'vip') return vipEnabled;
      if (name === 'escrow' && !escrowEnabled) return false;
      if ((name === 'market' || name === 'escrow') && !realmHasWindow(name)) return false;
      if (name === 'pentagram' && !pentagramState()?.enabled) return false;
      if (name === 'gremoryCase' && gremoryCase.hasItems()) return true;
      return (classic || !realmFeatures().isClassic) && (!season9 || currentSeason() === 's9');
    },
    bagOpen: () => itemWindows.bag.isOpen,
    message: (text) => chat.add(text, 'system'),
    vietnamese: () => currentLanguage() === 'vi',
  });
  const syncClassicRealmUi = () => {
    const f = realmFeatures();
    document.body.classList.toggle('hnmo-classic-realm', f.isClassic);
    const cashShopEnabled = f.cashShop && (state.cashShop?.available ?? false);
    document.body.classList.toggle(NO_CASH_SHOP_CLASS, !cashShopEnabled);
    document.body.classList.toggle('hnmo-no-mu-helper', !f.muHelper);
    document.body.classList.toggle('hnmo-no-master-level', !f.masterLevel);
    document.body.classList.toggle('hnmo-no-sd-shield', !f.sdShield);
    document.body.classList.toggle('hnmo-no-gens', !f.gens);
    document.body.classList.toggle('hnmo-no-market', !realmHasWindow('market'));
    document.body.classList.toggle('hnmo-no-escrow', !escrowEnabled || !realmHasWindow('escrow'));
    hud.setClassicGating({ sdShield: f.sdShield, cashShop: cashShopEnabled });
    autoPlayBar.setEnabled(f.muHelper);
    if (!f.muHelper) {
      settingsWindow.close();
      if (autoPlay.active) {
        autoPlay.requestStop();
        autoPlay.stop();
      }
    }
    windowMenu.setShowGens(f.gens);
    ranking.setClassicMode(f.isClassic);
    applyVipEnabled();
  };
  syncClassicRealmUi();
  onRealmFeaturesChange(syncClassicRealmUi);
  const PERSISTENT_HUD_DOCS = new Set([
    'rml-main_frame', 'rml-mu_helper_bar', 'rml-system_log', 'rml-chat_log', 'rml-chat_input',
    'rml-buff_strip', 'rml-party_list', 'rml-map_name', 'rml-tooltip', 'rml-loading',
    'rml-hud_status', 'rml-duel_watch_frame', 'rml-duel_watch_spectators', 'rml-empire_guardian_timer',
    'rml-ultimate_autoplay_window', 'rml-siege_warfare', 'rml-crywolf', 'rml-blood_castle_time',
    'rml-chaos_castle_time', 'rml-doppelganger_frame', 'rml-cursed_temple_system',
    'rml-duel_window', 'rml-master_level_band',
  ]);
  const hasOtherOverlayOpen = (): boolean => {
    if (chat.isOpen || windowMenu.isOpen) return true;
    const guideEl = document.getElementById('guide');
    if (guideEl && !guideEl.hidden) return true;
    if (document.querySelector('.confirm-dialog, .game-dialog')) return true;
    for (const el of document.querySelectorAll<HTMLElement>('.hnmo-panel-backdrop')) {
      if (getComputedStyle(el).display !== 'none') return true;
    }
    for (const el of document.querySelectorAll<HTMLElement>('.rml-document')) {
      if (el.classList.contains('rml-sys_menu')) continue;
      if (el.dataset.passive === 'true' || [...el.classList].some((cls) => PERSISTENT_HUD_DOCS.has(cls))) continue;
      if (!el.hidden && getComputedStyle(el).display !== 'none' && getComputedStyle(el).visibility !== 'hidden') return true;
    }
    return false;
  };
  const escapeHandledByOther = new WeakSet<KeyboardEvent>();
  window.addEventListener('keydown', (event) => {
    if (event.key !== 'Escape') return;
    if (sysMenu.isOpen) {
      sysMenu.close();
      sounds.click();
      event.preventDefault();
      event.stopImmediatePropagation();
      return;
    }
    if (hasOtherOverlayOpen() || document.activeElement?.matches('input, textarea, select')) {
      escapeHandledByOther.add(event);
    }
  }, true);
  window.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && !escapeHandledByOther.has(event) && !event.defaultPrevented && !event.ctrlKey && !event.altKey && !event.metaKey) {
      event.preventDefault();
      void sysMenu.open();
      return;
    }
    if (isTyping(event)) return;
    if (event.key === 'F1' && !event.ctrlKey && !event.altKey && !event.metaKey) {
      event.preventDefault();
      toggleGuide();
    } else if (isPlainKey(event, 'U') && !event.repeat) {
      event.preventDefault();
      void windowMenu.toggle();
    }
  });
  // Kalima's gates, Crywolf's HUD and altars, the castle siege's windows (ui/fieldEventWindows.ts).
  const siegeDockId = (which: 'guard' | 'gatekeeper' | 'gateSwitch' | 'catapult'): DockWindowId =>
    which === 'gateSwitch' ? 'gate_switch' : which;
  state.fieldEvents = setUpFieldEvents({
    connection, online, hero: () => ({ level: stats.level, masterLevel: characterWindow.masterLevel(), classIndex: character.classIndex }), inventory, mapNumber: () => state.mapNumber, world: () => state.world, worldGroup: () => state.worldGroup ?? null, camera, canvas: ui.canvas, audio: sounds.audio, music: sounds.musicStates, message: (text) => chat.add(text, 'system'), safeZone: inSafeZone,
    closeOthers: () => coordinator.closeGroupA(['guard', 'gatekeeper', 'gate_switch', 'catapult'], false),
    dockRight: (which) => coordinator.rightOffsetFor(siegeDockId(which)),
    dockTotalWidth: () => coordinator.totalRowWidth(),
    onDockedToggle: (which, open, width) => coordinator.setOpen(siegeDockId(which), open, width),
    bag: itemWindows.bag, guild: () => state.social?.guild ?? null, openMix: (type) => { void state.chaosMachine?.open(type); },
  });
  coordinator.register('guard', { slotOrder: 1, isOpen: () => state.fieldEvents?.guard.isOpen ?? false, dockedWidth: () => state.fieldEvents?.guard.window.dockedWidth ?? 190, close: (fromPlayer = false) => state.fieldEvents?.guard.window.close(fromPlayer), place: () => state.fieldEvents?.guard.window.refresh() });
  coordinator.register('gatekeeper', { slotOrder: 1, isOpen: () => state.fieldEvents?.gatekeeper.isOpen ?? false, dockedWidth: () => state.fieldEvents?.gatekeeper.window.dockedWidth ?? 190, close: (fromPlayer = false) => state.fieldEvents?.gatekeeper.window.close(fromPlayer), place: () => state.fieldEvents?.gatekeeper.window.refresh() });
  coordinator.register('gate_switch', { slotOrder: 1, isOpen: () => state.fieldEvents?.gateSwitch.isOpen ?? false, dockedWidth: () => state.fieldEvents?.gateSwitch.window.dockedWidth ?? 190, close: (fromPlayer = false) => state.fieldEvents?.gateSwitch.window.close(fromPlayer), place: () => state.fieldEvents?.gateSwitch.window.refresh() });
  coordinator.register('catapult', { slotOrder: 1, isOpen: () => state.fieldEvents?.catapult.isOpen ?? false, dockedWidth: () => state.fieldEvents?.catapult.window.dockedWidth ?? 190, close: (fromPlayer = false) => state.fieldEvents?.catapult.window.close(fromPlayer), place: () => state.fieldEvents?.catapult.window.refresh() });
  chat.add(welcomeMapMessage(mapName(info.MapId)), 'system');
  void syncBrowserLootFilterToServer({ realm: currentSeason(), characterName: character.name });
  heroClassIndex = character.classIndex;
  installWindowFold(() => document.body.classList.contains('hnmo-modern-hud'));
  const pickNearestDrop = (silentIfEmpty: boolean): boolean => {
    const chosen = selectNearestDrop(state.ground?.drops.values() ?? [], online.hero.cell, {
      maxCells: 5,
      filter: loadAutoLootFilter(),
    });
    if (!chosen) {
      if (!silentIfEmpty) chat.add('No item nearby to pick up.', 'system');
      return false;
    }
    state.ground!.pickUp(chosen);
    return true;
  };
  window.addEventListener('keydown', (event) => {
    if (!shouldTriggerSpacePickup({
      code: event.code,
      key: event.key,
      repeat: event.repeat,
      ctrlKey: event.ctrlKey,
      altKey: event.altKey,
      metaKey: event.metaKey,
      typing: isTyping(event),
      composing: isImeComposing(event),
      confirmOpen: confirmOpen(),
      pickingUp: state.ground?.pickingUp ?? false,
    })) return;
    event.preventDefault();
    pickNearestDrop(true);
  });
  state.mobileHud = new MobileHud({
    chat,
    getRealm: () => currentSeason(),
    getCharacterName: () => character.name,
    stickMove: (nx, ny) => { stickVector = { nx, ny }; },
    walkToCell: (cell) => {
      state.combat?.cancel();
      state.ground?.cancel();
      online.walkTo(cell);
    },
    fight: () => {
      const best = pickNearestMonster(9);
      if (!best) { chat.add('No monster nearby.', 'system'); return; }
      if (!state.combat?.cast(best, { ...best.cell })) state.combat?.attack(best);
    },
    cycleTarget: () => {
      const candidates = [...online.characters.values()]
        .filter((c) => c.kind === 'monster' && !c.dead && Math.max(Math.abs(c.cell.x - online.hero.cell.x), Math.abs(c.cell.y - online.hero.cell.y)) <= 10)
        .sort((a, b) => Math.hypot(a.cell.x - online.hero.cell.x, a.cell.y - online.hero.cell.y) - Math.hypot(b.cell.x - online.hero.cell.x, b.cell.y - online.hero.cell.y));
      if (candidates.length === 0) { lockedTarget = null; return null; }
      const currentIdx = lockedTarget ? candidates.findIndex((c) => c.id === lockedTarget!.id) : -1;
      lockedTarget = candidates[(currentIdx + 1) % candidates.length];
      if (!state.mobileHud?.active) state.overlay?.showTarget(lockedTarget);
      return lockedTarget.name;
    },
    pickNearest: () => pickNearestDrop(false),
    toggleAutoPlay: () => { if (realmFeatures().muHelper) autoPlay.toggle(); },
    openAutoSettings: () => { if (realmFeatures().muHelper) void settingsWindow.toggle(); },
    openBag: () => { void itemWindows.toggle(); },
    openCharacter: () => { void characterWindow.toggle(); },
    openParty: () => { void partyWindow.toggle(); },
    openWarp: () => { void moveWindow.toggle(); },
    openFullMap: () => { void miniMap.toggle(); },
    openRanking: () => { ranking.toggle(); },
    openGuide: () => toggleGuideOverlay(),
    openTimetable: () => timetable.toggle(),
    openCashShop: () => { void state.cashShop?.toggle(); },
    openSettings: () => { void gameOptionsWindow?.toggle(); },
    sendCommand: (command) => online.say(command),
    triggerAutoBuff: () => {
      if (!realmFeatures().muHelper) return;
      if (autoPlay.active) autoPlay.requestStop();
      const firstSkill = skills.skillAt(skills.current);
      if (firstSkill > 0) state.combat?.cast(online.hero, { ...online.hero.cell }, firstSkill);
      else chat.add('Select a buff skill or enable Auto Buff inside Auto Play (Z).', 'system');
    },
    toggleHidePlayers: () => {
      const next = !(gameOptionsWindow?.current.quality.hideOtherPlayers ?? false);
      gameOptionsWindow?.setPerformanceOption({ hideOtherPlayers: next });
      return next;
    },
    toggleBatterySaver: () => {
      const next = !(gameOptionsWindow ? isBatterySaver(gameOptionsWindow.current.quality) : false);
      gameOptionsWindow?.setBatterySaver(next);
      return next;
    },
    toggleWakeLock: () => {
      const next = !(gameOptionsWindow?.current.wakeLock ?? false);
      gameOptionsWindow?.setWakeLock(next);
      return next;
    },
    sellJunk: () => {
      if (!itemWindows.shop.isOpen) {
        chat.add('Talk to an NPC merchant first, then tap Sell Junk.', 'system');
        return;
      }
      // Regular inventory slots only (12..75), excluding personal store slots (>= 76).
      const filterOptions = {
        isBound: (slot: number) => Boolean(state.accountSafety?.giftAt(Storage.INVENTORY, slot)?.bound),
        isLocked: (slot: number) => Boolean(state.accountSafety?.lockAt(Storage.INVENTORY, slot)),
      };
      const junkEntries = collectSellJunkEntries(inventory.items, filterOptions);
      if (junkEntries.length === 0) {
        chat.add('No junk items to sell.', 'system');
        return;
      }
      chat.add(`Selling ${junkEntries.length} junk item(s)...`, 'system');
      runSellJunkQueue(junkEntries, {
        isShopOpen: () => itemWindows.shop.isOpen,
        getItem: (slot) => inventory.items.get(slot),
        filterOptions,
        isSellingPending: () => inventory.sellingSlot !== null,
        sell: (slot) => inventory.sell(slot),
        schedule: (fn, delayMs) => window.setTimeout(fn, delayMs),
      });
    },
    repairAll: () => {
      if (itemWindows.shop.isOpen) {
        inventory.repair(0xff, false);
        chat.add('Repair All sent to merchant.', 'system');
        return;
      }
      const slots: number[] = [];
      for (let slot = 0; slot < 12; slot++) {
        if (!isRepairedWithAll(slot)) continue; // the pet cannot be self-repaired away from an NPC
        const item = inventory.items.get(slot);
        if (!item) continue;
        try {
          if (item.durability < maxDurability(item)) slots.push(slot);
        } catch {
          slots.push(slot);
        }
      }
      if (slots.length === 0) {
        chat.add('No equipped items need repair.', 'system');
        return;
      }
      let cost = 0;
      try { cost = repairAllCost(slots.map((s) => [s, inventory.items.get(s)!]), true); } catch { /* ignore */ }
      const note = cost > 0
        ? `Self-repair away from a merchant costs 2.5× Zen (${cost.toLocaleString()} Zen). Continue?`
        : 'Self-repair away from a merchant costs 2.5× Zen. Continue?';
      void confirmInGame(note).then((yes) => {
        if (!yes) return;
        for (const slot of slots) inventory.repair(slot, true);
        chat.add(`Self-repair requested for ${slots.length} equipped item(s) (2.5× cost).`, 'system');
      });
    },
    openQuest: () => {
      if (onboarding.current?.status === 'active') onboarding.toggle();
      else quests.toggleMyQuest();
    },
    isMuted: () => sounds.audio.getSettings().muted,
    isEventInventoryAvailable: () => eventInventory.isAvailable(),
    toggleSound: () => {
      const next = !sounds.audio.getSettings().muted;
      sounds.audio.setMuted(next);
      return next;
    },
    switchCharacter: state.switchCharacter = () => {
      const switchPlan: ResumePlan = { ...comeBack, character: '', attempt: 0, lostAt: Date.now() };
      saveResumePlan(switchPlan);
      leavingPage = true;
      setLeaveGuardActive(false);
      try { connection.send('ClientToServer', 'LogOut', { Type: 1 }); } catch { /* closing */ }
      const controller = new AbortController();
      void reconnectTicket(switchPlan, controller.signal)
        .then((entry) => {
          if (entry !== 'signed-out') {
            location.hash = new URLSearchParams({ ticket: entry.ticket, account: entry.loginName, resume: '1' }).toString();
          } else if (reconnectPassword) {
            savePasswordSwitch(reconnectPassword, true);
          }
          leavePageReload();
        })
        .catch(() => {
          if (reconnectPassword) savePasswordSwitch(reconnectPassword, true);
          leavePageReload();
        });
    },
  });
  const initialHudMode = gameOptionsWindow?.current.hudMode ?? 'auto';
  state.mobileHud.setMode(initialHudMode);
  window.dispatchEvent(new CustomEvent('hnmo-hud-mode', { detail: { mode: initialHudMode } }));
  state.mobileHud.setInWorld(true);
  if (state.connection === connection && !connection.closed) {
    setLeaveGuardActive(true);
  }

  const openTouchAssignPicker = (title: string, choices: { label: string; onPick: () => void }[]) => {
    document.getElementById('hnmoTouchAssign')?.remove();
    const box = document.createElement('div');
    box.id = 'hnmoTouchAssign';
    // Its look: the touch controls' style (mobileHud.ts, touchArt.ts).
    const header = document.createElement('div');
    header.className = 'head';
    header.textContent = title;
    const closeBtn = document.createElement('button');
    closeBtn.type = 'button';
    closeBtn.textContent = currentLanguage() === 'vi' ? 'Đóng' : 'Close';
    closeBtn.onclick = () => box.remove();
    header.append(closeBtn);
    box.append(header);
    if (choices.length === 0) {
      const empty = document.createElement('div');
      empty.textContent = currentLanguage() === 'vi' ? 'Chưa có gì để chọn' : 'Nothing to choose yet';
      box.append(empty);
    }
    for (const c of choices) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.textContent = c.label;
      btn.onclick = () => { c.onPick(); box.remove(); };
      box.append(btn);
    }
    document.body.append(box);
  };

  window.addEventListener('hnmo-assign-skill', (event) => {
    const detail = (event as CustomEvent<{ slot: number; key: string }>).detail;
    if (!detail) return;
    const hotkey = Number(detail.key);
    if (Number.isNaN(hotkey)) return;
    if (hud.hoveredSkill >= 0) {
      skills.setHotkey(hotkey, hud.hoveredSkill);
      return;
    }
    const choices: { label: string; onPick: () => void }[] = [];
    for (const [idx, skillNum] of skills.skills) {
      if (skillNum <= 0) continue;
      const name = skillInfo(skillNum)?.name || `Skill #${skillNum}`;
      choices.push({ label: name, onPick: () => { skills.setHotkey(hotkey, idx); } });
    }
    openTouchAssignPicker(currentLanguage() === 'vi' ? `Chọn kỹ năng cho ô ${detail.slot + 1}` : `Skill for place ${detail.slot + 1}`, choices);
  });

  window.addEventListener('hnmo-assign-potion', (event) => {
    const detail = (event as CustomEvent<{ slot: number; key: string }>).detail;
    if (!detail) return;
    const hovered = (itemWindows.bag.isOpen ? itemWindows.bag.hoverSlot : null)
      ?? (itemWindows.extension.isOpen ? itemWindows.extension.hoverSlot : null);
    const hoveredItem = hovered !== null && hovered >= 12 ? inventory.items.get(hovered) : undefined;
    if (hoveredItem && hotkeys.bind(detail.slot, hoveredItem)) return;
    const seen = new Set<string>();
    const choices: { label: string; onPick: () => void }[] = [];
    for (const [slotIdx, item] of inventory.items) {
      if (slotIdx < 12) continue;
      const id = `${item.group}:${item.number}:${item.level}`;
      if (seen.has(id)) continue;
      const label = itemName(item.group, item.number) || `${item.group}:${item.number}`;
      // Show potions / consumables (group 14).
      if (item.group !== 14) continue;
      seen.add(id);
      choices.push({ label, onPick: () => { hotkeys.bind(detail.slot, item); } });
    }
    openTouchAssignPicker(currentLanguage() === 'vi' ? `Chọn bình cho ô ${detail.slot + 1}` : `Potion for place ${detail.slot + 1}`, choices);
  });
  earlyPackets.forEach((bytes) => online.handle(bytes));
  cleanupStartupUi = () => {
    dockCoordinator?.closeAll();
    buffStrip.close();
    autoPlayBar.close();
    hud.close();
    chat.closeDocs();
    settingsWindow.close();
  };
  onCloseExtras = () => {
    vip.reset(); vip.close(); giftBox.reset(); giftBox.close();
  };
  // Wait for essential HUD/bar/chat RML documents to mount before hiding the loading screen and marking __viewerReady.
  try {
    if (!startupActive || state.connection !== connection || connection.closed) {
      throw new StartupAbortedError('Connection closed before essential UI mount');
    }
    const aborted = new Promise<never>((_, reject) => { abortStartup = reject; });
    await Promise.race([Promise.all([buffStripReady, autoPlayBarReady, hudReady, chat.ready]), aborted]);
    if (!startupActive || state.connection !== connection || connection.closed) {
      throw new StartupAbortedError('Connection closed during essential UI mount');
    }
  } catch (error) {
    cleanupAttempt();
    if (!(error instanceof StartupAbortedError)) {
      await Promise.allSettled([buffStripReady, autoPlayBarReady, hudReady, chat.ready]);
      cleanupStartupUi();
    }
    throw error;
  }
  startupActive = false;
  abortStartup = null;
  deferBackgroundPrepare(false);
  meter.finish();
  worldMeter = null;
  hideLoadingScreen();
  // Back after a lost connection: the box goes, and a line in the chat says what happened.
  if (resuming) {
    chat.add('Reconnected: the connection to the server was lost.', 'system');
    const { autoPlay: wasPlaying } = resuming;
    endResume();
    if (wasPlaying) autoPlay.requestStart();
  }
  const measurePing = () => {
    const start = performance.now();
    void fetch('/health', { method: 'GET', cache: 'no-store' })
      .then(() => { state.pingMs = Math.max(1, Math.round(performance.now() - start)); })
      .catch(() => { /* offline */ });
  };
  measurePing();
  pingTimerId = window.setInterval(() => { if (state.connection === connection) measurePing(); }, 10000);
  const stillSession = () => state.connection === connection && !connection.closed;
  if (initialMap !== null) {
    setTimeout(() => { void prewarmMapMonsters(warmer, initialMap, () => stillSession() && state.mapNumber === initialMap); }, 1_500);
  }
  // The effect models, textures and programs are made ready in the background, so the first cast of a skill doesn't stall.
  setTimeout(() => { void effects.prewarm((object) => warmObject(warmer, object), stillSession); }, 3_000);
  // The items' glow passes (levels, shines, excellent, ancient, the cloak's chrome) likewise, on a sword.
  setTimeout(() => {
    void prewarmItemGlow((level, excellent, ancient, place) => createItemModel({ group: 0, number: 0, glowLevel: level, excellent, ancient }, place),
      (object) => warmObject(warmer, object), stillSession);
  }, 6_000);
  warmCharacterModels();
  // The touch HUD shows this line as a short toast with touch wording (mobileHud.ts styles #loading).
  setStatus(state.mobileHud.active
    ? `${character.name}: ${currentLanguage() === 'vi' ? 'Kéo cần để đi, chạm quái để đánh, chạm NPC để nói chuyện' : 'Drag the stick to walk, tap a monster to attack, tap an NPC to talk'}`
    : `${character.name} entered the world. Left-click to walk, right-drag to turn, wheel to zoom, I for the inventory, click an NPC to talk.`, 1);
}

// ---------- reconnect after a lost connection (net/reconnect.ts) ----------

/** The page is being left or the player logged out: a closing connection is no reason to reconnect. */
let leavingPage = false;
// A page really leaving (not a BFCache stop) ends the tries still in flight without the Cancel path: no late ticket is taken.
window.addEventListener('pagehide', (event) => {
  if (event.persisted) return;
  leavingPage = true;
  setLeaveGuardActive(false);
  reconnector?.stop();
  returnToChoice?.abort();
});
// Safari bfcache restore: clear leaving state and refresh canvas layout if the page was frozen.
window.addEventListener('pageshow', (event) => {
  if (!event.persisted) return;
  leavingPage = false;
  canvasBox = null;
  resize();
});
/** Another tab signed the website in or out: a ticket asked for before that may belong to someone else. */
let websiteSessionRevision = 0;
window.addEventListener('hnmo-website-session-changed', () => { websiteSessionRevision++; });
/** The return to the server choice after Cancel (one at a time), with its own abort. */
let returnToChoice: AbortController | null = null;
const PASSWORD_SWITCH_KEY = 'hnmo.passwordSwitch';

function savePasswordSwitch(auth: { account: string; password: string }, resume: boolean): void {
  try { sessionStorage.setItem(PASSWORD_SWITCH_KEY, JSON.stringify({ ...auth, resume })); } catch { /* ignore */ }
}

function consumePasswordSwitch(): { account: string; password: string; resume: boolean } | null {
  try {
    const raw = sessionStorage.getItem(PASSWORD_SWITCH_KEY);
    if (!raw) return null;
    sessionStorage.removeItem(PASSWORD_SWITCH_KEY);
    const parsed = JSON.parse(raw) as { account?: unknown; password?: unknown; resume?: unknown };
    if (typeof parsed.account !== 'string' || typeof parsed.password !== 'string') return null;
    return { account: parsed.account, password: parsed.password, resume: parsed.resume === true };
  } catch {
    return null;
  }
}

/** A password login's account and password, in this page only (a reconnect without a website session signs in with it). */
let reconnectPassword: { account: string; password: string } | null = null;
/** The plan being come back to after the reload, until the world is there again (or Cancel). */
let resuming: ResumePlan | null = null;
/** The last come-back: which try it was, and when it was over. */
let cameBack: { attempt: number; at: number } | null = null;
let reconnectBox: ReconnectDialog | null = null;
let reconnector: Reconnector | null = null;

/** The reconnect box (one), over the world or over the page. */
function showReconnectBox(over: 'world' | 'page'): ReconnectDialog {
  reconnectBox ??= new ReconnectDialog({ onCancel: () => { sounds.click(); if (reconnector?.active) reconnector.cancel(); else cancelReconnect(); } });
  reconnectBox.setDim(over);
  state.reconnect = reconnectBox;
  return reconnectBox;
}

function closeReconnectBox(): void {
  reconnectBox?.close();
  reconnectBox = null;
  state.reconnect = null;
}

/** The step of a come-back after the reload (the box follows the login). */
function resumeStep(step: ReconnectStep): void {
  if (!resuming) return;
  reconnectBox?.set(step);
  // Entering: the loading picture and its bar come under the box, seen through the light dim.
  if (step === 'joining') reconnectBox?.setDim('world');
}

/** The come-back is over (in the world again, or on the character list): the box and the plan go. */
function endResume(): void {
  if (resuming) cameBack = { attempt: resuming.attempt, at: performance.now() };
  resuming = null;
  clearResumePlan();
  closeReconnectBox();
}

/**
 * Starts the tries for a plan (a lost connection, or the next try after a failed reload); they go on until Cancel or
 * until they are spent. `note`: why the last one failed, for the player.
 */
function startReconnect(plan: ResumePlan, note = ''): void {
  if (reconnector?.active || returnToChoice) return;
  const box = showReconnectBox(state.online ? 'world' : 'page');
  let reason = note;
  box.setNote(reason);
  const run = new Reconnector({
    show: (step, countdown, attempt) => box.set(step, countdown, attempt),
    onWaitingOffline: (waiting) => box.setWaitingOffline(waiting),
    probe: (p, signal) => probeGameServer(p, signal).catch((error: unknown) => {
      // The server doesn't answer now: that, not why it refused before.
      if (!signal.aborted) { reason = ''; box.setNote(''); }
      throw error;
    }),
    ticket: reconnectTicket,
    resume: (_plan, entry) => {
      leavingPage = true;
      setLeaveGuardActive(false);
      location.hash = new URLSearchParams({ ticket: entry.ticket, account: entry.loginName, resume: '1' }).toString();
      leavePageReload();
    },
    signedOut: () => { void askToSignInAgain(plan); },
    gaveUp: (last) => { void askHowToGoOn(last, gaveUpLines(reason)); },
    cancelled: () => cancelReconnect(),
  });
  reconnector = run;
  void run.run(plan);
}

// The network is back, or the player looks at the page again: no waiting for the next try.
window.addEventListener('online', () => reconnector?.tryNow());
document.addEventListener('visibilitychange', () => { if (!document.hidden) reconnector?.tryNow(); });

/**
 * No (more) tries by themselves: the game's box says why, and the player tries again (the same server and character) or
 * chooses a server. Without a plan there is no place to come back to: "Try again" is the server choice.
 */
async function askHowToGoOn(plan: ResumePlan | null, lines: string[]): Promise<void> {
  closeReconnectBox();
  const answer = await showConfirm({
    lines,
    primaryLabel: plan ? LOSS_TEXTS.tryAgain : LOSS_TEXTS.servers,
    secondaryLabel: plan ? LOSS_TEXTS.servers : undefined,
    tag: 'connection-lost',
  });
  if (leavingPage) return;
  if (plan && answer.button === 'primary') startReconnect({ ...plan, attempt: 0, lostAt: Date.now() });
  else cancelReconnect();
}

/** The game server is back: the connect server gives its address and the server greets a new connection. */
async function probeGameServer(plan: ResumePlan, signal: AbortSignal): Promise<void> {
  const address = await fetchGameServerAddress(plan.relay, plan.connect, plan.serverId, signal);
  const probe = new Connection(plan.relay, { ...address, encrypted: true });
  // A socket closed before it ever opened rejects open(); a server that never answers ends the probe after 6 s.
  await withProbeAbort(probe, signal, async (connection) => {
    const greeted = connection.waitFor(0xf1, 0x00, 4000);
    greeted.catch(() => undefined);
    await connection.open();
    await greeted;
  }, 6000);
}

/** The website's last answer to a try to come back was a ticket of another account (signed in on another tab). */
let otherAccountSignedIn = false;

/** A one-time ticket of the website session for the plan's account; a password login signs the website in first. */
async function reconnectTicket(plan: ResumePlan, signal: AbortSignal): Promise<{ ticket: string; loginName: string } | 'signed-out'> {
  const revision = websiteSessionRevision;
  // Cancelled, or the website session changed under the request (another tab): this answer is not to be used.
  const stale = (): boolean => signal.aborted || websiteSessionRevision !== revision;
  const gone = (): never => { throw new DOMException('Aborted', 'AbortError'); };
  otherAccountSignedIn = false;
  let entry = await requestLoginTicket(signal);
  if (signal.aborted) gone();
  if (entry === 'signed-out' && reconnectPassword && reconnectPassword.account.toLowerCase() === plan.account.toLowerCase()) {
    const signedIn = await signInWebsite(reconnectPassword.account, reconnectPassword.password, signal);
    if (signal.aborted) gone();
    if (signedIn.ok) {
      entry = await requestLoginTicket(signal);
      if (signal.aborted) gone();
    }
  }
  if (stale()) return 'signed-out';
  // The website signed in as another account: that one's characters aren't these.
  if (entry !== 'signed-out' && entry.loginName.toLowerCase() !== plan.account.toLowerCase()) {
    otherAccountSignedIn = true;
    return 'signed-out';
  }
  return entry;
}

/**
 * The server answers but the player's website session is gone (HNMO was restarted, or the session ended by itself): says so, and
 * the button leads to the website's login. Signed in as another account meanwhile, the button leads to that one's server choice.
 */
async function askToSignInAgain(plan: ResumePlan): Promise<void> {
  closeReconnectBox();
  const vi = currentLanguage() === 'vi';
  await showConfirm({
    lines: otherAccountSignedIn
      ? [vi ? 'Bạn đang đăng nhập tài khoản khác.' : 'You are signed in as another account.']
      : (vi ? ['Phiên đăng nhập đã hết.', 'Hãy đăng nhập lại.'] : ['Your sign-in has ended.', 'Please sign in again.']),
    primaryLabel: vi ? 'Tiếp tục' : (otherAccountSignedIn ? 'Continue' : 'Sign in'),
    tag: 'reconnect-sign-in',
  });
  if (!leavingPage) cancelReconnect(appendSeasonToUrl('/account.html?play=1', parseLaunchSeason(plan.column)));
}

/** Cancel (the box's button): the box closes at once, the tries are already stopped, and the game goes back to the server choice. */
function cancelReconnect(signedOutUrl?: string): void {
  closeReconnectBox();
  resuming = null;
  clearResumePlan();
  if (returnToChoice) return;
  const controller = new AbortController();
  returnToChoice = controller;
  void backToServerChoice(controller.signal, signedOutUrl).finally(() => { if (returnToChoice === controller) returnToChoice = null; });
}

/**
 * Back to the server choice (Cancel), the website session checked first by asking it for a ticket (owner 2026-11-28):
 * valid, the page reloads into the server choice with the new ticket; ended, the login screen with only the website's
 * login button and a line saying so; the website unreachable, a box saying so with Retry, which asks again (the player
 * isn't told they are signed out). A page that logged in with the developers' password form goes to its login. The page
 * leaving (`signal` aborts, or leavingPage) ends it after whatever await it is in.
 */
async function backToServerChoice(signal: AbortSignal, signedOutUrl = '/index.html?session=ended'): Promise<void> {
  const over = (): boolean => signal.aborted || leavingPage;
  for (;;) {
    let entry: Awaited<ReturnType<typeof requestLoginTicket>>;
    try {
      entry = await requestLoginTicket(signal);
    } catch {
      if (over()) return;
      if (reconnectPassword) { leavingPage = true; leavePageTo('/index.html'); return; }
      const vi = currentLanguage() === 'vi';
      await showConfirm({
        lines: [vi ? 'Không kết nối được. Hãy thử lại.' : "Can't connect right now. Try again."],
        primaryLabel: vi ? 'Thử lại' : 'Retry',
        tag: 'reconnect-unreachable',
      });
      if (over()) return;
      continue;
    }
    if (over()) return;
    leavingPage = true;
    setLeaveGuardActive(false);
    if (entry !== 'signed-out') {
      location.hash = new URLSearchParams({ ticket: entry.ticket, account: entry.loginName }).toString();
      leavePageReload();
      return;
    }
    leavePageTo(reconnectPassword ? '/index.html' : signedOutUrl);
    return;
  }
}

/** The login screen after a reconnect found the website session ended: one line over the website's login button. */
function showSessionEnded(): void {
  const params = new URLSearchParams(location.search);
  if (params.get('session') !== 'ended') return;
  params.delete('session');
  history.replaceState(null, '', location.pathname + (params.toString() ? `?${params}` : '') + location.hash);
  ui.loginError.textContent = currentLanguage() === 'vi'
    ? 'Phiên đăng nhập trên trang web đã hết. Hãy đăng nhập lại trên trang web.'
    : 'Your website session has ended. Log in on the website again.';
  ui.loginError.hidden = false;
  ui.loginError.classList.add('session-ended');
}

function startGame(play: () => Promise<void>): void {
  ui.loginError.hidden = true;
  ui.loginForm.querySelector('fieldset')!.disabled = true;
  play().then(() => {
    if (!state.connection || state.connection.closed) return;
    document.body.classList.add('ready');
    ui.hud.hidden = false;
    notifyLobbyState();
    window.__viewerReady = true;
    window.__viewer = {
      get missingAssetCount() { return getMissingAssetCount(); },
      get missingAssets() { return getMissingAssets(); },
    };
  }).catch((error) => {
    deferBackgroundPrepare(false);
    worldMeter?.dispose();
    worldMeter = null;
    hideLoadingScreen();
    // The connection was lost on the way in: the reconnect box or its question is up already.
    if (error instanceof StartupAbortedError || reconnector?.active) {
      state.connection = undefined;
      return;
    }
    state.connection?.close();
    state.connection = undefined;
    console.error(error);
    clearStageLoadError();
    ui.login.hidden = false;
    ui.characters.hidden = true;
    ui.loginForm.querySelector('fieldset')!.disabled = false;
    // The login screen comes back with the error: the website's login button (the ticket is spent).
    document.body.classList.remove('stage-pending', 'ticket-entry');
    notifyLobbyState();
    showError(error);
    // A come-back that failed after the reload (the server still busy with the old session, say): the next try.
    const plan = resuming;
    if (error instanceof DestinationGoneError) {
      // The place the ticket was for is gone (or can't be confirmed): no more tries there, the login screen says so.
      if (plan) endResume();
      return;
    }
    const refusal = refusalOf(error);
    if (plan) {
      resuming = null;
      if (refusal.again) startReconnect({ ...plan, attempt: plan.attempt + 1 }, refusal.note);
      else void askHowToGoOn(null, [refusal.note]);
      return;
    }
    // The first way in with the website's ticket (which is spent now): the server choice again, with a new one.
    if (!reconnectPassword && (error instanceof ConnectionError || (error instanceof LoginRefusedError && refusal.again))) {
      void askHowToGoOn(null, [error instanceof ConnectionError ? LOSS_TEXTS.unreachable : refusal.note || error.message]);
    }
  });
}

function readTicketFromHash(): { account: string; ticket: string; go?: 'arena' | 'home'; season?: LaunchSeasonKey; resume: boolean } | null {
  const hash = location.hash.startsWith('#') ? location.hash.slice(1) : location.hash;
  if (!hash) return null;
  const parsed = readLaunchParamsFromUrl(hash, location.search);
  if (!parsed.ticket) return null;
  // Remove the one-time ticket from the address bar right away so it doesn't linger in history.
  history.replaceState(null, '', location.pathname + location.search);
  return {
    account: parsed.account,
    ticket: parsed.ticket,
    go: parsed.go,
    season: parsed.season,
    resume: parsed.resume,
  };
}

function updateWebsiteLoginButtonLanguage(): void {
  const button = document.getElementById('websiteLoginButton');
  if (button) button.textContent = currentLanguage() === 'vi' ? 'Đăng nhập trên trang web' : 'Log in on the website';
}

interface SavedAccountEntry {
  username: string;
  host: string;
  port: string;
  relay: string;
  updatedAt: number;
}

const SAVED_ACCOUNTS_KEY = 'hnmo.savedAccounts';

function loadSavedAccounts(): SavedAccountEntry[] {
  try {
    const parsed = JSON.parse(localStorage.getItem(SAVED_ACCOUNTS_KEY) ?? '[]') as unknown;
    return Array.isArray(parsed)
      ? parsed.filter((x): x is SavedAccountEntry => Boolean(x && typeof x.username === 'string' && x.username.trim()))
      : [];
  } catch {
    return [];
  }
}

function rememberSavedAccount(entry: Omit<SavedAccountEntry, 'updatedAt'>): void {
  if (!entry.username.trim()) return;
  const normalized = entry.username.trim();
  const next: SavedAccountEntry[] = [
    { ...entry, username: normalized, updatedAt: Date.now() },
    ...loadSavedAccounts().filter((a) => a.username.toLowerCase() !== normalized.toLowerCase()),
  ].slice(0, 6);
  try { localStorage.setItem(SAVED_ACCOUNTS_KEY, JSON.stringify(next)); } catch { /* ignore */ }
}

function removeSavedAccount(username: string): void {
  const next = loadSavedAccounts().filter((a) => a.username.toLowerCase() !== username.toLowerCase());
  try { localStorage.setItem(SAVED_ACCOUNTS_KEY, JSON.stringify(next)); } catch { /* ignore */ }
}

function renderSavedAccounts(): void {
  const container = document.getElementById('savedAccounts');
  if (!container) return;
  const list = loadSavedAccounts();
  container.hidden = list.length === 0;
  container.replaceChildren();
  if (list.length === 0) return;

  const head = document.createElement('div');
  head.className = 'saved-accounts-head';
  head.textContent = currentLanguage() === 'vi' ? 'Tài khoản đã lưu' : 'Saved accounts';

  const row = document.createElement('div');
  row.className = 'saved-accounts-list';
  for (const acc of list) {
    const chip = document.createElement('span');
    chip.className = 'saved-account-chip';
    const pickBtn = document.createElement('button');
    pickBtn.type = 'button';
    pickBtn.className = 'saved-account-pick';
    pickBtn.textContent = acc.username;
    const meta = document.createElement('small');
    meta.textContent = `:${acc.port || '44406'}`;
    pickBtn.append(meta);
    pickBtn.addEventListener('click', () => {
      for (const [key, val] of Object.entries({ username: acc.username, host: acc.host, port: acc.port, relay: acc.relay })) {
        const input = ui.loginForm.elements.namedItem(key) as HTMLInputElement | null;
        if (input && val) input.value = val;
      }
      const pw = ui.loginForm.elements.namedItem('password') as HTMLInputElement | null;
      pw?.focus();
    });
    const delBtn = document.createElement('button');
    delBtn.type = 'button';
    delBtn.className = 'saved-account-del';
    delBtn.textContent = '×';
    delBtn.setAttribute('aria-label', `Remove ${acc.username}`);
    delBtn.addEventListener('click', () => {
      removeSavedAccount(acc.username);
      renderSavedAccounts();
    });
    chip.append(pickBtn, delBtn);
    row.append(chip);
  }
  container.append(head, row);
}

function wireLoginCredentialWarnings(
  userInput: HTMLInputElement | null,
  passwordInput: HTMLInputElement | null,
): { updateLanguage: () => void; reset: () => void } {
  let showingCredentialWarning = false;
  const showCredentialWarning = () => {
    showingCredentialWarning = true;
    ui.loginError.textContent = currentLanguage() === 'vi' ? CREDENTIAL_ASCII_MESSAGE.vi : CREDENTIAL_ASCII_MESSAGE.en;
    ui.loginError.hidden = false;
  };
  const clearCredentialWarning = () => {
    if (showingCredentialWarning && !hasRejectedCredentialInput(userInput?.value ?? '', passwordInput?.value ?? '')) {
      showingCredentialWarning = false;
      ui.loginError.hidden = true;
    }
  };
  guardCredentialInput(userInput, 'account', showCredentialWarning, false, clearCredentialWarning);
  guardCredentialInput(passwordInput, 'password', showCredentialWarning, false, clearCredentialWarning);
  return {
    updateLanguage: () => { if (showingCredentialWarning) showCredentialWarning(); },
    reset: () => { showingCredentialWarning = false; },
  };
}

function initLogin() {
  document.body.classList.toggle('dev-login', devLoginOn());
  showSessionEnded();
  const saved = loadSettings();
  // HNMO.Web serves the page and the relay from the same address.
  const defaults = { relay: `${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/relay`, host: '127.0.0.1', port: 44406, username: '' };
  const initial = { ...defaults, ...saved };
  for (const [key, value] of Object.entries(initial)) {
    const input = ui.loginForm.elements.namedItem(key) as HTMLInputElement | null;
    if (input) input.value = String(value);
  }
  let updateCredentialWarningLanguage = () => {};
  let resetCredentialWarning = () => {};
  const loginUserInput = ui.loginForm.elements.namedItem('username') as HTMLInputElement | null;
  const loginPasswordInput = ui.loginForm.elements.namedItem('password') as HTMLInputElement | null;
  ({ updateLanguage: updateCredentialWarningLanguage, reset: resetCredentialWarning } = wireLoginCredentialWarnings(loginUserInput, loginPasswordInput));
  updateWebsiteLoginButtonLanguage();
  renderSavedAccounts();
  onLanguageChange(() => { updateWebsiteLoginButtonLanguage(); renderSavedAccounts(); updateCredentialWarningLanguage(); });
  mountLoginNewsPanel(document.getElementById('loginNewsPanel'));

  const fetchWebsiteSettings = (timeoutMs: number) => fetch('/website/settings', { cache: 'no-cache', signal: AbortSignal.timeout(timeoutMs) })
    .then((r) => (r.ok ? (r.json() as Promise<{ requireWebsiteLogin?: boolean; connectServerPort?: number; assetBaseUrl?: string }>) : null))
    .catch(() => null);
  const websiteSettingsPromise = fetchWebsiteSettings(3000);

  void websiteSettingsPromise.then((d) => {
    if (d?.assetBaseUrl && d.assetBaseUrl.startsWith('https://')) {
      setDataBaseUrl(d.assetBaseUrl);
    }
    if (d?.requireWebsiteLogin) {
      const fieldset = ui.loginForm.querySelector('fieldset');
      if (fieldset) fieldset.hidden = true;
    }
    if (d?.connectServerPort && d.connectServerPort > 0 && !saved.port) {
      const portInput = ui.loginForm.elements.namedItem('port') as HTMLInputElement | null;
      if (portInput && portInput.value === '44406') portInput.value = String(d.connectServerPort);
    }
  });

  const resolveConnectPort = async (form: LoginSettings, forceWebsitePort = false): Promise<LoginSettings> => {
    if (forceWebsitePort || (!saved.port && form.port === '44406')) {
      // The 3 s answer above only fills the form early. Connecting needs the real port: a server whose connect server
      // isn't on 44406 was otherwise dialled on 44406 whenever /website/settings came late (a busy computer, another
      // game tab entering the world), and the relay refused it ("Couldn't reach the relay").
      const d = (await websiteSettingsPromise) ?? (await fetchWebsiteSettings(15_000));
      if (d?.connectServerPort && d.connectServerPort > 0) {
        return { ...form, port: String(d.connectServerPort) };
      }
    }
    return form;
  };

  let preferredSeason: LaunchSeasonKey | undefined = readLaunchParamsFromUrl(location.hash, location.search).season;
  const applyPreferredSeason = (season: LaunchSeasonKey | undefined): void => {
    preferredSeason = season;
    if (season) {
      document.body.dataset.preferredSeason = season;
    } else {
      delete document.body.dataset.preferredSeason;
    }
    const loginLink = document.getElementById('websiteLoginButton') as HTMLAnchorElement | null;
    if (loginLink) {
      loginLink.href = appendSeasonToUrl('/account.html?play=1', season);
    }
  };
  applyPreferredSeason(preferredSeason);

  let ticketStarted = false;
  const startPendingTicket = (pendingTicket: NonNullable<ReturnType<typeof readTicketFromHash>>): void => {
    if (ticketStarted) return;
    ticketStarted = true;
    // Entering with the website's ticket: nothing of the login screen shows, only what comes next (index.html).
    document.body.classList.add('ticket-entry');
    const effectiveSeason = pendingTicket.season ?? preferredSeason;
    if (effectiveSeason) applyPreferredSeason(effectiveSeason);
    const form: LoginSettings = {
      username: pendingTicket.account || String(initial.username ?? ''),
      password: '',
      host: String(initial.host),
      port: String(initial.port),
      relay: String(initial.relay),
    };
    const usernameInput = ui.loginForm.elements.namedItem('username') as HTMLInputElement | null;
    if (usernameInput && form.username) usernameInput.value = form.username;
    // Back after a lost connection (net/reconnect.ts): the same server and character, the box until the world is there.
    const plan = pendingTicket.resume ? loadResumePlan(form.username) : null;
    if (plan) {
      resuming = plan;
      showReconnectBox('page').set('connecting');
      startGame(async () => playOnline({ ...(await resolveConnectPort(form, true)), relay: plan.relay }, pendingTicket.ticket, undefined, plan, effectiveSeason));
    } else if (pendingTicket.resume) {
      // A come-back ticket without its plan (another account's, expired or lost): never the server choice with a ticket
      // meant for a place; the login screen says so.
      startGame(async () => { throw new DestinationGoneError(destinationGone()); });
    } else {
      startGame(async () => playOnline(await resolveConnectPort(form, true), pendingTicket.ticket, pendingTicket.go, undefined, effectiveSeason));
    }
  };

  const pendingTicket = readTicketFromHash();
  if (pendingTicket) {
    startPendingTicket(pendingTicket);
  } else {
    const pwSwitch = consumePasswordSwitch();
    if (pwSwitch) {
      ticketStarted = true;
      document.body.classList.add('ticket-entry');
      const form: LoginSettings = {
        username: pwSwitch.account,
        password: pwSwitch.password,
        host: String(initial.host),
        port: String(initial.port),
        relay: String(initial.relay),
      };
      const plan = pwSwitch.resume ? loadResumePlan(pwSwitch.account) : null;
      if (plan) {
        resuming = plan;
        showReconnectBox('page').set('connecting');
        startGame(async () => playOnline({ ...(await resolveConnectPort(form)), relay: plan.relay }, undefined, undefined, plan, preferredSeason));
      } else {
        startGame(async () => playOnline(await resolveConnectPort(form), undefined, undefined, undefined, preferredSeason));
      }
    }
  }
  window.addEventListener('hashchange', () => {
    const nextSeason = readLaunchParamsFromUrl(location.hash, location.search).season;
    if (nextSeason) applyPreferredSeason(nextSeason);
    const ticket = readTicketFromHash();
    if (ticket) startPendingTicket(ticket);
  });

  ui.loginForm.addEventListener('submit', (event) => {
    event.preventDefault();
    resetCredentialWarning();
    ticketStarted = true;
    // The form's text inputs, by name.
    const data = new FormData(ui.loginForm);
    const field = (name: keyof LoginSettings) => String(data.get(name) ?? '');
    const form: LoginSettings = { username: field('username'), password: field('password'), host: field('host'), port: field('port'), relay: field('relay') };
    // Resolve /website/settings before persisting settings so a stale default port (44406) isn't locked into localStorage.
    startGame(async () => {
      const resolved = await resolveConnectPort(form);
      const portInput = ui.loginForm.elements.namedItem('port') as HTMLInputElement | null;
      if (portInput && portInput.value === '44406' && resolved.port !== '44406') portInput.value = resolved.port;
      const { password, username: _u, ...withoutUser } = resolved;
      saveSettings(withoutUser);
      return playOnline(resolved, undefined, undefined, undefined, preferredSeason);
    });
  });
}

resize();
initLogin();
initPwaSupport();
setUpGuide();
setUpBuildPlannerOverlay();
gameOptionsWindow = settingsWindow = setUpSettings(
  { renderer, scene, camera, effects: () => state.effects?.root },
  {
    performanceReport: () => { void perfWindow.open().then(() => perfWindow.record()); },
    textureQualityChanged: () => { clearTextureCache(); },
    hudModeChanged: (mode: HudMode) => {
      state.mobileHud?.setMode(mode);
      window.dispatchEvent(new CustomEvent('hnmo-hud-mode', { detail: { mode } }));
    },
    groundNamesChanged: (on) => { state.ground?.setNamesToggled(on); },
    groundNamesState: () => state.ground?.namesToggled ?? loadGameSettings().groundNames,
    cameraLockedChanged: (locked) => { cameraLocked = locked; },
    mapWeatherChanged: (on) => { syncMapWeather(on); },
    resetCamera: () => { resetCameraView(); },
    canSwitchSession: () => Boolean(state.switchCharacter && !document.getElementById('hud')?.hidden),
    switchCharacter: () => { state.switchCharacter?.(); },
    switchServer: () => { state.switchServer?.(); },
    testSpeedState: () => testSpeed.uiState,
    testSpeedChanged: (next) => { void testSpeed.update(next); },
  },
);
testSpeed.onChange(() => settingsWindow.refreshTestSpeed());
// The login theme (it starts with the first click or key: browsers hold sound back until then).
sounds.audio.playMusic(loginMusic(false));
// Row 134: Dev/QA Bot Studio is strictly opt-in via ?devqa=1; without it, no request is made and no code is loaded.
if (new URLSearchParams(location.search).get('devqa') === '1') {
  void import('./devqa/devQaPanelView.js').then(async ({ fetchDevQaStatus, mountDevQaPanel, postDevQaStopAll }) => {
    const status = await fetchDevQaStatus();
    if (!status.featureAllowed || !status.leaseValid) return;
    mountDevQaPanel({
      host: document.body,
      gateInput: {
        masterSwitchEnabled: status.featureAllowed,
        lease: {
          leaseId: 'server-verified',
          domain: 'HNMO-DEV-QA-LEASE-V1',
          featureSwitch: 'dev-qa:bot-studio',
          issuedAtUtc: new Date(Date.now() - 1000).toISOString(),
          expiresAtUtc: new Date(Date.now() + 3600_000).toISOString(),
          revoked: false,
          maxVisibleBots: 5,
          maxSwarmBots: 50,
          allowIsolatedTestSpeedMultiplier: false,
          isIsolatedTestMode: false,
          signatureVerified: status.leaseValid,
        },
        nowMs: Date.now(),
      },
      locale: currentLanguage() === 'vi' ? 'vi' : 'en',
      bindF9Hotkey: false, // F9 stays Top races.
      onStopAll: () => { void postDevQaStopAll(); },
    });
  }).catch(() => undefined);
}
requestAnimationFrame(frame);
}

/** The start screen's data of a secondary realm server: its own /website/data/<realm>, else matching-season world in Season 6.3's data. */
export function realmServerMeta(id: number, realm: RealmMetadataKey, own: Map<number, WebsiteServerMeta>, seasonSix: Map<number, WebsiteServerMeta>): WebsiteServerMeta | undefined {
  const mine = own.get(id);
  if (mine) return { ...mine, season: realm === 's9' ? 's9' : 's6', worldSeason: realm };
  const fromBase = seasonSix.get(id);
  return (fromBase?.worldSeason ?? fromBase?.season) === realm ? fromBase : undefined;
}

/** The start screen's data of a Season 9 server: its own program's, else a Season 9 world of Season 6.3's data. */
export function seasonNineServerMeta(id: number, own: Map<number, WebsiteServerMeta>, seasonSix: Map<number, WebsiteServerMeta>): WebsiteServerMeta | undefined {
  return realmServerMeta(id, 's9', own, seasonSix);
}

export function describeServerChoice(id: number, load: number, meta?: WebsiteServerMeta, vi = currentLanguage() === 'vi', inSeasonColumn = false): string {
  const groupName = meta?.worldLabel || (vi ? DEFAULT_SERVER_GROUP_NAME_VI : DEFAULT_SERVER_GROUP_NAME);
  const channel = (id % 20) + 1;
  const sharedLabel = formatSharedChannelLabel({
    groupName,
    channel,
    description: meta?.description,
    vip: !!meta?.vipOnly,
    pvp: meta?.pvpEnabled,
    load,
  }, vi);
  // The season badge comes with a world's name: without the website's data there is one world, Season 6.3.
  // In a season's column of the start screen the column says the season.
  const displaySeason = meta?.worldSeason ?? meta?.season ?? 's6';
  const badge = meta?.worldLabel && !inSeasonColumn
    ? ` <span class="season-badge season-${displaySeason}" title="${vi ? 'Phiên bản của thế giới này' : "This world's season"}">${worldSeasonBadge(displaySeason)}</span>`
    : '';
  const title = meta?.worldLabel ? `${escapeHtml(meta.worldLabel)}${badge} — ${escapeHtml(sharedLabel)}` : escapeHtml(sharedLabel);
  const vipBadge = meta?.vipOnly
    ? (vi ? ' 🔒 <span style="color:var(--gold);font-weight:700">[Phòng VIP]</span>' : ' 🔒 <span style="color:var(--gold);font-weight:700">[VIP only]</span>')
    : '';
  const details: string[] = [`${load}% ${vi ? 'tải' : 'load'}`];
  if (typeof meta?.experienceRate === 'number') details.push(`EXP ${meta.experienceRate}×`);
  if (typeof meta?.dropRate === 'number' && meta.dropRate !== 1) details.push(`Drop ${meta.dropRate}×`);
  if (typeof meta?.zenRate === 'number' && meta.zenRate !== 1) details.push(`Zen ${meta.zenRate}×`);
  if (meta?.pvpEnabled === false) details.push('Non-PvP');
  return inSeasonColumn
    ? `<span class="server-name">${title}${vipBadge}</span> <small>${details.join(' · ')}</small>`
    : `${title}${vipBadge} <small>${details.join(' · ')}</small>`;
}
