// Web Client HD Character, Wing & Skill Visuals Profile (Classic / Enhanced / HD).
// Complements CL-156w item upgrade glow with anisotropic filtering, crisp armor
// specular, wing/aura glow boost, particle density scaling, graceful WebGL
// capability fallback, persistence helpers, and shader uniform mapping (EN + VI).
// Zero deps, strict TS.

export type HdVisualsLocale = 'en' | 'vi';

export type HdVisualsTier = 'classic' | 'enhanced' | 'hd';

export interface WebGlVisualCapabilities {
  webgl2: boolean;
  maxAnisotropy: number;
  hasFloatTextures: boolean;
  isLowEndOrMobile?: boolean;
}

export interface HdVisualsSettings {
  requestedTier: HdVisualsTier;
  effectiveTier: HdVisualsTier;
  fallbackApplied: boolean;
  fallbackReason?: string;
  anisotropy: number;
  armorSpecular: number;
  wingAuraGlow: number;
  particleDensity: number;
  skillBloomEnabled: boolean;
}

export interface HdVisualsUniforms {
  uArmorSpecular: number;
  uWingAuraGlow: number;
  uParticleScale: number;
  uAnisotropy: number;
  uSkillBloom: 0 | 1;
}

export interface HdVisualsTierOption {
  value: HdVisualsTier;
  label: string;
  description: string;
}

export const HD_VISUALS_STORAGE_KEY = 'hnmo.graphics.hdVisualsTier';

const VALID_TIERS: readonly HdVisualsTier[] = ['classic', 'enhanced', 'hd'];

export function getHdVisualsTierOptions(locale: HdVisualsLocale = 'en'): HdVisualsTierOption[] {
  if (locale === 'vi') {
    return [
      {
        value: 'classic',
        label: 'Cổ điển',
        description: 'Nhẹ nhất cho thiết bị di động và máy cấu hình thấp.',
      },
      {
        value: 'enhanced',
        label: 'Nâng cao',
        description: 'Lọc texture mượt hơn, tăng nhẹ ánh sáng cánh và kỹ năng.',
      },
      {
        value: 'hd',
        label: 'HD',
        description: 'Độ nét giáp, cánh/hào quang và mật độ hạt kỹ năng tối đa.',
      },
    ];
  }
  return [
    {
      value: 'classic',
      label: 'Classic',
      description: 'Lightest preset for low-end devices and mobile GPUs.',
    },
    {
      value: 'enhanced',
      label: 'Enhanced',
      description: 'Anisotropic filtering with balanced armor and wing highlights.',
    },
    {
      value: 'hd',
      label: 'HD',
      description: 'Crisp armor specular, boosted wing/aura glow, and full skill particles.',
    },
  ];
}

export function serializeHdVisualsTier(tier: HdVisualsTier): string {
  return JSON.stringify({ tier, version: 1 });
}

export function parseHdVisualsTier(raw: string | null | undefined): HdVisualsTier {
  if (typeof raw !== 'string' || raw.trim().length === 0) {
    return 'classic';
  }
  const trimmed = raw.trim();
  if (VALID_TIERS.includes(trimmed as HdVisualsTier)) {
    return trimmed as HdVisualsTier;
  }
  try {
    const parsed: unknown = JSON.parse(trimmed);
    if (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) {
      const candidate = (parsed as Record<string, unknown>).tier;
      if (typeof candidate === 'string' && VALID_TIERS.includes(candidate as HdVisualsTier)) {
        return candidate as HdVisualsTier;
      }
    }
  } catch {
    // Corrupted storage falls back safely to classic.
  }
  return 'classic';
}

export function resolveHdVisualsSettings(
  requestedTier: HdVisualsTier,
  caps: WebGlVisualCapabilities | null | undefined,
  locale: HdVisualsLocale = 'en',
): HdVisualsSettings {
  const isVi = locale === 'vi';
  const safeMaxAniso =
    caps && Number.isFinite(caps.maxAnisotropy)
      ? Math.max(1, Math.min(16, Math.trunc(caps.maxAnisotropy)))
      : 1;
  const webgl2 = Boolean(caps?.webgl2);
  const hasFloat = Boolean(caps?.hasFloatTextures);
  const lowEnd = Boolean(caps?.isLowEndOrMobile);

  let effectiveTier: HdVisualsTier = requestedTier;
  let fallbackApplied = false;
  let fallbackReason: string | undefined;

  if (!caps || (!webgl2 && requestedTier === 'hd')) {
    effectiveTier = lowEnd ? 'classic' : 'enhanced';
    if (!caps) {
      effectiveTier = 'classic';
    }
    fallbackApplied = effectiveTier !== requestedTier;
    fallbackReason = isVi
      ? 'Thiết bị không hỗ trợ WebGL2; tự động giảm xuống mức ổn định.'
      : 'WebGL2 unavailable; automatically stepped down for stability.';
  } else if (requestedTier === 'hd' && (lowEnd || !hasFloat)) {
    effectiveTier = 'enhanced';
    fallbackApplied = true;
    fallbackReason = isVi
      ? 'Tự động giảm từ HD xuống Nâng cao để giữ FPS ổn định.'
      : 'Stepped down from HD to Enhanced to preserve smooth FPS.';
  } else if (requestedTier === 'enhanced' && lowEnd && !webgl2) {
    effectiveTier = 'classic';
    fallbackApplied = true;
    fallbackReason = isVi
      ? 'Thiết bị cấu hình thấp; tự động dùng chế độ Cổ điển.'
      : 'Low-end device detected; automatically using Classic preset.';
  }

  if (effectiveTier === 'hd') {
    return {
      requestedTier,
      effectiveTier,
      fallbackApplied,
      fallbackReason,
      anisotropy: Math.min(16, safeMaxAniso),
      armorSpecular: 1.45,
      wingAuraGlow: 1.4,
      particleDensity: 1.5,
      skillBloomEnabled: true,
    };
  }

  if (effectiveTier === 'enhanced') {
    return {
      requestedTier,
      effectiveTier,
      fallbackApplied,
      fallbackReason,
      anisotropy: Math.min(4, safeMaxAniso),
      armorSpecular: 1.2,
      wingAuraGlow: 1.15,
      particleDensity: 1.0,
      skillBloomEnabled: false,
    };
  }

  return {
    requestedTier,
    effectiveTier,
    fallbackApplied,
    fallbackReason,
    anisotropy: 1,
    armorSpecular: 1.0,
    wingAuraGlow: 1.0,
    particleDensity: 0.65,
    skillBloomEnabled: false,
  };
}

export function mapHdVisualsUniforms(settings: HdVisualsSettings): HdVisualsUniforms {
  return {
    uArmorSpecular: settings.armorSpecular,
    uWingAuraGlow: settings.wingAuraGlow,
    uParticleScale: settings.particleDensity,
    uAnisotropy: settings.anisotropy,
    uSkillBloom: settings.skillBloomEnabled ? 1 : 0,
  };
}
