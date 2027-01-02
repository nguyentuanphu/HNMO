// Adaptive Mobile & Tablet Landscape HUD (ROADMAP 17.1-17.8).
// A compact touch layout that leaves the game in view: a small hero card (life / mana; a tap for AG, SD and the
// status line), one top-right row (bag, item names, auto play, menu, mini map), a joystick with a chat bubble,
// the attack button with five skills on an arc, and a menu sheet (QoL row, grouped menu, the key list) for the
// rest. It keeps #touchBar and #touchFight (restyled while it shows).

import { leavePageReload } from './leaveGuard.js';
import type { Chat, ChatKind } from '../game/chat.js';
import type { Item } from '../game/inventory.js';
import { skillIconSprite } from '../game/skills.js';
import { currentLanguage, onLanguageChange, setLanguage } from '../i18n.js';
import { CHAT_MAX, isBlocked as chatIsBlocked, loadWindowSize, saveWindowSize, setBlocked as chatSetBlocked, type BoxWindowBounds } from '../game/chatExtras.js';
import { loadMiniMapData, type MiniMapMarker } from '../game/miniMapData.js';
import { isWakeLockActive, type HudMode } from '../render/quality.js';
import { drawItem } from './itemIcons.js';
import { iconDecorator } from './buffStrip.js';
import { applyDecorator, loadImage, syncOpenPanelState } from './rml.js';
import { ensureTouchArt, touchIcon, windowIcon, type TouchIcon } from './touchArt.js';
import { isTouchPhone } from './touchControls.js';
import { syncAutoLootModeToServer } from './savedLootFilterSync.js';

const MACROS_KEY = 'hnmo.chatMacros';
const LOOT_FILTER_KEY = 'hnmo.autoLootFilter';

export type LootFilterMode = 'all' | 'jewels' | 'zen';
const LOOT_FILTERS: readonly LootFilterMode[] = ['all', 'jewels', 'zen'];

export interface ChatMacro {
  label: string;
  text: string;
}

const DEFAULT_MACROS_EN: ChatMacro[] = [
  { label: 'Hi', text: 'Hello!' },
  { label: 'PT', text: 'Looking for party!' },
  { label: 'Buff', text: 'Buff please!' },
  { label: 'Reset', text: '/reset' },
  { label: 'Town', text: '/move lorencia' },
];

const DEFAULT_MACROS_VI: ChatMacro[] = [
  { label: 'Chào', text: 'Xin chào mọi người!' },
  { label: 'Xin PT', text: 'Cho mình xin slot party!' },
  { label: 'Xin Buff', text: 'Cho mình xin buff nhé!' },
  { label: 'Reset', text: '/reset' },
  { label: 'Về thành', text: '/move lorencia' },
];

export interface MobilePartyDot {
  name: string;
  cell: { x: number; y: number };
}

export interface MobileBuffBadge {
  /** The game's number of the buff, for its icon. */
  buff?: number;
  label: string;
  secondsLeft: number;
}

export interface MobileHudSnapshot {
  heroName: string;
  className: string;
  classIndex: number;
  level: number;
  resets: number;
  safeZone: boolean;
  fps: number;
  batterySaver: boolean;
  wakeLock: boolean;
  hideOtherPlayers: boolean;
  autoPlayActive: boolean;
  hp: number;
  maxHp: number;
  sd: number;
  maxSd: number;
  mp: number;
  maxMp: number;
  ag: number;
  maxAg: number;
  expFraction: number;
  expPercentText: string;
  mapNumber: number | null;
  mapName: string;
  cell: { x: number; y: number };
  buffs: MobileBuffBadge[];
  partyDots: MobilePartyDot[];
  targetName: string | null;
  skillHotkeys: {
    hotkey: string;
    selected: boolean;
    cooldown: number;
    usable: boolean;
    skillId?: number;
    cooldownRemainingSec?: number;
  }[];
  potionCounts: number[];
  /** Live potion items bound to slots Q/W/E/R for genuine 3D MU sprite rendering. */
  potionItems?: (Item | null)[];
  /** The target's life as a share (0-1) from the last hit; null or -1 while unknown. */
  targetHealth?: number | null;
  /** True when the locked target is a boss/elite mob. */
  targetIsBoss?: boolean;
  /** Live audio mute flag for the quick sound button. */
  muted?: boolean;
  /** Compact quest / onboarding tracker line pair. */
  quest?: { title: string; detail: string; done?: boolean } | null;
  /** Zen in the bag. */
  zen?: number;
  /** The round trip to the server in ms, when the game measures it. */
  pingMs?: number | null;
}

export interface MobileHudActions {
  chat: Chat;
  stickMove: (nx: number, ny: number) => void;
  walkToCell: (cell: { x: number; y: number }) => void;
  fight: () => void;
  cycleTarget: () => string | null;
  pickNearest: () => boolean;
  toggleAutoPlay: () => void;
  openAutoSettings: () => void;
  openBag: () => void;
  openCharacter: () => void;
  openParty: () => void;
  openWarp: () => void;
  openFullMap: () => void;
  openRanking: () => void;
  openGuide: () => void;
  openTimetable: () => void;
  openCashShop: () => void;
  openSettings: () => void;
  sendCommand: (command: string) => void;
  triggerAutoBuff: () => void;
  toggleHidePlayers: () => boolean;
  toggleBatterySaver: () => boolean;
  toggleWakeLock: () => boolean;
  sellJunk: () => void;
  repairAll: () => void;
  setLootFilter?: (mode: LootFilterMode) => void;
  /** Current season/realm key (e.g. s6, s9, arena, classic) for server-side loot filter sync. */
  getRealm?: () => string;
  /** Current character name for server-side loot filter sync. */
  getCharacterName?: () => string;
  /** Blocks or unblocks a player's chat (long press on their line). */
  setBlocked?: (name: string, blocked: boolean) => void;
  isBlocked?: (name: string) => boolean;
  /** Opens Quest window or active onboarding step. */
  openQuest?: () => void;
  /** Toggles game sound mute and returns the new muted state. */
  toggleSound?: () => boolean;
  isMuted?: () => boolean;
  /** Back to the character list. */
  switchCharacter?: () => void;
  isEventInventoryAvailable?: () => boolean;
}

interface Labels {
  safeZone: string;
  combatZone: string;
  lv: string;
  rs: string;
  ranking: string;
  guide: string;
  reset: string;
  events: string;
  shop: string;
  settings: string;
  autoPlay: string;
  autoShort: string;
  autoBuff: string;
  warp: string;
  party: string;
  pick: string;
  bag: string;
  menu: string;
  macros: string;
  editMacros: string;
  saveMacros: string;
  chatPlaceholder: string;
  send: string;
  tabs: string[];
  targetNone: string;
  qolTitle: string;
  sellJunk: string;
  repairAll: string;
  hidePlayers: string;
  batterySaver: string;
  wakeLock: string;
  lootFilter: string;
  lootNames: Record<LootFilterMode, string>;
  touchBarToggle: string;
  close: string;
  wakeActive: string;
  pinchHint: string;
  guild: string;
  on: string;
  off: string;
  hudSize: string;
  hideAll: string;
  showAll: string;
  hideShort: string;
  showShort: string;
  unfoldRow: string;
  questFold: string;
  layout: string;
  layouts: string[];
  assignHint: string;
  done: string;
  moreMacros: string;
  sizes: [string, string, string];
  groups: { character: string; social: string; trade: string; activities: string; settings: string; help: string; switchChar: string };
  block: string;
  unblock: string;
  report: string;
  reportHint: string;
  chatToggle: string;
  pickUp: string;
  skillPage: string;
  switchConfirm: string;
  battery: string;
  powerSave: string;
  questDefaultTitle: string;
  questDefaultDetail: string;
  soundMute: string;
  soundShort: string;
  editShort: string;
  fullMap: string;
}

function labels(): Labels {
  const vi = currentLanguage() === 'vi';
  return {
    safeZone: vi ? 'An Toàn' : 'Safe Zone',
    combatZone: vi ? 'Chiến Đấu' : 'Combat',
    lv: vi ? 'Cấp' : 'Lv',
    rs: 'RS',
    ranking: vi ? 'BXH' : 'Rank',
    guide: vi ? 'Cẩm Nang' : 'Guide',
    reset: 'Reset',
    events: vi ? 'Hoạt Động' : 'Events',
    shop: 'Cash Shop',
    settings: vi ? 'Cài Đặt' : 'Settings',
    autoPlay: vi ? 'Tự động' : 'Auto',
    autoShort: vi ? 'Tự động' : 'Auto',
    autoBuff: 'Auto Buff',
    warp: vi ? 'Dịch Chuyển' : 'Warp',
    party: vi ? 'Tổ Đội' : 'Party',
    pick: vi ? 'Nhặt' : 'Pick',
    bag: vi ? 'Túi Đồ' : 'Bag',
    menu: 'Menu',
    macros: vi ? 'Mẫu Chat' : 'Macros',
    editMacros: vi ? 'Sửa câu mẫu chat' : 'Edit Chat Macros',
    saveMacros: vi ? 'Lưu' : 'Save',
    chatPlaceholder: vi ? 'Nhập tin nhắn...' : 'Type a message...',
    send: vi ? 'Gửi' : 'Send',
    tabs: vi ? ['Thế giới', 'Mật', 'Đội', 'Hội', 'Hệ thống'] : ['All', 'Whisper', 'Party', 'Guild', 'System'],
    targetNone: vi ? 'Mục tiêu' : 'Target',
    qolTitle: vi ? 'Tiện ích & Cài đặt nhanh' : 'Quick Menu & Mobile QoL',
    sellJunk: vi ? 'Bán đồ rác' : 'Sell Junk',
    repairAll: vi ? 'Sửa tất cả' : 'Repair All',
    hidePlayers: vi ? 'Ẩn người chơi' : 'Hide Players',
    batterySaver: vi ? 'Tiết kiệm pin (30 khung hình/giây)' : 'Battery Saver (30 FPS)',
    wakeLock: vi ? 'Giữ sáng màn hình' : 'Keep Screen Awake',
    lootFilter: vi ? 'Lọc tự nhặt' : 'Auto-Loot Filter',
    lootNames: {
      all: vi ? 'Tất cả' : 'All items',
      jewels: vi ? 'Ngọc & Hoàn Hảo' : 'Jewels + Exc',
      zen: vi ? 'Chỉ Zen' : 'Zen only',
    },
    touchBarToggle: vi ? 'Phím Tắt' : 'Keys',
    close: vi ? 'Đóng' : 'Close',
    wakeActive: vi ? 'Sáng MH' : 'Awake',
    pinchHint: vi ? 'Chạm để đi' : 'Tap map to walk',
    guild: vi ? 'Bang' : 'Guild',
    on: vi ? 'BẬT' : 'ON',
    off: vi ? 'TẮT' : 'OFF',
    hudSize: vi ? 'Cỡ giao diện' : 'HUD size',
    sizes: vi ? ['Nhỏ', 'Vừa', 'Lớn'] : ['Small', 'Normal', 'Large'],
    groups: vi
      ? { character: 'Nhân vật', social: 'Xã hội', trade: 'Giao dịch', activities: 'Hoạt động', settings: 'Cài đặt', help: 'Trợ giúp', switchChar: 'Đổi nhân vật' }
      : { character: 'Character', social: 'Social', trade: 'Trade', activities: 'Activities', settings: 'Settings', help: 'Help', switchChar: 'Switch character' },
    block: vi ? 'Chặn' : 'Block',
    unblock: vi ? 'Bỏ chặn' : 'Unblock',
    report: vi ? 'Báo cáo' : 'Report',
    reportHint: vi
      ? 'Để báo cáo %s: chụp màn hình và gửi cho GM trong game hoặc qua trang hỗ trợ của website.'
      : 'To report %s: take a screenshot and send it to a GM in the game or through the website\'s support page.',
    chatToggle: vi ? 'Ẩn/hiện chat' : 'Show/hide chat',
    pickUp: vi ? 'Nhặt đồ' : 'Pick up',
    skillPage: vi ? 'Đổi trang kỹ năng (1-5 / 6-0)' : 'Switch skill page (1-5 / 6-0)',
    switchConfirm: vi ? 'Về màn chọn nhân vật? Trò chơi sẽ tải lại.' : 'Go back to the character list? The game reloads.',
    battery: vi ? 'Pin' : 'Battery',
    powerSave: vi ? 'Tiết kiệm pin' : 'Power save',
    questDefaultTitle: vi ? 'Nhiệm vụ & Hướng dẫn' : 'Quests & Guide',
    questDefaultDetail: vi ? 'Chạm để xem nhiệm vụ (T/Y)' : 'Tap for quests & steps (T/Y)',
    soundMute: vi ? 'Bật / Tắt âm thanh' : 'Mute / Unmute sound',
    soundShort: vi ? 'Loa' : 'Sound',
    editShort: vi ? 'Sửa' : 'Edit',
    hideAll: vi ? 'Ẩn hết' : 'Hide all',
    showAll: vi ? 'Hiện lại' : 'Show again',
    hideShort: vi ? 'Ẩn' : 'Hide',
    showShort: vi ? 'Hiện' : 'Show',
    unfoldRow: vi ? 'Mở / thu gọn hàng nút' : 'Open / fold the row of buttons',
    questFold: vi ? 'Mở / thu gọn nhiệm vụ' : 'Open / fold the quest',
    layout: vi ? 'Sắp xếp nút' : 'Button layout',
    layouts: vi ? ['Một hàng', 'Vòng cung'] : ['One row', 'Arc'],
    assignHint: vi ? 'Chạm một ô để đặt kỹ năng hoặc bình máu' : 'Tap a place to set its skill or potion',
    done: vi ? 'Xong' : 'Done',
    moreMacros: vi ? 'Xem thêm câu mẫu' : 'More quick messages',
    fullMap: vi ? 'Bản đồ lớn' : 'Full map',
  };
}

const HUD_SCALE_KEY = 'hnmo.mobileHudScale';
const HUD_SCALES = [0.91, 1, 1.18] as const;
const SKILL_PAGE_KEY = 'hnmo.mobileSkillPage';
const MAP_OPEN_KEY = 'hnmo.mobileMiniMapOpen';
const QUEST_COLLAPSED_KEY = 'hnmo.mobileQuestFolded';
const ROW_FOLDED_KEY = 'hnmo.mobileRowFolded';
const LAYOUT_KEY = 'hnmo.mobileButtonLayout';
const HERO_OPEN_KEY = 'hnmo.mobileHeroOpen';
const CHAT_OPEN_KEY = 'hnmo.mobileChatOpen';
const CLEAN_KEY = 'hnmo.mobileHudClean';
/** The smallest page on which every part of the HUD has its own place; a smaller page makes all parts smaller. */
const HUD_PAGE = { width: 667, height: 375 } as const;

function readNumber(key: string, fallback: number): number {
  try { const v = Number(localStorage.getItem(key)); return Number.isFinite(v) && localStorage.getItem(key) !== null ? v : fallback; } catch { return fallback; }
}
function writeValue(key: string, value: string): void {
  try { localStorage.setItem(key, value); } catch { /* private window: not remembered */ }
}

