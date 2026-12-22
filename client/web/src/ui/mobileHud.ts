// Adaptive Mobile & Tablet Landscape HUD (ROADMAP 17.1-17.8).
// A compact touch layout that leaves the game in view: a small hero card (life / mana; a tap for AG, SD and the
// status line), one top-right row (bag, item names, auto play, menu, mini map), a joystick with a chat bubble,
// the attack button with five skills on an arc, and a menu sheet (QoL row, grouped menu, the key list) for the
// rest. It keeps #touchBar and #touchFight (restyled while it shows).

import type { Chat, ChatKind } from '../game/chat.js';
import type { Item } from '../game/inventory.js';
import { skillIconSprite } from '../game/skills.js';
import { currentLanguage, onLanguageChange } from '../i18n.js';
import { isBlocked as chatIsBlocked, loadWindowSize, saveWindowSize, setBlocked as chatSetBlocked, type BoxWindowBounds } from '../game/chatExtras.js';
import { loadMiniMapData, type MiniMapMarker } from '../game/miniMapData.js';
import { isWakeLockActive, type HudMode } from '../render/quality.js';
import { drawItem } from './itemIcons.js';
import { decoratorBackground, syncOpenPanelState } from './rml.js';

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
    autoPlay: vi ? 'Treo Máy' : 'Auto',
    autoShort: vi ? 'Treo' : 'Auto',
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
    batterySaver: vi ? 'Tiết kiệm pin (30 FPS)' : 'Battery Saver (30 FPS)',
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
      ? 'Để báo cáo %s: chụp màn hình (📷) và gửi cho GM trong game hoặc qua trang hỗ trợ của website.'
      : 'To report %s: take a screenshot (📷) and send it to a GM in the game or through the website\'s support page.',
    chatToggle: vi ? 'Ẩn/hiện chat' : 'Show/hide chat',
    pickUp: vi ? 'Nhặt đồ' : 'Pick up',
    skillPage: vi ? 'Đổi trang kỹ năng (1-5 / 6-0)' : 'Switch skill page (1-5 / 6-0)',
    switchConfirm: vi ? 'Về màn chọn nhân vật? Trò chơi sẽ tải lại.' : 'Go back to the character list? The game reloads.',
    battery: vi ? 'Pin' : 'Battery',
    powerSave: vi ? 'Tiết kiệm pin' : 'Power save',
    questDefaultTitle: vi ? 'Nhiệm vụ & Hướng dẫn' : 'Quests & Guide',
    questDefaultDetail: vi ? 'Chạm để xem nhiệm vụ (T/Y)' : 'Tap for quests & steps (T/Y)',
    soundMute: vi ? 'Bật / Tắt âm thanh' : 'Mute / Unmute sound',
    fullMap: vi ? 'Bản đồ lớn' : 'Full map',
  };
}

const HUD_SCALE_KEY = 'hnmo.mobileHudScale';
const HUD_SCALES = [0.85, 1, 1.18] as const;
const SKILL_PAGE_KEY = 'hnmo.mobileSkillPage';
const MAP_OPEN_KEY = 'hnmo.mobileMiniMapOpen';
const QUEST_COLLAPSED_KEY = 'hnmo.mobileQuestCollapsed';

const CLASS_CREST_SVGS: readonly string[] = [
  '<svg viewBox="0 0 36 36" aria-hidden="true"><path d="M10 26L23 11" stroke="#f4d388" stroke-width="2.2" stroke-linecap="round"/><circle cx="24" cy="10" r="3.8" fill="#38bdf8" stroke="#bae6fd" stroke-width="1"/></svg>',
  '<svg viewBox="0 0 36 36" aria-hidden="true"><path d="M11 25L24 10M14 27L26 15" stroke="#f87171" stroke-width="2.2" stroke-linecap="round"/><path d="M9 22l4 4" stroke="#f4d388" stroke-width="2" stroke-linecap="round"/></svg>',
  '<svg viewBox="0 0 36 36" aria-hidden="true"><path d="M12 8C21 11 21 25 12 28" fill="none" stroke="#86efac" stroke-width="2" stroke-linecap="round"/><path d="M11 18h14M22 15l3 3-3 3" fill="none" stroke="#f4d388" stroke-width="1.6" stroke-linecap="round"/></svg>',
  '<svg viewBox="0 0 36 36" aria-hidden="true"><path d="M10 25L23 10" stroke="#f4d388" stroke-width="2.2" stroke-linecap="round"/><circle cx="24" cy="10" r="3.2" fill="#a855f7" stroke="#e9d5ff" stroke-width="1"/></svg>',
  '<svg viewBox="0 0 36 36" aria-hidden="true"><path d="M11 25L22 12" stroke="#f4d388" stroke-width="2.2" stroke-linecap="round"/><path d="M19 9l4 1-1 4" fill="#fbbf24"/></svg>',
  '<svg viewBox="0 0 36 36" aria-hidden="true"><circle cx="18" cy="14" r="5" fill="#c084fc" fill-opacity="0.35" stroke="#e9d5ff" stroke-width="1.6"/><path d="M18 19v9" stroke="#f4d388" stroke-width="2" stroke-linecap="round"/></svg>',
  '<svg viewBox="0 0 36 36" aria-hidden="true"><path d="M11 21l6-9 8 5-5 8z" fill="#fb923c" fill-opacity="0.4" stroke="#fdba74" stroke-width="1.6"/></svg>',
];

const RADAR_ICON_SVG = '<svg class="mh-radar-svg" viewBox="0 0 44 44" aria-hidden="true"><rect x="1" y="1" width="42" height="42" rx="7" fill="#0d1119"/><path d="M11 1V43M22 1V43M33 1V43M1 11H43M1 22H43M1 33H43" stroke="#334155" stroke-width="0.7" stroke-opacity="0.7"/><circle cx="22" cy="22" r="11" fill="none" stroke="#4ade80" stroke-opacity="0.35" stroke-dasharray="2 2"/><path d="M22 22L29 14L33 21Z" fill="#facc15" fill-opacity="0.25"/><circle cx="22" cy="22" r="2.4" fill="#fde047"/><circle cx="30" cy="14" r="1.7" fill="#38bdf8"/><circle cx="14" cy="30" r="1.7" fill="#ef4444"/></svg>';
const SOUND_ON_SVG = '<svg viewBox="0 0 20 20" aria-hidden="true"><path d="M3 8h4l5-4v12l-5-4H3V8z" fill="currentColor"/><path d="M14.5 6.5a5 5 0 0 1 0 7" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"/></svg>';
const SOUND_OFF_SVG = '<svg viewBox="0 0 20 20" aria-hidden="true"><path d="M3 8h4l5-4v12l-5-4H3V8z" fill="currentColor"/><path d="M14 7l4 6M18 7l-4 6" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"/></svg>';
const SWORD_ICON_SVG = '<svg viewBox="0 0 36 36" class="mh-sword-icon" aria-hidden="true"><path d="M27 7l-4 1-11 11-2-2-2 2 3 3-3 3 2 2 3-3 3 3 2-2-2-2 11-11 1-4z" fill="#f4d388" stroke="#fff3c4" stroke-width="0.9" stroke-linejoin="round"/></svg>';
const TARGET_SKULL_SVG = '<svg viewBox="0 0 16 16" aria-hidden="true"><circle cx="8" cy="7" r="4.8" fill="#dc2626" fill-opacity="0.38" stroke="#fca5a5" stroke-width="1.2"/><circle cx="6.4" cy="6.6" r="1" fill="#fecaca"/><circle cx="9.6" cy="6.6" r="1" fill="#fecaca"/><path d="M6.2 11.5V13.5M8 11.5V13.5M9.8 11.5V13.5" stroke="#fca5a5" stroke-width="1.1"/></svg>';
const AUTO_BOLT_SVG = '<svg viewBox="0 0 24 24" class="mh-btn-ico" aria-hidden="true"><path d="M13 3L6 14h6l-1 7 7-11h-6l1-7z" fill="currentColor"/></svg>';
const PICK_ICON_SVG = '<svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true"><path d="M12 4v8m0 0-3-3m3 3 3-3M5 14v4a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-4" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"/></svg>';
const TARGET_ICON_SVG = '<svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true"><circle cx="12" cy="12" r="7" fill="none" stroke="currentColor" stroke-width="1.8"/><circle cx="12" cy="12" r="2" fill="currentColor"/><path d="M12 2v3M12 19v3M2 12h3M19 12h3" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/></svg>';

