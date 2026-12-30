/**
 * Map Weather & Festival Mode Renderer model (zero binary assets, < 2% GPU overhead).
 *
 * Drives lightweight procedural particle simulation + ambient/fog lighting tint
 * per map from `MapWeatherFestivalConfig`. Supports `clear`, `snow`, `rain`,
 * `sunset`, `night`, and `festival-lanterns` in EN + VI.
 */

export type WeatherFestivalMode =
  | 'clear'
  | 'snow'
  | 'rain'
  | 'sunset'
  | 'night'
  | 'festival-lanterns';

export interface RgbColor {
  r: number;
  g: number;
  b: number;
}

export interface MapWeatherFestivalConfig {
  enabled: boolean;
  mapNumber: number;
  mode: WeatherFestivalMode;
  intensity?: number;
  lowSpec?: boolean;
  mobile?: boolean;
}

export interface WeatherLightingProfile {
  mode: WeatherFestivalMode;
  ambientTint: RgbColor;
  fogTint: RgbColor;
  fogDensityMultiplier: number;
  lanternEmissiveBoost: number;
  particleCount: number;
  particleSizePx: number;
  particleAlpha: number;
  fallSpeed: number;
  windDrift: number;
  estimatedGpuBudgetPercent: number;
  zeroBinaryAssets: true;
  label: { en: string; vi: string };
}

export interface WeatherParticle {
  x: number;
  y: number;
  speedScale: number;
  phase: number;
  sizeScale: number;
}

export const DESKTOP_MAX_PARTICLES = 180;
export const MOBILE_LOW_SPEC_MAX_PARTICLES = 48;
export const MAX_WEATHER_DT_SEC = 0.1;
export const MAX_ESTIMATED_GPU_BUDGET_PERCENT = 2.0;

export const VALID_WEATHER_MODES: readonly WeatherFestivalMode[] = Object.freeze([
  'clear',
  'snow',
  'rain',
  'sunset',
  'night',
  'festival-lanterns',
]);

export const WEATHER_MODE_LABELS: Readonly<Record<WeatherFestivalMode, { en: string; vi: string }>> = Object.freeze({
  clear: { en: 'Clear', vi: 'Quang đãng' },
  snow: { en: 'Snow', vi: 'Tuyết rơi' },
  rain: { en: 'Rain', vi: 'Mưa rơi' },
  sunset: { en: 'Sunset', vi: 'Hoàng hôn' },
  night: { en: 'Night', vi: 'Ban đêm' },
  'festival-lanterns': { en: 'Festival Lanterns', vi: 'Đèn lồng lễ hội' },
});

interface ModeDefaults {
  ambientTint: RgbColor;
  fogTint: RgbColor;
  fogDensityMultiplier: number;
  lanternEmissiveBoost: number;
  baseParticles: number;
  particleSizePx: number;
  particleAlpha: number;
  fallSpeed: number;
  windDrift: number;
  gpuPercentAtFull: number;
}

const MODE_DEFAULTS: Readonly<Record<WeatherFestivalMode, ModeDefaults>> = Object.freeze({
  clear: {
    ambientTint: { r: 1.0, g: 1.0, b: 1.0 },
    fogTint: { r: 1.0, g: 1.0, b: 1.0 },
    fogDensityMultiplier: 1.0,
    lanternEmissiveBoost: 0.0,
    baseParticles: 0,
    particleSizePx: 0,
    particleAlpha: 0,
    fallSpeed: 0,
    windDrift: 0,
    gpuPercentAtFull: 0.0,
  },
  snow: {
    ambientTint: { r: 0.92, g: 0.96, b: 1.04 },
    fogTint: { r: 0.85, g: 0.9, b: 0.98 },
    fogDensityMultiplier: 1.25,
    lanternEmissiveBoost: 0.0,
    baseParticles: 140,
    particleSizePx: 3.0,
    particleAlpha: 0.72,
    fallSpeed: 0.22,
    windDrift: 0.06,
    gpuPercentAtFull: 1.2,
  },
  rain: {
    ambientTint: { r: 0.78, g: 0.84, b: 0.94 },
    fogTint: { r: 0.62, g: 0.7, b: 0.82 },
    fogDensityMultiplier: 1.38,
    lanternEmissiveBoost: 0.0,
    baseParticles: 180,
    particleSizePx: 1.8,
    particleAlpha: 0.48,
    fallSpeed: 1.15,
    windDrift: 0.14,
    gpuPercentAtFull: 1.5,
  },
  sunset: {
    ambientTint: { r: 1.08, g: 0.84, b: 0.66 },
    fogTint: { r: 0.95, g: 0.68, b: 0.48 },
    fogDensityMultiplier: 1.12,
    lanternEmissiveBoost: 0.25,
    baseParticles: 24,
    particleSizePx: 2.5,
    particleAlpha: 0.32,
    fallSpeed: 0.06,
    windDrift: 0.04,
    gpuPercentAtFull: 0.6,
  },
  night: {
    ambientTint: { r: 0.56, g: 0.64, b: 0.86 },
    fogTint: { r: 0.2, g: 0.26, b: 0.42 },
    fogDensityMultiplier: 1.32,
    lanternEmissiveBoost: 0.45,
    baseParticles: 36,
    particleSizePx: 2.0,
    particleAlpha: 0.45,
    fallSpeed: 0.04,
    windDrift: 0.03,
    gpuPercentAtFull: 0.7,
  },
  'festival-lanterns': {
    ambientTint: { r: 1.05, g: 0.88, b: 0.7 },
    fogTint: { r: 0.68, g: 0.42, b: 0.3 },
    fogDensityMultiplier: 1.08,
    lanternEmissiveBoost: 0.85,
    baseParticles: 64,
    particleSizePx: 5.0,
    particleAlpha: 0.86,
    fallSpeed: -0.11,
    windDrift: 0.05,
    gpuPercentAtFull: 1.4,
  },
});

