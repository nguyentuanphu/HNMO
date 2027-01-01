// 3D Map Weather & Atmospheric Lighting Renderer (tracker 67).
// Ports the game's original weather from client/src/source/Render/Effects/ZzzEffectFireLeave.cpp:
//   - Lorencia (0):        CreateLorenciaLeaf    (World1/leaf01.tga / .jpg, alphaTest, max 80)
//   - Devias (2), Raklion (57, 58): CreateDeviasSnow (leaf01/leaf02, Glow/additive, max 80, scale 5 / 10)
//   - Noria (3):           CreateAtlanseLeaf     (World4/leaf01.tga, alphaTest, max 80 — NO lanterns)
//   - Atlans (7):          CreateAtlanseLeaf     (World8/leaf01.tga, Glow/additive, max 80 — NO rain)
//   - Icarus (10), DS (9, 32), CC (18..23, 53):
//                          CreateHeavenRain / CreateDevilSquareRain / CreateChaosCastleRain
//                          (World1/rain01.tga Glow, Plane 1x20, + rain02.tga / rain03.tga ground circles)
// Everything renders inside the 3D scene (`root`), never over UI windows, using only the game's
// original textures loaded through `loadTexture`. Zero binary assets added to the repo.

import * as THREE from 'three';
import { loadTexture } from '../bmd.js';
import { filesFolder } from '../world.js';
import type { WeatherFestivalMode, WeatherLightingProfile } from './mapWeatherFestival.js';
import { resolveWeatherLightingProfile } from './mapWeatherFestival.js';

export type AuthenticWeatherKind = 'none' | 'lorencia-leaf' | 'devias-snow' | 'noria-leaf' | 'atlans-leaf' | 'rain';

export interface AuthenticWeatherSpec {
  kind: AuthenticWeatherKind;
  /** Folder name inside Data/, e.g. 'World1', 'World3', 'World4', 'World8'. */
  primaryDir: string;
  /** Primary particle texture candidates (loaded in order until one succeeds). */
  primaryFiles: readonly string[];
  /** Optional rare secondary particle texture (Devias leaf02, 10% chance). */
  secondaryFiles?: readonly string[];
  /** Optional ground splash ring textures for rain (BITMAP_RAIN_CIRCLE). */
  splashFiles?: readonly string[];
  /** Blending mode from RenderLeaves() in ZzzEffectFireLeave.cpp. */
  glow: boolean;
  /** Desktop max particle count from MoveLeaves() in ZzzEffectFireLeave.cpp. */
  desktopCount: number;
  /** Phone / low-spec particle cap. */
  mobileCount: number;
  /** Quad width / height in world units from RenderLeaves(). */
  width: number;
  height: number;
  /** Secondary texture scale (Devias snow: 10 vs 5). */
  secondaryScale: number;
  /** Spawn height min/max above hero. */
  spawnZMin: number;
  spawnZMax: number;
  /** Base downward speed range (in world units per 25fps tick). */
  speedMin: number;
  speedMax: number;
  /** Tilt angle X in degrees (rain/snow = -30°). */
  tiltDeg: number;
  /** Associated WeatherLightingProfile mode for subtle fog modulation. */
  profileMode: WeatherFestivalMode;
}

const DEVIL_SQUARE_MAPS = new Set([9, 32]);
const CHAOS_CASTLE_MAPS = new Set([18, 19, 20, 21, 22, 23, 53]);
const RAKLION_MAPS = new Set([57, 58]);

