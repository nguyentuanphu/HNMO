// Deterministic visual-tier profile for Item Upgrade Glow and HD Effects
// (+0..+6, +7..+9, +10..+12, +13..+15 + Excellent emerald, Ancient ice/gold,
// 380 violet, Socket cyan) with an "HD Effects" toggle (Off / Standard / Enhanced),
// safe level clamping (0..15), and EN + VI setting labels. Zero deps, strict TS.

export type VisualLocale = 'en' | 'vi';

export type HdEffectsQuality = 'off' | 'standard' | 'enhanced';

export type UpgradeGlowBand = 'none' | 'low' | 'mid' | 'high';

export type ItemRarityAccent = 'normal' | 'excellent' | 'ancient' | 'level380' | 'socket';

export interface ItemUpgradeVisualInput {
  level: number;
  quality?: HdEffectsQuality;
  isExcellent?: boolean;
  isAncient?: boolean;
  isLevel380?: boolean;
  hasSockets?: boolean;
}

export interface ItemUpgradeVisualProfile {
  clampedLevel: number;
  band: UpgradeGlowBand;
  quality: HdEffectsQuality;
  accent: ItemRarityAccent;
  accentHex: string;
  glowIntensity: number; // 0..1
  particleCount: number;
  specularBoost: number; // 1.0..2.0
  enableBloom: boolean;
  label: string;
}

export interface HdEffectsOption {
  value: HdEffectsQuality;
  label: string;
  description: string;
}

export const ACCENT_COLORS: Readonly<Record<ItemRarityAccent, string>> = Object.freeze({
  normal: '#f0e6d2',
  excellent: '#33d97a',
  ancient: '#66d9ff',
  level380: '#c070ff',
  socket: '#40e8e0',
});

export function clampItemLevel(level: number): number {
  if (!Number.isFinite(level)) {
    return 0;
  }
  return Math.min(15, Math.max(0, Math.trunc(level)));
}

export function resolveGlowBand(clampedLevel: number): UpgradeGlowBand {
  if (clampedLevel >= 13) return 'high';
  if (clampedLevel >= 10) return 'mid';
  if (clampedLevel >= 7) return 'low';
  return 'none';
}

export function resolveRarityAccent(input: ItemUpgradeVisualInput): ItemRarityAccent {
  if (input.isAncient) return 'ancient';
  if (input.isExcellent) return 'excellent';
  if (input.isLevel380) return 'level380';
  if (input.hasSockets) return 'socket';
  return 'normal';
}

export function getHdEffectsOptions(locale: VisualLocale = 'en'): HdEffectsOption[] {
  if (locale === 'vi') {
    return [
      {
        value: 'off',
        label: 'Tắt',
        description: 'Tắt ánh sáng nâng cấp và hạt hiệu ứng để tối ưu FPS.',
      },
      {
        value: 'standard',
        label: 'Tiêu chuẩn',
        description: 'Ánh sáng nâng cấp cân bằng theo đúng bản gốc.',
      },
      {
        value: 'enhanced',
        label: 'Nâng cao (HD)',
        description: 'Tăng cường độ rực, phản chiếu và mật độ hạt HD.',
      },
    ];
  }
  return [
    {
      value: 'off',
      label: 'Off',
      description: 'Disable upgrade glow and effect particles for maximum FPS.',
    },
    {
      value: 'standard',
      label: 'Standard',
      description: 'Classic balanced upgrade glow and specular highlights.',
    },
    {
      value: 'enhanced',
      label: 'Enhanced (HD)',
      description: 'Boosted glow intensity, bloom, and HD particle density.',
    },
  ];
}

export function resolveItemUpgradeVisualProfile(
  input: ItemUpgradeVisualInput,
  locale: VisualLocale = 'en',
): ItemUpgradeVisualProfile {
  const clampedLevel = clampItemLevel(input.level);
  const band = resolveGlowBand(clampedLevel);
  const quality: HdEffectsQuality = input.quality ?? 'standard';
  const accent = resolveRarityAccent(input);
  const accentHex = ACCENT_COLORS[accent];

  const baseIntensity =
    band === 'high' ? 0.85 : band === 'mid' ? 0.55 : band === 'low' ? 0.3 : 0;
  const baseParticles =
    band === 'high' ? 12 : band === 'mid' ? 6 : band === 'low' ? 2 : 0;
  const baseSpecular =
    band === 'high' ? 1.5 : band === 'mid' ? 1.3 : band === 'low' ? 1.15 : 1.0;

  let glowIntensity = baseIntensity;
  let particleCount = baseParticles;
  let specularBoost = baseSpecular;
  let enableBloom = false;

  if (quality === 'off') {
    glowIntensity = 0;
    particleCount = 0;
    specularBoost = 1.0;
    enableBloom = false;
  } else if (quality === 'enhanced') {
    glowIntensity = Math.min(1, Number((baseIntensity * 1.25).toFixed(2)));
    particleCount = Math.round(baseParticles * 1.75);
    specularBoost = Math.min(2, Number((baseSpecular + 0.25).toFixed(2)));
    enableBloom = band !== 'none';
  }

  const label =
    locale === 'vi'
      ? `Hiệu ứng HD: +${clampedLevel} (${accent})`
      : `HD Effects: +${clampedLevel} (${accent})`;

  return {
    clampedLevel,
    band,
    quality,
    accent,
    accentHex,
    glowIntensity,
    particleCount,
    specularBoost,
    enableBloom,
    label,
  };
}
