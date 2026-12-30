// Gameplay keybinding validation, conflict detection, reserved-browser protection,
// EN/VI labels, and safe persistence (zero dependencies, strict TypeScript).

export const KEYBINDINGS_STORAGE_KEY = 'hnmo.keybindings.v1';

export type KeybindingAction =
  | 'inventory'
  | 'character'
  | 'move'
  | 'party'
  | 'trade'
  | 'autoPlay'
  | 'cameraLock'
  | 'settings'
  | 'help'
  | 'toggleHud'
  | 'closeWindow'
  | 'slot1'
  | 'slot2'
  | 'slot3'
  | 'slot4'
  | 'slot5'
  | 'potionHp'
  | 'potionMp'
  | 'potionSd'
  | 'potionAg';

export interface KeybindingStorage {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

export const DEFAULT_KEYBINDINGS: Readonly<Record<KeybindingAction, string>> = {
  inventory: 'I',
  character: 'C',
  move: 'M',
  party: 'P',
  trade: 'T',
  autoPlay: 'Z',
  cameraLock: 'Y',
  settings: 'O',
  help: 'F1',
  toggleHud: 'Alt+B',
  closeWindow: 'Escape',
  slot1: '1',
  slot2: '2',
  slot3: '3',
  slot4: '4',
  slot5: '5',
  potionHp: 'Q',
  potionMp: 'W',
  potionSd: 'E',
  potionAg: 'R',
};

export const ACTION_LABELS: Readonly<Record<KeybindingAction, Readonly<{ en: string; vi: string }>>> = {
  inventory: { en: 'Inventory', vi: 'Túi đồ' },
  character: { en: 'Character', vi: 'Nhân vật' },
  move: { en: 'Warp / Move', vi: 'Di chuyển' },
  party: { en: 'Party', vi: 'Tổ đội' },
  trade: { en: 'Trade', vi: 'Giao dịch' },
  autoPlay: { en: 'Auto Play', vi: 'Tự động đánh' },
  cameraLock: { en: 'Lock camera', vi: 'Khóa góc nhìn' },
  settings: { en: 'Settings', vi: 'Cài đặt' },
  help: { en: 'Help', vi: 'Hướng dẫn' },
  toggleHud: { en: 'Toggle HUD', vi: 'Ẩn/hiện HUD' },
  closeWindow: { en: 'Close window', vi: 'Đóng cửa sổ' },
  slot1: { en: 'Skill slot 1', vi: 'Ô kỹ năng 1' },
  slot2: { en: 'Skill slot 2', vi: 'Ô kỹ năng 2' },
  slot3: { en: 'Skill slot 3', vi: 'Ô kỹ năng 3' },
  slot4: { en: 'Skill slot 4', vi: 'Ô kỹ năng 4' },
  slot5: { en: 'Skill slot 5', vi: 'Ô kỹ năng 5' },
  potionHp: { en: 'HP Potion', vi: 'Bình máu (HP)' },
  potionMp: { en: 'MP Potion', vi: 'Bình năng lượng (MP)' },
  potionSd: { en: 'SD Potion', vi: 'Bình giáp (SD)' },
  potionAg: { en: 'AG Potion', vi: 'Bình nội lực (AG)' },
};

const RESERVED_BROWSER_CHORDS = new Set([
  'Ctrl+T',
  'Ctrl+W',
  'Ctrl+N',
  'Ctrl+R',
  'Ctrl+L',
  'Ctrl+Shift+I',
  'Cmd+Q',
  'Cmd+W',
  'Cmd+R',
  'Cmd+T',
  'F5',
  'F11',
  'F12',
]);

export type KeybindingUpdateResult =
  | { ok: true; chord: string }
  | { ok: false; reason: 'empty-chord' | 'reserved-browser' | 'duplicate-binding'; conflictAction?: KeybindingAction };

export function normalizeChord(raw: string): string {
  const parts = raw
    .split('+')
    .map((p) => p.trim())
    .filter((p) => p.length > 0);
  if (parts.length === 0) return '';

  const modifiers: string[] = [];
  let key = '';
  for (const part of parts) {
    const lower = part.toLowerCase();
    if (lower === 'ctrl' || lower === 'control') {
      if (!modifiers.includes('Ctrl')) modifiers.push('Ctrl');
    } else if (lower === 'alt' || lower === 'option') {
      if (!modifiers.includes('Alt')) modifiers.push('Alt');
    } else if (lower === 'shift') {
      if (!modifiers.includes('Shift')) modifiers.push('Shift');
    } else if (lower === 'cmd' || lower === 'meta') {
      if (!modifiers.includes('Cmd')) modifiers.push('Cmd');
    } else if (lower === 'esc' || lower === 'escape') {
      key = 'Escape';
    } else if (/^f\d{1,2}$/i.test(part)) {
      key = part.toUpperCase();
    } else {
      key = part.length === 1 ? part.toUpperCase() : part[0].toUpperCase() + part.slice(1);
    }
  }
  return key.length === 0 ? '' : [...modifiers, key].join('+');
}

export function isReservedBrowserChord(chord: string): boolean {
  return RESERVED_BROWSER_CHORDS.has(normalizeChord(chord));
}

export class KeybindingManager {
  private readonly storage: KeybindingStorage | undefined;
  private bindings: Record<KeybindingAction, string>;

  constructor(storage?: KeybindingStorage) {
    this.storage = storage;
    this.bindings = this.load();
  }

  getBindings(): Readonly<Record<KeybindingAction, string>> {
    return { ...this.bindings };
  }

  getLabel(action: KeybindingAction, lang: 'en' | 'vi'): string {
    return ACTION_LABELS[action][lang];
  }

  assign(action: KeybindingAction, rawChord: string): KeybindingUpdateResult {
    const chord = normalizeChord(rawChord);
    if (!chord) return { ok: false, reason: 'empty-chord' };
    if (isReservedBrowserChord(chord)) return { ok: false, reason: 'reserved-browser' };

    for (const [otherAction, boundChord] of Object.entries(this.bindings) as Array<[KeybindingAction, string]>) {
      if (otherAction !== action && boundChord === chord) {
        return { ok: false, reason: 'duplicate-binding', conflictAction: otherAction };
      }
    }

    this.bindings = { ...this.bindings, [action]: chord };
    this.save();
    return { ok: true, chord };
  }

  resetToDefaults(): Record<KeybindingAction, string> {
    this.bindings = { ...DEFAULT_KEYBINDINGS };
    this.save();
    return { ...this.bindings };
  }

  private load(): Record<KeybindingAction, string> {
    const result: Record<KeybindingAction, string> = { ...DEFAULT_KEYBINDINGS };
    if (!this.storage) return result;
    try {
      const raw = this.storage.getItem(KEYBINDINGS_STORAGE_KEY);
      if (!raw) return result;
      const parsed = JSON.parse(raw) as Record<string, unknown>;
      const used = new Set<string>();
      for (const action of Object.keys(DEFAULT_KEYBINDINGS) as KeybindingAction[]) {
        const candidate = typeof parsed[action] === 'string' ? normalizeChord(parsed[action]) : '';
        if (candidate && !isReservedBrowserChord(candidate) && !used.has(candidate)) {
          result[action] = candidate;
        }
        used.add(result[action]);
      }
      return result;
    } catch {
      return result;
    }
  }

  private save(): void {
    if (!this.storage) return;
    try {
      this.storage.setItem(KEYBINDINGS_STORAGE_KEY, JSON.stringify(this.bindings));
    } catch {
      // Ignore quota / private browsing errors.
    }
  }
}