export function resolveAuthenticWeatherSpec(mapNumber: number | null | undefined): AuthenticWeatherSpec | null {
  if (mapNumber === null || mapNumber === undefined) return null;
  const worldDir = `World${filesFolder(mapNumber)}`;

  if (mapNumber === 0) {
    return {
      kind: 'lorencia-leaf',
      primaryDir: worldDir,
      primaryFiles: ['leaf01.tga', 'leaf01.jpg'],
      glow: false,
      desktopCount: 80,
      mobileCount: 40,
      width: 6,
      height: 6,
      secondaryScale: 1,
      spawnZMin: 50,
      spawnZMax: 349,
      speedMin: 1.6,
      speedMax: 3.2,
      tiltDeg: 0,
      profileMode: 'clear',
    };
  }

  if (mapNumber === 2 || RAKLION_MAPS.has(mapNumber)) {
    return {
      kind: 'devias-snow',
      primaryDir: worldDir,
      primaryFiles: ['leaf01.jpg', 'leaf01.tga'],
      secondaryFiles: ['leaf02.jpg', 'leaf02.tga'],
      glow: true,
      desktopCount: 80,
      mobileCount: 48,
      width: 5,
      height: 5,
      secondaryScale: 2,
      spawnZMin: 200,
      spawnZMax: 399,
      speedMin: 8,
      speedMax: 23,
      tiltDeg: -30,
      profileMode: 'snow',
    };
  }

  if (mapNumber === 3) {
    return {
      kind: 'noria-leaf',
      primaryDir: worldDir,
      primaryFiles: ['leaf01.tga', 'leaf01.jpg'],
      glow: false,
      desktopCount: 80,
      mobileCount: 40,
      width: 6,
      height: 6,
      secondaryScale: 1,
      spawnZMin: 50,
      spawnZMax: 349,
      speedMin: 1.6,
      speedMax: 3.2,
      tiltDeg: 0,
      profileMode: 'clear',
    };
  }

  if (mapNumber === 7) {
    // Atlans is underwater: CreateAtlanseLeaf (glowing drifting underwater particles, NO rain).
    return {
      kind: 'atlans-leaf',
      primaryDir: worldDir,
      primaryFiles: ['leaf01.tga', 'leaf01.jpg'],
      glow: true,
      desktopCount: 80,
      mobileCount: 40,
      width: 6,
      height: 6,
      secondaryScale: 1,
      spawnZMin: 50,
      spawnZMax: 349,
      speedMin: 1.6,
      speedMax: 3.2,
      tiltDeg: 0,
      profileMode: 'clear',
    };
  }

  if (mapNumber === 10 || DEVIL_SQUARE_MAPS.has(mapNumber) || CHAOS_CASTLE_MAPS.has(mapNumber)) {
    const isChaosCastle = CHAOS_CASTLE_MAPS.has(mapNumber);
    const isDevilSquare = DEVIL_SQUARE_MAPS.has(mapNumber);
    return {
      kind: 'rain',
      primaryDir: 'World1',
      primaryFiles: ['rain01.tga'],
      splashFiles: ['rain02.tga', 'rain03.tga'],
      glow: true,
      desktopCount: isDevilSquare ? 80 : 40,
      mobileCount: isDevilSquare ? 48 : 32,
      width: 1.8,
      height: 28,
      secondaryScale: 1,
      spawnZMin: 200,
      spawnZMax: 399,
      speedMin: isChaosCastle ? 40 : 20,
      speedMax: isChaosCastle ? 79 : 43,
      tiltDeg: -30,
      profileMode: 'rain',
    };
  }

  return null;
}

export function defaultWeatherModeForMap(mapNumber: number | null | undefined): WeatherFestivalMode {
  return resolveAuthenticWeatherSpec(mapNumber)?.profileMode ?? 'clear';
}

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

/** Applies subtle fog tint/density when weather is active, or restores exact base sky/fog when off. */
export function applyWeatherFog(
  fog: FogTarget,
  baseColor: RgbLike,
  baseNear: number,
  baseFar: number,
  profile: WeatherLightingProfile,
): void {
  if (profile.mode === 'clear' || profile.fogDensityMultiplier <= 1.0) {
    fog.color.setRGB(baseColor.r, baseColor.g, baseColor.b);
    fog.near = baseNear;
    fog.far = baseFar;
    return;
  }
  const blend = 0.22;
  const r = Math.max(0, Math.min(1, baseColor.r * (1 - blend) + profile.fogTint.r * blend * 0.3));
  const g = Math.max(0, Math.min(1, baseColor.g * (1 - blend) + profile.fogTint.g * blend * 0.3));
  const b = Math.max(0, Math.min(1, baseColor.b * (1 - blend) + profile.fogTint.b * blend * 0.3));
  fog.color.setRGB(r, g, b);
  const density = Math.max(1, Math.min(1.4, profile.fogDensityMultiplier));
  fog.near = Math.round(baseNear / Math.pow(density, 0.35));
  fog.far = Math.round(baseFar / Math.pow(density, 0.2));
}