function buffIconSvg(label: string): string {
  const low = label.toLowerCase();
  if (low.includes('vip')) {
    return '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M8 2l1.8 4H14l-3.4 2.6L11.8 13 8 10.4 4.2 13l1.2-4.4L2 6h4.2L8 2z" fill="#fbbf24" fill-opacity="0.45" stroke="#fde68a" stroke-width="1.2"/></svg>';
  }
  return '<svg viewBox="0 0 16 16" aria-hidden="true"><path d="M8 1.5L13.5 3.5V7.5C13.5 11 11 13.5 8 14.5C5 13.5 2.5 11 2.5 7.5V3.5L8 1.5Z" fill="#38bdf8" fill-opacity="0.35" stroke="#7dd3fc" stroke-width="1.3"/></svg>';
}

function readNumber(key: string, fallback: number): number {
  try { const v = Number(localStorage.getItem(key)); return Number.isFinite(v) && localStorage.getItem(key) !== null ? v : fallback; } catch { return fallback; }
}
function writeValue(key: string, value: string): void {
  try { localStorage.setItem(key, value); } catch { /* private window: not remembered */ }
}

/** The grouped menu (left: groups, right: buttons); keys and window events as the desktop's keys open them. */
interface MenuEntry { icon: string; svg?: string; en: string; vi: string; key?: string; event?: string; run?: (hud: MobileHud) => void }
const BUG_ICON_SVG = '<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M9 5.5 7.5 3M15 5.5 16.5 3"/><circle cx="12" cy="7.5" r="2.5" fill="currentColor" stroke="none"/><ellipse cx="12" cy="14.5" rx="5.5" ry="6.5"/><path d="M12 8.5v12.5M6.5 12H4m2.5 3.5H3.5M7.5 19l-2 1.5M17.5 12H20m-2.5 3.5h3M16.5 19l2 1.5"/><circle cx="9.7" cy="13" r="1" fill="currentColor" stroke="none"/><circle cx="14.3" cy="13" r="1" fill="currentColor" stroke="none"/><circle cx="9.7" cy="16.8" r="1" fill="currentColor" stroke="none"/><circle cx="14.3" cy="16.8" r="1" fill="currentColor" stroke="none"/></svg>';
const MENU_GROUPS: { id: keyof Labels['groups']; entries: MenuEntry[] }[] = [
  { id: 'character', entries: [
    { icon: 'I', en: 'Bag', vi: 'Túi đồ', key: 'i' },
    { icon: 'C', en: 'Character', vi: 'Nhân vật', key: 'c' },
    { icon: '+', en: 'Add stats', vi: 'Cộng điểm', event: 'hnmo-add-stats-open' },
    { icon: 'T', en: 'Quests', vi: 'Nhiệm vụ', key: 't' },
    { icon: 'J', en: 'Missions', vi: 'Nhiệm vụ ngày', key: 'j' },
    { icon: 'Z', en: 'Auto play', vi: 'Treo máy', key: 'z' },
    { icon: 'M', en: 'Warp', vi: 'Dịch chuyển', key: 'm' },
    { icon: 'B', en: 'Auto buff', vi: 'Tự buff', run: (hud) => hud.autoBuff() },
    { icon: 'R', en: 'Reset', vi: 'Reset', run: (hud) => hud.resetInfo() },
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
    { icon: 'ESC', en: 'Escrow', vi: 'Ký quỹ', event: 'hnmo-escrow-open' },
    { icon: 'JWL', en: 'Jewel bank', vi: 'Ngân hàng ngọc', event: 'hnmo-jewel-bank-open' },
    { icon: 'EXC', en: 'Leftovers', vi: 'Đồ thừa', event: 'hnmo-leftovers-open' },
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
    { icon: 'AR', en: 'Arena', vi: 'Đấu trường', event: 'hnmo-arena-open' },
  ] },
  { id: 'settings', entries: [
    { icon: 'O', en: 'Settings', vi: 'Cài đặt', key: 'o' },
    { icon: 'SZ', en: 'HUD size', vi: 'Cỡ giao diện', run: (hud) => hud.cycleScale() },
    { icon: 'Z', en: 'Auto play settings', vi: 'Cài đặt treo máy', key: 'z' },
  ] },
  { id: 'help', entries: [
    { icon: 'i', en: 'Guide', vi: 'Cẩm nang', run: (hud) => hud.openGuideFromMenu() },
    { icon: 'Y', en: 'New-player guide', vi: 'Hướng dẫn tân thủ', key: 'y' },
    { icon: 'CAM', en: 'Screenshot', vi: 'Chụp màn hình', event: 'hnmo-share-open' },
    { icon: 'BUG', svg: BUG_ICON_SVG, en: 'Report a bug', vi: 'Báo lỗi', event: 'hnmo-bug-report-open' },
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

function pressKey(name: string): void {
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
  top: max(52px, calc(env(safe-area-inset-top, 0px) + 50px));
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

/* Round / RPG dark-gold bevel buttons, at least 36 px */
.mh-top-btn, .mh-round-btn {
  all: unset;
  box-sizing: border-box;
  cursor: pointer;
  min-width: 40px;
  height: 40px;
  border-radius: 10px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 4px;
  background: linear-gradient(180deg, rgba(24, 29, 44, 0.88), rgba(11, 14, 22, 0.9));
  border: 1.5px solid rgba(201, 162, 74, 0.62);
  box-shadow: inset 0 1px 0 rgba(255, 232, 173, 0.16), 0 2px 6px rgba(0, 0, 0, 0.45);
  color: #f3e4bc;
  font-size: 16px;
  font-weight: 700;
  line-height: 1;
  touch-action: manipulation;
}
.mh-round-btn { min-width: 36px; height: 36px; border-radius: 999px; font-size: 15px; }
.mh-top-btn.on, .mh-round-btn.on {
  background: linear-gradient(180deg, rgba(168, 125, 42, 0.6), rgba(92, 66, 18, 0.72));
  border-color: #ffd666;
  color: #fff3c4;
}
.mh-btn-ico { width: 14px; height: 14px; flex: 0 0 auto; }

/* 1. Hero card V2, top left (compact 174 px): crest badge, name/Lv/RS, Safe Zone pill, HP/MP + mini SD/AG; tap toggles full status/power-save */
.mh-hero {
  position: fixed;
  top: max(6px, env(safe-area-inset-top, 0px));
  left: max(8px, env(safe-area-inset-left, 0px));
  width: 174px;
  box-sizing: border-box;
  display: grid;
  grid-template-columns: 34px 1fr;
  gap: 6px;
  align-items: start;
  padding: 5px 7px 5px 5px;
  border-radius: 10px;
  background: linear-gradient(180deg, rgba(16, 20, 32, 0.84), rgba(9, 12, 20, 0.86));
  border: 1.5px solid rgba(201, 162, 74, 0.55);
  box-shadow: inset 0 1px 0 rgba(255, 232, 173, 0.14), 0 3px 10px rgba(0, 0, 0, 0.45);
}
.mh-avatar {
  width: 34px;
  height: 34px;
  border-radius: 50%;
  background: radial-gradient(circle at 35% 30%, #634a22, #151926);
  border: 1.5px solid #e2ba60;
  box-shadow: 0 0 8px rgba(226, 186, 96, 0.28);
  display: grid;
  place-items: center;
  font-weight: 800;
  font-size: 10px;
  color: #ffe8ad;
  overflow: hidden;
}
.mh-avatar svg { width: 26px; height: 26px; display: block; }
.mh-hero-meta { display: grid; gap: 2px; min-width: 0; }
.mh-hero-top { display: flex; gap: 4px; align-items: center; font-size: 11px; line-height: 1.15; white-space: nowrap; overflow: hidden; }
.mh-hero-name { font-weight: 700; color: #f6e7c1; overflow: hidden; text-overflow: ellipsis; }
.mh-hero-lv { font-size: 9px; color: #c7cde0; flex: 0 0 auto; }
.mh-bars { display: grid; gap: 2px; }
.mh-bars-mini { display: grid; grid-template-columns: 1fr 1fr; gap: 3px; }
.mh-bar { position: relative; height: 8.5px; border-radius: 3px; background: rgba(0, 0, 0, 0.62); border: 1px solid rgba(255, 255, 255, 0.08); overflow: hidden; }
.mh-bars-mini .mh-bar { height: 6.5px; }
.mh-bar.sd[hidden] { display: none; }
.mh-bar-fill { position: absolute; inset: 0 auto 0 0; width: 0%; transition: width 0.15s; }
.mh-bar.hp .mh-bar-fill { background: linear-gradient(90deg, #991b1b, #ef4444); }
.mh-bar.mp .mh-bar-fill { background: linear-gradient(90deg, #1d4ed8, #3b82f6); }
.mh-bar.ag .mh-bar-fill { background: linear-gradient(90deg, #854d0e, #eab308); }
.mh-bar.sd .mh-bar-fill { background: linear-gradient(90deg, #475569, #cbd5e1); }
.mh-bar-text { position: absolute; inset: 0; display: grid; place-items: center; font-size: 7px; font-weight: 700; color: #fff; text-shadow: 0 1px 1px #000; line-height: 1; white-space: nowrap; }
.mh-bars-mini .mh-bar-text { font-size: 5.8px; }
.mh-hero-badges { display: flex; align-items: center; justify-content: space-between; gap: 4px; margin-top: 1px; }
.mh-hero-more { display: none; gap: 3px; font-size: 9.5px; color: #b8bfd2; margin-top: 2px; }
.mh-hero.mh-expanded .mh-hero-more { display: grid; }
.mh-hero.mh-expanded { width: 204px; }
.mh-zone { justify-self: start; padding: 1px 5px; border-radius: 999px; font-size: 8.5px; font-weight: 700; background: rgba(72, 185, 110, 0.22); color: #86efac; border: 1px solid rgba(72, 185, 110, 0.35); line-height: 1.15; }
.mh-zone.combat { background: rgba(235, 136, 72, 0.22); color: #fdba74; border-color: rgba(235, 136, 72, 0.38); }
.mh-telemetry { font-size: 9px; color: #a5acc0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.mh-status { display: flex; align-items: center; gap: 4px; white-space: normal; }
.mh-power {
  all: unset;
  cursor: pointer;
  flex: 0 0 auto;
  width: 36px;
  height: 36px;
  border-radius: 8px;
  display: grid;
  place-items: center;
  font-size: 15px;
  background: rgba(25, 31, 46, 0.9);
  border: 1px solid rgba(255, 255, 255, 0.16);
}
.mh-power.on { background: rgba(201, 162, 74, 0.35); border-color: #d9b155; }
.mh-buffs {
  position: fixed;
  top: max(64px, calc(env(safe-area-inset-top, 0px) + 64px));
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
  border-radius: 5px;
  background: rgba(12, 16, 26, 0.78);
  border: 1px solid rgba(201, 162, 74, 0.35);
  font-size: 8.5px;
  color: #ffe8ad;
}
.mh-buff svg { width: 11px; height: 11px; flex: 0 0 auto; }

/* 2. Top right, one RPG row: [Bag Alt Menu] [Auto] [Radar] */
.mh-topright {
  position: fixed;
  top: max(6px, env(safe-area-inset-top, 0px));
  right: calc(max(8px, env(safe-area-inset-right, 0px)) + 44px);
  display: flex;
  gap: 4px;
}
.mh-auto-toggle { width: 74px; min-width: 74px; padding: 0 6px; font-size: 11px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
body.hnmo-modern-hud:has(#touchBar.shown) #mobileMenuBtn { display: none; }
body.hnmo-modern-hud #touchBar {
  top: max(6px, env(safe-area-inset-top, 0px)) !important;
  right: calc(max(8px, env(safe-area-inset-right, 0px)) + 124px) !important;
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
body.hnmo-modern-hud #touchBar button:not([data-key="i"]):not(.names):not(.more) { display: none; }
body.hnmo-modern-hud #touchBar button {
  min-width: 40px;
  min-height: 40px;
  width: 40px;
  height: 40px;
  padding: 0;
  border-radius: 10px;
  font-size: 0;
  background: linear-gradient(180deg, rgba(24, 29, 44, 0.88), rgba(11, 14, 22, 0.9));
  border: 1.5px solid rgba(201, 162, 74, 0.62);
  box-shadow: inset 0 1px 0 rgba(255, 232, 173, 0.16), 0 2px 6px rgba(0, 0, 0, 0.45);
}
body.hnmo-modern-hud #touchBar button::before { font-size: 11px; font-weight: 700; line-height: 1; color: #f3e4bc; }
body.hnmo-modern-hud #touchBar button[data-key="i"]::before { content: 'Bag'; }
body.hnmo-modern-hud #touchBar button.names::before { content: 'Alt'; }
body.hnmo-modern-hud #touchBar button.more::before { content: 'Menu'; }
body.hnmo-modern-hud #touchBar button.on { background: linear-gradient(180deg, rgba(168, 125, 42, 0.6), rgba(92, 66, 18, 0.72)); border-color: #ffd666; }
/* The ⋯ list lives in the menu sheet while the modern HUD shows. */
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
  top: max(6px, env(safe-area-inset-top, 0px));
  left: calc(max(8px, env(safe-area-inset-left, 0px)) + 180px);
  right: calc(max(8px, env(safe-area-inset-right, 0px)) + 264px);
  width: auto;
  max-width: 210px;
  min-width: 0;
  margin-inline: auto;
  display: grid;
  gap: 2px;
  padding: 3px 9px 4px;
  border-radius: 9px;
  background: linear-gradient(180deg, rgba(22, 13, 18, 0.86), rgba(10, 12, 20, 0.88));
  border: 1.5px solid rgba(235, 110, 86, 0.58);
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.45);
  text-align: center;
  touch-action: manipulation;
}
@media (min-width: 601px) {
  #mobileHud:has(.mh-hero.mh-expanded) .mh-targetbar {
    left: calc(max(8px, env(safe-area-inset-left, 0px)) + 210px);
  }
}
@media (max-width: 600px) {
  .mh-targetbar {
    top: max(50px, calc(env(safe-area-inset-top, 0px) + 50px));
    left: 50%;
    right: auto;
    transform: translateX(-50%);
    width: min(210px, 46vw);
  }
}
.mh-targetbar.boss { border-color: #fbbf24; background: linear-gradient(180deg, rgba(46, 14, 20, 0.92), rgba(18, 9, 14, 0.92)); box-shadow: 0 0 12px rgba(251, 191, 36, 0.25); }
.mh-targetbar[hidden] { display: none; }
.mh-targetbar-row { display: flex; align-items: center; justify-content: center; gap: 4px; min-width: 0; }
.mh-targetbar-icon { display: inline-flex; width: 13px; height: 13px; flex: 0 0 auto; }
.mh-targetbar-icon[hidden] { display: none; }
.mh-targetbar-icon svg { width: 13px; height: 13px; }
.mh-targetbar-name { font-size: 10.5px; font-weight: 700; color: #ffd2c4; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.mh-targetbar.boss .mh-targetbar-name { color: #fde68a; }
.mh-targetbar-track { height: 5px; border-radius: 3px; background: rgba(0, 0, 0, 0.65); overflow: hidden; }
.mh-targetbar-fill { height: 100%; width: 100%; background: linear-gradient(90deg, #991b1b, #ef4444); transition: width 0.15s; }
.mh-targetbar.boss .mh-targetbar-fill { background: linear-gradient(90deg, #b91c1c, #f59e0b); }
.mh-targetbar.unknown .mh-targetbar-fill { opacity: 0.48; }

/* 3. Radar Mini map + Collapsible 2-line Quest Tracker on Top Right */
.mh-minimap {
  position: fixed;
  top: max(6px, env(safe-area-inset-top, 0px));
  right: max(8px, env(safe-area-inset-right, 0px));
}
.mh-map-btn { width: 40px; height: 40px; padding: 0; overflow: hidden; }
.mh-radar-svg { width: 34px; height: 34px; display: block; border-radius: 6px; }
.mh-minimap-body {
  position: absolute;
  top: 44px;
  right: 0;
  width: 118px;
  border-radius: 9px;
  background: rgba(9, 12, 20, 0.84);
  border: 1.5px solid rgba(201, 162, 74, 0.55);
  overflow: hidden;
  box-shadow: 0 4px 12px rgba(0, 0, 0, 0.5);
}
.mh-minimap.mh-map-closed .mh-minimap-body { display: none; }
.mh-minimap-head { display: flex; align-items: center; justify-content: space-between; gap: 4px; padding: 2px 5px; font-size: 9px; font-weight: 600; color: #ffe8ad; white-space: nowrap; background: rgba(20, 25, 38, 0.9); }
.mh-minimap-head span { overflow: hidden; text-overflow: ellipsis; min-width: 0; }
.mh-fullmap-btn { all: unset; cursor: pointer; font-size: 9px; padding: 1px 4px; border-radius: 4px; background: rgba(201, 162, 74, 0.25); border: 1px solid rgba(201, 162, 74, 0.45); color: #fff3c4; flex: 0 0 auto; }
.mh-minimap canvas { display: block; width: 118px; height: 74px; touch-action: none; cursor: crosshair; }
.mh-mini-btn { all: unset; cursor: pointer; }
.mh-quest-tracker {
  position: fixed;
  top: max(52px, calc(env(safe-area-inset-top, 0px) + 52px));
  right: max(8px, env(safe-area-inset-right, 0px));
  width: 152px;
  box-sizing: border-box;
  border-radius: 8px;
  background: rgba(10, 13, 20, 0.78);
  border: 1px solid rgba(201, 162, 74, 0.45);
  padding: 3px 6px;
  display: grid;
  gap: 1px;
  transition: top 0.14s ease;
}
#mobileMiniMap:not(.mh-map-closed) ~ .mh-quest-tracker {
  top: max(154px, calc(env(safe-area-inset-top, 0px) + 154px));
  width: 140px;
}
.mh-quest-head { display: flex; align-items: center; justify-content: space-between; gap: 4px; }
.mh-quest-open { all: unset; cursor: pointer; flex: 1; min-width: 0; display: grid; gap: 1px; text-align: left; }
.mh-quest-title { font-size: 9.5px; font-weight: 700; color: #fde68a; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; line-height: 1.2; }
.mh-quest-detail { font-size: 8.5px; color: #cbd5e1; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; line-height: 1.2; }
.mh-quest-collapse { all: unset; cursor: pointer; font-size: 9px; color: #d4b25c; width: 18px; height: 18px; display: grid; place-items: center; border-radius: 4px; flex: 0 0 auto; }
.mh-quest-tracker.collapsed .mh-quest-detail { display: none; }

/* 4. Bottom left: chat + mute over the joystick, plus compact 2-line chat ticker low beside the joystick */
.mh-left-cluster {
  position: fixed;
  left: max(12px, env(safe-area-inset-left, 0px));
  bottom: max(12px, env(safe-area-inset-bottom, 0px));
  display: grid;
  justify-items: start;
  gap: 6px;
}
.mh-left-top { display: flex; gap: 5px; align-items: center; }
.mh-sound-btn svg { width: 16px; height: 16px; }
.mh-sound-btn.muted { color: #fca5a5; border-color: rgba(248, 113, 113, 0.55); }
.mh-stick {
  position: relative;
  width: 96px;
  height: 96px;
  border-radius: 50%;
  background: radial-gradient(circle, rgba(255, 255, 255, 0.05) 0%, rgba(12, 16, 26, 0.45) 72%);
  border: 1.5px solid rgba(255, 255, 255, 0.2);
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
  border-radius: 50%;
  background: radial-gradient(circle at 35% 30%, #f1cf7a, #7d6028);
  border: 1.5px solid #fff0c2;
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.5);
  pointer-events: none;
}
.mh-stick-mark { position: absolute; font-size: 8px; color: rgba(255, 240, 200, 0.5); pointer-events: none; line-height: 1; }
.mh-stick-mark.up { top: 5px; left: 50%; transform: translateX(-50%); }
.mh-stick-mark.down { bottom: 5px; left: 50%; transform: translateX(-50%); }
.mh-stick-mark.left { left: 6px; top: 50%; transform: translateY(-50%); }
.mh-stick-mark.right { right: 6px; top: 50%; transform: translateY(-50%); }
.mh-chat-ticker {
  all: unset;
  box-sizing: border-box;
  cursor: pointer;
  position: fixed;
  left: max(116px, calc(env(safe-area-inset-left, 0px) + 114px));
  bottom: max(10px, calc(env(safe-area-inset-bottom, 0px) + 4px));
  width: min(176px, 24vw);
  height: 34px;
  padding: 3px 7px;
  border-radius: 7px;
  background: rgba(9, 12, 20, 0.58);
  border: 1px solid rgba(201, 162, 74, 0.28);
  display: grid;
  align-content: center;
  gap: 1px;
  overflow: hidden;
  touch-action: manipulation;
}
.mh-ticker-line { font-size: 9.5px; line-height: 1.25; color: #dfe4f0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; text-shadow: 0 1px 1px #000; }
.mh-ticker-line.system { color: #9de2a8; }
.mh-ticker-line.whisper { color: #f6b2ef; }
.mh-ticker-line.party { color: #8ad2ff; }
.mh-ticker-line.guild { color: #ffd484; }

/* 5. Chat: closed until 💬 or ticker tap; open, a small see-through panel low on the left, clear of the centre */
.mh-chat {
  position: fixed;
  left: max(12px, env(safe-area-inset-left, 0px));
  bottom: max(160px, calc(env(safe-area-inset-bottom, 0px) + 156px));
  width: min(210px, 28vw);
  min-width: 170px;
  max-height: calc(100vh - 134px - env(safe-area-inset-top, 0px) - env(safe-area-inset-bottom, 0px));
  box-sizing: border-box;
  background: rgba(9, 12, 20, 0.45);
  border: 1px solid rgba(255, 255, 255, 0.1);
  border-radius: 8px;
  padding: 4px 16px 4px 6px;
  display: grid;
  gap: 3px;
}
/* On landscape mobile / short viewports, dock the open chat panel beside the joystick and above the ticker so it stays clear of the top-left hero card (HP/MP bars & Safe Zone badge). */
@media (min-width: 520px) and (max-height: 520px) {
  .mh-chat {
    left: max(116px, calc(env(safe-area-inset-left, 0px) + 114px));
    bottom: max(48px, calc(env(safe-area-inset-bottom, 0px) + 44px));
  }
}
.mh-chat-resize {
  position: absolute;
  top: 2px;
  right: 2px;
  width: 14px;
  height: 14px;
  cursor: nesw-resize;
  touch-action: none;
  border-radius: 3px;
  background: linear-gradient(225deg, rgba(255, 232, 173, 0.7) 0 5px, transparent 5px);
}
.mh-chat.mh-collapsed { display: none; }
.mh-chat-tabs { display: flex; gap: 2px; align-items: center; overflow-x: auto; scrollbar-width: none; }
.mh-chat-tab { all: unset; cursor: pointer; flex: 1; text-align: center; font-size: 9.5px; min-height: 28px; padding: 2px 4px; border-radius: 4px; color: #a6aec2; white-space: nowrap; display: inline-flex; align-items: center; justify-content: center; }
.mh-chat-tab.active { background: rgba(201, 162, 74, 0.25); color: #ffe8ad; font-weight: 700; }
.mh-chat-lines { height: 46px; overflow-y: auto; font-size: 10.5px; line-height: 1.3; color: #dfe4f0; touch-action: pan-y; text-shadow: 0 1px 1px #000; }
.mh-chat-line.system { color: #9de2a8; }
.mh-chat-line.error { color: #ff8e80; }
.mh-chat-line.whisper { color: #f6b2ef; }
.mh-chat-line.party { color: #8ad2ff; }
.mh-chat-line.guild { color: #ffd484; }
.mh-chat-line[data-sender] { cursor: context-menu; }
.mh-chat-input-row { display: flex; gap: 4px; }
.mh-chat-input-row input { flex: 1; min-width: 0; font-size: 11px; padding: 3px 6px; border-radius: 5px; border: 1px solid rgba(255, 255, 255, 0.18); background: rgba(16, 20, 32, 0.8); color: #fff; }
.mh-circle-btn {
  all: unset;
  box-sizing: border-box;
  cursor: pointer;
  min-width: 36px;
  height: 36px;
  padding: 0 8px;
  border-radius: 999px;
  background: rgba(25, 31, 46, 0.92);
  border: 1px solid rgba(255, 255, 255, 0.16);
  color: #e9ecf4;
  font-size: 11px;
  font-weight: 600;
  display: inline-flex;
  align-items: center;
  justify-content: center;
}
.mh-macros { display: flex; gap: 3px; align-items: center; overflow-x: auto; scrollbar-width: none; }
.mh-macro-btn { all: unset; cursor: pointer; min-height: 32px; padding: 2px 8px; border-radius: 999px; background: rgba(34, 41, 60, 0.8); font-size: 9.5px; color: #d6dcf0; white-space: nowrap; display: inline-flex; align-items: center; }

/* 6. Exp: a 10-pip ARPG bar along the very bottom */
.mh-exp { position: fixed; left: 0; right: 0; bottom: 0; height: 5px; background: rgba(0, 0, 0, 0.62); overflow: hidden; }
.mh-exp-fill { height: 100%; width: 0%; background: linear-gradient(90deg, #9f7929, #f5cf70); transition: width 0.2s; }
.mh-exp-ticks { position: absolute; inset: 0; display: grid; grid-template-columns: repeat(10, 1fr); pointer-events: none; }
.mh-exp-ticks span { border-right: 1px solid rgba(0, 0, 0, 0.65); }
.mh-exp-ticks span:last-child { border-right: 0; }
.mh-exp-label { display: none; }

/* 7. Bottom right: ARPG attack button with Sword SVG, five skills with live sprite + SVG radial cooldown, and 3D potions Q/W/E + outer arc tools. */
body.hnmo-modern-hud #touchFight, .mh-right-tools {
  position: fixed;
  right: max(8px, env(safe-area-inset-right, 0px)) !important;
  bottom: max(8px, env(safe-area-inset-bottom, 0px)) !important;
  width: 220px;
  height: 220px;
  pointer-events: none;
}
body.hnmo-modern-hud #touchFight { display: block !important; z-index: 25; }
.mh-right-tools { z-index: 25; }
body.hnmo-modern-hud #touchFight button, .mh-right-tools .mh-arc {
  position: absolute;
  pointer-events: auto;
  box-sizing: border-box;
  display: grid;
  place-items: center;
  padding: 0;
  border-radius: 50%;
  background: radial-gradient(circle at 35% 30%, rgba(28, 34, 52, 0.92), rgba(11, 14, 22, 0.94));
  border: 1.5px solid rgba(201, 162, 74, 0.78);
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.55);
  color: #f6e7c1;
  font-weight: 700;
  touch-action: manipulation;
  overflow: visible;
}
body.hnmo-modern-hud #touchFight button:not(.potion):not(.fight) { width: 40px; height: 40px; min-width: 40px; min-height: 40px; font-size: 13px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(1) { right: 128px; bottom: 4px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(2) { right: 120px; bottom: 48px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(3) { right: 92px; bottom: 92px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(4) { right: 48px; bottom: 120px; }
body.hnmo-modern-hud #touchFight button:nth-of-type(5) { right: 4px; bottom: 128px; }
body.hnmo-modern-hud #touchFight button.hnmo-skill-selected { border-color: #ffd666; box-shadow: 0 0 12px rgba(255, 206, 86, 0.75); }
body.hnmo-modern-hud #touchFight button .mh-skill-icon { position: absolute; inset: 3px; border-radius: 50%; pointer-events: none; background-size: cover !important; background-position: center !important; }
body.hnmo-modern-hud #touchFight button .mh-cd-ring { position: absolute; inset: -2px; width: 44px; height: 44px; transform: rotate(-90deg); pointer-events: none; opacity: 0; }
body.hnmo-modern-hud #touchFight button.on-cd .mh-cd-ring { opacity: 1; }
body.hnmo-modern-hud #touchFight button .mh-cd-ring circle { fill: rgba(6, 9, 15, 0.52); stroke: #facc15; stroke-width: 2.5; stroke-dasharray: 106.81; stroke-dashoffset: 106.81; stroke-linecap: round; }
body.hnmo-modern-hud #touchFight button .mh-cd-sec { position: relative; z-index: 2; font-size: 10px; font-weight: 800; color: #fff; text-shadow: 0 1px 2px #000; pointer-events: none; }
body.hnmo-modern-hud #touchFight button .tc-key { position: absolute; bottom: -3px; left: -3px; z-index: 3; min-width: 13px; height: 13px; padding: 0 2px; border-radius: 999px; background: rgba(10, 13, 20, 0.92); border: 1px solid rgba(201, 162, 74, 0.55); color: #f3e4bc; font-size: 8px; line-height: 11px; text-align: center; pointer-events: none; }
body.hnmo-modern-hud #touchFight button.has-sprite .tc-key { opacity: 0.92; }
body.hnmo-modern-hud #touchFight button.potion { width: 36px; height: 36px; min-width: 36px; min-height: 36px; font-size: 11px; border-color: rgba(140, 175, 235, 0.75); }
body.hnmo-modern-hud #touchFight button.potion:nth-of-type(6) { right: 174px; bottom: 10px; }
body.hnmo-modern-hud #touchFight button.potion:nth-of-type(7) { right: 170px; bottom: 58px; }
body.hnmo-modern-hud #touchFight button.potion:nth-of-type(8) { right: 174px; bottom: 100px; display: grid !important; }
body.hnmo-modern-hud #touchFight button.potion:nth-of-type(9) { display: none; }
body.hnmo-modern-hud #touchFight button.potion .mh-potion-canvas { width: 24px; height: 24px; pointer-events: none; z-index: 1; }
body.hnmo-modern-hud #touchFight button.potion .tc-key { top: -3px; left: -3px; bottom: auto; border-color: rgba(140, 175, 235, 0.65); }
body.hnmo-modern-hud #touchFight button.potion[data-count]:not([data-count=""])::after {
  content: attr(data-count);
  position: absolute;
  bottom: -4px;
  right: -5px;
  z-index: 3;
  min-width: 14px;
  padding: 0 3px;
  border-radius: 999px;
  background: #0a0d14;
  border: 1px solid rgba(201, 162, 74, 0.45);
  color: #ffe9a8;
  font-size: 8.5px;
  line-height: 12px;
  text-align: center;
}
.mh-right-tools .mh-arc { width: 36px; height: 36px; min-width: 36px; min-height: 36px; font-size: 13px; }
.mh-right-tools .mh-arc.pick { right: 138px; bottom: 138px; }
.mh-right-tools .mh-arc.target { right: 76px; bottom: 168px; }
.mh-right-tools .mh-arc.page { right: 12px; bottom: 174px; font-size: 11px; }
body.hnmo-modern-hud #touchFight button.fight {
  width: 64px;
  height: 64px;
  min-width: 64px;
  right: 10px;
  bottom: 10px;
  font-size: 10px;
  background: radial-gradient(circle at 35% 30%, rgba(122, 86, 28, 0.92), rgba(40, 26, 8, 0.94) 74%);
  border: 2px solid #f0c96d;
  box-shadow: inset 0 1px 0 rgba(255, 240, 194, 0.3), 0 0 14px rgba(240, 201, 109, 0.35);
  color: #fff2c4;
}
body.hnmo-modern-hud #touchFight button.fight .mh-sword-icon { width: 32px; height: 32px; pointer-events: none; }
body.hnmo-modern-hud #touchFight button.fight .tc-fight-label { position: absolute; bottom: 5px; font-size: 8.5px; font-weight: 800; letter-spacing: 0.4px; color: #fde68a; pointer-events: none; }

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
  overflow-y: auto;
  background: rgba(11, 14, 23, 0.96);
  border: 1px solid #c9a24a;
  border-bottom: 0;
  border-radius: 14px 14px 0 0;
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
  border: 1px solid rgba(201, 162, 74, 0.45);
  background: rgba(25, 31, 46, 0.92);
  color: #ffe8ad;
  border-radius: 8px;
  padding: 6px 8px;
  font: 600 11.5px system-ui, sans-serif;
  cursor: pointer;
  min-height: 36px;
}
.mh-sheet-sub { font-size: 11px; color: #a6aec2; }
.mh-macro-row { display: grid; grid-template-columns: 90px 1fr; gap: 6px; }
.mh-macro-row input { padding: 6px 8px; border-radius: 6px; border: 1px solid #323c54; background: #141926; color: #fff; }
.mh-menu { display: grid; grid-template-columns: 112px 1fr; gap: 8px; border-top: 1px solid rgba(201, 162, 74, 0.3); padding-top: 8px; }
.mh-menu-side { display: grid; gap: 4px; align-content: start; }
.mh-menu-group { all: unset; cursor: pointer; min-height: 36px; box-sizing: border-box; padding: 9px 8px; border-radius: 7px; font-size: 12px; font-weight: 600; color: #c8cfdf; background: rgba(25, 31, 46, 0.7); }
.mh-menu-group.active { background: rgba(201, 162, 74, 0.3); color: #ffe8ad; }
.mh-menu-links { grid-column: 1 / -1; display: flex; justify-content: center; align-items: center; gap: 8px; padding-top: 6px; border-top: 1px solid rgba(201, 162, 74, 0.2); font-size: 12px; }
.mh-menu-links a { color: #d4af37; text-decoration: none; }
.mh-menu-links a:hover, .mh-menu-links a:focus-visible { text-decoration: underline; }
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
  border-radius: 9px;
  background: rgba(25, 31, 46, 0.92);
  border: 1px solid rgba(201, 162, 74, 0.35);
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
body[data-panel-open="true"] #mobileChatTicker,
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

function saveAutoLootFilter(mode: LootFilterMode): void {
  try { localStorage.setItem(LOOT_FILTER_KEY, mode); } catch { /* ignore */ }
}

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
  private chatTickerEl!: HTMLButtonElement;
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
  private questCollapsed = readNumber(QUEST_COLLAPSED_KEY, 0) === 1;

  constructor(private readonly actions: MobileHudActions) {
    const style = document.createElement('style');
    style.id = 'mobileHudStyles';
    style.textContent = CSS;
    document.head.append(style);

    this.root = document.createElement('div');
    this.root.id = 'mobileHud';
    this.root.hidden = true;

    this.sheet = document.createElement('div');
    this.sheet.id = 'mobileHudSheet';
    this.closeSheet();

    this.buildDom();
    document.body.append(this.root, this.sheet);
    this.applyScale();
    this.applySkillPage();
    // The battery's level for the status line, where the browser tells it.
    const nav = navigator as Navigator & { getBattery?: () => Promise<{ level: number; addEventListener(t: string, f: () => void): void }> };
    nav.getBattery?.().then((battery) => {
      const read = () => { this.batteryLevel = battery.level; };
      read();
      battery.addEventListener('levelchange', read);
    }).catch(() => undefined);

    this.actions.chat.onChange(() => this.renderChat());
    // The key bar's ⋯ (touchControls) opens the menu sheet while this HUD shows; a key in its list closes it.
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
    document.documentElement.style.setProperty('--mh-scale', String(scale));
  }

  /** The next size: S, M, L, S, … (remembered). */
  cycleScale(): void {
    const at = HUD_SCALES.indexOf(this.scale as typeof HUD_SCALES[number]);
    this.scale = HUD_SCALES[(at + 1) % HUD_SCALES.length];
    writeValue(HUD_SCALE_KEY, String(this.scale));
    this.applyScale();
  }

  private sizeName(): string {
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
    this.mapToggleEl.classList.toggle('on', this.mapOpen);
    this.mapToggleEl.setAttribute('aria-expanded', String(this.mapOpen));
  }

  private applyMutedState(muted: boolean): void {
    this.soundBtnEl.classList.toggle('muted', muted);
    this.soundBtnEl.innerHTML = muted ? SOUND_OFF_SVG : SOUND_ON_SVG;
    const label = labels().soundMute;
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
      if (!b.querySelector('.mh-cd-ring')) {
        const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        svg.setAttribute('class', 'mh-cd-ring');
        svg.setAttribute('viewBox', '0 0 40 40');
        const circle = document.createElementNS('http://www.w3.org/2000/svg', 'circle');
        circle.setAttribute('cx', '20');
        circle.setAttribute('cy', '20');
        circle.setAttribute('r', '17');
        svg.append(circle);
        b.append(svg);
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
      canvas.width = 24;
      canvas.height = 24;
      b.prepend(canvas);
    }
    const fightBtn = btns[9];
    if (fightBtn && !fightBtn.querySelector('.mh-sword-icon')) {
      fightBtn.insertAdjacentHTML('afterbegin', SWORD_ICON_SVG);
    }
  }

  openGuideFromMenu(): void {
    this.closeSheet();
    this.actions.openGuide();
  }

  /** Back to the character list, after asking. */
  switchCharacter(): void {
    if (!window.confirm(labels().switchConfirm)) return;
    this.closeSheet();
    if (this.actions.switchCharacter) this.actions.switchCharacter();
    else location.reload();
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
    blockBtn.textContent = `🚫 ${blocked ? l.unblock : l.block}`;
    blockBtn.addEventListener('click', () => { (this.actions.setBlocked ?? chatSetBlocked)(name, !blocked); this.closeSheet(); this.renderChat(); });
    const reportBtn = document.createElement('button');
    reportBtn.type = 'button'; reportBtn.className = 'mh-sheet-btn'; reportBtn.id = 'mobileChatReport';
    reportBtn.textContent = `⚑ ${l.report}`;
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
    const powerBtn = round('mobilePowerSave', '⚡', 'mh-power', () => {
      const on = this.actions.toggleBatterySaver();
      powerBtn.classList.toggle('on', on);
    });
    this.statusEl.append(powerBtn, statusText);
    const more = document.createElement('div');
    more.className = 'mh-hero-more';
    more.append(this.telemetryEl, this.statusEl);
    meta.append(top, barsEl, badges, more);
    heroCard.append(this.avatarEl, meta);
    heroCard.addEventListener('click', (e) => {
      if ((e.target as HTMLElement).closest('button')) return;
      heroCard.classList.toggle('mh-expanded');
    });

    this.buffsEl = document.createElement('div');
    this.buffsEl.id = 'mobileBuffRow';
    this.buffsEl.className = 'mh-buffs';

    // 2. Top right: one small row. In the game the key bar (#touchBar) adds the bag, item names and its ⋯
    // menu next to it (touchControls); here: auto play on / off, the menu (☰) and the radar mini map.
    const topRight = document.createElement('div');
    topRight.id = 'mobileTopRight';
    topRight.className = 'mh-topright mh-interactive';
    stop(topRight);
    this.autoToggleEl = round('mobileAutoToggle', '', 'mh-top-btn mh-auto-toggle', () => this.actions.toggleAutoPlay());
    this.autoToggleEl.innerHTML = AUTO_BOLT_SVG;
    this.autoTextEl = document.createElement('span');
    this.autoToggleEl.append(this.autoTextEl);
    const menuBtn = round('mobileMenuBtn', '☰', 'mh-top-btn', () => this.toggleMenu());
    menuBtn.setAttribute('aria-label', 'Menu');
    topRight.append(this.autoToggleEl, menuBtn);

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
    this.targetIconEl.innerHTML = TARGET_SKULL_SVG;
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

    // 3. The radar mini map: a square radar button; open, a compact card under the top row (remembered).
    const mapCard = document.createElement('div');
    mapCard.id = 'mobileMiniMap';
    mapCard.className = 'mh-minimap mh-interactive';
    stop(mapCard);
    this.mapToggleEl = round('mobileMiniMapToggle', '', 'mh-top-btn mh-map-btn', () => {
      this.mapOpen = !this.mapOpen;
      writeValue(MAP_OPEN_KEY, this.mapOpen ? '1' : '0');
      this.applyMapOpen();
    });
    this.mapToggleEl.innerHTML = RADAR_ICON_SVG;
    const mapBody = document.createElement('div');
    mapBody.className = 'mh-minimap-body';
    const mapHead = document.createElement('div');
    mapHead.className = 'mh-minimap-head';
    this.mapTitleEl = document.createElement('span');
    this.mapTitleEl.textContent = '-';
    this.fullMapBtnEl = round('mobileFullMapBtn', '⛶', 'mh-fullmap-btn', () => this.actions.openFullMap());
    mapHead.append(this.mapTitleEl, this.fullMapBtnEl);
    this.mapCanvas = document.createElement('canvas');
    this.mapCanvas.id = 'mobileMiniMapCanvas';
    this.mapCanvas.width = 118;
    this.mapCanvas.height = 74;
    this.wireMiniMapGestures();
    this.hidePlayersBtn = document.createElement('button');
    this.hidePlayersBtn.type = 'button';
    this.hidePlayersBtn.id = 'mobileHidePlayersBtn';
    mapBody.append(mapHead, this.mapCanvas);
    mapCard.append(this.mapToggleEl, mapBody);
    this.mapCardEl = mapCard;

    // Collapsible 2-line Quest Tracker under top-right / minimap
    this.questTrackerEl = document.createElement('div');
    this.questTrackerEl.id = 'mobileQuestTracker';
    this.questTrackerEl.className = `mh-quest-tracker mh-interactive${this.questCollapsed ? ' collapsed' : ''}`;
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
    this.questCollapseBtn = round('mobileQuestCollapse', this.questCollapsed ? '▸' : '▾', 'mh-quest-collapse', () => {
      this.questCollapsed = !this.questCollapsed;
      writeValue(QUEST_COLLAPSED_KEY, this.questCollapsed ? '1' : '0');
      this.questTrackerEl.classList.toggle('collapsed', this.questCollapsed);
      this.questCollapseBtn.textContent = this.questCollapsed ? '▸' : '▾';
    });
    questHead.append(questOpen, this.questCollapseBtn);
    this.questTrackerEl.append(questHead);

    // 4. Bottom left: chat + mute over the joystick, plus compact 2-line chat ticker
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
    for (const [dir, mark] of [['up', '▲'], ['down', '▼'], ['left', '◀'], ['right', '▶']] as const) {
      const arrow = document.createElement('span');
      arrow.className = `mh-stick-mark ${dir}`;
      arrow.textContent = mark;
      this.stickEl.append(arrow);
    }
    this.stickEl.append(this.knobEl);
    this.wireThumbstick();
    this.chatToggleEl = round('mobileChatToggle', '💬', 'mh-round-btn mh-chat-bubble', () => {
      const closed = this.chatCardEl.classList.toggle('mh-collapsed');
      this.chatToggleEl.classList.toggle('on', !closed);
    });
    this.soundBtnEl = round('mobileSoundQuick', '', 'mh-round-btn mh-sound-btn', () => {
      const muted = this.actions.toggleSound ? this.actions.toggleSound() : !(this.latest?.muted ?? false);
      this.applyMutedState(muted);
    });
    this.applyMutedState(this.actions.isMuted?.() ?? false);
    leftTop.append(this.chatToggleEl, this.soundBtnEl);
    leftCluster.append(leftTop, this.stickEl);

    this.chatTickerEl = round('mobileChatTicker', '', 'mh-chat-ticker mh-interactive', () => {
      const closed = this.chatCardEl.classList.toggle('mh-collapsed');
      this.chatToggleEl.classList.toggle('on', !closed);
    });

    // 5. Chat: closed until 💬; open, a small see-through panel low on the left (the macros inside it).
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
    this.chatInputEl.maxLength = 60;
    const sendBtn = this.btn((l) => l.send, () => this.submitChat(), 'mh-circle-btn');
    sendBtn.type = 'submit';
    inputRow.addEventListener('submit', (e) => { e.preventDefault(); this.submitChat(); });
    inputRow.append(this.chatInputEl, sendBtn);
    this.macroBarEl = document.createElement('div');
    this.macroBarEl.id = 'mobileMacroBar';
    this.macroBarEl.className = 'mh-macros';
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
    chatCard.append(resizeCorner, this.chatTabsWrap, this.chatLinesEl, inputRow, this.macroBarEl);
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
    this.targetPill.innerHTML = TARGET_ICON_SVG;
    const pickBtn = round('mobilePickBtn', '', 'mh-round-btn mh-arc pick', () => { this.actions.pickNearest(); });
    pickBtn.innerHTML = PICK_ICON_SVG;
    rightTools.append(this.skillPageEl, this.targetPill, pickBtn);

    this.root.append(heroCard, this.buffsEl, topRight, this.targetBarEl, mapCard, this.questTrackerEl, leftCluster, this.chatTickerEl, chatCard, expWrap, rightTools);
    this.enhanceTouchFight();
    this.applyMapOpen();
    this.refreshLabels();
    this.renderChat();
  }

  /** The target lock button: its title says the locked monster ("" = none). */
  private showTargetLock(name: string | null | undefined): void {
    const l = labels();
    this.targetPill.title = name ? `🎯 ${name}` : `🎯 ${l.targetNone}`;
    this.targetPill.dataset.target = name ?? '';
    this.targetPill.classList.toggle('on', Boolean(name));
  }

  /** ☰ (and the key bar's ⋯ in the game): the menu sheet opens or closes. */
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
    this.chatInputEl.placeholder = l.chatPlaceholder;
    if (!this.latest?.targetName) this.showTargetLock(null);
    if (!this.latest) this.autoTextEl.textContent = `${l.autoShort} ${l.off}`;
    this.mapToggleEl.title = this.mapOpen ? '▲' : '▼';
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
    editBtn.textContent = '✎';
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
    this.chatTickerEl.replaceChildren();
    const recent = lines.slice(-2);
    for (const msg of recent) {
      const tl = document.createElement('div');
      tl.className = `mh-ticker-line ${msg.kind as ChatKind}`;
      tl.textContent = `${msg.id ? `${msg.id}: ` : ''}${msg.text}${msg.count > 1 ? ` (x${msg.count})` : ''}`;
      this.chatTickerEl.append(tl);
    }
    this.chatTickerEl.hidden = recent.length === 0;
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
    // Floating joystick: appears wherever the thumb touches the left half of the screen.
    window.addEventListener('pointerdown', (e) => {
      if (!this.active || e.pointerType !== 'touch' || activeId !== null) return;
      if (e.clientX >= window.innerWidth * 0.5 || e.clientY < 74) return;
      const target = e.target as HTMLElement | null;
      if (target?.closest('.mh-interactive, #panel, button, input, select, textarea, a, .rml-window')) return;
      floating = true;
      activeId = e.pointerId;
      const left = Math.max(8, Math.min(window.innerWidth * 0.5 - 104, e.clientX - 48));
      const top = Math.max(74, Math.min(window.innerHeight - 104, e.clientY - 48));
      this.stickEl.style.position = 'fixed';
      this.stickEl.style.left = `${left}px`;
      this.stickEl.style.top = `${top}px`;
      this.stickEl.style.zIndex = '25';
      updateStick(e.clientX, e.clientY);
    });
    window.addEventListener('pointermove', (e) => {
      if (activeId === e.pointerId) updateStick(e.clientX, e.clientY);
    });
    window.addEventListener('pointerup', (e) => release(e.pointerId));
    window.addEventListener('pointercancel', (e) => release(e.pointerId));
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
      this.loadedMarkerMap = snap.mapNumber;
      void loadMiniMapData(snap.mapNumber).then((d) => { if (d) this.mapMarkers = d.markers; }).catch(() => undefined);
    }
    const ctx = this.mapCanvas.getContext('2d');
    if (!ctx) return;
    const w = this.mapCanvas.width, h = this.mapCanvas.height;
    ctx.clearRect(0, 0, w, h);
    ctx.fillStyle = '#0c111c';
    ctx.fillRect(0, 0, w, h);

    // Subtle radar grid
    ctx.strokeStyle = 'rgba(201, 162, 74, 0.12)';
    ctx.lineWidth = 1;
    for (let x = 16; x < w; x += 24) { ctx.beginPath(); ctx.moveTo(x, 0); ctx.lineTo(x, h); ctx.stroke(); }
    for (let y = 16; y < h; y += 24) { ctx.beginPath(); ctx.moveTo(0, y); ctx.lineTo(w, y); ctx.stroke(); }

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

    for (const marker of this.mapMarkers) {
      if (marker.kind !== 1 && marker.kind !== 2) continue;
      const p = project(marker.location[0], marker.location[1]);
      if (p.x < 0 || p.x > w || p.y < 0 || p.y > h) continue;
      ctx.fillStyle = marker.kind === 2 ? '#58a6ff' : '#63d488';
      ctx.beginPath();
      ctx.arc(p.x, p.y, marker.kind === 2 ? 3 : 2, 0, Math.PI * 2);
      ctx.fill();
    }

    for (const mate of snap.partyDots) {
      const p = project(mate.cell.x, mate.cell.y);
      ctx.fillStyle = '#4be3ff';
      ctx.beginPath();
      ctx.arc(p.x, p.y, 3.2, 0, Math.PI * 2);
      ctx.fill();
    }

    if (this.walkPing && Date.now() < this.walkPing.until) {
      const p = project(this.walkPing.x, this.walkPing.y);
      ctx.strokeStyle = '#ffd666';
      ctx.beginPath();
      ctx.arc(p.x, p.y, 5, 0, Math.PI * 2);
      ctx.stroke();
    }

    // Hero centered arrow
    ctx.fillStyle = '#ffd666';
    ctx.beginPath();
    ctx.moveTo(w / 2, h / 2 - 5);
    ctx.lineTo(w / 2 + 4, h / 2 + 4);
    ctx.lineTo(w / 2 - 4, h / 2 + 4);
    ctx.closePath();
    ctx.fill();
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
        saveAutoLootFilter(next);
        this.actions.setLootFilter?.(next);
        lootBtn.textContent = `${l.lootFilter}: ${l.lootNames[next]}`;
      }, 'mobileQolLootFilter');
    }
    addAction(l.groups.settings, () => { this.closeSheet(); pressKey('o'); }, 'mobileQolSettings');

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
        const b = document.createElement('button');
        b.type = 'button';
        b.className = 'mh-menu-item';
        if (entry.key) b.dataset.key = entry.key;
        if (entry.event) b.dataset.menuEvent = entry.event;
        const icon = document.createElement('span');
        icon.className = 'mh-menu-icon';
        if (entry.svg) icon.innerHTML = entry.svg;
        else icon.textContent = entry.icon;
        const name = document.createElement('span');
        name.textContent = vi ? entry.vi : entry.en;
        b.append(icon, name);
        b.addEventListener('click', () => {
          if (entry.run) { entry.run(this); return; }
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
    const crest = CLASS_CREST_SVGS[snap.classIndex];
    if (this.avatarEl.dataset.crestIdx !== String(snap.classIndex)) {
      this.avatarEl.dataset.crestIdx = String(snap.classIndex);
      if (crest) this.avatarEl.innerHTML = crest;
      else this.avatarEl.textContent = badge;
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
      chip.innerHTML = buffIconSvg(b.label);
      const txt = document.createElement('span');
      txt.textContent = b.secondsLeft > 0 ? `${b.label} ${Math.ceil(b.secondsLeft)}s` : b.label;
      chip.append(txt);
      this.buffsEl.append(chip);
    }

    this.mapTitleEl.textContent = `${snap.mapName} ${snap.cell.x},${snap.cell.y}`;
    this.hidePlayersBtn.classList.toggle('on', snap.hideOtherPlayers);
    this.autoToggleEl.classList.toggle('on', snap.autoPlayActive);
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
        const ico = b.querySelector<HTMLSpanElement>('.mh-skill-icon');
        const sig = `${info.skillId ?? 0}:${info.usable ? 1 : 0}`;
        if (ico && b.dataset.mhSkillSig !== sig) {
          b.dataset.mhSkillSig = sig;
          const sprite = info.skillId ? skillIconSprite(info.skillId, info.usable) : '';
          b.classList.toggle('has-sprite', Boolean(sprite));
          if (sprite) {
            void decoratorBackground(`image(${sprite})`).then((css) => {
              if (b.dataset.mhSkillSig === sig) ico.style.background = css.replace(/^background:\s*/, '').replace(/;\s*$/, '');
            }).catch(() => undefined);
          } else {
            ico.style.background = '';
          }
        }
        const circle = b.querySelector<SVGCircleElement>('.mh-cd-ring circle');
        if (circle) {
          circle.style.strokeDashoffset = (106.81 * (1 - Math.max(0, Math.min(1, info.cooldown)))).toFixed(1);
        }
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
        b.dataset.count = count > 0 ? String(count) : '+';
        const item = snap.potionItems?.[p] ?? null;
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

    this.drawMiniMap();
  }
}
