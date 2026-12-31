// C2 PBR material defaults, staggered sky cubemap reflection probe scheduler,
// and terrain batch tuple key builder (CL-109w).
// Matches audits-and-designs/scaffolding-110/contracts/client-c1-c5-and-launcher.h.

export const PbrMaterialFlags = {
  None: 0,
  HasNormalMap: 1 << 0,
  HasOrmMap: 1 << 1, // R=Occlusion, G=Roughness, B=Metallic
  HasEmissive: 1 << 2,
  UsesReflectionProbe: 1 << 3,
  IsAlphaCutout: 1 << 4,
} as const;

export interface PbrMaterialUniform {
  normalScale: number;
  defaultOcclusion: number;
  defaultRoughness: number;
  defaultMetallic: number;
  flags: number;
  metalGain: number;
}

export const REFLECTION_PROBE_CONFIG = {
  faceResolution: 128,
  filteredMipCount: 5,
  faceUpdateEveryFrames: 2, // 1 face every 2 frames
  filterUpdateEveryFrames: 14, // filter pass every 14th frame
  faceCount: 6,
} as const;

export const UNUSED_TERRAIN_LAYER = 0xffff;
export const TERRAIN_FLAG_HAS_WATER = 1 << 0;
export const TERRAIN_FLAG_HAS_ABYSS_CUT = 1 << 1;

export interface TerrainTileInput {
  tileIndex: number;
  noGround?: boolean;
  baseLayerId: number;
  overlay1LayerId?: number | null;
  overlay2LayerId?: number | null;
  hasWater?: boolean;
  hasAbyssCut?: boolean;
}

export interface TerrainBatch {
  key: string;
  baseLayerId: number;
  overlay1LayerId: number;
  overlay2LayerId: number;
  flags: number;
  tileIndices: number[];
}

export interface ProbeFrameAction {
  renderFace: number | null;
  runFilterPass: boolean;
}

/** Returns contract-exact PBR defaults (`normalScale=0`, `AO=1`, `roughness=0.85`, `metallic=0`). */
export function defaultPbrMaterial(overrides: Partial<PbrMaterialUniform> = {}): PbrMaterialUniform {
  return {
    normalScale: 0.0,
    defaultOcclusion: 1.0,
    defaultRoughness: 0.85,
    defaultMetallic: 0.0,
    flags: PbrMaterialFlags.None,
    metalGain: 1.0,
    ...overrides,
  };
}

/** Schedules amortized sky cubemap updates: 1 face every 2 frames, filter pass every 14th frame. */
export function stepReflectionProbe(frameIndex: number): ProbeFrameAction {
  if (!Number.isInteger(frameIndex) || frameIndex < 0) {
    return { renderFace: null, runFilterPass: false };
  }
  const renderFace =
    frameIndex % REFLECTION_PROBE_CONFIG.faceUpdateEveryFrames === 0
      ? Math.floor(frameIndex / REFLECTION_PROBE_CONFIG.faceUpdateEveryFrames) % REFLECTION_PROBE_CONFIG.faceCount
      : null;
  const runFilterPass =
    frameIndex > 0 && frameIndex % REFLECTION_PROBE_CONFIG.filterUpdateEveryFrames === 0;
  return { renderFace, runFilterPass };
}

/** Groups visible terrain tiles into 1-3 layer draw batches, culling `noGround` tiles. */
export function buildTerrainBatches(tiles: readonly TerrainTileInput[]): TerrainBatch[] {
  const byKey = new Map<string, TerrainBatch>();
  for (const t of tiles) {
    if (t.noGround) continue;
    const base = t.baseLayerId & 0xffff;
    const o1 = t.overlay1LayerId == null ? UNUSED_TERRAIN_LAYER : t.overlay1LayerId & 0xffff;
    const o2 = t.overlay2LayerId == null ? UNUSED_TERRAIN_LAYER : t.overlay2LayerId & 0xffff;
    const flags =
      (t.hasWater ? TERRAIN_FLAG_HAS_WATER : 0) |
      (t.hasAbyssCut ? TERRAIN_FLAG_HAS_ABYSS_CUT : 0);
    const key = `${base}|${o1}|${o2}|${flags}`;
    let batch = byKey.get(key);
    if (!batch) {
      batch = { key, baseLayerId: base, overlay1LayerId: o1, overlay2LayerId: o2, flags, tileIndices: [] };
      byKey.set(key, batch);
    }
    batch.tileIndices.push(t.tileIndex);
  }
  return Array.from(byKey.values()).sort((a, b) => (a.key < b.key ? -1 : a.key > b.key ? 1 : 0));
}
