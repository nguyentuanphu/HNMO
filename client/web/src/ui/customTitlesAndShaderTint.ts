/**
 * Custom Overhead Title, Guild Crest Glow Overlay & Shader-Tint Item/Wing Reskin helper.
 *
 * Strictly visual (`zeroGameplayStatChange: true`, `statBonus: 0`):
 * - Overhead titles: XSS-sanitized, control/bidi stripped, EN/VI font-safe code-point clamp (<= 24).
 * - Guild crest glow: clamped alpha/intensity presets.
 * - Shader-tint reskin config: validated compact JSON (< 5 KB), clamped RGB (0..1) and emissive (0..2).
 */

export type TitleGlowTier = 'none' | 'subtle' | 'radiant' | 'champion';

export interface OverheadTitleConfig {
  rawText: string;
  colorHex?: string;
  glowTier?: TitleGlowTier;
  guildCrestGlowAlpha?: number;
}

export interface SanitizedOverheadTitle {
  text: string;
  escapedHtml: string;
  colorHex: string;
  glowTier: TitleGlowTier;
  glowBlurPx: number;
  guildCrestGlowAlpha: number;
  visible: boolean;
  zeroGameplayStatChange: true;
}

export interface RgbFloat {
  r: number;
  g: number;
  b: number;
}

export interface ShaderTintEntry {
  slot: string;
  baseTint: RgbFloat;
  emissiveTint: RgbFloat;
  emissiveIntensity: number;
  blendStrength: number;
}

export interface ShaderTintValidationResult {
  ok: boolean;
  byteLength: number;
  entries?: ShaderTintEntry[];
  reason?: 'too-large' | 'invalid-json' | 'invalid-shape' | 'empty';
  message: { en: string; vi: string };
  statBonus: 0;
  zeroGameplayStatChange: true;
}

export const MAX_TITLE_CODE_POINTS = 24;
export const MAX_RESKIN_CONFIG_BYTES = 5120;
export const MAX_EMISSIVE_INTENSITY = 2.0;
export const DEFAULT_TITLE_COLOR_HEX = '#F1C67E';

const HEX_COLOR_RE = /^#[0-9a-fA-F]{6}$/;
const SLOT_KEY_RE = /^[a-z][a-z0-9_-]{1,31}$/;

const GLOW_BLUR_BY_TIER: Readonly<Record<TitleGlowTier, number>> = Object.freeze({
  none: 0,
  subtle: 4,
  radiant: 8,
  champion: 12,
});

export const TITLE_GLOW_LABELS: Readonly<Record<TitleGlowTier, { en: string; vi: string }>> = Object.freeze({
  none: { en: 'None', vi: 'Không' },
  subtle: { en: 'Subtle', vi: 'Dịu nhẹ' },
  radiant: { en: 'Radiant', vi: 'Rực sáng' },
  champion: { en: 'Champion', vi: 'Quán quân' },
});

function clamp(value: number, min: number, max: number): number {
  if (!Number.isFinite(value)) return min;
  return Math.max(min, Math.min(max, value));
}

export function stripControlAndBidiChars(raw: string): string {
  return String(raw ?? '').replace(
    /[\u0000-\u001F\u007F-\u009F\u061C\u200E\u200F\u202A-\u202E\u2066-\u2069]/g,
    '',
  );
}