/** The grouped menu (left: groups, right: buttons); keys and window events as the desktop's keys open them. */
interface MenuEntry { icon: string; art?: TouchIcon; en: string; vi: string; key?: string; event?: string; run?: (hud: MobileHud) => void; /** The present choice; the entry stays open and shows the next one. */ state?: (hud: MobileHud) => string; visible?: (hud: MobileHud) => boolean }
const MENU_GROUPS: { id: keyof Labels['groups']; entries: MenuEntry[] }[] = [
  { id: 'character', entries: [
    { icon: 'I', en: 'Bag', vi: 'Túi đồ', key: 'i' },
    { icon: 'EI', en: 'Event bag', vi: 'Túi sự kiện', event: 'hnmo-event-inventory-open', visible: (hud) => hud.isEventInventoryAvailable() },
    { icon: 'C', en: 'Character', vi: 'Nhân vật', key: 'c' },
    { icon: '+', en: 'Add stats', vi: 'Cộng điểm', event: 'hnmo-add-stats-open' },
    { icon: 'T', en: 'Quests', vi: 'Nhiệm vụ', key: 't' },
    { icon: 'J', en: 'Missions', vi: 'Nhiệm vụ ngày', key: 'j' },
    { icon: 'Z', en: 'Auto Play', vi: 'Tự động chơi', key: 'z' },
    { icon: 'M', en: 'Warp', vi: 'Dịch chuyển', key: 'm' },
    { icon: 'B', en: 'Auto buff', vi: 'Tự buff', run: (hud) => hud.autoBuff() },
    { icon: 'R', en: 'Reset', vi: 'Reset', art: 'reset', run: (hud) => hud.resetInfo() },
    { icon: 'MAP', en: 'Full map', vi: 'Bản đồ', key: 'Tab' },
    { icon: 'MNT', en: 'Mount chain', vi: 'Bộ sưu tập thú cưỡi', event: 'hnmo-mount-chain-open' },
  ] },
  { id: 'social', entries: [
    { icon: 'P', en: 'Party', vi: 'Tổ đội', key: 'p' },
    { icon: 'F', en: 'Friends', vi: 'Bạn bè', key: 'f' },
    { icon: 'G', en: 'Guild', vi: 'Bang hội', key: 'g' },
    { icon: 'D', en: 'Commands', vi: 'Lệnh', key: 'd' },
    { icon: 'K', en: 'Community', vi: 'Cộng đồng', key: 'k' },
    { icon: 'GN', en: 'Gens', vi: 'Gens', key: 'b' },
    { icon: 'MR', en: 'Marriage', vi: 'Kết hôn', event: 'hnmo-marriage-open' },
    { icon: 'BOX', en: 'Mailbox', vi: 'Hộp thư', event: 'hnmo-giftbox-open' },
  ] },
  { id: 'trade', entries: [
    { icon: 'X', en: 'Cash shop', vi: 'Cửa hàng', key: 'x' },
    { icon: 'MKT', en: 'Market', vi: 'Chợ', event: 'hnmo-market-open' },
    { icon: 'ESC', en: 'Safe trades', vi: 'Giao dịch bảo đảm', event: 'hnmo-escrow-open' },
    { icon: 'JWL', en: 'Jewel bank', vi: 'Ngân hàng ngọc', event: 'hnmo-jewel-bank-open' },
    { icon: 'EXC', en: 'Leftovers', vi: 'Đổi đồ dư', event: 'hnmo-leftovers-open' },
    { icon: 'TOP', en: 'Top-up', vi: 'Nạp', event: 'hnmo-topup-milestones-open' },
    { icon: 'GFT', en: 'Gift code', vi: 'Mã quà', event: 'hnmo-gift-codes-open' },
    { icon: 'VIP', en: 'VIP', vi: 'VIP', event: 'hnmo-vip-open' },
  ] },
  { id: 'activities', entries: [
    { icon: 'H', en: 'Events', vi: 'Sự kiện', key: 'h' },
    { icon: 'N', en: 'World bosses', vi: 'Boss thế giới', key: 'n' },
    { icon: 'L', en: 'Lucky number', vi: 'Số may mắn', key: 'l' },
    { icon: 'TOP', en: 'Top races', vi: 'Đua top', event: 'hnmo-top-races-open' },
    { icon: 'RNK', en: 'Rankings', vi: 'Xếp hạng', event: 'hnmo-ranking-open' },
    { icon: 'PLN', en: 'Season plan', vi: 'Lộ trình mùa', event: 'hnmo-season-plan-open' },
    { icon: 'Catch-up', en: 'Catch-up cap', vi: 'Giới hạn đuổi kịp', event: 'hnmo-catchup-open' },
    { icon: 'Alerts', en: 'Event alerts', vi: 'Thông báo sự kiện', event: 'hnmo-event-alerts-open' },
    { icon: 'AR', en: 'Arena', vi: 'Đấu trường', event: 'hnmo-arena-open' },
  ] },
  { id: 'settings', entries: [
    { icon: 'O', en: 'Settings', vi: 'Cài đặt', key: 'o' },
    { icon: 'SZ', en: 'HUD size', vi: 'Cỡ giao diện', art: 'maximize', run: (hud) => hud.cycleScale(), state: (hud) => hud.sizeName() },
    { icon: 'BT', en: 'Button layout', vi: 'Sắp xếp nút', art: 'settings', run: (hud) => hud.cycleLayout(), state: (hud) => hud.layoutName() },
    { icon: '+', en: 'Set skills & potions', vi: 'Đặt kỹ năng & bình máu', art: 'plus', run: (hud) => hud.startAssigning() },
    { icon: 'Z', en: 'Auto Play settings', vi: 'Cài đặt tự động chơi', key: 'z' },
    { icon: 'PS', en: 'Power saver', vi: 'Tiết kiệm pin', art: 'lock', event: 'hnmo-power-saver-toggle' },
    { icon: 'EN', en: 'Language', vi: 'Ngôn ngữ', run: () => { void setLanguage(currentLanguage() === 'vi' ? 'en' : 'vi'); }, state: () => currentLanguage() === 'vi' ? 'VN' : 'EN' },
  ] },
  { id: 'help', entries: [
    { icon: 'i', en: 'Guide', vi: 'Cẩm nang', art: 'guide', run: (hud) => hud.openGuideFromMenu() },
    { icon: 'BP', en: 'Build planner', vi: 'Bảng tính chỉ số', event: 'hnmo-build-planner-open' },
    { icon: 'Y', en: 'New-player guide', vi: 'Hướng dẫn tân thủ', key: 'y' },
    { icon: 'NEW', en: 'News', vi: 'Tin tức', event: 'hnmo-news-open' },
    { icon: 'CAM', en: 'Screenshot', vi: 'Chụp màn hình', event: 'hnmo-share-open' },
    { icon: 'Bug', en: 'Report a bug', vi: 'Báo lỗi', event: 'hnmo-bug-report-open' },
  ] },
  { id: 'switchChar', entries: [
    { icon: 'CH', en: 'Character list', vi: 'Danh sách nhân vật', run: (hud) => hud.switchCharacter() },
  ] },
];
const CLASSIC_EXCLUDED_MENU_EVENTS = new Set([
  'hnmo-jewel-bank-open',
  'hnmo-market-open',
  'hnmo-escrow-open',
  'hnmo-marriage-open',
  'hnmo-season-plan-open',
  'hnmo-leftovers-open',
  'hnmo-mount-chain-open',
]);

/** Whether a mobile HUD menu event is disabled in Classic 0.97d mode (matches touchControls.ts). */
export function isClassicExcludedMenuEvent(eventName: string | undefined): boolean {
  return !!eventName && CLASSIC_EXCLUDED_MENU_EVENTS.has(eventName);
}

const MENU_GROUP_KEY = 'hnmo.mobileMenuGroup';
function localStorageGroup(): keyof Labels['groups'] {
  try { return (localStorage.getItem(MENU_GROUP_KEY) ?? 'character') as keyof Labels['groups']; } catch { return 'character'; }
}

export function pressKey(name: string): void {
  window.dispatchEvent(new KeyboardEvent('keydown', { key: name, code: /^[0-9]$/.test(name) ? `Digit${name}` : name.length === 1 ? `Key${name.toUpperCase()}` : name, bubbles: true }));
}

