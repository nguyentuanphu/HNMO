// The keys of the game's windows, the same in the web game and on the desktop: client/src/source/UI/Hnmo/HnmoShortcuts.h
// holds the same table, and tests/window-keys.test.mjs compares the two. Titles, help and the guide take the key from here.

export interface WindowKey {
  /** The window, as in the desktop's list of windows (HnmoWindowList.cpp). */
  name: string;
  /** 'H', 'Shift+T', 'Alt+G' or 'Ctrl+P'. */
  key: string;
  en: string;
  vi: string;
  /** Classic 0.97d has it. */
  classic: boolean;
  /** Only a Season 9 server has it. */
  season9?: boolean;
  /** The key belongs to the bag (extension, repair) while the bag is open. */
  bagClosed?: boolean;
  /** Only one of the two clients has this window. */
  only?: 'web' | 'desktop';
}

// Sorted as the help shows them: single keys, Shift, Alt, Ctrl.
export const WINDOW_KEYS: readonly WindowKey[] = [
  { name: 'missions', key: 'J', en: 'Missions', vi: 'Nhiệm vụ ngày', classic: true },
  { name: 'timetable', key: 'H', en: 'Events', vi: 'Sự kiện', classic: true },
  { name: 'worldBosses', key: 'N', en: 'World bosses', vi: 'Boss thế giới', classic: true },
  { name: 'onboarding', key: 'Y', en: 'New-player guide', vi: 'Hướng dẫn tân thủ', classic: true },
  { name: 'settings', key: 'O', en: 'Settings', vi: 'Cài đặt', classic: true },
  { name: 'community', key: 'K', en: 'Community', vi: 'Cộng đồng', classic: true, bagClosed: true },
  { name: 'luckyNumber', key: 'L', en: 'Lucky number', vi: 'Số may mắn', classic: true, bagClosed: true },
  { name: 'chatCommands', key: 'Shift+J', en: 'Chat commands', vi: 'Lệnh chat', classic: true },
  { name: 'market', key: 'Shift+T', en: 'Market', vi: 'Chợ', classic: false },
  { name: 'escrow', key: 'Shift+C', en: 'Safe trades', vi: 'Giao dịch bảo đảm', classic: false },
  { name: 'jewelBank', key: 'Shift+B', en: 'Jewel bank', vi: 'Ngân hàng ngọc', classic: false },
  { name: 'seasonPlan', key: 'Shift+V', en: 'Season plan', vi: 'Lộ trình mùa', classic: false },
  { name: 'topRaces', key: 'Shift+D', en: 'Top races', vi: 'Đua top', classic: true },
  { name: 'leftovers', key: 'Shift+O', en: 'Leftovers', vi: 'Đổi đồ dư', classic: false },
  { name: 'rankings', key: 'Shift+H', en: 'Rankings', vi: 'Bảng xếp hạng', classic: true },
  { name: 'giftCodes', key: 'Shift+X', en: 'Gift code', vi: 'Mã quà', classic: true },
  { name: 'guildLevels', key: 'Shift+G', en: 'Guild level', vi: 'Cấp bang hội', classic: true },
  { name: 'partyOptions', key: 'Shift+P', en: 'Quick party', vi: 'Tổ đội nhanh', classic: true },
  { name: 'mountChain', key: 'Shift+U', en: 'Mount chain', vi: 'Bộ sưu tập thú cưỡi', classic: false },
  { name: 'marriage', key: 'Shift+M', en: 'Marriage', vi: 'Kết hôn', classic: false },
  { name: 'addStats', key: 'Shift+A', en: 'Add stats', vi: 'Cộng điểm', classic: true },
  { name: 'news', key: 'Shift+N', en: 'News', vi: 'Tin tức', classic: true },
  { name: 'giftBox', key: 'Alt+G', en: 'Mailbox', vi: 'Hộp thư', classic: true },
  { name: 'vip', key: 'Alt+U', en: 'VIP', vi: 'VIP', classic: false },
  { name: 'arena', key: 'Alt+A', en: 'Arena', vi: 'Đấu trường', classic: true },
  { name: 'bugReport', key: 'Alt+B', en: 'Report a bug', vi: 'Báo lỗi', classic: true },
  { name: 'topUpMilestones', key: 'Alt+T', en: 'Top-up milestones', vi: 'Thưởng mốc nạp', classic: true },
  { name: 'muun', key: 'Alt+N', en: 'Muun', vi: 'Muun', classic: false, season9: true },
  { name: 'gremoryCase', key: 'Alt+K', en: 'Gremory Case', vi: 'Kho Thưởng Gremory', classic: false, season9: true },
  { name: 'matching', key: 'Alt+L', en: 'Party and guild matching', vi: 'Tìm tổ đội và bang hội', classic: false, season9: true },
  { name: 'storeSearch', key: 'Alt+S', en: 'Store search', vi: 'Tìm cửa hàng', classic: false, season9: true },
  { name: 'eventInventory', key: 'Alt+E', en: 'Event bag', vi: 'Túi sự kiện', classic: false, season9: true },
  { name: 'pentagram', key: 'Ctrl+P', en: 'Pentagram', vi: 'Pentagram', classic: false, season9: true },
];

