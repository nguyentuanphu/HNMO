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

// ---------- Live Custom Visuals Slice (/portal/custom-visuals) ----------

export type CustomVisualsSeason = 's6' | 's9' | 'arena' | 'classic';

export interface CustomTitleSlice {
  id: string;
  sourceKind: string;
  titleEn: string;
  titleVi: string;
  colorHex: string;
  sanitizedEn: SanitizedOverheadTitle;
  sanitizedVi: SanitizedOverheadTitle;
  zeroGameplayStatChange: true;
}

export interface CustomItemTintSlice {
  itemGroup: number;
  itemNumber: number;
  baseTintRgb: string;
  emissiveRgb: string;
  emissiveStrength: number;
  statBonus: 0;
}

export interface CustomWeatherSlice {
  enabled: boolean;
  mapNumber: number;
  mode: string;
  intensity: number;
  labelEn: string;
  labelVi: string;
}

export interface CustomRankBadgeSlice {
  tierIndex: number;
  pvmDamageBonusPercent: number;
  pvmDefenseBonusPercent: number;
  pvmExpBonusPercent: number;
  pvpDamageBonusPercent: 0;
  pvpDefenseBonusPercent: 0;
  pvpExpBonusPercent: 0;
}

export interface CustomVisualsSlice {
  enabled: boolean;
  realmKey: CustomVisualsSeason;
  revision: number;
  expiresAtUtc: string | null;
  zeroGameplayStatChange: true;
  pvpBonusZero: true;
  titles: readonly CustomTitleSlice[];
  tints: readonly CustomItemTintSlice[];
  weather: readonly CustomWeatherSlice[];
  rankBadges: readonly CustomRankBadgeSlice[];
}

const VALID_SEASONS = new Set<CustomVisualsSeason>(['s6', 's9', 'arena', 'classic']);
const sliceCache = new Map<CustomVisualsSeason, { etag: string | null; slice: CustomVisualsSlice }>();
let activeSlice: CustomVisualsSlice | null = null;

function normalizeSeason(season: string): CustomVisualsSeason {
  const lower = String(season ?? '').trim().toLowerCase() as CustomVisualsSeason;
  return VALID_SEASONS.has(lower) ? lower : 's6';
}

function isExpired(expiresAtUtc: unknown, nowMs = Date.now()): boolean {
  if (typeof expiresAtUtc !== 'string' || !expiresAtUtc.trim()) return false;
  const parsed = Date.parse(expiresAtUtc);
  return Number.isFinite(parsed) && parsed <= nowMs;
}

export function parseCustomVisualsSlice(raw: unknown, fallbackSeason: string, nowMs = Date.now()): CustomVisualsSlice | null {
  if (!raw || typeof raw !== 'object') return null;
  const obj = raw as Record<string, unknown>;
  if (obj.enabled !== true || isExpired(obj.expiresAtUtc, nowMs)) return null;

  const realmKey = normalizeSeason(typeof obj.realmKey === 'string' ? obj.realmKey : fallbackSeason);
  const titles: CustomTitleSlice[] = [];
  if (Array.isArray(obj.titles)) {
    for (const entry of obj.titles) {
      if (!entry || typeof entry !== 'object') continue;
      const t = entry as Record<string, unknown>;
      const id = stripControlAndBidiChars(String(t.id ?? '')).trim();
      if (!id) continue;
      const colorHex = sanitizeHexColor(typeof t.colorHex === 'string' ? t.colorHex : undefined);
      const sanitizedEn = buildOverheadTitle({ rawText: String(t.titleEn ?? t.titleVi ?? ''), colorHex });
      const sanitizedVi = buildOverheadTitle({ rawText: String(t.titleVi ?? t.titleEn ?? ''), colorHex });
      if (!sanitizedEn.visible && !sanitizedVi.visible) continue;
      titles.push({
        id,
        sourceKind: stripControlAndBidiChars(String(t.sourceKind ?? '')).trim(),
        titleEn: sanitizedEn.text,
        titleVi: sanitizedVi.text,
        colorHex,
        sanitizedEn,
        sanitizedVi,
        zeroGameplayStatChange: true,
      });
    }
  }

  const tints: CustomItemTintSlice[] = [];
  if (Array.isArray(obj.tints)) {
    for (const entry of obj.tints) {
      if (!entry || typeof entry !== 'object') continue;
      const item = entry as Record<string, unknown>;
      const itemGroup = Math.trunc(Number(item.itemGroup));
      const itemNumber = Math.trunc(Number(item.itemNumber));
      if (!Number.isFinite(itemGroup) || !Number.isFinite(itemNumber) || itemGroup < 0 || itemNumber < 0) continue;
      tints.push({
        itemGroup,
        itemNumber,
        baseTintRgb: sanitizeHexColor(typeof item.baseTintRgb === 'string' ? item.baseTintRgb : undefined, '#FFFFFF'),
        emissiveRgb: sanitizeHexColor(typeof item.emissiveRgb === 'string' ? item.emissiveRgb : undefined, '#000000'),
        emissiveStrength: Number(clamp(Number(item.emissiveStrength ?? 0), 0, MAX_EMISSIVE_INTENSITY).toFixed(3)),
        statBonus: 0,
      });
    }
  }

  const weather: CustomWeatherSlice[] = [];
  if (Array.isArray(obj.weather)) {
    for (const entry of obj.weather) {
      if (!entry || typeof entry !== 'object') continue;
      const w = entry as Record<string, unknown>;
      if (w.enabled === false) continue;
      weather.push({
        enabled: true,
        mapNumber: Math.trunc(Number(w.mapNumber ?? 0)),
        mode: stripControlAndBidiChars(String(w.mode ?? '')).trim(),
        intensity: Number(clamp(Number(w.intensity ?? 0.5), 0, 1).toFixed(3)),
        labelEn: stripControlAndBidiChars(String(w.labelEn ?? '')).trim(),
        labelVi: stripControlAndBidiChars(String(w.labelVi ?? '')).trim(),
      });
    }
  }

  const rankBadges: CustomRankBadgeSlice[] = [];
  if (Array.isArray(obj.rankBadges)) {
    for (const entry of obj.rankBadges) {
      if (!entry || typeof entry !== 'object') continue;
      const r = entry as Record<string, unknown>;
      const tierIndex = Math.trunc(Number(r.tierIndex ?? 0));
      if (tierIndex <= 0) continue;
      rankBadges.push({
        tierIndex,
        pvmDamageBonusPercent: Math.max(0, Math.trunc(Number(r.pvmDamageBonusPercent ?? 0))),
        pvmDefenseBonusPercent: Math.max(0, Math.trunc(Number(r.pvmDefenseBonusPercent ?? 0))),
        pvmExpBonusPercent: Math.max(0, Math.trunc(Number(r.pvmExpBonusPercent ?? 0))),
        pvpDamageBonusPercent: 0,
        pvpDefenseBonusPercent: 0,
        pvpExpBonusPercent: 0,
      });
    }
  }

  return {
    enabled: true,
    realmKey,
    revision: Math.max(0, Math.trunc(Number(obj.revision ?? 0))),
    expiresAtUtc: typeof obj.expiresAtUtc === 'string' ? obj.expiresAtUtc : null,
    zeroGameplayStatChange: true,
    pvpBonusZero: true,
    titles,
    tints,
    weather,
    rankBadges,
  };
}