const CSS = `
/* ---- Compact touch HUD: the game first. Everything sits in the corners; the centre stays clear. ---- */

/* The modern HUD stands in for the classic bottom bar, chat log, system log and auto play bar. */
body.hnmo-modern-hud .rml-main_frame,
body.hnmo-modern-hud .rml-chat_log,
body.hnmo-modern-hud .rml-system_log,
body.hnmo-modern-hud .rml-mu_helper_bar { display: none !important; }

/* The status line ("entered the world", …) as a one-line toast, top centre under the top row. */
body.hnmo-modern-hud #loading {
  top: calc(var(--mh-top) + 48px);
  bottom: auto;
  width: auto;
  max-width: min(360px, 46vw);
  padding: 3px 10px;
  pointer-events: none;
}
body.hnmo-modern-hud #loading #status { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; font-size: 11px; }
body.hnmo-modern-hud #loading #track { display: none; }

/* HUD size S / M / L (remembered): the HUD's parts and the fight buttons. */
#mobileHud > *, body.hnmo-modern-hud #touchFight, body.hnmo-modern-hud #touchBar { zoom: var(--mh-scale, 1); }

#mobileHud {
  position: fixed;
  inset: 0;
  pointer-events: none;
  z-index: 24;
  font-family: system-ui, -apple-system, "Segoe UI", sans-serif;
  color: #e6e8ef;
  user-select: none;
}
#mobileHud[hidden] { display: none !important; }
#mobileHud button, #mobileHud input, #mobileHud .mh-interactive { pointer-events: auto; }

/* The top row's and the thumbs' buttons, 44 px for a finger; their pictures come from touchArt.ts */
.mh-top-btn, .mh-round-btn {
  all: unset;
  box-sizing: border-box;
  cursor: pointer;
  position: relative;
  width: 44px;
  height: 44px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 4px;
  color: #f3e4bc;
  font-size: 11.5px;
  font-weight: 700;
  line-height: 1;
  text-shadow: 0 1px 2px #000;
  touch-action: manipulation;
}
.mh-auto-toggle .touch-icon { width: 14px; height: 14px; }
/* Folded parts, and "Hide all": only the stick, the fight buttons, the potions and the life and mana bars stay. */
#mobileHud.mh-row-folded :is(.mh-auto-toggle, #mobileMenuBtn, .mh-sound-btn),
body:has(#mobileHud.mh-row-folded).hnmo-modern-hud #touchBar,
#mobileHud.mh-clean :is(.mh-minimap, .mh-quest-tracker, .mh-buffs, .mh-targetbar, .mh-chat, .mh-left-top, .mh-topright > :not(.mh-hide-all)),
body:has(#mobileHud.mh-clean).hnmo-modern-hud #touchBar { display: none !important; }

/* 1. Hero card V2, top left (compact 174 px): crest badge, name/Lv/RS, Safe Zone pill, HP/MP + mini SD/AG; tap toggles full status/power-save */
.mh-hero {
  position: fixed;
  top: max(6px, env(safe-area-inset-top, 0px));
  left: max(8px, env(safe-area-inset-left, 0px));
  width: 158px;
  box-sizing: border-box;
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 6px;
  align-items: start;
  padding: 5px 7px;
  background: rgba(12, 11, 9, 0.8);
}
.mh-avatar {
  width: 34px;
  height: 34px;
  background: rgba(12, 11, 9, 0.8);
  display: grid;
  place-items: center;
  font-weight: 800;
  font-size: 10px;
  color: #ffe8ad;
  overflow: hidden;
}
.mh-buff-icon { width: 13px; height: 18px; flex: 0 0 auto; }
.mh-hero-meta { display: grid; gap: 2px; min-width: 0; }
.mh-hero-top { display: flex; gap: 4px; align-items: center; font-size: 11px; line-height: 1.15; white-space: nowrap; overflow: hidden; }
.mh-hero-name { font-weight: 700; color: #f6e7c1; overflow: hidden; text-overflow: ellipsis; }
.mh-hero-lv { font-size: 9px; color: #c7cde0; flex: 0 0 auto; }
.mh-bars { display: grid; gap: 2px; }
.mh-bars-mini { display: grid; grid-template-columns: 1fr 1fr; gap: 3px; }
.mh-bar { position: relative; height: 10px; background: rgba(0, 0, 0, 0.62); overflow: hidden; }
.mh-bars-mini .mh-bar { height: 6.5px; }
.mh-bar.sd[hidden] { display: none; }
.mh-bar-fill { position: absolute; inset: 0 auto 0 0; width: 0%; transition: width 0.15s; }
.mh-bar-text { position: absolute; inset: 0; display: grid; place-items: center; font-size: 7px; font-weight: 700; color: #fff; text-shadow: 0 1px 1px #000; line-height: 1; white-space: nowrap; }
.mh-bars-mini .mh-bar-text { font-size: 5.8px; }
.mh-hero-badges { display: flex; align-items: center; justify-content: space-between; gap: 4px; margin-top: 1px; }
.mh-hero-more { display: none; gap: 3px; font-size: 9.5px; color: #b8bfd2; margin-top: 2px; }
.mh-hero.mh-expanded .mh-hero-more { display: grid; }
.mh-hero:not(.mh-expanded) :is(.mh-avatar, .mh-bars-mini, .mh-hero-badges) { display: none; }
.mh-hero.mh-expanded { width: 190px; grid-template-columns: 34px minmax(0, 1fr); padding-left: 5px; }
.mh-zone { justify-self: start; padding: 1px 5px; font-size: 8.5px; font-weight: 700; background: rgba(72, 185, 110, 0.22); color: #86efac; line-height: 1.15; }
.mh-zone.combat { background: rgba(235, 136, 72, 0.22); color: #fdba74; }
.mh-telemetry { font-size: 9px; color: #a5acc0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.mh-status { display: flex; align-items: center; gap: 4px; white-space: normal; }
.mh-power {
  all: unset;
  cursor: pointer;
  flex: 0 0 auto;
  width: 44px;
  height: 44px;
  display: grid;
  place-items: center;
  font-size: 11px;
}
.mh-buffs {
  position: fixed;
  top: calc(max(6px, env(safe-area-inset-top, 0px)) + 54px);
  left: max(8px, env(safe-area-inset-left, 0px));
  display: flex;
  gap: 3px;
  flex-wrap: wrap;
  max-width: 174px;
  max-height: 38px;
  overflow: hidden;
}
.mh-hero.mh-expanded ~ .mh-buffs { display: none; }
.mh-buff {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 1px 5px 1px 3px;
  background: rgba(12, 11, 9, 0.78);
  font-size: 8.5px;
  color: #ffe8ad;
}

/* 2. Top right, one row left of the small map: [Bag Alt Menu] [Auto] [fold] [hide all] */
body.hnmo-modern-hud { --mh-map: 92px; --mh-map-height: 60px; }
body.hnmo-modern-hud:has(#mobileMiniMap:not(.mh-map-closed)) { --mh-map: 124px; --mh-map-height: 94px; }
body.hnmo-modern-hud { --mh-top: max(6px, env(safe-area-inset-top, 0px)); --mh-right: max(8px, env(safe-area-inset-right, 0px)); }
.mh-topright {
  position: fixed;
  top: var(--mh-top);
  right: calc(var(--mh-right) + var(--mh-map) + 6px);
  display: flex;
  gap: 4px;
}
#mobileHud.mh-clean .mh-topright { right: var(--mh-right); }
.mh-auto-toggle { width: 84px; padding: 0 4px; font-size: 11px; white-space: nowrap; overflow: hidden; }
body.hnmo-modern-hud:has(#touchBar.shown) #mobileMenuBtn { display: none; }
body.hnmo-modern-hud #touchBar {
  top: var(--mh-top) !important;
  /* The auto play button, fold, hide all, and any wide right-docked windows stand right of it. */
  right: max(calc(var(--mh-right) + var(--mh-map, 92px) + 190px), calc(var(--hnmo-docked-right, 0px) / var(--mh-scale, 1) + 8px)) !important;
  left: auto !important;
  bottom: auto !important;
  transform: none !important;
  flex-direction: row !important;
  gap: 4px !important;
  padding: 0;
  background: none;
  border: 0;
  z-index: 30;
}
body.hnmo-modern-hud.hnmo-no-mu-helper #touchBar { right: max(calc(var(--mh-right) + var(--mh-map, 92px) + 102px), calc(var(--hnmo-docked-right, 0px) / var(--mh-scale, 1) + 8px)) !important; }
body.hnmo-modern-hud #touchBar button:not([data-key="i"]):not(.names):not(.more) { display: none; }
body.hnmo-modern-hud #touchBar button { width: 44px; height: 44px; padding: 0; font-size: 11.5px; }
/* The key list lives in the menu sheet while the modern HUD shows. */
body.hnmo-modern-hud > #touchMore { display: none !important; }
#mobileHudSheet #touchMore {
  position: static;
  transform: none;
  display: flex;
  flex-direction: row;
  flex-wrap: wrap;
  gap: 4px;
  max-width: none;
  padding: 0;
  background: none;
  border: 0;
}
#mobileHudSheet #touchMore button { min-width: 36px; min-height: 36px; padding: 0 6px; font-size: 12px; }

/* Interactive Target / Boss bar, bounded cleanly between Hero card and top-right #touchBar across narrow & 1.18x viewports */
.mh-targetbar {
  all: unset;
  box-sizing: border-box;
  cursor: pointer;
  position: fixed;
  top: var(--mh-top);
  left: calc(max(8px, env(safe-area-inset-left, 0px)) + 164px);
  right: calc(var(--mh-right) + var(--mh-map) + 104px);
  width: auto;
  max-width: 190px;
  min-width: 0;
  margin-inline: auto;
  display: grid;
  align-content: center;
  gap: 3px;
  height: 44px;
  padding: 3px 9px 4px;
  background: rgba(12, 11, 9, 0.8);
  text-align: center;
  touch-action: manipulation;
}
#mobileHud:has(.mh-hero.mh-expanded) .mh-targetbar { left: calc(max(8px, env(safe-area-inset-left, 0px)) + 196px); }
/* With the row open the bar stands under it. */
#mobileHud:not(.mh-row-folded) .mh-targetbar { top: calc(var(--mh-top) + 50px); right: calc(var(--mh-right) + var(--mh-map) + 6px); }
/* The short line of text (a map's name, how to walk) has its place below the bar in both. */
body.hnmo-modern-hud:has(#mobileHud:not(.mh-row-folded)) #loading { top: calc(var(--mh-top) + 98px); }
.mh-targetbar[hidden] { display: none; }
.mh-targetbar-row { display: flex; align-items: center; justify-content: center; gap: 4px; min-width: 0; }
.mh-targetbar-icon[hidden] { display: none; }
.mh-targetbar-name { font-size: 10.5px; font-weight: 700; color: #ffd2c4; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.mh-targetbar.boss .mh-targetbar-name { color: #fde68a; }
.mh-targetbar-track { height: 5px; background: rgba(0, 0, 0, 0.65); overflow: hidden; }
.mh-targetbar-fill { height: 100%; width: 100%; background: rgba(12, 11, 9, 0.8); transition: width 0.15s; }
.mh-targetbar.unknown .mh-targetbar-fill { opacity: 0.48; }

/* 3. The map in the corner: small (a tap opens it), or larger with the full map's button. Under it the quest. */
.mh-minimap { position: fixed; top: var(--mh-top); right: var(--mh-right); width: var(--mh-map); }
.mh-targetbar-icon .touch-icon { width: 12px; height: 12px; }
.mh-minimap-body { position: relative; width: var(--mh-map); height: var(--mh-map-height); overflow: hidden; }
.mh-minimap canvas { display: block; width: 100%; height: 80px; touch-action: none; cursor: crosshair; }
.mh-minimap.mh-map-closed canvas { height: 100%; }
.mh-minimap-head { box-sizing: border-box; height: 14px; padding: 0 6px 2px; font-size: 9px; line-height: 12px; font-weight: 600; text-align: center; color: #ffe8ad; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; background: rgba(12, 11, 9, 0.7); }
.mh-minimap.mh-map-closed :is(.mh-minimap-head, .mh-fullmap-btn) { display: none; }
/* On the open map its two buttons are small marks in the upper corners with room for a finger around them. */
.mh-minimap .mh-map-btn, .mh-fullmap-btn { all: unset; box-sizing: border-box; cursor: pointer; position: absolute; z-index: 1; top: 0; right: 0; width: 44px; height: 44px; padding: 4px; display: flex; justify-content: end; align-items: start; }
.mh-minimap .mh-fullmap-btn { right: auto; left: 0; justify-content: start; }
.mh-minimap.mh-map-closed .mh-map-btn { width: 100%; height: 100%; }
.mh-minimap.mh-map-closed .mh-map-btn .touch-icon { display: none; }
.mh-minimap .mh-map-btn .touch-icon, .mh-fullmap-btn .touch-icon { width: 15px; height: 15px; }
.mh-quest-tracker {
  position: fixed;
  top: calc(var(--mh-top) + var(--mh-map-height) + 3px);
  right: var(--mh-right);
  width: 170px;
  height: 44px;
  box-sizing: border-box;
  padding: 0 0 0 8px;
}
.mh-quest-head { display: flex; align-items: center; height: 100%; }
.mh-quest-open { all: unset; cursor: pointer; flex: 1; min-width: 0; height: 100%; display: grid; align-content: center; gap: 1px; text-align: left; }
.mh-quest-title { font-size: 10px; font-weight: 700; color: #fde68a; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; line-height: 1.2; }
.mh-quest-detail { font-size: 9px; color: #cbd5e1; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; line-height: 1.2; }
.mh-quest-collapse { all: unset; cursor: pointer; width: 44px; height: 44px; display: grid; place-items: center; flex: 0 0 auto; }
.mh-quest-collapse .touch-icon { width: 14px; height: 14px; }
.mh-quest-tracker.collapsed { width: 44px; padding: 0; }
.mh-quest-tracker.collapsed .mh-quest-open { display: none; }
.mh-quest-tracker.collapsed .mh-quest-collapse .touch-icon { width: 24px; height: 24px; }

/* 4. Bottom left: chat + mute over the joystick */
.mh-left-cluster {
  position: fixed;
  left: max(12px, env(safe-area-inset-left, 0px));
  bottom: max(12px, env(safe-area-inset-bottom, 0px));
  display: grid;
  justify-items: start;
  gap: 6px;
}
.mh-left-top { display: flex; gap: 5px; align-items: center; }
.mh-sound-btn.muted { color: #fca5a5; }
.mh-stick {
  position: relative;
  width: 96px;
  height: 96px;
  touch-action: none;
}
.mh-stick-knob {
  position: absolute;
  left: 50%;
  top: 50%;
  width: 40px;
  height: 40px;
  margin-left: -20px;
  margin-top: -20px;
  pointer-events: none;
}
/* 5. Chat: closed until its button is tapped (gold when something new came); open, a see-through panel between the stick and the skills, above the potions and the keyboard */
.mh-chat {
  position: fixed;
  left: calc(max(12px, env(safe-area-inset-left, 0px)) + 106px);
  bottom: calc(max(68px, var(--hnmo-keyboard-inset, 0px) / var(--mh-scale, 1) + 4px) + env(safe-area-inset-bottom, 0px));
  width: 250px;
  max-width: calc(100vw / var(--mh-scale, 1) - 118px - 266px - env(safe-area-inset-left, 0px) - env(safe-area-inset-right, 0px));
  max-height: calc(100vh / var(--mh-scale, 1) - 58px - env(safe-area-inset-top, 0px) - max(68px, var(--hnmo-keyboard-inset, 0px) / var(--mh-scale, 1) + 4px) - env(safe-area-inset-bottom, 0px));
  max-height: calc(100dvh / var(--mh-scale, 1) - 58px - env(safe-area-inset-top, 0px) - max(68px, var(--hnmo-keyboard-inset, 0px) / var(--mh-scale, 1) + 4px) - env(safe-area-inset-bottom, 0px));
  overflow: hidden;
  box-sizing: border-box;
  background: rgba(12, 11, 9, 0.45);
  padding: 5px 7px;
  display: flex;
  flex-direction: column;
  gap: 3px;
}
#mobileHud:not(.mh-row-folded):has(.mh-targetbar:not([hidden])) .mh-chat {
  max-height: calc(100vh / var(--mh-scale, 1) - 104px - env(safe-area-inset-top, 0px) - max(68px, var(--hnmo-keyboard-inset, 0px) / var(--mh-scale, 1) + 4px) - env(safe-area-inset-bottom, 0px));
  max-height: calc(100dvh / var(--mh-scale, 1) - 104px - env(safe-area-inset-top, 0px) - max(68px, var(--hnmo-keyboard-inset, 0px) / var(--mh-scale, 1) + 4px) - env(safe-area-inset-bottom, 0px));
}
.mh-chat-resize {
  position: absolute;
  top: 0;
  right: 0;
  width: 36px;
  height: 36px;
  cursor: nesw-resize;
  touch-action: none;
}
.mh-chat.mh-collapsed { display: none; }
.mh-chat-tabs { display: flex; gap: 2px; align-items: center; overflow-x: auto; scrollbar-width: none; flex: 0 0 auto; }
.mh-chat-tab { all: unset; cursor: pointer; flex: 1; text-align: center; font-size: 9.5px; min-width: 44px; height: 44px; box-sizing: border-box; padding: 2px; color: #a6aec2; white-space: nowrap; display: inline-flex; align-items: center; justify-content: center; }
.mh-chat-lines { flex: 1 1 24px; min-height: 18px; max-height: calc(100vh / var(--mh-scale, 1) - 300px); max-height: calc(100dvh / var(--mh-scale, 1) - 300px); overflow-y: auto; font-size: 10.5px; line-height: 1.3; color: #dfe4f0; touch-action: pan-y; text-shadow: 0 1px 1px #000; }
.mh-chat-line.system { color: #9de2a8; }
.mh-chat-line.error { color: #ff8e80; }
.mh-chat-line.whisper { color: #f6b2ef; }
.mh-chat-line.party { color: #8ad2ff; }
.mh-chat-line.guild { color: #ffd484; }
.mh-chat-line[data-sender] { cursor: context-menu; }
.mh-chat-input-row { display: flex; gap: 4px; }
.mh-chat-input-row input { flex: 1; min-width: 0; height: 44px; box-sizing: border-box; font-size: 11px; padding: 3px 6px; background: rgba(12, 11, 9, 0.8); color: #fff; }
@media (pointer: coarse) { .mh-chat-input-row input { font-size: 16px; } }
.mh-circle-btn {
  all: unset;
  box-sizing: border-box;
  cursor: pointer;
  min-width: 44px;
  height: 44px;
  padding: 0 8px;
  background: rgba(12, 11, 9, 0.92);
  color: #e9ecf4;
  font-size: 11px;
  font-weight: 600;
  display: inline-flex;
  align-items: center;
  justify-content: center;
}
.mh-macro-strip { display: flex; gap: 3px; }
.mh-macro-more { padding: 0; }
.mh-macro-more .touch-icon { width: 14px; height: 14px; rotate: -90deg; }
.mh-macros { flex: 1; min-width: 0; display: flex; gap: 3px; align-items: center; overflow-x: auto; scrollbar-width: none; }
.mh-macro-btn { all: unset; cursor: pointer; box-sizing: border-box; flex: 0 0 auto; min-width: 44px; height: 44px; justify-content: center; padding: 2px 8px; background: rgba(12, 11, 9, 0.8); font-size: 9.5px; color: #d6dcf0; white-space: nowrap; display: inline-flex; align-items: center; }

/* 6. Exp: a 10-pip ARPG bar along the very bottom */
.mh-exp { position: fixed; left: 0; right: 0; bottom: 0; height: 5px; background: rgba(0, 0, 0, 0.62); overflow: hidden; }
.mh-exp-fill { height: 100%; width: 0%; background: rgba(12, 11, 9, 0.8); transition: width 0.2s; }
.mh-exp-ticks { position: absolute; inset: 0; display: grid; grid-template-columns: repeat(10, 1fr); pointer-events: none; }
.mh-exp-ticks span { border-right: 1px solid rgba(0, 0, 0, 0.65); }
.mh-exp-ticks span:last-child { border-right: 0; }
.mh-exp-label { display: none; }

#hnmoTouchAssign { position: fixed; top: 10px; left: 50%; translate: -50% 0; z-index: 60; box-sizing: border-box; width: min(300px, 90vw); max-height: calc(100vh - 100px); max-height: calc(100dvh - 100px); overflow-y: auto; padding: 10px; display: grid; gap: 4px; font: 600 12px system-ui, sans-serif; color: #f3e2bd; }
#hnmoTouchAssign .head { display: flex; justify-content: space-between; align-items: center; }
#hnmoTouchAssign button { all: unset; box-sizing: border-box; min-height: 44px; padding: 4px 14px; display: flex; align-items: center; cursor: pointer; }
.mh-assign-hint { position: fixed; top: 76px; left: 50%; translate: -50% 0; z-index: 27; display: none; align-items: center; gap: 10px; padding: 8px 12px; font-size: 12px; color: #f3e2bd; }
body.hnmo-assigning .mh-assign-hint { display: flex; }

/* 7. Bottom right: the attack button in the corner. One set of buttons, two sets of places: one straight row with the
   potions left of the skills, or (body.hnmo-buttons-arc) the skills on an arc and the potions at the bottom centre. */
body.hnmo-modern-hud #touchFight, .mh-right-tools {
  position: fixed;
  inset: 0 max(0px, env(safe-area-inset-right, 0px)) env(safe-area-inset-bottom, 0px) env(safe-area-inset-left, 0px) !important;
  width: auto;
  height: auto;
  pointer-events: none;
}
body.hnmo-modern-hud #touchFight { display: block !important; z-index: 25; }
.mh-right-tools { z-index: 25; }
body.hnmo-modern-hud #touchFight button, .mh-right-tools .mh-arc {
  position: absolute;
  pointer-events: auto;
  box-sizing: border-box;
  width: 44px;
  height: 44px;
  min-width: 0;
  min-height: 0;
  display: grid;
  place-items: center;
  padding: 0;
  color: #f6e7c1;
  font-weight: 700;
  touch-action: manipulation;
}
body.hnmo-modern-hud #touchFight button:not(.potion):not(.fight) { width: 46px; height: 46px; }
body.hnmo-modern-hud #touchFight button.fight { width: 76px; height: 76px; right: 16px; bottom: 20px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(1) { right: 303px; bottom: 12px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(2) { right: 252px; bottom: 12px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(3) { right: 201px; bottom: 12px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(4) { right: 150px; bottom: 12px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(5) { right: 99px; bottom: 12px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(6) { right: 458px; bottom: 13px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(7) { right: 409px; bottom: 13px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(8) { right: 360px; bottom: 13px; }
.mh-right-tools .mh-arc.target { right: 134px; bottom: 110px; }
.mh-right-tools .mh-arc.pick { right: 83px; bottom: 110px; }
.mh-right-tools .mh-arc.page { right: 32px; bottom: 110px; }
body.hnmo-modern-hud.hnmo-buttons-arc #touchFight button:nth-of-type(1) { right: 157px; bottom: 11px; }
body.hnmo-modern-hud.hnmo-buttons-arc #touchFight button:nth-of-type(2) { right: 154px; bottom: 72px; }
body.hnmo-modern-hud.hnmo-buttons-arc #touchFight button:nth-of-type(3) { right: 122px; bottom: 125px; }
body.hnmo-modern-hud.hnmo-buttons-arc #touchFight button:nth-of-type(4) { right: 70px; bottom: 157px; }
body.hnmo-modern-hud.hnmo-buttons-arc #touchFight button:nth-of-type(5) { right: 9px; bottom: 161px; }
body.hnmo-modern-hud.hnmo-buttons-arc #touchFight button:nth-of-type(6) { right: auto; left: calc(50% - 72px); }
body.hnmo-modern-hud.hnmo-buttons-arc #touchFight button:nth-of-type(7) { right: auto; left: calc(50% - 22px); }
body.hnmo-modern-hud.hnmo-buttons-arc #touchFight button:nth-of-type(8) { right: auto; left: calc(50% + 28px); }
body.hnmo-buttons-arc .mh-right-tools .mh-arc.target { right: 193px; bottom: 129px; }
body.hnmo-buttons-arc .mh-right-tools .mh-arc.pick { right: 142px; bottom: 175px; }
body.hnmo-buttons-arc .mh-right-tools .mh-arc.page { right: 216px; bottom: 62px; }
/* No keyboard, no key names. An empty place shows only while the player sets the places; with no skill (or potion) set
   at all the first one shows, so there is something to tap. */
body.hnmo-modern-hud #touchFight button.potion:nth-of-type(9),
body.hnmo-modern-hud #touchFight :is(.tc-key, .tc-fight-label),
body.hnmo-modern-hud:not(.hnmo-assigning) #touchFight button.mh-empty:not(.mh-first) { display: none; }
body.hnmo-modern-hud #touchFight button.mh-empty::after { content: '+'; position: absolute; inset: 0; display: grid; place-items: center; font-size: 20px; }
/* The icon keeps the game's 20 x 28 shape; the red wipe over it empties as the skill cools down, as in the game's bar. */
body.hnmo-modern-hud #touchFight button .mh-skill-icon { position: absolute; inset: 4px 9px; pointer-events: none; }
body.hnmo-modern-hud #touchFight button .mh-cd-wipe { position: absolute; left: 9px; right: 9px; bottom: 4px; max-height: 38px; height: 0; background: rgba(255, 128, 128, 0.5); pointer-events: none; }
body.hnmo-modern-hud #touchFight button .mh-cd-sec { position: relative; z-index: 2; font-size: 13px; font-weight: 800; color: #fff; text-shadow: 0 1px 2px #000; pointer-events: none; }
body.hnmo-modern-hud #touchFight button.potion .mh-potion-canvas { width: 30px; height: 30px; pointer-events: none; }
body.hnmo-modern-hud #touchFight button.potion[data-count]:not([data-count=""], .mh-empty)::after {
  content: attr(data-count);
  position: absolute;
  bottom: 3px;
  right: 5px;
  z-index: 3;
  color: #fff;
  font-size: 10px;
  line-height: 12px;
  text-shadow: 0 0 2px #000, 0 1px 2px #000, 1px 0 2px #000;
  pointer-events: none;
}

body.hnmo-no-mu-helper #mobileAutoToggle { display: none !important; }
body.hnmo-no-sd-shield .mh-bar.sd { display: none !important; }
/* The menu sheet (QoL row, grouped menu, the key list) and the macro / player sheets */
#mobileHudSheet {
  position: fixed;
  left: 50%;
  bottom: env(safe-area-inset-bottom, 0px);
  transform: translateX(-50%);
  width: min(600px, 100vw);
  box-sizing: border-box;
  max-height: min(calc(100vh - 20px), 520px);
  max-height: min(calc(100dvh - 20px), 520px);
  overflow-y: auto;
  background: rgba(12, 11, 9, 0.96);
  border-bottom: 0;
  padding: 10px 12px 14px;
  z-index: 75;
  color: #e6e8ef;
  display: grid;
  gap: 8px;
  pointer-events: auto;
  font-family: system-ui, -apple-system, "Segoe UI", sans-serif;
}
#mobileHudSheet[hidden] { display: none !important; }
.mh-sheet-head { display: flex; justify-content: space-between; align-items: center; border-bottom: 1px solid rgba(201, 162, 74, 0.3); padding-bottom: 6px; }
.mh-sheet-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)); gap: 6px; }
.mh-sheet-btn {
  background: rgba(12, 11, 9, 0.92);
  color: #ffe8ad;
  padding: 6px 8px;
  font: 600 11.5px system-ui, sans-serif;
  cursor: pointer;
  min-height: 36px;
}
.mh-sheet-sub { font-size: 11px; color: #a6aec2; }
.mh-macro-row { display: grid; grid-template-columns: 90px 1fr; gap: 6px; }
.mh-macro-row input { padding: 6px 8px; background: rgba(12, 11, 9, 0.8); color: #fff; }
.mh-menu { display: grid; grid-template-columns: 112px 1fr; gap: 8px; border-top: 1px solid rgba(201, 162, 74, 0.3); padding-top: 8px; }
.mh-menu-side { display: grid; gap: 4px; align-content: start; }
.mh-menu-group { all: unset; cursor: pointer; min-height: 36px; box-sizing: border-box; padding: 9px 8px; font-size: 12px; font-weight: 600; color: #c8cfdf; background: rgba(12, 11, 9, 0.7); }
.mh-menu-links { grid-column: 1 / -1; display: flex; justify-content: center; align-items: center; gap: 8px; padding-top: 6px; border-top: 1px solid rgba(201, 162, 74, 0.2); font-size: 12px; }
.mh-menu-links a { color: #d4af37; text-decoration: none; }
.mh-menu-links a:hover, .mh-menu-links a:focus-visible { text-decoration: underline; }
@media (max-height: 450px) {
  #mobileHudSheet {
    max-height: calc(100vh - 8px - env(safe-area-inset-top, 0px) - env(safe-area-inset-bottom, 0px));
    max-height: calc(100dvh - 8px - env(safe-area-inset-top, 0px) - env(safe-area-inset-bottom, 0px));
    padding: 6px 10px 8px;
    gap: 4px;
  }
  .mh-sheet-head { padding-bottom: 4px; }
  .mh-menu { padding-top: 6px; gap: 6px; }
  .mh-menu-side { gap: 2px; }
  .mh-menu-group { min-height: 30px; padding: 5px 8px; font-size: 11px; }
  .mh-menu-links { padding-top: 4px; font-size: 11px; }
}
.mh-menu-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(76px, 1fr)); gap: 6px; align-content: start; }
.mh-menu-item {
  all: unset;
  cursor: pointer;
  display: grid;
  justify-items: center;
  align-content: center;
  min-width: 44px;
  min-height: 44px;
  gap: 3px;
  padding: 7px 4px;
  background: rgba(12, 11, 9, 0.92);
  color: #ffe8ad;
  font-size: 10.5px;
  font-weight: 600;
  text-align: center;
}
.mh-menu-icon { font-size: 19px; line-height: 1; }
/* Suppress floating touch HUD controls whenever any RmlUi or DOM panel/modal is open so close buttons and tabs stay unobstructed, keeping #touchBar toggleable. */
body[data-panel-open="true"] #touchFight,
body[data-panel-open="true"] #mobileHud .mh-right-tools,
body[data-panel-open="true"] #mobileHud .mh-left-cluster,
body[data-panel-open="true"] #mobileHud .mh-minimap,
body[data-panel-open="true"] #mobileHud .mh-topright,
body[data-panel-open="true"] #mobileHud .mh-targetbar,
body[data-panel-open="true"] #mobileHud .mh-buffs,
body[data-panel-open="true"] #mobileHud .mh-hero,
body[data-panel-open="true"] #mobileQuestTracker,
body[data-panel-open="true"] #mobileChatBox,
body[data-panel-open="true"] .hnmo-guide-button,
body[data-panel-open="true"] .rml-hnmo_onboarding {
  opacity: 0 !important;
  visibility: hidden !important;
  pointer-events: none !important;
  transition: opacity 0.12s ease;
}
`;

