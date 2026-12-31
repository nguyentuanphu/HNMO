// Runtime renderer that connects mapWeatherFestival.ts to the live web game (tracker 67).
// Zero binary assets, DPR=1 single 2D overlay canvas behind HUD (no extra WebGL draw calls or shaders),
// and safe fog tint/density modulation that restores the exact base sky/fog when disabled.

import {
  createWeatherParticles,
  resolveWeatherLightingProfile,
  stepWeatherParticles,
  type WeatherFestivalMode,
  type WeatherLightingProfile,
  type WeatherParticle,
} from './mapWeatherFestival.js';

export interface FogTarget {
  color: { r: number; g: number; b: number; setRGB(r: number, g: number, b: number): unknown };
  near: number;
  far: number;
}

export interface RgbLike {
  r: number;
  g: number;
  b: number;
}

/** Default weather/atmosphere mode per MU map number. */
export function defaultWeatherModeForMap(mapNumber: number | null | undefined): WeatherFestivalMode {
  switch (mapNumber) {
    case 0: // Lorencia
    case 8: // Tarkan
    case 33: // Aida
      return 'sunset';
    case 1: // Dungeon
    case 4: // Lost Tower
    case 10: // Icarus
      return 'night';
    case 2: // Devias
    case 34: // Crywolf
    case 57: // Raklion
    case 58: // Raklion Boss
      return 'snow';
    case 3: // Noria
    case 51: // Elbeland
      return 'festival-lanterns';
    case 7: // Atlans
      return 'rain';
    default:
      return 'clear';
  }
}

/** Tuned intensity per map so particles enhance atmosphere without obscuring combat. */
export function defaultWeatherIntensityForMap(mapNumber: number | null | undefined): number {
  switch (mapNumber) {
    case 2: // Devias
    case 57: // Raklion
    case 58: // Raklion Boss
      return 0.85;
    case 3: // Noria
    case 51: // Elbeland
      return 0.7;
    case 7: // Atlans
      return 0.65;
    case 0: // Lorencia
      return 0.5;
    default:
      return 0.6;
  }
}

/** Applies weather fog tint & density multiplier to a Three.js fog-like object, or restores base values. */
export function applyWeatherFog(
  fog: FogTarget,
  baseColor: RgbLike,
  baseNear: number,
  baseFar: number,
  profile: WeatherLightingProfile,
): void {
  if (profile.mode === 'clear' || profile.fogDensityMultiplier <= 1.0 && profile.ambientTint.r === 1 && profile.ambientTint.g === 1 && profile.ambientTint.b === 1) {
    fog.color.setRGB(baseColor.r, baseColor.g, baseColor.b);
    fog.near = baseNear;
    fog.far = baseFar;
    return;
  }
  const blend = 0.28;
  const r = Math.max(0, Math.min(1, baseColor.r * (1 - blend) + profile.fogTint.r * blend * 0.35));
  const g = Math.max(0, Math.min(1, baseColor.g * (1 - blend) + profile.fogTint.g * blend * 0.35));
  const b = Math.max(0, Math.min(1, baseColor.b * (1 - blend) + profile.fogTint.b * blend * 0.35));
  fog.color.setRGB(r, g, b);
  const density = Math.max(1, Math.min(1.5, profile.fogDensityMultiplier));
  fog.near = Math.round(baseNear / Math.pow(density, 0.45));
  fog.far = Math.round(baseFar / Math.pow(density, 0.25));
}

export interface MapWeatherState {
  enabled: boolean;
  mapNumber: number | null;
  lowSpec?: boolean;
  mobile?: boolean;
}

export class MapWeatherRenderer {
  private canvas: HTMLCanvasElement | null = null;
  private ctx: CanvasRenderingContext2D | null = null;
  private enabled = true;
  private mapNumber: number | null = null;
  private lowSpec = false;
  private mobile = false;
  private profile: WeatherLightingProfile = resolveWeatherLightingProfile({ enabled: false, mapNumber: 0, mode: 'clear' });
  private particles: WeatherParticle[] = [];
  private width = 0;
  private height = 0;

  get activeProfile(): WeatherLightingProfile {
    return this.profile;
  }

  get particleCount(): number {
    return this.particles.length;
  }

  private isCompactViewport(): boolean {
    if (typeof window === 'undefined') return false;
    return window.innerWidth <= 900 || window.innerHeight <= 500;
  }

  setState(next: MapWeatherState): void {
    this.enabled = next.enabled;
    this.mapNumber = next.mapNumber;
    this.lowSpec = Boolean(next.lowSpec);
    this.mobile = next.mobile ?? this.isCompactViewport();

    const mode = next.enabled ? defaultWeatherModeForMap(next.mapNumber) : 'clear';
    const intensity = defaultWeatherIntensityForMap(next.mapNumber);
    const prevMode = this.profile.mode;
    const prevCount = this.profile.particleCount;

    this.profile = resolveWeatherLightingProfile({
      enabled: next.enabled && mode !== 'clear',
      mapNumber: next.mapNumber ?? 0,
      mode,
      intensity,
      lowSpec: this.lowSpec,
      mobile: this.mobile,
    });

    if (this.profile.mode === 'clear' || this.profile.particleCount <= 0) {
      this.particles = [];
      this.clearCanvas();
      if (this.canvas) this.canvas.style.display = 'none';
      return;
    }

    if (prevMode !== this.profile.mode || prevCount !== this.profile.particleCount || this.particles.length !== this.profile.particleCount) {
      this.particles = createWeatherParticles(this.profile.particleCount, (next.mapNumber ?? 0) * 131 + 1337);
    }
    this.ensureCanvas();
    if (this.canvas) this.canvas.style.display = '';
    this.resize();
  }