export function activeCustomVisualsSlice(): CustomVisualsSlice | null {
  if (activeSlice && isExpired(activeSlice.expiresAtUtc)) {
    activeSlice = null;
  }
  return activeSlice;
}

export function clearCustomVisualsSlice(season?: string): void {
  if (season) sliceCache.delete(normalizeSeason(season));
  else sliceCache.clear();
  activeSlice = null;
}

export function getActiveCustomTitle(locale: 'en' | 'vi' = 'en', id?: string): SanitizedOverheadTitle | null {
  const slice = activeCustomVisualsSlice();
  if (!slice || slice.titles.length === 0) return null;
  const match = id ? slice.titles.find((t) => t.id === id) : slice.titles[0];
  if (!match) return null;
  return locale === 'vi' ? match.sanitizedVi : match.sanitizedEn;
}

export function getActiveItemTint(itemGroup: number, itemNumber: number): CustomItemTintSlice | null {
  const slice = activeCustomVisualsSlice();
  if (!slice) return null;
  return slice.tints.find((t) => t.itemGroup === itemGroup && t.itemNumber === itemNumber) ?? null;
}

export function getActiveRankBadge(tierIndex?: number): CustomRankBadgeSlice | null {
  const slice = activeCustomVisualsSlice();
  if (!slice || slice.rankBadges.length === 0) return null;
  return tierIndex !== undefined ? slice.rankBadges.find((b) => b.tierIndex === tierIndex) ?? null : slice.rankBadges[0];
}

export function formatRankBadgeLabel(badge: CustomRankBadgeSlice, locale: 'en' | 'vi' = 'en'): string {
  return locale === 'vi' ? `Huy hiệu hạng ${badge.tierIndex} (PvP +0%)` : `Rank ${badge.tierIndex} Badge (PvP +0%)`;
}

export async function fetchCustomVisualsSlice(
  season: string,
  fetchImpl: typeof fetch = fetch,
): Promise<CustomVisualsSlice | null> {
  const key = normalizeSeason(season);
  const cached = sliceCache.get(key);
  const headers: Record<string, string> = {};
  if (cached?.etag) headers['If-None-Match'] = cached.etag;

  try {
    const response = await fetchImpl(`/portal/custom-visuals?season=${encodeURIComponent(key)}`, {
      method: 'GET',
      cache: 'no-cache',
      credentials: 'same-origin',
      headers,
    });

    if (response.status === 304 && cached && !isExpired(cached.slice.expiresAtUtc)) {
      activeSlice = cached.slice;
      return cached.slice;
    }

    if (response.status === 204 || !response.ok) {
      sliceCache.delete(key);
      activeSlice = null;
      return null;
    }

    const parsed: unknown = await response.json().catch(() => null);
    const slice = parseCustomVisualsSlice(parsed, key);
    if (!slice) {
      sliceCache.delete(key);
      activeSlice = null;
      return null;
    }

    const etag = response.headers?.get?.('etag') ?? response.headers?.get?.('x-hnmo-sha256') ?? null;
    sliceCache.set(key, { etag, slice });
    activeSlice = slice;
    return slice;
  } catch {
    return null;
  }
}