const CLASS_BADGES = ['DW', 'DK', 'ELF', 'MG', 'DL', 'SUM', 'RF'];

function loadMacros(): ChatMacro[] {
  const fallback = currentLanguage() === 'vi' ? DEFAULT_MACROS_VI : DEFAULT_MACROS_EN;
  try {
    const raw = localStorage.getItem(MACROS_KEY);
    if (!raw) return fallback.map((m) => ({ ...m }));
    const parsed = JSON.parse(raw) as unknown;
    if (!Array.isArray(parsed)) return fallback.map((m) => ({ ...m }));
    const cleaned: ChatMacro[] = [];
    for (let i = 0; i < 5; i++) {
      const entry = parsed[i] as Partial<ChatMacro> | undefined;
      cleaned.push({
        label: typeof entry?.label === 'string' && entry.label.trim() ? entry.label.trim().slice(0, 14) : fallback[i].label,
        text: typeof entry?.text === 'string' && entry.text.trim() ? entry.text.trim().slice(0, 80) : fallback[i].text,
      });
    }
    return cleaned;
  } catch {
    return fallback.map((m) => ({ ...m }));
  }
}

function saveMacros(macros: ChatMacro[]): void {
  try { localStorage.setItem(MACROS_KEY, JSON.stringify(macros)); } catch { /* ignore */ }
}

export function loadAutoLootFilter(): LootFilterMode {
  try {
    const raw = localStorage.getItem(LOOT_FILTER_KEY);
    return LOOT_FILTERS.includes(raw as LootFilterMode) ? raw as LootFilterMode : 'all';
  } catch {
    return 'all';
  }
}

function saveAutoLootFilter(mode: LootFilterMode, realm?: string, characterName?: string): void {
  try { localStorage.setItem(LOOT_FILTER_KEY, mode); } catch { /* ignore */ }
  void syncAutoLootModeToServer(mode, { realm, characterName });
}

/** Draws a touch button's skill icon; runs on every update. One that failed is asked for again after a growing wait. */
export function syncTouchSkillIcon(button: HTMLElement, icon: HTMLElement, skillId: number | null | undefined, usable: boolean): void {
  const sprite = skillId ? skillIconSprite(skillId, usable) : '';
  button.classList.toggle('has-sprite', Boolean(sprite));
  if (sprite) { applyDecorator(icon, `image(${sprite})`); return; }
  delete icon.dataset.decorator;
  icon.style.background = '';
}

/** The full map's marks (mini_map_ui_*.tga) and the side of each in its picture. */
const MAP_MARKS = { cha: 17.5, npc: 17.5, party: 17.5, portal: 17.5 } as const;
type MapMark = keyof typeof MAP_MARKS;

export class MobileHud {
  private readonly root: HTMLDivElement;
  private readonly sheet: HTMLDivElement;
  private mode: HudMode = 'auto';
  private inWorld = false;
  private touchActive = typeof window !== 'undefined' && (window.matchMedia?.('(pointer: coarse)').matches ?? false);
  private activeChatTab = 0;
  private macros: ChatMacro[] = loadMacros();
  private lootFilter: LootFilterMode = loadAutoLootFilter();
  private mapZoom = 1;
  private mapMarkers: MiniMapMarker[] = [];
  private mapPicture: HTMLCanvasElement | null = null;
  private mapPictureIsNaviMap = false;
  private readonly mapMarks: Partial<Record<MapMark, HTMLCanvasElement>> = {};
  private loadedMarkerMap: number | null = null;
  private walkPing: { x: number; y: number; until: number } | null = null;
  private latest: MobileHudSnapshot | null = null;

  // Dynamic elements kept directly for zero-rebuild frame updates
  private avatarEl!: HTMLDivElement;
  private nameEl!: HTMLSpanElement;
  private lvEl!: HTMLSpanElement;
  private zoneEl!: HTMLSpanElement;
  private telemetryEl!: HTMLDivElement;
  private buffsEl!: HTMLDivElement;
  private touchMoreEl: HTMLElement | null = null;
  private mapTitleEl!: HTMLSpanElement;
  private mapCanvas!: HTMLCanvasElement;
  private hidePlayersBtn!: HTMLButtonElement;
  private stickEl!: HTMLDivElement;
  private knobEl!: HTMLDivElement;
  private targetPill!: HTMLButtonElement;
  private expFillEl!: HTMLDivElement;
  private expLabelEl!: HTMLDivElement;
  private chatTabsWrap!: HTMLDivElement;
  private chatLinesEl!: HTMLDivElement;
  private chatInputEl!: HTMLInputElement;
  private macroBarEl!: HTMLDivElement;
  private actionLabels: { btn: HTMLButtonElement; read: (l: Labels) => string }[] = [];
  // The bars in the hero card, the top-right row, the target bar, the status line, the combat extras.
  private bars: Record<'hp' | 'mp' | 'ag' | 'sd', { fill: HTMLDivElement; text: HTMLSpanElement; row: HTMLDivElement }> = {} as never;
  private autoToggleEl!: HTMLButtonElement;
  private autoIconEl!: HTMLSpanElement;
  private autoTextEl!: HTMLSpanElement;
  private mapToggleEl!: HTMLButtonElement;
  private mapCardEl!: HTMLDivElement;
  private fullMapBtnEl!: HTMLButtonElement;
  private questTrackerEl!: HTMLDivElement;
  private questTitleEl!: HTMLSpanElement;
  private questDetailEl!: HTMLSpanElement;
  private questCollapseBtn!: HTMLButtonElement;
  private chatToggleEl!: HTMLButtonElement;
  private soundBtnEl!: HTMLButtonElement;
  private rowFoldEl!: HTMLButtonElement;
  private rowFoldIcon!: HTMLSpanElement;
  private hideAllEl!: HTMLButtonElement;
  private questFoldIcon!: HTMLSpanElement;
  private heroCardEl!: HTMLDivElement;
  private newestLine = '';
  private targetBarEl!: HTMLButtonElement;
  private targetIconEl!: HTMLSpanElement;
  private targetNameEl!: HTMLSpanElement;
  private targetFillEl!: HTMLDivElement;
  private statusEl!: HTMLDivElement;
  private skillPageEl!: HTMLButtonElement;
  private chatCardEl!: HTMLDivElement;
  private batteryLevel: number | null = null;
  private scale = readNumber(HUD_SCALE_KEY, 1);
  private skillPage = readNumber(SKILL_PAGE_KEY, 0) === 1 ? 1 : 0;
  private mapOpen = readNumber(MAP_OPEN_KEY, 0) === 1;
  /** What is folded (remembered); a phone starts with the quest, the chat and the top row folded. */
  private questCollapsed = readNumber(QUEST_COLLAPSED_KEY, isTouchPhone() ? 1 : 0) === 1;
  private rowFolded = readNumber(ROW_FOLDED_KEY, isTouchPhone() ? 1 : 0) === 1;
  private heroOpen = readNumber(HERO_OPEN_KEY, 0) === 1;
  private chatOpen = readNumber(CHAT_OPEN_KEY, 0) === 1;
  private clean = readNumber(CLEAN_KEY, 0) === 1;
  private layout = readNumber(LAYOUT_KEY, 0);
  private assignHintEl!: HTMLSpanElement;
  private macroMoreEl!: HTMLButtonElement;

