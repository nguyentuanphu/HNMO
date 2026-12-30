// C1 WebGL2 2D spatial point-light grid matching contracts/client-c1-c5-and-launcher.h (CL-108).
// Layout:
// - 128x128 grid covering the 256x256 tile world (2 m = 200 world units per cell).
// - Each cell stores up to 8 closest 1-based uint16 indices into the light table (0 = empty).
// - Mobile WebGL2 fallback packs 2 RGBA16UI texels per cell (256x128).
// - Light table is RGBA32F 512x2:
//     row 0: (x, y, z, radius)
//     row 1: (r * intensity, g * intensity, b * intensity, castsCharacterShadows ? 1 : 0)

export const LIGHT_GRID_DIM = 128;
export const LIGHT_GRID_CELL_COUNT = LIGHT_GRID_DIM * LIGHT_GRID_DIM;
export const LIGHT_GRID_CELL_METERS = 2.0;
export const LIGHT_GRID_CELL_WORLD_UNITS = 200.0;
export const INV_CELL_SIZE_WORLD = 1.0 / LIGHT_GRID_CELL_WORLD_UNITS;
export const MAX_LIGHTS_PER_CELL = 8;
export const MAX_DYNAMIC_LIGHTS_PER_FRAME = 511;
export const LIGHT_TABLE_WIDTH = 512;
export const LIGHT_TABLE_HEIGHT = 2;

export interface PointLightInput {
  x: number;
  y: number;
  z: number;
  radius: number;
  r: number;
  g: number;
  b: number;
  intensity?: number;
  /** Preserves SceneLighting.h:145 shadow-caster flag in w channel. */
  castsCharacterShadows?: boolean;
}

export interface LightGridHeaderUniform {
  gridDim: number;
  activeLightCount: number;
  invCellSizeWorld: number;
  dynamicLightWrap: number;
}

export interface LightGridBuildResult {
  /** 128 * 128 * 8 uint16 indices (16 bytes per cell, 0 = empty). */
  cellGrid: Uint16Array;
  /** 256 * 128 * 4 uint16 RGBA16UI texture packing (2 texels per cell for mobile WebGL2). */
  mobileCellGrid: Uint16Array;
  /** 512 * 2 * 4 float32 RGBA32F light table (slot 0 unused/zeroed, slots 1..511 active). */
  lightTable: Float32Array;
  header: LightGridHeaderUniform;
}