interface LeafParticle {
  x: number;
  y: number;
  z: number;
  startX: number;
  startY: number;
  startZ: number;
  vx: number;
  vy: number;
  vz: number;
  ax: number;
  ay: number;
  az: number;
  tx: number;
  ty: number;
  tz: number;
  scale: number;
  secondary: boolean;
  alpha: number;
  landed: boolean;
}

interface RainCircle {
  active: boolean;
  x: number;
  y: number;
  z: number;
  age: number;
  maxAge: number;
}

const MAX_RAIN_CIRCLES = 24;
const BASE_TICK_HZ = 25; // ZzzEffectFireLeave velocities are in world units per 25fps frame

function randRange(min: number, max: number): number {
  return min + Math.random() * (max - min);
}

async function loadFirstTexture(dirs: string[], files: readonly string[], mapNumber: number): Promise<THREE.Texture | null> {
  for (const file of files) {
    const tex = await loadTexture(dirs, file, { map: mapNumber });
    if (tex) {
      // Clone before overriding wrapping so bmd.ts's shared textureCache entry stays intact,
      // and clearMeshes() can safely dispose() the clone on every map change.
      const clone = tex.clone();
      clone.wrapS = THREE.ClampToEdgeWrapping;
      clone.wrapT = THREE.ClampToEdgeWrapping;
      clone.needsUpdate = true;
      return clone;
    }
  }
  return null;
}

export interface MapWeather3DConfig {
  enabled: boolean;
  mapNumber: number | null;
  lowSpec?: boolean;
  mobile?: boolean;
}

export interface MapWeatherFrameContext {
  heroPosition: { x: number; y: number; z: number } | null;
  heightAt: (x: number, y: number) => number;
  cameraQuaternion?: THREE.Quaternion;
}

export class MapWeatherRenderer {
  private readonly group = new THREE.Group();
  private readonly quadGeo = new THREE.PlaneGeometry(1, 1);
  private readonly circleGeo = new THREE.PlaneGeometry(1, 1);
  private readonly dummy = new THREE.Object3D();

  private primaryMesh: THREE.InstancedMesh | null = null;
  private secondaryMesh: THREE.InstancedMesh | null = null;
  private circleMesh: THREE.InstancedMesh | null = null;

  private spec: AuthenticWeatherSpec | null = null;
  private profile: WeatherLightingProfile = resolveWeatherLightingProfile({ enabled: false, mapNumber: 0, mode: 'clear' });
  private particles: LeafParticle[] = [];
  private circles: RainCircle[] = [];
  private circleCursor = 0;

  private enabled = true;
  private mapNumber: number | null = null;
  private lowSpec = false;
  private mobile = false;
  private loadToken = 0;
  private mountedParent: THREE.Object3D | null = null;
  private weatherPhase = 0;

  constructor() {
    this.group.name = 'hnmo_authentic_weather_3d';
    this.group.renderOrder = 30;
    this.circleGeo.rotateX(0); // lies flat in XY (Z-up)
  }

  get activeProfile(): WeatherLightingProfile {
    return this.profile;
  }

  get activeSpec(): AuthenticWeatherSpec | null {
    return this.spec;
  }

  get particleCount(): number {
    return this.particles.length;
  }

  attachTo(parent: THREE.Object3D): void {
    if (this.mountedParent === parent) return;
    if (this.mountedParent) this.mountedParent.remove(this.group);
    parent.add(this.group);
    this.mountedParent = parent;
  }

  private isCompactViewport(): boolean {
    if (typeof window === 'undefined') return false;
    return window.innerWidth <= 900 || window.innerHeight <= 500;
  }