function clamp(value: number, min: number, max: number): number {
  if (!Number.isFinite(value)) return min;
  return Math.max(min, Math.min(max, value));
}

export function normalizeWeatherMode(raw: string | null | undefined): WeatherFestivalMode {
  const lower = String(raw ?? '').trim().toLowerCase() as WeatherFestivalMode;
  return VALID_WEATHER_MODES.includes(lower) ? lower : 'clear';
}

export function resolveWeatherLightingProfile(
  config: Partial<MapWeatherFestivalConfig> | null | undefined,
): WeatherLightingProfile {
  const enabled = Boolean(config?.enabled);
  const mode = enabled ? normalizeWeatherMode(config?.mode) : 'clear';
  const intensity = clamp(config?.intensity ?? 1.0, 0, 1);
  const d = MODE_DEFAULTS[mode];
  const cap = config?.lowSpec || config?.mobile ? MOBILE_LOW_SPEC_MAX_PARTICLES : DESKTOP_MAX_PARTICLES;
  const particleCount = mode === 'clear' || intensity <= 0
    ? 0
    : Math.min(cap, Math.max(1, Math.round(d.baseParticles * intensity)));
  const scaleRatio = d.baseParticles > 0 ? particleCount / d.baseParticles : 0;
  const estimatedGpuBudgetPercent = Math.min(
    MAX_ESTIMATED_GPU_BUDGET_PERCENT,
    Number((d.gpuPercentAtFull * Math.max(0.25, scaleRatio)).toFixed(2)),
  );

  return {
    mode,
    ambientTint: {
      r: Number((1 + (d.ambientTint.r - 1) * intensity).toFixed(3)),
      g: Number((1 + (d.ambientTint.g - 1) * intensity).toFixed(3)),
      b: Number((1 + (d.ambientTint.b - 1) * intensity).toFixed(3)),
    },
    fogTint: { ...d.fogTint },
    fogDensityMultiplier: Number((1 + (d.fogDensityMultiplier - 1) * intensity).toFixed(3)),
    lanternEmissiveBoost: Number((d.lanternEmissiveBoost * intensity).toFixed(3)),
    particleCount,
    particleSizePx: d.particleSizePx,
    particleAlpha: Number((d.particleAlpha * intensity).toFixed(3)),
    fallSpeed: d.fallSpeed,
    windDrift: d.windDrift,
    estimatedGpuBudgetPercent: mode === 'clear' ? 0 : estimatedGpuBudgetPercent,
    zeroBinaryAssets: true,
    label: WEATHER_MODE_LABELS[mode],
  };
}

function mulberry32(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

export function createWeatherParticles(count: number, seed = 1337): WeatherParticle[] {
  const safeCount = Math.min(DESKTOP_MAX_PARTICLES, Math.max(0, Math.floor(count)));
  const rand = mulberry32(seed);
  const particles: WeatherParticle[] = [];
  for (let i = 0; i < safeCount; i++) {
    particles.push({
      x: rand(),
      y: rand(),
      speedScale: 0.7 + rand() * 0.6,
      phase: rand() * Math.PI * 2,
      sizeScale: 0.75 + rand() * 0.6,
    });
  }
  return particles;
}

export function stepWeatherParticles(
  particles: readonly WeatherParticle[],
  profile: WeatherLightingProfile,
  dtSeconds: number,
): WeatherParticle[] {
  const dt = clamp(dtSeconds, 0, MAX_WEATHER_DT_SEC);
  if (dt === 0 || particles.length === 0 || profile.mode === 'clear') {
    return particles.map((p) => ({ ...p }));
  }

  return particles.map((p) => {
    const nextPhase = p.phase + dt * 2.1;
    const sway = Math.sin(nextPhase) * 0.012 * dt;
    let x = p.x + profile.windDrift * dt * p.speedScale + sway;
    let y = p.y + profile.fallSpeed * dt * p.speedScale;

    if (x < 0) x += 1;
    if (x >= 1) x -= 1;
    if (y < 0) y += 1;
    if (y >= 1) y -= 1;

    return {
      x,
      y,
      speedScale: p.speedScale,
      phase: nextPhase,
      sizeScale: p.sizeScale,
    };
  });
}