  constructor(private readonly actions: MobileHudActions) {
    const style = document.createElement('style');
    style.id = 'mobileHudStyles';
    style.textContent = CSS;
    document.head.append(style);
    ensureTouchArt();

    this.root = document.createElement('div');
    this.root.id = 'mobileHud';
    this.root.hidden = true;

    this.sheet = document.createElement('div');
    this.sheet.id = 'mobileHudSheet';
    this.closeSheet();

    this.buildDom();
    document.body.append(this.root, this.sheet);
    this.applyLayout();
    this.applyScale();
    window.addEventListener('resize', () => this.applyScale());
    this.applySkillPage();
    // The battery's level for the status line, where the browser tells it.
    const nav = navigator as Navigator & { getBattery?: () => Promise<{ level: number; addEventListener(t: string, f: () => void): void }> };
    nav.getBattery?.().then((battery) => {
      const read = () => { this.batteryLevel = battery.level; };
      read();
      battery.addEventListener('levelchange', read);
    }).catch(() => undefined);

    this.actions.chat.onChange(() => this.renderChat());
    // The key bar's menu button (touchControls) opens the menu sheet while this HUD shows; a key in its list closes it.
    window.addEventListener('hnmo-touch-more', () => {
      // The sheet's own state decides (the list's open class can be stale after a QoL button).
      if (this.active) this.toggleMenu();
    });
    this.sheet.addEventListener('click', (e) => {
      if ((e.target as HTMLElement).closest('#touchMore button')) this.closeSheet();
    }, true);
    onLanguageChange(() => {
      this.macros = loadMacros();
      this.refreshLabels();
      this.renderChat();
      if (this.latest) this.update(this.latest);
    });
  }

  get active(): boolean {
    return this.inWorld && (this.mode === 'modern' || (this.mode === 'auto' && this.touchActive));
  }

  setMode(mode: HudMode): void {
    this.mode = mode;
    this.syncVisibility();
  }

  setTouchDetected(touch: boolean): void {
    if (this.touchActive === touch) return;
    this.touchActive = touch;
    this.syncVisibility();
  }

  setInWorld(inWorld: boolean): void {
    this.inWorld = inWorld;
    this.syncVisibility();
  }

  /** Which five skills the skill buttons hold: 0 = keys 1-5, 1 = keys 6-0. */
  get skillPageIndex(): number {
    return this.skillPage;
  }

  /** The HUD's size (S / M / L), on the HUD and the fight buttons. */
  private applyScale(): void {
    const scale = HUD_SCALES.includes(this.scale as typeof HUD_SCALES[number]) ? this.scale : 1;
    // Typing: the keyboard makes the page low, the buttons keep their size.
    if (document.activeElement === this.chatInputEl) return;
    const fits = Math.min(window.innerWidth / HUD_PAGE.width, window.innerHeight / HUD_PAGE.height);
    document.documentElement.style.setProperty('--mh-scale', String(Math.min(scale, Math.round(fits * 1000) / 1000)));
  }

  /** The next size: S, M, L, S, … (remembered). */
  cycleScale(): void {
    const at = HUD_SCALES.indexOf(this.scale as typeof HUD_SCALES[number]);
    this.scale = HUD_SCALES[(at + 1) % HUD_SCALES.length];
    writeValue(HUD_SCALE_KEY, String(this.scale));
    this.applyScale();
  }

  /** One set of buttons, two sets of places (CSS): 0 = one straight row, 1 = an arc around the attack button. */
  private applyLayout(): void {
    document.body.classList.toggle('hnmo-buttons-arc', this.layout === 1);
  }

  cycleLayout(): void {
    this.layout = this.layout === 1 ? 0 : 1;
    writeValue(LAYOUT_KEY, String(this.layout));
    this.applyLayout();
  }

  layoutName(): string {
    return labels().layouts[this.layout === 1 ? 1 : 0];
  }

  /** Shows the empty places too, until "Done": a tap on a place then fills it (touchControls.ts). */
  startAssigning(): void {
    this.closeSheet();
    document.body.classList.add('hnmo-assigning');
  }

  private stopAssigning(): void {
    document.body.classList.remove('hnmo-assigning');
    document.getElementById('hnmoTouchAssign')?.remove();
  }

  sizeName(): string {
    const at = Math.max(0, HUD_SCALES.indexOf(this.scale as typeof HUD_SCALES[number]));
    return labels().sizes[at];
  }

  /** The skill page on the 1/2 button, told to the fight buttons (touchControls) with an event. */
  private applySkillPage(): void {
    if (this.skillPageEl) {
      this.skillPageEl.textContent = this.skillPage === 0 ? '1/2' : '2/2';
      this.skillPageEl.classList.toggle('on', this.skillPage === 1);
    }
    window.dispatchEvent(new CustomEvent('hnmo-skill-page', { detail: { page: this.skillPage } }));
  }

  private applyMapOpen(): void {
    this.mapCardEl.classList.toggle('mh-map-closed', !this.mapOpen);
    this.mapToggleEl.setAttribute('aria-expanded', String(this.mapOpen));
  }

  /** Folds or opens the parts as remembered. The open hero card and the open chat need the same place: one at a time. */
  private applyFolds(): void {
    const l = labels();
    this.root.classList.toggle('mh-row-folded', this.rowFolded);
    this.root.classList.toggle('mh-clean', this.clean);
    this.rowFoldIcon.dataset.icon = this.rowFolded ? 'down' : 'up';
    this.rowFoldEl.title = l.unfoldRow;
    this.rowFoldEl.setAttribute('aria-label', l.unfoldRow);
    this.rowFoldEl.setAttribute('aria-expanded', String(!this.rowFolded));
    this.hideAllEl.textContent = this.clean ? l.showShort : l.hideShort;
    this.hideAllEl.title = this.clean ? l.showAll : l.hideAll;
    this.hideAllEl.setAttribute('aria-label', this.hideAllEl.title);
    this.questTrackerEl.classList.toggle('collapsed', this.questCollapsed);
    this.questFoldIcon.dataset.icon = this.questCollapsed ? 'quest' : 'up';
    this.questCollapseBtn.title = l.questFold;
    this.questCollapseBtn.setAttribute('aria-label', l.questFold);
    this.questCollapseBtn.setAttribute('aria-expanded', String(!this.questCollapsed));
    this.heroCardEl.classList.toggle('mh-expanded', this.heroOpen);
    this.chatCardEl.classList.toggle('mh-collapsed', !this.chatOpen);
    this.chatToggleEl.classList.toggle('on', this.chatOpen);
    this.chatToggleEl.title = l.chatToggle;
    this.chatToggleEl.setAttribute('aria-label', l.chatToggle);
    this.chatToggleEl.setAttribute('aria-expanded', String(this.chatOpen));
  }

  private setFold(part: 'questCollapsed' | 'rowFolded' | 'heroOpen' | 'chatOpen' | 'clean', value: boolean): void {
    this[part] = value;
    if (value && part === 'chatOpen') this.heroOpen = false;
    if (value && part === 'heroOpen') this.chatOpen = false;
    const keys = { questCollapsed: QUEST_COLLAPSED_KEY, rowFolded: ROW_FOLDED_KEY, heroOpen: HERO_OPEN_KEY, chatOpen: CHAT_OPEN_KEY, clean: CLEAN_KEY } as const;
    for (const [name, key] of Object.entries(keys) as [keyof typeof keys, string][]) writeValue(key, this[name] ? '1' : '0');
    this.applyFolds();
  }

  private applyMutedState(muted: boolean): void {
    this.soundBtnEl.classList.toggle('muted', muted);
    const label = labels().soundMute;
    this.soundBtnEl.textContent = labels().soundShort;
    this.soundBtnEl.title = label;
    this.soundBtnEl.setAttribute('aria-label', label);
    this.soundBtnEl.setAttribute('aria-pressed', String(muted));
  }

  private enhanceTouchFight(): void {
    const fightEl = document.getElementById('touchFight');
    if (!fightEl || fightEl.dataset.v2Enhanced === '1') return;
    fightEl.dataset.v2Enhanced = '1';
    const btns = fightEl.querySelectorAll<HTMLButtonElement>('button');
    for (let i = 0; i < 5; i++) {
      const b = btns[i];
      if (!b) continue;
      if (!b.querySelector('.mh-skill-icon')) {
        const ico = document.createElement('span');
        ico.className = 'mh-skill-icon';
        b.prepend(ico);
      }
      if (!b.querySelector('.mh-cd-wipe')) {
        const wipe = document.createElement('span');
        wipe.className = 'mh-cd-wipe';
        b.append(wipe);
      }
      if (!b.querySelector('.mh-cd-sec')) {
        const sec = document.createElement('span');
        sec.className = 'mh-cd-sec';
        b.append(sec);
      }
    }
    for (let p = 0; p < 4; p++) {
      const b = btns[5 + p];
      if (!b || b.querySelector('.mh-potion-canvas')) continue;
      const canvas = document.createElement('canvas');
      canvas.className = 'mh-potion-canvas';
      canvas.width = 30;
      canvas.height = 30;
      b.prepend(canvas);
    }
    const fightBtn = btns[9];
    if (fightBtn && !fightBtn.querySelector('.touch-icon')) {
      fightBtn.prepend(touchIcon('attack'));
    }
  }

  openGuideFromMenu(): void {
    this.closeSheet();
    this.actions.openGuide();
  }

  isEventInventoryAvailable(): boolean {
    return this.actions.isEventInventoryAvailable?.() === true;
  }

  /** Back to the character list, after asking. */
  switchCharacter(): void {
    if (!window.confirm(labels().switchConfirm)) return;
    this.closeSheet();
    if (this.actions.switchCharacter) this.actions.switchCharacter();
    else leavePageReload();
  }

  /** A long press on a player's chat line: block / unblock, or how to report. */
  private openPlayerSheet(name: string): void {
    const l = labels();
    this.clearSheet();
    this.sheet.hidden = false;
    syncOpenPanelState();
    const head = document.createElement('div');
    head.className = 'mh-sheet-head';
    const title = document.createElement('strong');
    title.textContent = name;
    const closeBtn = document.createElement('button');
    closeBtn.type = 'button'; closeBtn.className = 'mh-sheet-btn'; closeBtn.style.minHeight = '36px'; closeBtn.style.minWidth = '36px'; closeBtn.textContent = l.close;
    closeBtn.addEventListener('click', () => this.closeSheet());
    head.append(title, closeBtn);
    const grid = document.createElement('div');
    grid.className = 'mh-sheet-grid';
    const blocked = (this.actions.isBlocked ?? chatIsBlocked)(name);
    const blockBtn = document.createElement('button');
    blockBtn.type = 'button'; blockBtn.className = 'mh-sheet-btn'; blockBtn.id = 'mobileChatBlock';
    blockBtn.textContent = blocked ? l.unblock : l.block;
    blockBtn.addEventListener('click', () => { (this.actions.setBlocked ?? chatSetBlocked)(name, !blocked); this.closeSheet(); this.renderChat(); });
    const reportBtn = document.createElement('button');
    reportBtn.type = 'button'; reportBtn.className = 'mh-sheet-btn'; reportBtn.id = 'mobileChatReport';
    reportBtn.textContent = l.report;
    reportBtn.addEventListener('click', () => { this.actions.chat.add(l.reportHint.replace('%s', name), 'system'); this.closeSheet(); });
    grid.append(blockBtn, reportBtn);
    this.sheet.append(head, grid);
  }

  /** The status line: zen · FPS · ping · network · battery · level and exp. */
  private renderStatus(snap: MobileHudSnapshot): void {
    const l = labels();
    const parts: string[] = [];
    if (typeof snap.zen === 'number') parts.push(snap.zen.toLocaleString());
    parts.push(`${snap.fps} FPS`);
    if (typeof snap.pingMs === 'number') parts.push(`${Math.round(snap.pingMs)} ms`);
    if (navigator.onLine === false) parts.push('Offline');
    if (this.batteryLevel !== null && Number.isFinite(this.batteryLevel)) parts.push(`${Math.round(this.batteryLevel * 100)}%`);
    parts.push(`EXP ${snap.expPercentText}`);
    const text = this.statusEl.querySelector<HTMLSpanElement>('.mh-status-text');
    if (text) text.textContent = parts.join(' · ');
    const save = this.statusEl.querySelector<HTMLButtonElement>('.mh-power');
    if (save) {
      save.classList.toggle('on', snap.batterySaver);
      save.textContent = l.battery;
      save.title = `${l.powerSave}: ${snap.batterySaver ? l.on : l.off}`;
    }
  }

  private syncVisibility(): void {
    const show = this.active;
    this.root.hidden = !show;
    document.body.classList.toggle('hnmo-modern-hud', show);
    if (!show) {
      this.closeSheet();
      // The key list goes back to the page for the classic touch bar.
      if (this.touchMoreEl && this.touchMoreEl.parentElement !== document.body) document.body.append(this.touchMoreEl);
    }
  }

  /** Empties the sheet, keeping hold of the key list (#touchMore) if it was in it. */
  private clearSheet(): void {
    this.touchMoreEl ??= document.getElementById('touchMore');
    this.sheet.classList.remove('mh-menu-sheet');
    this.sheet.replaceChildren();
  }

  private btn(label: (l: Labels) => string, onClick: () => void, cls = 'mh-circle-btn'): HTMLButtonElement {
    const el = document.createElement('button');
    el.type = 'button';
    el.className = cls;
    el.textContent = label(labels());
    el.addEventListener('pointerdown', (e) => e.stopPropagation());
    el.addEventListener('click', (e) => { e.stopPropagation(); onClick(); });
    this.actionLabels.push({ btn: el, read: label });
    return el;
  }

  private buildDom(): void {
    const stop = (el: HTMLElement) => el.addEventListener('pointerdown', (e) => e.stopPropagation());
    const round = (id: string, text: string, cls: string, run: () => void) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.id = id;
      b.className = cls;
      b.textContent = text;
      stop(b);
      b.addEventListener('click', (e) => { e.stopPropagation(); run(); });
      return b;
    };