  applyToFog(fog: FogTarget, baseColor: RgbLike, baseNear: number, baseFar: number): void {
    applyWeatherFog(fog, baseColor, baseNear, baseFar, this.profile);
  }

  resize(): void {
    if (typeof window === 'undefined') return;
    const w = Math.max(1, Math.floor(window.innerWidth));
    const h = Math.max(1, Math.floor(window.innerHeight));
    const compact = this.isCompactViewport();
    if (compact !== this.mobile) {
      this.mobile = compact;
      this.setState({ enabled: this.enabled, mapNumber: this.mapNumber, lowSpec: this.lowSpec, mobile: compact });
    }
    if (!this.canvas) return;
    if (this.width === w && this.height === h) return;
    this.width = w;
    this.height = h;
    // Keep DPR at 1 for minimal GPU/fillrate overhead on phones and Intel Macs.
    this.canvas.width = w;
    this.canvas.height = h;
  }

  stepAndDraw(dtSeconds: number): void {
    if (!this.enabled || this.profile.mode === 'clear' || this.particles.length === 0 || !this.ctx || !this.canvas) return;
    if (this.width <= 0 || this.height <= 0) this.resize();
    if (this.width <= 0 || this.height <= 0) return;

    this.particles = stepWeatherParticles(this.particles, this.profile, dtSeconds);
    const ctx = this.ctx;
    const w = this.width;
    const h = this.height;
    ctx.clearRect(0, 0, w, h);

    // Subtle atmospheric lighting wash (pure Canvas2D, zero WebGL overhead).
    const { r, g, b } = this.profile.ambientTint;
    if (this.profile.mode === 'night') {
      ctx.fillStyle = 'rgba(18, 28, 62, 0.14)';
      ctx.fillRect(0, 0, w, h);
    } else if (this.profile.mode === 'sunset') {
      ctx.fillStyle = 'rgba(255, 168, 92, 0.05)';
      ctx.fillRect(0, 0, w, h);
    } else if (this.profile.mode === 'festival-lanterns') {
      ctx.fillStyle = 'rgba(255, 148, 64, 0.06)';
      ctx.fillRect(0, 0, w, h);
    } else if (r < 0.9 || g < 0.9 || b < 0.9) {
      ctx.fillStyle = `rgba(${Math.round(r * 255)}, ${Math.round(g * 255)}, ${Math.round(b * 255)}, 0.05)`;
      ctx.fillRect(0, 0, w, h);
    }

    const alpha = Math.max(0.05, Math.min(0.95, this.profile.particleAlpha));
    const sizeBase = this.profile.particleSizePx;

    if (this.profile.mode === 'rain') {
      ctx.strokeStyle = `rgba(195, 220, 255, ${alpha.toFixed(2)})`;
      ctx.lineWidth = 1;
      ctx.beginPath();
      for (const p of this.particles) {
        const px = p.x * w;
        const py = p.y * h;
        const len = 8 + p.sizeScale * 8;
        ctx.moveTo(px, py);
        ctx.lineTo(px + 2.5, py + len);
      }
      ctx.stroke();
      return;
    }

    if (this.profile.mode === 'snow') {
      ctx.fillStyle = `rgba(240, 248, 255, ${alpha.toFixed(2)})`;
      ctx.beginPath();
      for (const p of this.particles) {
        const px = p.x * w;
        const py = p.y * h;
        const rad = Math.max(1, sizeBase * p.sizeScale * 0.65);
        ctx.moveTo(px + rad, py);
        ctx.arc(px, py, rad, 0, Math.PI * 2);
      }
      ctx.fill();
      return;
    }

    if (this.profile.mode === 'festival-lanterns') {
      for (const p of this.particles) {
        const px = p.x * w;
        const py = p.y * h;
        const rad = Math.max(1.5, sizeBase * p.sizeScale * 0.7);
        const flicker = 0.75 + 0.25 * Math.sin(p.phase * 1.7);
        ctx.fillStyle = `rgba(255, 198, 92, ${(alpha * flicker).toFixed(2)})`;
        ctx.beginPath();
        ctx.arc(px, py, rad, 0, Math.PI * 2);
        ctx.fill();
      }
      return;
    }

    // sunset / night floating motes
    ctx.fillStyle = this.profile.mode === 'sunset'
      ? `rgba(255, 224, 168, ${alpha.toFixed(2)})`
      : `rgba(186, 214, 255, ${alpha.toFixed(2)})`;
    ctx.beginPath();
    for (const p of this.particles) {
      const px = p.x * w;
      const py = p.y * h;
      const rad = Math.max(0.9, sizeBase * p.sizeScale * 0.55);
      ctx.moveTo(px + rad, py);
      ctx.arc(px, py, rad, 0, Math.PI * 2);
    }
    ctx.fill();
  }

  private ensureCanvas(): void {
    if (this.canvas || typeof document === 'undefined' || !document.body) return;
    const canvas = document.createElement('canvas');
    canvas.id = 'hnmo-weather-canvas';
    canvas.setAttribute('aria-hidden', 'true');
    Object.assign(canvas.style, {
      position: 'fixed',
      left: '0',
      top: '0',
      width: '100%',
      height: '100%',
      pointerEvents: 'none',
      zIndex: '2',
    });
    document.body.appendChild(canvas);
    this.canvas = canvas;
    this.ctx = canvas.getContext('2d');
  }

  private clearCanvas(): void {
    if (this.ctx && this.width > 0 && this.height > 0) {
      this.ctx.clearRect(0, 0, this.width, this.height);
    }
  }

  dispose(): void {
    this.particles = [];
    this.canvas?.remove();
    this.canvas = null;
    this.ctx = null;
    this.width = 0;
    this.height = 0;
  }
}