  setState(next: MapWeather3DConfig): void {
    const prevKey = `${this.enabled}|${this.mapNumber}|${this.lowSpec}|${this.mobile}`;
    this.enabled = next.enabled;
    this.mapNumber = next.mapNumber;
    this.lowSpec = Boolean(next.lowSpec);
    this.mobile = next.mobile ?? this.isCompactViewport();

    const spec = next.enabled ? resolveAuthenticWeatherSpec(next.mapNumber) : null;
    this.spec = spec;
    this.profile = resolveWeatherLightingProfile({
      enabled: Boolean(spec && spec.profileMode !== 'clear'),
      mapNumber: next.mapNumber ?? 0,
      mode: spec?.profileMode ?? 'clear',
      intensity: 0.75,
      lowSpec: this.lowSpec,
      mobile: this.mobile,
    });

    if (!spec) {
      this.loadToken++;
      this.clearMeshes();
      this.particles = [];
      this.circles = [];
      this.group.visible = false;
      return;
    }

    const nextKey = `${this.enabled}|${this.mapNumber}|${this.lowSpec}|${this.mobile}`;
    if (prevKey === nextKey && this.primaryMesh) {
      this.group.visible = true;
      return;
    }

    this.group.visible = true;
    const count = this.mobile || this.lowSpec ? spec.mobileCount : spec.desktopCount;
    this.initParticles(count);
    void this.loadMeshes(spec, next.mapNumber ?? 0, count);
  }

  applyToFog(fog: FogTarget, baseColor: RgbLike, baseNear: number, baseFar: number): void {
    applyWeatherFog(fog, baseColor, baseNear, baseFar, this.profile);
  }

  resize(): void {
    const compact = this.isCompactViewport();
    if (compact !== this.mobile) {
      this.setState({ enabled: this.enabled, mapNumber: this.mapNumber, lowSpec: this.lowSpec, mobile: compact });
    }
  }

  private initParticles(count: number): void {
    this.particles = [];
    for (let i = 0; i < count; i++) {
      this.particles.push({
        x: 0, y: 0, z: 0,
        startX: 0, startY: 0, startZ: 0,
        vx: 0, vy: 0, vz: 0,
        ax: 0, ay: 0, az: 0,
        tx: 0, ty: 0, tz: 0,
        scale: 1,
        secondary: false,
        alpha: 0, // alpha 0 triggers immediate spawn around hero on first update
        landed: true,
      });
    }
    this.circles = Array.from({ length: MAX_RAIN_CIRCLES }, () => ({
      active: false, x: 0, y: 0, z: 0, age: 0, maxAge: 0.45,
    }));
    this.circleCursor = 0;
  }

  private async loadMeshes(spec: AuthenticWeatherSpec, mapNumber: number, count: number): Promise<void> {
    const token = ++this.loadToken;
    this.clearMeshes();

    const dirs = spec.primaryDir === 'World1' ? ['World1'] : [spec.primaryDir, 'World1', 'World3'];
    const primaryTex = await loadFirstTexture(dirs, spec.primaryFiles, mapNumber);
    if (token !== this.loadToken || !primaryTex) return;

    const primaryMat = new THREE.MeshBasicMaterial({
      map: primaryTex,
      transparent: true,
      depthWrite: false,
      side: THREE.DoubleSide,
      fog: false,
      blending: spec.glow ? THREE.AdditiveBlending : THREE.NormalBlending,
      alphaTest: spec.glow ? 0 : 0.15,
    });

    const primary = new THREE.InstancedMesh(this.quadGeo, primaryMat, count);
    primary.frustumCulled = false;
    primary.count = count;
    primary.renderOrder = 30;
    this.group.add(primary);
    this.primaryMesh = primary;

    if (spec.secondaryFiles?.length) {
      const secondaryTex = await loadFirstTexture(dirs, spec.secondaryFiles, mapNumber);
      if (token === this.loadToken && secondaryTex) {
        const secondaryMat = new THREE.MeshBasicMaterial({
          map: secondaryTex,
          transparent: true,
          depthWrite: false,
          side: THREE.DoubleSide,
          fog: false,
          blending: spec.glow ? THREE.AdditiveBlending : THREE.NormalBlending,
        });
        const secondary = new THREE.InstancedMesh(this.quadGeo, secondaryMat, count);
        secondary.frustumCulled = false;
        secondary.count = 0;
        secondary.renderOrder = 30;
        this.group.add(secondary);
        this.secondaryMesh = secondary;
      }
    }

    if (spec.splashFiles?.length) {
      const splashTex = await loadFirstTexture(['World1', 'World10'], spec.splashFiles, mapNumber);
      if (token === this.loadToken && splashTex) {
        const circleMat = new THREE.MeshBasicMaterial({
          map: splashTex,
          transparent: true,
          depthWrite: false,
          side: THREE.DoubleSide,
          fog: false,
          blending: THREE.AdditiveBlending,
          opacity: 0.72,
        });
        const circles = new THREE.InstancedMesh(this.circleGeo, circleMat, MAX_RAIN_CIRCLES);
        circles.frustumCulled = false;
        circles.count = 0;
        circles.renderOrder = 29;
        this.group.add(circles);
        this.circleMesh = circles;
      }
    }
  }