/** The web game's keys before 1.0.9: pressing one names the new key. Shift+R, once the rankings, drinks R's potion. */
export const OLD_WINDOW_KEYS: Readonly<Record<string, string>> = {
  F6: 'market', 'Shift+F6': 'escrow', F7: 'jewelBank', F8: 'seasonPlan', F9: 'topRaces', F10: 'leftovers',
};

type KeyPress = Pick<KeyboardEvent, 'key' | 'code' | 'altKey' | 'ctrlKey' | 'metaKey' | 'shiftKey'>;

const byName = new Map(WINDOW_KEYS.map((entry) => [entry.name, entry]));

/** Returns true during IME composition (e.g. macOS Vietnamese Telex/VNI or CJK input) so Enter/Escape do not submit early. */
export function isImeComposing(event: Partial<Pick<KeyboardEvent, 'isComposing' | 'keyCode'>>): boolean {
  return event.isComposing === true || event.keyCode === 229;
}

/** The letter of a key press; a Mac's Option writes another sign ("∫" for B, "Ω" for Z), so there the key's place counts. */
export function letterOf(event: KeyPress): string {
  if (/^[a-z]$/i.test(event.key)) return event.key.toUpperCase();
  const place = event.altKey ? /^Key([A-Z])$/.exec(event.code ?? '') : null;
  return place ? place[1] : event.key;
}

/** The press as the lists write it; undefined with the Cmd key or with two modifiers (AltGr is Ctrl and Alt). */
function pressed(event: KeyPress): string | undefined {
  if (event.metaKey || Number(event.altKey) + Number(event.ctrlKey) + Number(event.shiftKey) > 1) return undefined;
  return `${event.ctrlKey ? 'Ctrl+' : event.altKey ? 'Alt+' : event.shiftKey ? 'Shift+' : ''}${letterOf(event)}`;
}

/** Whether the player writes in a field, also one inside a window of the game (its own shadow root). */
export function isTyping(event: Event): boolean {
  const target = event.composedPath()[0] ?? event.target;
  return target instanceof Element && target.closest('input, textarea, select, [contenteditable]:not([contenteditable="false"])') !== null;
}

/** A letter alone: the same letter with Shift, Alt or Ctrl belongs to another window. */
export function isPlainKey(event: KeyPress, letter: string): boolean {
  return !event.altKey && !event.ctrlKey && !event.metaKey && !event.shiftKey && event.key.toUpperCase() === letter;
}

export interface WindowKeyPress { entry: WindowKey; old: boolean }

/** The window a key press asks for in the web game. */
export function windowForKey(event: KeyPress): WindowKeyPress | undefined {
  const press = pressed(event);
  if (press === undefined) return undefined;
  const entry = WINDOW_KEYS.find(({ key, only }) => key === press && only !== 'desktop');
  if (entry) return { entry, old: false };
  const old = byName.get(Object.hasOwn(OLD_WINDOW_KEYS, press) ? OLD_WINDOW_KEYS[press] : '');
  return old && { entry: old, old: true };
}

export interface WindowKeyOptions {
  /** Opens or closes each window; one which is missing listens to its key itself. */
  toggle: Record<string, () => void>;
  /** Whether this season and this host offer the window. */
  offered: (entry: WindowKey) => boolean;
  bagOpen: () => boolean;
  message: (text: string) => void;
  vietnamese: () => boolean;
}

/** Listens to the keys of all windows. */
export function installWindowKeys(options: WindowKeyOptions): void {
  window.addEventListener('keydown', (event) => {
    if (event.defaultPrevented || isImeComposing(event) || isTyping(event)) return;
    const found = windowForKey(event);
    if (!found || !options.toggle[found.entry.name] || !options.offered(found.entry) || (found.entry.bagClosed && options.bagOpen())) return;
    event.preventDefault();
    if (event.repeat) return;
    const { entry, old } = found;
    if (old) options.message(options.vietnamese() ? `${entry.vi}: bấm ${entry.key}` : `${entry.en}: press ${entry.key}`);
    else options.toggle[entry.name]();
  });
}