/** Builds the CPU-side buffers ready for WebGL2 RGBA16UI + RGBA32F upload. */
export function buildLightGrid(lights: readonly PointLightInput[], dynamicLightWrap = 0.35): LightGridBuildResult {
  const cellGrid = new Uint16Array(LIGHT_GRID_CELL_COUNT * MAX_LIGHTS_PER_CELL);
  const lightTable = new Float32Array(LIGHT_TABLE_WIDTH * LIGHT_TABLE_HEIGHT * 4);

  const activeCount = Math.min(lights.length, MAX_DYNAMIC_LIGHTS_PER_FRAME);
  const activeLights: PointLightInput[] = [];

  // Write slots 1..activeCount into RGBA32F 512x2 table (row 0 = pos+radius, row 1 = color+shadowFlag).
  const row1Offset = LIGHT_TABLE_WIDTH * 4;
  for (let i = 0; i < activeCount; i++) {
    const src = lights[i];
    if (!src || !(src.radius > 0)) continue;
    const slot = activeLights.length + 1; // 1-based; 0 = empty
    activeLights.push(src);
    const intensity = src.intensity ?? 1.0;

    const pOff = slot * 4;
    lightTable[pOff] = src.x;
    lightTable[pOff + 1] = src.y;
    lightTable[pOff + 2] = src.z;
    lightTable[pOff + 3] = src.radius;

    const cOff = row1Offset + pOff;
    lightTable[cOff] = src.r * intensity;
    lightTable[cOff + 1] = src.g * intensity;
    lightTable[cOff + 2] = src.b * intensity;
    lightTable[cOff + 3] = src.castsCharacterShadows ? 1.0 : 0.0;
  }

  // Per-cell closest-8 accumulation using parallel squared-distance tracking.
  const cellDistSq = new Float32Array(LIGHT_GRID_CELL_COUNT * MAX_LIGHTS_PER_CELL);
  cellDistSq.fill(Number.POSITIVE_INFINITY);

  for (let i = 0; i < activeLights.length; i++) {
    const light = activeLights[i];
    const slot = i + 1;
    const r = light.radius;
    const rSq = r * r;

    const minCx = clampCell(Math.floor((light.x - r) * INV_CELL_SIZE_WORLD));
    const maxCx = clampCell(Math.floor((light.x + r) * INV_CELL_SIZE_WORLD));
    const minCz = clampCell(Math.floor((light.z - r) * INV_CELL_SIZE_WORLD));
    const maxCz = clampCell(Math.floor((light.z + r) * INV_CELL_SIZE_WORLD));

    for (let cz = minCz; cz <= maxCz; cz++) {
      const cellMinZ = cz * LIGHT_GRID_CELL_WORLD_UNITS;
      const cellMaxZ = cellMinZ + LIGHT_GRID_CELL_WORLD_UNITS;
      const centerZ = cellMinZ + LIGHT_GRID_CELL_WORLD_UNITS * 0.5;
      const nearZ = Math.max(cellMinZ, Math.min(light.z, cellMaxZ));
      const dNearZ = light.z - nearZ;
      const dCenterZ = light.z - centerZ;

      for (let cx = minCx; cx <= maxCx; cx++) {
        const cellMinX = cx * LIGHT_GRID_CELL_WORLD_UNITS;
        const cellMaxX = cellMinX + LIGHT_GRID_CELL_WORLD_UNITS;
        const nearX = Math.max(cellMinX, Math.min(light.x, cellMaxX));
        const dNearX = light.x - nearX;
        if (dNearX * dNearX + dNearZ * dNearZ > rSq) continue;

        const centerX = cellMinX + LIGHT_GRID_CELL_WORLD_UNITS * 0.5;
        const dCenterX = light.x - centerX;
        const distSq = dCenterX * dCenterX + dCenterZ * dCenterZ;

        const base = (cz * LIGHT_GRID_DIM + cx) * MAX_LIGHTS_PER_CELL;
        insertClosestLight(cellGrid, cellDistSq, base, slot, distSq);
      }
    }
  }

  return {
    cellGrid,
    mobileCellGrid: packMobileRgba16Ui(cellGrid),
    lightTable,
    header: {
      gridDim: LIGHT_GRID_DIM,
      activeLightCount: activeLights.length,
      invCellSizeWorld: INV_CELL_SIZE_WORLD,
      dynamicLightWrap,
    },
  };
}

/** Reads the 8 uint16 light slots (1-based, 0 = empty) for grid cell (cx, cz). */
export function getCellLightSlots(cellGrid: Uint16Array, cx: number, cz: number): number[] {
  if (cx < 0 || cx >= LIGHT_GRID_DIM || cz < 0 || cz >= LIGHT_GRID_DIM) {
    return [0, 0, 0, 0, 0, 0, 0, 0];
  }
  const base = (cz * LIGHT_GRID_DIM + cx) * MAX_LIGHTS_PER_CELL;
  return Array.from(cellGrid.subarray(base, base + MAX_LIGHTS_PER_CELL));
}

/** Packs 128x128x8 uint16 indices into a 256x128 RGBA16UI buffer (2 texels per cell). */
export function packMobileRgba16Ui(cellGrid: Uint16Array): Uint16Array {
  // Identical linear uint16 layout: texel (2*cx, cz) = slots [0..3], texel (2*cx+1, cz) = slots [4..7].
  return new Uint16Array(cellGrid);
}

function clampCell(value: number): number {
  return value < 0 ? 0 : value >= LIGHT_GRID_DIM ? LIGHT_GRID_DIM - 1 : value;
}

function insertClosestLight(
  grid: Uint16Array,
  distSqBuf: Float32Array,
  base: number,
  slot: number,
  distSq: number,
): void {
  const last = base + MAX_LIGHTS_PER_CELL - 1;
  if (distSq > distSqBuf[last]) return;
  if (distSq === distSqBuf[last] && grid[last] !== 0 && slot >= grid[last]) return;

  let pos = last;
  while (pos > base) {
    const prev = pos - 1;
    const prevDist = distSqBuf[prev];
    const prevSlot = grid[prev];
    const closer = distSq < prevDist || (distSq === prevDist && (prevSlot === 0 || slot < prevSlot));
    if (!closer) break;
    grid[pos] = prevSlot;
    distSqBuf[pos] = prevDist;
    pos--;
  }
  grid[pos] = slot;
  distSqBuf[pos] = distSq;
}