    // 1. Top left: a small hero card (portrait, name, level, thin life and mana bars). A tap opens AG / SD and
    // the status line (zen · FPS · network · battery · exp) with the power-save switch.
    const heroCard = document.createElement('div');
    heroCard.id = 'mobileHeroCard';
    heroCard.className = 'mh-hero mh-interactive';
    stop(heroCard);
    this.avatarEl = document.createElement('div');
    this.avatarEl.className = 'mh-avatar';
    this.avatarEl.textContent = 'DK';
    const meta = document.createElement('div');
    meta.className = 'mh-hero-meta';
    const top = document.createElement('div');
    top.className = 'mh-hero-top';
    this.nameEl = document.createElement('span');
    this.nameEl.className = 'mh-hero-name';
    this.nameEl.textContent = '-';
    this.lvEl = document.createElement('span');
    this.lvEl.className = 'mh-hero-lv';
    top.append(this.nameEl, this.lvEl);
    const barsEl = document.createElement('div');
    barsEl.className = 'mh-bars';
    const miniBarsEl = document.createElement('div');
    miniBarsEl.className = 'mh-bars-mini';
    for (const kind of ['hp', 'mp', 'ag', 'sd'] as const) {
      const row = document.createElement('div');
      row.className = `mh-bar ${kind}`;
      const fill = document.createElement('div');
      fill.className = 'mh-bar-fill';
      const text = document.createElement('span');
      text.className = 'mh-bar-text';
      row.append(fill, text);
      if (kind === 'ag' || kind === 'sd') miniBarsEl.append(row);
      else barsEl.append(row);
      this.bars[kind] = { fill, text, row };
    }
    barsEl.append(miniBarsEl);
    this.zoneEl = document.createElement('span');
    this.zoneEl.className = 'mh-zone';
    const badges = document.createElement('div');
    badges.className = 'mh-hero-badges';
    badges.append(this.zoneEl);
    this.telemetryEl = document.createElement('div');
    this.telemetryEl.className = 'mh-telemetry';
    this.statusEl = document.createElement('div');
    this.statusEl.id = 'mobileStatusLine';
    this.statusEl.className = 'mh-status';
    const statusText = document.createElement('span');
    statusText.className = 'mh-status-text';
    const powerBtn = round('mobilePowerSave', '', 'mh-power', () => {
      const on = this.actions.toggleBatterySaver();
      powerBtn.classList.toggle('on', on);
    });
    powerBtn.dataset.noI18n = ''; // "Pin" is the Vietnamese word for the battery already
    this.statusEl.append(powerBtn, statusText);
    const more = document.createElement('div');
    more.className = 'mh-hero-more';
    more.append(this.telemetryEl, this.statusEl);
    meta.append(top, barsEl, badges, more);
    heroCard.append(this.avatarEl, meta);
    heroCard.addEventListener('click', (e) => {
      if ((e.target as HTMLElement).closest('button')) return;
      this.setFold('heroOpen', !this.heroOpen);
    });

    this.heroCardEl = heroCard;

    this.buffsEl = document.createElement('div');
    this.buffsEl.id = 'mobileBuffRow';
    this.buffsEl.className = 'mh-buffs';

    // 2. Top right: one small row. In the game the key bar (#touchBar) adds the bag, item names and its
    // menu next to it (touchControls); here: auto play on / off, the menu and the radar mini map.
    const topRight = document.createElement('div');
    topRight.id = 'mobileTopRight';
    topRight.className = 'mh-topright mh-interactive';
    stop(topRight);
    this.autoToggleEl = round('mobileAutoToggle', '', 'mh-top-btn mh-auto-toggle', () => this.actions.toggleAutoPlay());
    this.autoIconEl = touchIcon('start');
    this.autoToggleEl.append(this.autoIconEl);
    this.autoTextEl = document.createElement('span');
    this.autoToggleEl.append(this.autoTextEl);
    const menuBtn = round('mobileMenuBtn', 'Menu', 'mh-top-btn', () => this.toggleMenu());
    menuBtn.setAttribute('aria-label', 'Menu');
    this.rowFoldEl = round('mobileRowFold', '', 'mh-top-btn', () => this.setFold('rowFolded', !this.rowFolded));
    this.rowFoldIcon = touchIcon('down');
    this.rowFoldEl.append(this.rowFoldIcon);
    this.hideAllEl = round('mobileHideAll', '', 'mh-top-btn mh-hide-all', () => this.setFold('clean', !this.clean));
    this.hideAllEl.dataset.noI18n = ''; // said in both languages here
    topRight.append(this.autoToggleEl, menuBtn, this.rowFoldEl, this.hideAllEl);

    // The interactive target/boss HP bar, top centre, while locked onto a target (tap to cycle).
    this.targetBarEl = round('mobileTargetBar', '', 'mh-targetbar mh-interactive', () => {
      const locked = this.actions.cycleTarget();
      this.showTargetLock(locked);
    });
    this.targetBarEl.hidden = true;
    const targetRow = document.createElement('div');
    targetRow.className = 'mh-targetbar-row';
    this.targetIconEl = document.createElement('span');
    this.targetIconEl.className = 'mh-targetbar-icon';
    this.targetIconEl.append(touchIcon('boss'));
    this.targetIconEl.hidden = true;
    this.targetNameEl = document.createElement('span');
    this.targetNameEl.className = 'mh-targetbar-name';
    targetRow.append(this.targetIconEl, this.targetNameEl);
    const targetTrack = document.createElement('div');
    targetTrack.className = 'mh-targetbar-track';
    this.targetFillEl = document.createElement('div');
    this.targetFillEl.className = 'mh-targetbar-fill';
    targetTrack.append(this.targetFillEl);
    this.targetBarEl.append(targetRow, targetTrack);

    // 3. The mini map in the corner: small, a tap opens it larger (remembered).
    const mapCard = document.createElement('div');
    mapCard.id = 'mobileMiniMap';
    mapCard.className = 'mh-minimap mh-interactive';
    stop(mapCard);
    this.mapToggleEl = round('mobileMiniMapToggle', '', 'mh-map-btn', () => {
      this.mapOpen = !this.mapOpen;
      writeValue(MAP_OPEN_KEY, this.mapOpen ? '1' : '0');
      this.applyMapOpen();
    });
    this.mapToggleEl.append(touchIcon('down'));
    const mapBody = document.createElement('div');
    mapBody.className = 'mh-minimap-body';
    const mapHead = document.createElement('div');
    mapHead.className = 'mh-minimap-head';
    this.mapTitleEl = document.createElement('span');
    this.mapTitleEl.textContent = '-';
    this.fullMapBtnEl = round('mobileFullMapBtn', '', 'mh-fullmap-btn', () => this.actions.openFullMap());
    this.fullMapBtnEl.append(touchIcon('maximize'));
    mapHead.append(this.mapTitleEl);
    this.mapCanvas = document.createElement('canvas');
    this.mapCanvas.id = 'mobileMiniMapCanvas';
    this.mapCanvas.width = 118;
    this.mapCanvas.height = 80;
    this.loadMapMarks();
    this.wireMiniMapGestures();
    this.hidePlayersBtn = document.createElement('button');
    this.hidePlayersBtn.type = 'button';
    this.hidePlayersBtn.id = 'mobileHidePlayersBtn';
    mapBody.append(this.mapCanvas, mapHead);
    mapCard.append(mapBody, this.mapToggleEl, this.fullMapBtnEl);
    this.mapCardEl = mapCard;

    // Collapsible 2-line Quest Tracker under top-right / minimap
    this.questTrackerEl = document.createElement('div');
    this.questTrackerEl.id = 'mobileQuestTracker';
    this.questTrackerEl.className = 'mh-quest-tracker mh-interactive';
    stop(this.questTrackerEl);
    const questHead = document.createElement('div');
    questHead.className = 'mh-quest-head';
    const questOpen = document.createElement('button');
    questOpen.type = 'button';
    questOpen.className = 'mh-quest-open';
    this.questTitleEl = document.createElement('span');
    this.questTitleEl.className = 'mh-quest-title';
    this.questDetailEl = document.createElement('span');
    this.questDetailEl.className = 'mh-quest-detail';
    questOpen.append(this.questTitleEl, this.questDetailEl);
    questOpen.addEventListener('click', (e) => {
      e.stopPropagation();
      if (this.actions.openQuest) this.actions.openQuest();
      else pressKey('t');
    });
    this.questFoldIcon = touchIcon('quest');
    this.questCollapseBtn = round('mobileQuestCollapse', '', 'mh-quest-collapse', () => this.setFold('questCollapsed', !this.questCollapsed));
    this.questCollapseBtn.append(this.questFoldIcon);
    questHead.append(questOpen, this.questCollapseBtn);
    this.questTrackerEl.append(questHead);

    // 4. Bottom left: chat + mute over the joystick
    const leftCluster = document.createElement('div');
    leftCluster.className = 'mh-left-cluster';
    const leftTop = document.createElement('div');
    leftTop.className = 'mh-left-top';
    this.stickEl = document.createElement('div');
    this.stickEl.id = 'mobileThumbstick';
    this.stickEl.className = 'mh-stick mh-interactive';
    this.stickEl.dataset.nx = '0';
    this.stickEl.dataset.ny = '0';
    this.knobEl = document.createElement('div');
    this.knobEl.className = 'mh-stick-knob';
    this.stickEl.append(this.knobEl);
    this.wireThumbstick();
    this.chatToggleEl = round('mobileChatToggle', '', 'mh-round-btn mh-chat-bubble', () => {
      this.setFold('chatOpen', !this.chatOpen);
      this.renderChat();
    });
    this.chatToggleEl.append(touchIcon('chat'));
    this.soundBtnEl = round('mobileSoundQuick', '', 'mh-round-btn mh-sound-btn', () => {
      const muted = this.actions.toggleSound ? this.actions.toggleSound() : !(this.latest?.muted ?? false);
      this.applyMutedState(muted);
    });
    this.applyMutedState(this.actions.isMuted?.() ?? false);
    leftTop.append(this.chatToggleEl, this.soundBtnEl);
    leftCluster.append(leftTop, this.stickEl);

    // 5. Chat: closed until its button; open, a small see-through panel low on the left (the macros inside it).
    const chatCard = document.createElement('div');
    chatCard.id = 'mobileChatBox';
    chatCard.className = 'mh-chat mh-interactive mh-collapsed';
    stop(chatCard);
    this.chatTabsWrap = document.createElement('div');
    this.chatTabsWrap.className = 'mh-chat-tabs';
    this.chatLinesEl = document.createElement('div');
    this.chatLinesEl.id = 'mobileChatLines';
    this.chatLinesEl.className = 'mh-chat-lines';
    this.wireChatSwipe();
    const inputRow = document.createElement('form');
    inputRow.className = 'mh-chat-input-row';
    this.chatInputEl = document.createElement('input');
    this.chatInputEl.id = 'mobileChatInput';
    this.chatInputEl.maxLength = CHAT_MAX;
    const sendBtn = this.btn((l) => l.send, () => this.submitChat(), 'mh-circle-btn');
    sendBtn.type = 'submit';
    inputRow.addEventListener('submit', (e) => { e.preventDefault(); this.submitChat(); });
    inputRow.append(this.chatInputEl, sendBtn);
    this.macroBarEl = document.createElement('div');
    this.macroBarEl.id = 'mobileMacroBar';
    this.macroBarEl.className = 'mh-macros';
    // The row slides; its last button says so and slides it, back to the start at its end.
    const macroStrip = document.createElement('div');
    macroStrip.className = 'mh-macro-strip';
    this.macroMoreEl = round('mobileMacroMore', '', 'mh-macro-btn mh-macro-more', () => {
      const bar = this.macroBarEl;
      const atEnd = bar.scrollLeft + bar.clientWidth >= bar.scrollWidth - 2;
      bar.scrollTo({ left: atEnd ? 0 : bar.scrollLeft + bar.clientWidth * 0.8, behavior: 'smooth' });
    });
    this.macroMoreEl.append(touchIcon('down'));
    macroStrip.append(this.macroBarEl, this.macroMoreEl);
    const drawerBounds: BoxWindowBounds = { minW: 170, maxW: 560, minH: 46, maxH: 360 };
    const savedDrawer = loadWindowSize('mobile_chat', drawerBounds);
    if (savedDrawer) {
      chatCard.style.width = `${savedDrawer.width}px`;
      this.chatLinesEl.style.height = `${savedDrawer.height}px`;
    }
    const resizeCorner = document.createElement('div');
    resizeCorner.id = 'mobileChatResize';
    resizeCorner.className = 'mh-chat-resize';
    resizeCorner.title = 'Drag to resize';
    resizeCorner.addEventListener('pointerdown', (e) => {
      e.preventDefault();
      e.stopPropagation();
      const startX = e.clientX;
      const startY = e.clientY;
      const startW = chatCard.getBoundingClientRect().width || savedDrawer?.width || 210;
      const startH = this.chatLinesEl.getBoundingClientRect().height || savedDrawer?.height || 46;
      let latest = { width: Math.round(startW), height: Math.round(startH) };
      const move = (ev: PointerEvent) => {
        const w = Math.max(drawerBounds.minW, Math.min(drawerBounds.maxW, Math.round(startW + (ev.clientX - startX))));
        const h = Math.max(drawerBounds.minH, Math.min(drawerBounds.maxH, Math.round(startH + (startY - ev.clientY))));
        latest = { width: w, height: h };
        chatCard.style.width = `${w}px`;
        this.chatLinesEl.style.height = `${h}px`;
      };
      const up = () => {
        window.removeEventListener('pointermove', move);
        window.removeEventListener('pointerup', up);
        saveWindowSize('mobile_chat', latest, drawerBounds);
      };
      window.addEventListener('pointermove', move);
      window.addEventListener('pointerup', up);
    });
    chatCard.append(resizeCorner, this.chatTabsWrap, this.chatLinesEl, inputRow, macroStrip);
    this.chatCardEl = chatCard;

    // 6. Exp: a 10-pip ARPG bar along the very bottom.
    const expWrap = document.createElement('div');
    expWrap.id = 'mobileExpLine';
    expWrap.className = 'mh-exp';
    this.expFillEl = document.createElement('div'); this.expFillEl.className = 'mh-exp-fill';
    const expTicks = document.createElement('div'); expTicks.className = 'mh-exp-ticks';
    for (let i = 0; i < 10; i++) expTicks.append(document.createElement('span'));
    this.expLabelEl = document.createElement('div'); this.expLabelEl.className = 'mh-exp-label';
    expWrap.append(this.expFillEl, expTicks, this.expLabelEl);

    // 7. Bottom right, on the outer ring of the fight buttons (#touchFight keeps its 10 buttons):
    // the skill page (1/2), target lock and pick up.
    const rightTools = document.createElement('div');
    rightTools.id = 'mobileRightTools';
    rightTools.className = 'mh-right-tools';
    this.skillPageEl = round('mobileSkillPage', '1/2', 'mh-round-btn mh-arc page', () => {
      this.skillPage = this.skillPage === 0 ? 1 : 0;
      writeValue(SKILL_PAGE_KEY, String(this.skillPage));
      this.applySkillPage();
    });
    this.targetPill = round('mobileTargetLock', '', 'mh-round-btn mh-arc target', () => {
      const locked = this.actions.cycleTarget();
      this.showTargetLock(locked);
    });
    const aim = document.createElement('span');
    aim.className = 'touch-target-mark';
    this.targetPill.append(aim);
    const pickBtn = round('mobilePickBtn', '', 'mh-round-btn mh-arc pick', () => { this.actions.pickNearest(); });
    pickBtn.append(touchIcon('pick'));
    rightTools.append(this.skillPageEl, this.targetPill, pickBtn);

    const assignCard = document.createElement('div');
    assignCard.className = 'mh-assign-hint mh-interactive';
    this.assignHintEl = document.createElement('span');
    assignCard.append(this.assignHintEl, this.btn((l) => l.done, () => this.stopAssigning(), 'mh-circle-btn'));

