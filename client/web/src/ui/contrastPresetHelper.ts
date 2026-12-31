// High-contrast accessibility preset palettes, WCAG 2.1 contrast-ratio validation,
// EN/VI labels, and safe storage persistence (zero dependencies, strict TypeScript).

export type ContrastPresetId = 'default' | 'high-contrast';

export const CONTRAST_PRESET_STORAGE_KEY = 'hnmo.contrast.preset.v1';
export const WCAG_AA_NORMAL_TEXT = 4.5;
export const WCAG_AA_LARGE_OR_UI = 3.0;

export interface ContrastPalette {
  id: ContrastPresetId;
  surface: string;
  text: string;
  muted: string;
  accent: string;
  accentText: string;
  danger: string;
  border: string;
}

export interface PresetStorageLike {
  getItem(key: string): string | null;
  setItem(key: string, value: string): void;
}

export const CONTRAST_PALETTES: Readonly<Record<ContrastPresetId, Readonly<ContrastPalette>>> = {
  default: {
    id: 'default',
    surface: '#0a0c14',
    text: '#e6e8ef',
    muted: '#9aa0b2',
    accent: '#c9a24a',
    accentText: '#0a0c14',
    danger: '#ef7a6c',
    border: '#5e657a',
  },
  'high-contrast': {
    id: 'high-contrast',
    surface: '#000000',
    text: '#ffffff',
    muted: '#e0e4f0',
    accent: '#ffd84d',
    accentText: '#000000',
    danger: '#ff8a80',
    border: '#b8c0d4',
  },
};

export const CONTRAST_PRESET_LABELS = {
  en: {
    default: 'Default',
    'high-contrast': 'High contrast',
  },
  vi: {
    default: 'Mặc định',
    'high-contrast': 'Tương phản cao',
  },
} as const;

function parseHexRgb(hex: string): [number, number, number] {
  const clean = hex.trim().replace(/^#/, '');
  const full = clean.length === 3
    ? clean[0] + clean[0] + clean[1] + clean[1] + clean[2] + clean[2]
    : clean;
  if (!/^[0-9a-fA-F]{6}$/.test(full)) {
    throw new Error(`Invalid hex color: "${hex}"`);
  }
  return [
    parseInt(full.slice(0, 2), 16),
    parseInt(full.slice(2, 4), 16),
    parseInt(full.slice(4, 6), 16),
  ];
}

function srgbChannelToLinear(channel: number): number {
  const c = channel / 255;
  return c <= 0.03928 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4);
}

export function relativeLuminance(hex: string): number {
  const [r, g, b] = parseHexRgb(hex);
  return (
    0.2126 * srgbChannelToLinear(r)
    + 0.7152 * srgbChannelToLinear(g)
    + 0.0722 * srgbChannelToLinear(b)
  );
}

export function contrastRatio(foregroundHex: string, backgroundHex: string): number {
  const l1 = relativeLuminance(foregroundHex);
  const l2 = relativeLuminance(backgroundHex);
  const lighter = Math.max(l1, l2);
  const darker = Math.min(l1, l2);
  return (lighter + 0.05) / (darker + 0.05);
}

export function meetsWcagAA(
  foregroundHex: string,
  backgroundHex: string,
  largeOrControl = false,
): boolean {
  const threshold = largeOrControl ? WCAG_AA_LARGE_OR_UI : WCAG_AA_NORMAL_TEXT;
  return contrastRatio(foregroundHex, backgroundHex) >= threshold;
}

export function getContrastPresetLabel(preset: ContrastPresetId, lang: 'en' | 'vi'): string {
  return CONTRAST_PRESET_LABELS[lang][preset];
}

export function loadContrastPreset(storage?: PresetStorageLike | null): ContrastPresetId {
  if (!storage) return 'default';
  try {
    return storage.getItem(CONTRAST_PRESET_STORAGE_KEY) === 'high-contrast'
      ? 'high-contrast'
      : 'default';
  } catch {
    return 'default';
  }
}

export function saveContrastPreset(
  storage: PresetStorageLike | null | undefined,
  preset: ContrastPresetId,
): boolean {
  if (!storage) return false;
  try {
    storage.setItem(CONTRAST_PRESET_STORAGE_KEY, preset);
    return true;
  } catch {
    return false;
  }
}