export function escapeHtmlText(raw: string): string {
  return String(raw ?? '')
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

export function truncateCodePoints(raw: string, maxCodePoints: number): string {
  const points = Array.from(raw);
  if (points.length <= maxCodePoints) return raw;
  return points.slice(0, maxCodePoints).join('');
}

export function sanitizeHexColor(raw: string | undefined, fallback = DEFAULT_TITLE_COLOR_HEX): string {
  const trimmed = String(raw ?? '').trim();
  return HEX_COLOR_RE.test(trimmed) ? trimmed.toUpperCase() : fallback;
}

export function buildOverheadTitle(config: OverheadTitleConfig): SanitizedOverheadTitle {
  const stripped = stripControlAndBidiChars(config.rawText)
    .replace(/<[^>]*>/g, '')
    .replace(/https?:\/\/\S+/gi, '')
    .replace(/\s+/g, ' ')
    .trim();
  const text = truncateCodePoints(stripped, MAX_TITLE_CODE_POINTS).trim();
  const glowTier: TitleGlowTier =
    config.glowTier && config.glowTier in GLOW_BLUR_BY_TIER ? config.glowTier : 'none';

  return {
    text,
    escapedHtml: escapeHtmlText(text),
    colorHex: sanitizeHexColor(config.colorHex),
    glowTier,
    glowBlurPx: text.length > 0 ? GLOW_BLUR_BY_TIER[glowTier] : 0,
    guildCrestGlowAlpha: Number(clamp(config.guildCrestGlowAlpha ?? 0, 0, 1).toFixed(3)),
    visible: text.length > 0,
    zeroGameplayStatChange: true,
  };
}

function normalizeRgb(raw: unknown, fallback: RgbFloat): RgbFloat {
  if (!raw || typeof raw !== 'object') return { ...fallback };
  const obj = raw as Record<string, unknown>;
  return {
    r: Number(clamp(Number(obj.r ?? fallback.r), 0, 1).toFixed(3)),
    g: Number(clamp(Number(obj.g ?? fallback.g), 0, 1).toFixed(3)),
    b: Number(clamp(Number(obj.b ?? fallback.b), 0, 1).toFixed(3)),
  };
}

export function validateShaderTintConfig(rawJson: string): ShaderTintValidationResult {
  const text = String(rawJson ?? '');
  const byteLength = new TextEncoder().encode(text).byteLength;

  if (byteLength === 0) {
    return {
      ok: false,
      byteLength,
      reason: 'empty',
      message: {
        en: 'Shader-tint config is empty.',
        vi: 'Cấu hình màu sắc hiệu ứng bị trống.',
      },
      statBonus: 0,
      zeroGameplayStatChange: true,
    };
  }

  if (byteLength > MAX_RESKIN_CONFIG_BYTES) {
    return {
      ok: false,
      byteLength,
      reason: 'too-large',
      message: {
        en: `Shader-tint config exceeds ${MAX_RESKIN_CONFIG_BYTES} bytes.`,
        vi: `Cấu hình màu sắc vượt quá giới hạn ${MAX_RESKIN_CONFIG_BYTES} byte.`,
      },
      statBonus: 0,
      zeroGameplayStatChange: true,
    };
  }

  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch {
    return {
      ok: false,
      byteLength,
      reason: 'invalid-json',
      message: {
        en: 'Shader-tint config is not valid JSON.',
        vi: 'Cấu hình màu sắc không phải JSON hợp lệ.',
      },
      statBonus: 0,
      zeroGameplayStatChange: true,
    };
  }

  if (!parsed || typeof parsed !== 'object' || !Array.isArray((parsed as { entries?: unknown }).entries)) {
    return {
      ok: false,
      byteLength,
      reason: 'invalid-shape',
      message: {
        en: 'Shader-tint config must contain an entries array.',
        vi: 'Cấu hình màu sắc phải có mảng entries.',
      },
      statBonus: 0,
      zeroGameplayStatChange: true,
    };
  }

  const rawEntries = (parsed as { entries: unknown[] }).entries;
  const entries: ShaderTintEntry[] = [];
  for (const item of rawEntries) {
    if (!item || typeof item !== 'object') continue;
    const obj = item as Record<string, unknown>;
    const slot = String(obj.slot ?? '').trim().toLowerCase();
    if (!SLOT_KEY_RE.test(slot)) continue;
    entries.push({
      slot,
      baseTint: normalizeRgb(obj.baseTint, { r: 1, g: 1, b: 1 }),
      emissiveTint: normalizeRgb(obj.emissiveTint, { r: 0, g: 0, b: 0 }),
      emissiveIntensity: Number(clamp(Number(obj.emissiveIntensity ?? 0), 0, MAX_EMISSIVE_INTENSITY).toFixed(3)),
      blendStrength: Number(clamp(Number(obj.blendStrength ?? 0.5), 0, 1).toFixed(3)),
    });
  }

  if (entries.length === 0) {
    return {
      ok: false,
      byteLength,
      reason: 'empty',
      message: {
        en: 'No valid shader-tint entries found.',
        vi: 'Không tìm thấy mục màu sắc hợp lệ.',
      },
      statBonus: 0,
      zeroGameplayStatChange: true,
    };
  }

  return {
    ok: true,
    byteLength,
    entries,
    message: {
      en: `Loaded ${entries.length} visual reskin tint(s).`,
      vi: `Đã nạp ${entries.length} cấu hình màu sắc hiển thị.`,
    },
    statBonus: 0,
    zeroGameplayStatChange: true,
  };
}