    this.root.append(assignCard, heroCard, this.buffsEl, topRight, this.targetBarEl, mapCard, this.questTrackerEl, leftCluster, chatCard, expWrap, rightTools);
    this.enhanceTouchFight();
    this.applyMapOpen();
    this.applyFolds();
    this.refreshLabels();
    this.renderChat();
  }

  /** The target lock button: its title says the locked monster ("" = none). */
  private showTargetLock(name: string | null | undefined): void {
    const l = labels();
    this.targetPill.title = name ? `${l.targetNone}: ${name}` : l.targetNone;
    this.targetPill.dataset.target = name ?? '';
    this.targetPill.classList.toggle('on', Boolean(name));
  }

  /** The menu button (and the key bar's in the game): the menu sheet opens or closes. */
  toggleMenu(open = this.sheet.hidden || !this.sheet.classList.contains('mh-menu-sheet')): void {
    if (open) this.openQuickSheet();
    else this.closeSheet();
  }

  private closeSheet(): void {
    this.sheet.hidden = true;
    this.sheet.classList.remove('mh-menu-sheet');
    document.getElementById('touchMore')?.classList.remove('open');
    syncOpenPanelState();
  }

  autoBuff(): void {
    this.closeSheet();
    this.actions.triggerAutoBuff();
  }

  resetInfo(): void {
    this.closeSheet();
    this.actions.sendCommand('/reset info');
  }

  private refreshLabels(): void {
    const l = labels();
    for (const entry of this.actionLabels) entry.btn.textContent = entry.read(l);
    this.macroMoreEl.title = l.moreMacros;
    this.macroMoreEl.setAttribute('aria-label', l.moreMacros);
    this.assignHintEl.textContent = l.assignHint;
    this.applyFolds();
    this.chatInputEl.placeholder = l.chatPlaceholder;
    if (!this.latest?.targetName) this.showTargetLock(null);
    if (!this.latest) this.autoTextEl.textContent = `${l.autoShort} ${l.off}`;
    this.mapToggleEl.title = l.fullMap;
    this.mapToggleEl.setAttribute('aria-label', l.fullMap);
    this.fullMapBtnEl.title = l.fullMap;
    this.soundBtnEl.title = l.soundMute;
    if (!this.latest?.quest) {
      this.questTitleEl.textContent = l.questDefaultTitle;
      this.questDetailEl.textContent = l.questDefaultDetail;
    }

    this.chatTabsWrap.replaceChildren();
    l.tabs.forEach((name, idx) => {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = `mh-chat-tab${idx === this.activeChatTab ? ' active' : ''}`;
      b.textContent = name;
      b.addEventListener('click', () => {
        this.activeChatTab = idx;
        this.actions.chat.setTab(idx);
        this.renderChat();
      });
      this.chatTabsWrap.append(b);
    });

    this.macroBarEl.replaceChildren();
    this.macros.forEach((macro, index) => {
      const mBtn = document.createElement('button');
      mBtn.type = 'button';
      mBtn.className = 'mh-macro-btn';
      mBtn.dataset.macro = String(index);
      mBtn.textContent = macro.label;
      mBtn.title = macro.text;
      mBtn.addEventListener('click', () => {
        this.actions.chat.submitText(macro.text, this.activeChatTab === 2 ? 1 : this.activeChatTab === 3 ? 2 : 0);
      });
      this.macroBarEl.append(mBtn);
    });
    const editBtn = document.createElement('button');
    editBtn.type = 'button';
    editBtn.id = 'mobileMacroEditBtn';
    editBtn.className = 'mh-macro-btn';
    editBtn.textContent = l.editShort;
    editBtn.title = l.editMacros;
    editBtn.addEventListener('click', () => this.openMacroEditor());
    this.macroBarEl.append(editBtn);
  }

  private submitChat(): void {
    const text = this.chatInputEl.value.trim();
    if (!text) return;
    const channel = this.activeChatTab === 2 ? 1 : this.activeChatTab === 3 ? 2 : 0;
    if (this.actions.chat.submitText(text, channel)) {
      this.chatInputEl.value = '';
    }
  }

  private renderChat(): void {
    const tabs = this.chatTabsWrap.querySelectorAll<HTMLButtonElement>('.mh-chat-tab');
    tabs.forEach((btn, idx) => btn.classList.toggle('active', idx === this.activeChatTab));
    const lines = this.actions.chat.getMessages(this.activeChatTab).slice(-8);
    this.chatLinesEl.replaceChildren();
    for (const msg of lines) {
      const line = document.createElement('div');
      line.className = `mh-chat-line ${msg.kind as ChatKind}`;
      line.textContent = `${msg.id ? `${msg.id}: ` : ''}${msg.text}${msg.count > 1 ? ` (x${msg.count})` : ''}`;
      if (msg.id && msg.id !== this.latest?.heroName) this.wireLongPress(line, msg.id);
      this.chatLinesEl.append(line);
    }
    this.chatLinesEl.scrollTop = this.chatLinesEl.scrollHeight;
    // Folded, the chat's button turns gold when a player wrote something new.
    const last = this.actions.chat.getMessages(0).filter((msg) => msg.id && msg.id !== this.latest?.heroName).at(-1);
    const newest = last ? `${last.id}: ${last.text} ${last.count}` : '';
    if (newest !== this.newestLine) this.chatToggleEl.classList.toggle('mh-new', !this.chatOpen && newest !== '');
    if (this.chatOpen) this.chatToggleEl.classList.remove('mh-new');
    this.newestLine = newest;
  }

  /** Holding a player's line for half a second opens Block / Report for that player. */
  private wireLongPress(line: HTMLElement, name: string): void {
    let timer = 0;
    let at: { x: number; y: number } | null = null;
    const cancel = () => { window.clearTimeout(timer); at = null; };
    line.dataset.sender = name;
    line.addEventListener('pointerdown', (e) => {
      at = { x: e.clientX, y: e.clientY };
      timer = window.setTimeout(() => { at = null; this.openPlayerSheet(name); }, 520);
    });
    line.addEventListener('pointermove', (e) => { if (at && Math.hypot(e.clientX - at.x, e.clientY - at.y) > 10) cancel(); });
    line.addEventListener('pointerup', cancel);
    line.addEventListener('pointercancel', cancel);
    line.addEventListener('contextmenu', (e) => { e.preventDefault(); cancel(); this.openPlayerSheet(name); });
  }

  private wireChatSwipe(): void {
    let startX: number | null = null;
    this.chatLinesEl.addEventListener('pointerdown', (e) => { startX = e.clientX; });
    this.chatLinesEl.addEventListener('pointerup', (e) => {
      if (startX === null) return;
      const dx = e.clientX - startX;
      startX = null;
      if (Math.abs(dx) < 38) return;
      const next = (this.activeChatTab + (dx < 0 ? 1 : 4)) % 5;
      this.activeChatTab = next;
      this.actions.chat.setTab(next);
      this.renderChat();
    });
  }

  private wireThumbstick(): void {
    const MAX_R = 34;
    let activeId: number | null = null;
    let floating = false;
    const resetFloat = () => {
      if (!floating) return;
      floating = false;
      this.stickEl.style.position = '';
      this.stickEl.style.left = '';
      this.stickEl.style.top = '';
      this.stickEl.style.zIndex = '';
    };
    const updateStick = (clientX: number, clientY: number) => {
      const rect = this.stickEl.getBoundingClientRect();
      const cx = rect.left + rect.width / 2;
      const cy = rect.top + rect.height / 2;
      const dx = clientX - cx;
      const dy = clientY - cy;
      const dist = Math.hypot(dx, dy);
      const clamped = Math.min(MAX_R, dist);
      const angle = Math.atan2(dy, dx);
      const kx = dist > 0 ? Math.cos(angle) * clamped : 0;
      const ky = dist > 0 ? Math.sin(angle) * clamped : 0;
      this.knobEl.style.transform = `translate(${kx.toFixed(1)}px, ${ky.toFixed(1)}px)`;
      const nx = Math.round((kx / MAX_R) * 100) / 100;
      const ny = Math.round((ky / MAX_R) * 100) / 100;
      this.stickEl.dataset.nx = String(nx);
      this.stickEl.dataset.ny = String(ny);
      this.actions.stickMove(nx, ny);
    };
    const release = (pointerId: number) => {
      if (activeId !== pointerId) return;
      activeId = null;
      this.knobEl.style.transform = 'translate(0px, 0px)';
      this.stickEl.dataset.nx = '0';
      this.stickEl.dataset.ny = '0';
      this.actions.stickMove(0, 0);
      resetFloat();
    };
    this.stickEl.addEventListener('pointerdown', (e) => {
      e.preventDefault();
      e.stopPropagation();
      activeId = e.pointerId;
      this.stickEl.setPointerCapture?.(e.pointerId);
      updateStick(e.clientX, e.clientY);
    });
    // Floating joystick: activates on drag (> 10px) on the left half of the screen so taps still reach canvas.
    let floatCandidate: { id: number; x: number; y: number } | null = null;
    window.addEventListener('pointerdown', (e) => {
      if (!this.active || e.pointerType !== 'touch') return;
      if (activeId !== null || (floatCandidate && floatCandidate.id !== e.pointerId)) {
        floatCandidate = null;
        return;
      }
      if (e.clientX >= window.innerWidth * 0.5 || e.clientY < 74) return;
      const target = e.target as HTMLElement | null;
      if (target?.closest('.mh-interactive, #panel, button, input, select, textarea, a, .rml-window')) return;
      floatCandidate = { id: e.pointerId, x: e.clientX, y: e.clientY };
    });
    window.addEventListener('pointermove', (e) => {
      if (floatCandidate && e.pointerId === floatCandidate.id && Math.hypot(e.clientX - floatCandidate.x, e.clientY - floatCandidate.y) > 10) {
        floating = true;
        activeId = e.pointerId;
        const left = Math.max(8, Math.min(window.innerWidth * 0.5 - 104, floatCandidate.x - 48));
        const top = Math.max(74, Math.min(window.innerHeight - 104, floatCandidate.y - 48));
        this.stickEl.style.position = 'fixed';
        this.stickEl.style.left = `${left}px`;
        this.stickEl.style.top = `${top}px`;
        this.stickEl.style.zIndex = '25';
        floatCandidate = null;
      }
      if (activeId === e.pointerId) updateStick(e.clientX, e.clientY);
    });
    const releaseOrCancel = (e: PointerEvent) => {
      if (floatCandidate?.id === e.pointerId) floatCandidate = null;
      release(e.pointerId);
    };
    window.addEventListener('pointerup', releaseOrCancel);
    window.addEventListener('pointercancel', releaseOrCancel);
  }

  private wireMiniMapGestures(): void {
    const pointers = new Map<number, { x: number; y: number }>();
    let downPos: { x: number; y: number } | null = null;
    let pinchDist = 0;

    this.mapCanvas.addEventListener('pointerdown', (e) => {
      e.stopPropagation();
      pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      if (pointers.size === 1) downPos = { x: e.clientX, y: e.clientY };
      else if (pointers.size === 2) {
        downPos = null;
        const [a, b] = [...pointers.values()];
        pinchDist = Math.hypot(a.x - b.x, a.y - b.y);
      }
    });
    this.mapCanvas.addEventListener('pointermove', (e) => {
      if (!pointers.has(e.pointerId)) return;
      pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      if (pointers.size === 2 && pinchDist > 0) {
        const [a, b] = [...pointers.values()];
        const next = Math.hypot(a.x - b.x, a.y - b.y);
        if (next > 5) {
          this.mapZoom = Math.max(0.6, Math.min(2.6, +(this.mapZoom * (next / pinchDist)).toFixed(2)));
          pinchDist = next;
          this.drawMiniMap();
        }
      }
    });
    const lift = (e: PointerEvent) => {
      const wasTap = pointers.size === 1 && downPos && Math.hypot(e.clientX - downPos.x, e.clientY - downPos.y) < 10;
      pointers.delete(e.pointerId);
      if (pointers.size < 2) pinchDist = 0;
      if (wasTap && this.latest) {
        const rect = this.mapCanvas.getBoundingClientRect();
        const scalePx = 1.6 * this.mapZoom;
        const dx = (e.clientX - (rect.left + rect.width / 2)) / scalePx;
        const dy = (e.clientY - (rect.top + rect.height / 2)) / scalePx;
        // Inverse 45 deg rotation to MU cell coordinates
        const cos = Math.SQRT1_2;
        const cellDx = Math.round(dx * cos + dy * cos);
        const cellDy = Math.round(dy * cos - dx * cos);
        const tx = Math.max(0, Math.min(255, this.latest.cell.x + cellDx));
        const ty = Math.max(0, Math.min(255, this.latest.cell.y - cellDy));
        this.walkPing = { x: tx, y: ty, until: Date.now() + 3500 };
        this.actions.walkToCell({ x: tx, y: ty });
        this.drawMiniMap();
      }
      downPos = null;
    };
    this.mapCanvas.addEventListener('pointerup', lift);
    this.mapCanvas.addEventListener('pointercancel', lift);
  }

  private drawMiniMap(): void {
    const snap = this.latest;
    if (!snap) return;
    if (snap.mapNumber !== null && snap.mapNumber !== this.loadedMarkerMap) {
      const map = snap.mapNumber;
      this.loadedMarkerMap = map;
      this.mapMarkers = [];
      this.mapPicture = null;
      this.mapPictureIsNaviMap = false;
      void loadMiniMapData(snap.mapNumber).then(async (d) => {
        const worldPicture = d ? await loadImage(d.pictureUrl) : null;
        const naviPicture = !worldPicture && d?.naviMapUrl ? await loadImage(d.naviMapUrl) : null;
        const picture = worldPicture ?? naviPicture;
        if (this.loadedMarkerMap !== map) return;
        this.mapMarkers = d?.markers ?? [];
        this.mapPicture = picture;
        this.mapPictureIsNaviMap = !worldPicture && naviPicture !== null;
        this.drawMiniMap();
      }).catch(() => undefined);
    }
    const ctx = this.mapCanvas.getContext('2d');
    if (!ctx) return;
    const w = this.mapCanvas.width, h = this.mapCanvas.height;
    ctx.clearRect(0, 0, w, h);
    ctx.fillStyle = '#0c0b09';
    ctx.fillRect(0, 0, w, h);

    const cos = Math.SQRT1_2;
    const scalePx = 1.6 * this.mapZoom;
    const project = (cx: number, cy: number) => {
      const dx = cx - snap.cell.x;
      const dy = snap.cell.y - cy;
      return {
        x: w / 2 + (dx - dy) * cos * scalePx,
        y: h / 2 + (dx + dy) * cos * scalePx,
      };
    };

    // The world's picture, turned as on the full map: its columns are the cells' y, its rows the cells' x.
    if (this.mapPicture) {
      const k = cos * scalePx;
      ctx.save();
      ctx.transform(k, -k, k, k, w / 2 - k * (snap.cell.x + snap.cell.y), h / 2 - k * (snap.cell.x - snap.cell.y));
      if (this.mapPictureIsNaviMap) {
        ctx.translate(128, 128);
        ctx.rotate(Math.PI / 2);
        ctx.translate(-128, -128);
      }
      ctx.drawImage(this.mapPicture, 0, 0, 256, 256);
      ctx.restore();
    }

    const mark = (name: MapMark, x: number, y: number, size: number) => {
      const picture = this.mapMarks[name];
      const side = MAP_MARKS[name];
      if (picture && x >= 0 && x <= w && y >= 0 && y <= h) ctx.drawImage(picture, 0, 0, side, side, x - size / 2, y - size / 2, size, size);
    };
    for (const marker of this.mapMarkers) {
      if (marker.kind !== 1 && marker.kind !== 2) continue;
      const p = project(marker.location[0], marker.location[1]);
      if (marker.kind === 2) mark('portal', p.x, p.y, 13);
      else mark('npc', p.x, p.y, 8);
    }
    for (const mate of snap.partyDots) {
      const p = project(mate.cell.x, mate.cell.y);
      mark('party', p.x, p.y, 9);
    }
    if (this.walkPing && Date.now() < this.walkPing.until) {
      const p = project(this.walkPing.x, this.walkPing.y);
      ctx.strokeStyle = '#ffd666';
      ctx.beginPath();
      ctx.arc(p.x, p.y, 5, 0, Math.PI * 2);
      ctx.stroke();
    }
    mark('cha', w / 2, h / 2, 12);
  }

  private loadMapMarks(): void {
    for (const name of Object.keys(MAP_MARKS) as MapMark[]) {
      void loadImage(`/data/Interface/mini_map_ui_${name}.tga`).then((picture) => {
        if (!picture) return;
        this.mapMarks[name] = picture;
        this.drawMiniMap();
      });
    }
  }

  private openMacroEditor(): void {
    const l = labels();
    this.clearSheet();
    this.sheet.hidden = false;
    syncOpenPanelState();
    const head = document.createElement('div');
    head.className = 'mh-sheet-head';
    const title = document.createElement('strong');
    title.textContent = l.editMacros;
    const closeBtn = document.createElement('button');
    closeBtn.type = 'button'; closeBtn.className = 'mh-sheet-btn'; closeBtn.style.minHeight = '36px'; closeBtn.style.minWidth = '36px'; closeBtn.textContent = l.close;
    closeBtn.addEventListener('click', () => this.closeSheet());
    head.append(title, closeBtn);
    this.sheet.append(head);

    const inputs: { label: HTMLInputElement; text: HTMLInputElement }[] = [];
    for (const macro of this.macros) {
      const row = document.createElement('div');
      row.className = 'mh-macro-row';
      const lbl = document.createElement('input');
      lbl.value = macro.label; lbl.maxLength = 14;
      const txt = document.createElement('input');
      txt.value = macro.text; txt.maxLength = 80;
      inputs.push({ label: lbl, text: txt });
      row.append(lbl, txt);
      this.sheet.append(row);
    }

    const saveBtn = document.createElement('button');
    saveBtn.type = 'button';
    saveBtn.id = 'mobileMacroSaveBtn';
    saveBtn.className = 'mh-sheet-btn';
    saveBtn.textContent = l.saveMacros;
    saveBtn.addEventListener('click', () => {
      this.macros = inputs.map((pair, idx) => ({
        label: pair.label.value.trim() || `M${idx + 1}`,
        text: pair.text.value.trim() || this.macros[idx].text,
      }));
      saveMacros(this.macros);
      this.refreshLabels();
      this.closeSheet();
    });
    this.sheet.append(saveBtn);
  }

  private openQuickSheet(): void {
    const l = labels();
    const snap = this.latest;
    this.clearSheet();
    this.sheet.hidden = false;
    syncOpenPanelState();

    const head = document.createElement('div');
    head.className = 'mh-sheet-head';
    const title = document.createElement('strong');
    title.textContent = l.qolTitle;
    const closeBtn = document.createElement('button');
    closeBtn.type = 'button'; closeBtn.className = 'mh-sheet-btn'; closeBtn.style.minHeight = '36px'; closeBtn.style.minWidth = '36px'; closeBtn.textContent = l.close;
    closeBtn.addEventListener('click', () => this.closeSheet());
    head.append(title, closeBtn);

    const grid = document.createElement('div');
    grid.className = 'mh-sheet-grid';
    const addAction = (text: string, onClick: () => void, id?: string) => {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'mh-sheet-btn';
      if (id) b.id = id;
      b.textContent = text;
      b.addEventListener('click', onClick);
      grid.append(b);
      return b;
    };

    if (!document.body.classList.contains('hnmo-no-mu-helper')) {
      addAction(l.autoPlay, () => { this.closeSheet(); this.actions.openAutoSettings(); }, 'mobileQolAuto');
    }
    addAction(l.repairAll, () => { this.actions.repairAll(); this.closeSheet(); }, 'mobileQolRepairAll');
    addAction(l.sellJunk, () => { this.actions.sellJunk(); this.closeSheet(); }, 'mobileQolSellJunk');
    if (!document.body.classList.contains('hnmo-no-mu-helper')) {
      const lootBtn = addAction(`${l.lootFilter}: ${l.lootNames[this.lootFilter]}`, () => {
        const next = LOOT_FILTERS[(LOOT_FILTERS.indexOf(this.lootFilter) + 1) % LOOT_FILTERS.length];
        this.lootFilter = next;
        saveAutoLootFilter(next, this.actions.getRealm?.(), this.actions.getCharacterName?.());
        this.actions.setLootFilter?.(next);
        lootBtn.textContent = `${l.lootFilter}: ${l.lootNames[next]}`;
      }, 'mobileQolLootFilter');
    }
    this.sheet.append(head, grid, this.buildGroupedMenu());
    this.sheet.classList.add('mh-menu-sheet');
  }

  /** The grouped menu: groups on the left, a grid of icon + label buttons on the right. */
  private buildGroupedMenu(): HTMLDivElement {
    const l = labels();
    const vi = currentLanguage() === 'vi';
    const wrap = document.createElement('div');
    wrap.id = 'mobileMenuGroups';
    wrap.className = 'mh-menu';
    const side = document.createElement('div');
    side.className = 'mh-menu-side';
    const body = document.createElement('div');
    body.className = 'mh-menu-grid';
    let current = MENU_GROUPS.some((g) => g.id === localStorageGroup()) ? localStorageGroup() : 'character';
    const show = () => {
      side.querySelectorAll<HTMLButtonElement>('button').forEach((b) => b.classList.toggle('active', b.dataset.group === current));
      body.replaceChildren();
      const group = MENU_GROUPS.find((g) => g.id === current) ?? MENU_GROUPS[0];
      const cls = document.body.classList;
      for (const entry of group.entries) {
        if (entry.key === 'x' && cls.contains('hnmo-no-cash-shop')) continue;
        if (entry.key === 'b' && cls.contains('hnmo-no-gens')) continue;
        if (entry.key === 'z' && cls.contains('hnmo-no-mu-helper')) continue;
        if (entry.en === 'Auto buff' && cls.contains('hnmo-no-mu-helper')) continue;
        if (entry.event === 'hnmo-vip-open' && cls.contains('hnmo-no-vip')) continue;
        if (entry.event === 'hnmo-arena-open' && cls.contains('hnmo-no-arena')) continue;
        if (entry.event === 'hnmo-market-open' && cls.contains('hnmo-no-market')) continue;
        if (entry.event === 'hnmo-escrow-open' && cls.contains('hnmo-no-escrow')) continue;
        if (cls.contains('hnmo-classic-realm') && isClassicExcludedMenuEvent(entry.event)) continue;
        if (entry.visible && !entry.visible(this)) continue;
        const b = document.createElement('button');
        b.type = 'button';
        b.className = 'mh-menu-item';
        if (entry.key) b.dataset.key = entry.key;
        if (entry.event) b.dataset.menuEvent = entry.event;
        const icon = document.createElement('span');
        icon.className = 'mh-menu-icon';
        const picture = entry.art ?? windowIcon(entry);
        if (picture) icon.append(touchIcon(picture));
        else icon.textContent = entry.icon;
        const name = document.createElement('span');
        const text = () => `${vi ? entry.vi : entry.en}${entry.state ? `: ${entry.state(this)}` : ''}`;
        name.textContent = text();
        b.append(icon, name);
        b.addEventListener('click', () => {
          if (entry.run) { entry.run(this); if (entry.state) name.textContent = text(); return; }
          this.closeSheet();
          if (entry.event) window.dispatchEvent(new Event(entry.event));
          else if (entry.key) pressKey(entry.key);
        });
        body.append(b);
      }
    };
    for (const group of MENU_GROUPS) {
      const b = document.createElement('button');
      b.type = 'button';
      b.className = 'mh-menu-group';
      b.dataset.group = group.id;
      b.textContent = l.groups[group.id];
      b.addEventListener('click', () => { current = group.id; writeValue(MENU_GROUP_KEY, group.id); show(); });
      side.append(b);
    }
    show();
    const links = document.createElement('div');
    links.className = 'mh-menu-links';
    links.id = 'mobileMenuCommunityLinks';
    const site = document.createElement('a');
    site.href = 'https://hnmo.au';
    site.target = '_blank';
    site.rel = 'noopener noreferrer';
    site.textContent = vi ? 'Trang web HNMO' : 'HNMO website';
    site.title = site.textContent;
    site.setAttribute('aria-label', site.textContent);
    const dot = document.createElement('span');
    dot.textContent = '·';
    dot.setAttribute('aria-hidden', 'true');
    const fb = document.createElement('a');
    fb.href = 'https://www.facebook.com/hnmodevelopments';
    fb.target = '_blank';
    fb.rel = 'noopener noreferrer';
    fb.textContent = 'Facebook';
    fb.title = vi ? 'HNMO trên Facebook' : 'HNMO on Facebook';
    fb.setAttribute('aria-label', fb.title);
    links.append(site, dot, fb);
    wrap.append(side, body, links);
    return wrap;
  }

  update(snap: MobileHudSnapshot): void {
    this.latest = snap;
    if (!this.active) return;
    const l = labels();

    const badge = CLASS_BADGES[snap.classIndex] ?? 'MU';
    if (this.avatarEl.dataset.crestIdx !== String(snap.classIndex)) {
      this.avatarEl.dataset.crestIdx = String(snap.classIndex);
      this.avatarEl.textContent = badge;
      this.avatarEl.title = badge;
    }
    this.nameEl.textContent = snap.heroName || '-';
    this.lvEl.textContent = `${l.lv}.${snap.level} · ${l.rs}:${snap.resets}`;
    this.zoneEl.textContent = snap.safeZone ? l.safeZone : l.combatZone;
    this.zoneEl.classList.toggle('combat', !snap.safeZone);
    this.telemetryEl.textContent = `${snap.className || '-'}${snap.batterySaver ? ' · Saver' : ''}${isWakeLockActive() ? ` · ${l.wakeActive}` : ''}`;

    this.buffsEl.replaceChildren();
    for (const b of snap.buffs.slice(0, 6)) {
      const chip = document.createElement('span');
      chip.className = 'mh-buff';
      if (b.buff) {
        const icon = document.createElement('span');
        icon.className = 'mh-buff-icon';
        applyDecorator(icon, iconDecorator(b.buff));
        chip.append(icon);
      }
      const txt = document.createElement('span');
      txt.textContent = b.secondsLeft > 0 ? `${b.label} ${Math.ceil(b.secondsLeft)}s` : b.label;
      chip.append(txt);
      this.buffsEl.append(chip);
    }

    this.mapTitleEl.textContent = `${snap.mapName} ${snap.cell.x},${snap.cell.y}`;
    this.hidePlayersBtn.classList.toggle('on', snap.hideOtherPlayers);
    this.autoToggleEl.classList.toggle('on', snap.autoPlayActive);
    this.autoIconEl.dataset.icon = snap.autoPlayActive ? 'stop' : 'start';
    this.autoTextEl.textContent = `${l.autoShort} ${snap.autoPlayActive ? l.on : l.off}`;
    this.applyMutedState(snap.muted ?? this.actions.isMuted?.() ?? false);
    this.questTitleEl.textContent = snap.quest?.title || l.questDefaultTitle;
    this.questDetailEl.textContent = snap.quest?.detail || l.questDefaultDetail;
    this.showTargetLock(snap.targetName);
    // The target bar: name, boss state, and life fraction, hidden with no target.
    this.targetBarEl.hidden = !snap.targetName;
    if (snap.targetName) {
      const health = typeof snap.targetHealth === 'number' && snap.targetHealth >= 0 ? Math.min(1, snap.targetHealth) : null;
      this.targetIconEl.hidden = !snap.targetIsBoss;
      this.targetBarEl.classList.toggle('boss', !!snap.targetIsBoss);
      this.targetNameEl.textContent = health === null ? snap.targetName : `${snap.targetName} · ${Math.round(health * 100)}%`;
      this.targetFillEl.style.width = `${((health ?? 1) * 100).toFixed(1)}%`;
      this.targetBarEl.classList.toggle('unknown', health === null);
    }

    // Life, mana, AG and SD bars on the hero card (SD only where the hero has it).
    const setBar = (kind: 'hp' | 'mp' | 'ag' | 'sd', cur: number, max: number) => {
      const bar = this.bars[kind];
      const pct = max > 0 ? Math.max(0, Math.min(100, (cur / max) * 100)) : 0;
      bar.fill.style.width = `${pct.toFixed(1)}%`;
      bar.text.textContent = `${kind.toUpperCase()} ${Math.max(0, Math.round(cur))} / ${Math.round(max)}`;
    };
    setBar('hp', snap.hp, snap.maxHp);
    setBar('mp', snap.mp, snap.maxMp);
    setBar('ag', snap.ag, snap.maxAg);
    setBar('sd', snap.sd, snap.maxSd);
    this.bars.sd.row.hidden = !(snap.maxSd > 1);
    this.renderStatus(snap);

    const expPct = Math.max(0, Math.min(100, snap.expFraction * 100));
    this.expFillEl.style.width = `${expPct.toFixed(2)}%`;
    this.expLabelEl.textContent = snap.expPercentText;

    // Sync live skill sprites, radial cooldowns, 3D potion sprites & counts onto #touchFight buttons
    this.enhanceTouchFight();
    const fightEl = document.getElementById('touchFight');
    if (fightEl) {
      const btns = fightEl.querySelectorAll<HTMLButtonElement>('button');
      for (let i = 0; i < 5; i++) {
        const b = btns[i];
        const info = snap.skillHotkeys[i];
        if (!b || !info) continue;
        b.classList.toggle('hnmo-skill-selected', info.selected);
        b.classList.toggle('on-cd', info.cooldown > 0);
        b.classList.toggle('mh-empty', !info.skillId);
        const ico = b.querySelector<HTMLSpanElement>('.mh-skill-icon');
        if (ico) syncTouchSkillIcon(b, ico, info.skillId, info.usable);
        const wipe = b.querySelector<HTMLSpanElement>('.mh-cd-wipe');
        if (wipe) wipe.style.height = `${(38 * Math.max(0, Math.min(1, info.cooldown))).toFixed(1)}px`;
        const secEl = b.querySelector<HTMLSpanElement>('.mh-cd-sec');
        if (secEl) {
          const left = info.cooldownRemainingSec ?? 0;
          secEl.textContent = info.cooldown > 0 && left > 0.05 ? `${Math.ceil(left)}s` : '';
        }
      }
      for (let p = 0; p < 4; p++) {
        const b = btns[5 + p];
        if (!b) continue;
        const count = snap.potionCounts[p] ?? 0;
        b.dataset.count = count > 0 ? String(count) : '0';
        const item = snap.potionItems?.[p] ?? null;
        b.classList.toggle('mh-empty', !item && count === 0);
        const canvas = b.querySelector<HTMLCanvasElement>('.mh-potion-canvas');
        const pSig = item ? `${item.group}:${item.number}:${item.level}` : '';
        if (canvas && b.dataset.mhPotionSig !== pSig) {
          b.dataset.mhPotionSig = pSig;
          if (item) {
            void drawItem(canvas, item).catch(() => undefined);
          } else {
            canvas.getContext('2d')?.clearRect(0, 0, canvas.width, canvas.height);
          }
        }
      }
    }

    if (fightEl) {
      const all = [...fightEl.querySelectorAll('button')];
      for (const places of [all.slice(0, 5), all.slice(5, 8)]) places[0]?.classList.toggle('mh-first', places.every((b) => b.classList.contains('mh-empty')));
    }

    this.drawMiniMap();
  }
}