  private spawnParticle(p: LeafParticle, spec: AuthenticWeatherSpec, hero: { x: number; y: number; z: number }): void {
    p.x = hero.x + randRange(-800, 799);
    p.y = hero.y + randRange(-500, 899);
    p.z = hero.z + randRange(spec.spawnZMin, spec.spawnZMax);
    p.startX = p.x;
    p.startY = p.y;
    p.startZ = p.z;
    p.alpha = 1;
    p.landed = false;
    p.secondary = Boolean(spec.secondaryFiles && Math.random() < 0.1);
    p.scale = p.secondary ? spec.secondaryScale : 1;

    if (spec.kind === 'devias-snow' || spec.kind === 'rain') {
      const rainAngleDeg = spec.kind === 'rain' ? Math.sin(this.weatherPhase * 0.5 + 50) * 10 : 0;
      const tiltRad = ((spec.tiltDeg - rainAngleDeg) * Math.PI) / 180;
      const speed = randRange(spec.speedMin, spec.speedMax);
      p.vx = 0;
      p.vy = Math.sin(tiltRad) * speed;
      p.vz = -Math.cos(tiltRad) * speed;
      p.ax = tiltRad;
      p.ay = 0;
      p.az = 0;
      p.tx = 0;
      p.ty = 0;
      p.tz = 0;
    } else {
      // CreateLorenciaLeaf / CreateAtlanseLeaf
      let vx = -randRange(64, 127) * 0.1;
      if (p.y < hero.y + 100) vx = -vx + 3.2;
      p.vx = vx;
      p.vy = randRange(-16, 15) * 0.1;
      p.vz = randRange(-16, 15) * 0.1;
      p.ax = Math.random() * Math.PI * 2;
      p.ay = Math.random() * Math.PI * 2;
      p.az = Math.random() * Math.PI * 2;
      p.tx = randRange(-8, 7) * 0.1;
      p.ty = randRange(-32, 31) * 0.1;
      p.tz = randRange(-8, 7) * 0.1;
    }
  }

  private spawnRainCircle(x: number, y: number, z: number): void {
    const c = this.circles[this.circleCursor];
    this.circleCursor = (this.circleCursor + 1) % this.circles.length;
    c.active = true;
    c.x = x;
    c.y = y;
    c.z = z + 8;
    c.age = 0;
    c.maxAge = 0.35 + Math.random() * 0.2;
  }

  update(dtSeconds: number, ctx: MapWeatherFrameContext): void {
    const spec = this.spec;
    if (!this.enabled || !spec || !ctx.heroPosition || !this.primaryMesh || this.particles.length === 0) return;

    const dt = Math.max(0, Math.min(0.1, dtSeconds));
    const factor = dt * BASE_TICK_HZ;
    this.weatherPhase += dt;

    const hero = ctx.heroPosition;
    const isLeaf = spec.kind === 'lorencia-leaf' || spec.kind === 'noria-leaf' || spec.kind === 'atlans-leaf';
    const isSnow = spec.kind === 'devias-snow';
    const isRain = spec.kind === 'rain';

    let primaryIdx = 0;
    let secondaryIdx = 0;

    for (const p of this.particles) {
      if (p.alpha <= 0) {
        this.spawnParticle(p, spec, hero);
      }

      if (p.landed) {
        p.alpha -= 0.05 * factor;
        if (p.alpha <= 0) {
          this.spawnParticle(p, spec, hero);
        }
      } else {
        p.x += p.vx * factor;
        p.y += p.vy * factor;
        p.z += p.vz * factor;

        if (isLeaf) {
          p.vx += randRange(-8, 7) * 0.1 * factor;
          p.vy += randRange(-8, 7) * 0.1 * factor;
          p.vz += randRange(-8, 7) * 0.1 * factor;
          p.tx += randRange(-4, 3) * 0.02 * factor;
          p.ty += randRange(-8, 7) * 0.02 * factor;
          p.tz += randRange(-4, 3) * 0.02 * factor;
          p.ax += p.tx * factor;
          p.ay += p.ty * factor;
          p.az += p.tz * factor;
        }

        const groundZ = ctx.heightAt(p.x, p.y);
        if (p.z <= groundZ) {
          p.z = groundZ;
          if (isRain) {
            if (Math.random() < 0.35) this.spawnRainCircle(p.x, p.y, groundZ);
            this.spawnParticle(p, spec, hero);
          } else {
            p.landed = true;
          }
        } else {
          const dx = p.x - p.startX;
          const dy = p.y - p.startY;
          const dz = p.z - p.startZ;
          if (dx * dx + dy * dy + dz * dz >= 200000 * 4) {
            this.spawnParticle(p, spec, hero);
          }
        }
      }

      const d = this.dummy;
      d.position.set(p.x, p.y, p.z);
      if (isSnow && ctx.cameraQuaternion) {
        d.quaternion.copy(ctx.cameraQuaternion);
      } else if (isRain) {
        d.rotation.set(Math.PI / 2 + p.ax, 0, 0);
      } else {
        d.rotation.set(p.ax, p.ay, p.az);
      }
      const s = p.scale * (p.landed ? Math.max(0.2, p.alpha) : 1);
      d.scale.set(spec.width * s, spec.height * s, 1);
      d.updateMatrix();

      if (p.secondary && this.secondaryMesh) {
        this.secondaryMesh.setMatrixAt(secondaryIdx++, d.matrix);
      } else {
        this.primaryMesh.setMatrixAt(primaryIdx++, d.matrix);
      }
    }

    this.primaryMesh.count = primaryIdx;
    this.primaryMesh.instanceMatrix.needsUpdate = true;
    if (this.secondaryMesh) {
      this.secondaryMesh.count = secondaryIdx;
      this.secondaryMesh.instanceMatrix.needsUpdate = true;
    }

    if (this.circleMesh) {
      let cIdx = 0;
      for (const c of this.circles) {
        if (!c.active) continue;
        c.age += dt;
        if (c.age >= c.maxAge) {
          c.active = false;
          continue;
        }
        const t = c.age / c.maxAge;
        const size = 6 + t * 22;
        this.dummy.position.set(c.x, c.y, c.z);
        this.dummy.rotation.set(0, 0, 0);
        this.dummy.scale.set(size, size, 1);
        this.dummy.updateMatrix();
        this.circleMesh.setMatrixAt(cIdx++, this.dummy.matrix);
      }
      this.circleMesh.count = cIdx;
      this.circleMesh.instanceMatrix.needsUpdate = true;
    }
  }

  private clearMeshes(): void {
    for (const mesh of [this.primaryMesh, this.secondaryMesh, this.circleMesh]) {
      if (!mesh) continue;
      this.group.remove(mesh);
      const mat = mesh.material as THREE.MeshBasicMaterial;
      mat.map?.dispose();
      mat.dispose();
      mesh.dispose();
    }
    this.primaryMesh = null;
    this.secondaryMesh = null;
    this.circleMesh = null;
  }

  dispose(): void {
    this.loadToken++;
    this.clearMeshes();
    if (this.mountedParent) {
      this.mountedParent.remove(this.group);
      this.mountedParent = null;
    }
    this.quadGeo.dispose();
    this.circleGeo.dispose();
  }
}
