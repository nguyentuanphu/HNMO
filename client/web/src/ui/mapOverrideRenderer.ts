// Lightweight, fail-closed renderer/applier for server-verified map-override.json
// payloads (HNMO-MAP-OVERRIDE-V1). Contains ZERO authoring, brush, or preset
// editor code — only runtime validation and pure map/object application.
// Zero deps, strict TS.

export const MAP_OVERRIDE_DOMAIN = 'HNMO-MAP-OVERRIDE-V1';
export const MAP_OVERRIDE_MAX_BYTES = 32_768;
export const MAP_GRID_SIZE = 256;
export const CLASSIC_MAX_MAP_ID = 16;
export const OBJECT_SCALE_MIN = 0.25;
export const OBJECT_SCALE_MAX = 4.0;

export type MapOverrideTileFlag = 'pk_free' | 'safezone' | 'wall' | 'wall_blocked' | 'restore_vanilla';
export type MapOverrideObjectOp = 'hide' | 'swap' | 'place';

export interface Vec3 {
  x: number;
  y: number;
  z: number;
}

export interface TileOverride {
  x1: number;
  y1: number;
  x2: number;
  y2: number;
  flag: MapOverrideTileFlag;
  borderOnly?: boolean;
}

export interface ObjectOverride {
  op: MapOverrideObjectOp;
  instanceRef: string;
  objectId: number;
  position?: Vec3;
  rotation?: Vec3;
  scale?: number;
  tintRgb?: string;
}

export interface VerifiedMapOverridePayload {
  schemaVersion: 1;
  domain: typeof MAP_OVERRIDE_DOMAIN;
  mapId: number;
  revision: number;
  seasonCode: string;
  presetId?: string;
  sha256?: string;
  tileOverrides: TileOverride[];
  objectOverrides: ObjectOverride[];
}

export interface MapOverrideValidationContext {
  enabled: boolean;
  expectedMapId: number;
  seasonCode: string;
  allowedObjectIds?: ReadonlySet<number>;
}

export type MapOverrideParseResult =
  | { ok: true; payload: VerifiedMapOverridePayload; byteSize: number }
  | { ok: false; reason: string; fallback: 'vanilla' };

export interface MapObjectInstance {
  instanceRef: string;
  objectId: number;
  position: Vec3;
  rotation: Vec3;
  scale: number;
  tintRgb?: string;
}

export interface TerrainFlagBits {
  SAFEZONE: number;
  WALL: number;
  PK_FREE: number;
}

const VALID_FLAGS: ReadonlySet<string> = new Set(['pk_free', 'safezone', 'wall', 'wall_blocked', 'restore_vanilla']);
const VALID_OPS: ReadonlySet<string> = new Set(['hide', 'swap', 'place']);
const HEX_COLOR_RE = /^#[0-9a-fA-F]{6}$/;

function isValidTileCoord(value: unknown): value is number {
  return typeof value === 'number' && Number.isInteger(value) && value >= 0 && value < MAP_GRID_SIZE;
}

function isValidVec3(value: unknown): value is Vec3 {
  if (!value || typeof value !== 'object') return false;
  const v = value as Record<string, unknown>;
  return (
    typeof v.x === 'number' && Number.isFinite(v.x)
    && typeof v.y === 'number' && Number.isFinite(v.y)
    && typeof v.z === 'number' && Number.isFinite(v.z)
  );
}

function utf8ByteLength(text: string): number {
  return new TextEncoder().encode(text).byteLength;
}

export function parseMapOverridePayload(
  rawJson: string | null | undefined,
  context: MapOverrideValidationContext,
): MapOverrideParseResult {
  if (!context.enabled) {
    return { ok: false, reason: 'feature-disabled', fallback: 'vanilla' };
  }
  if (typeof rawJson !== 'string' || rawJson.trim().length === 0) {
    return { ok: false, reason: 'empty-payload', fallback: 'vanilla' };
  }

  const byteSize = utf8ByteLength(rawJson);
  if (byteSize > MAP_OVERRIDE_MAX_BYTES) {
    return { ok: false, reason: 'payload-too-large', fallback: 'vanilla' };
  }

  let parsed: unknown;
  try {
    parsed = JSON.parse(rawJson);
  } catch {
    return { ok: false, reason: 'invalid-json', fallback: 'vanilla' };
  }

  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
    return { ok: false, reason: 'invalid-root', fallback: 'vanilla' };
  }

  const p = parsed as Record<string, unknown>;
  const schemaVersion = p.schemaVersion ?? 1;
  const domain = p.domain ?? MAP_OVERRIDE_DOMAIN;
  if (schemaVersion !== 1 || domain !== MAP_OVERRIDE_DOMAIN) {
    return { ok: false, reason: 'invalid-domain-or-version', fallback: 'vanilla' };
  }

  const mapId = p.mapId;
  if (typeof mapId !== 'number' || !Number.isInteger(mapId) || mapId < 0 || mapId !== context.expectedMapId) {
    return { ok: false, reason: 'map-id-mismatch', fallback: 'vanilla' };
  }

  const isClassic = context.seasonCode.toLowerCase() === 'classic';
  if (isClassic && mapId > CLASSIC_MAX_MAP_ID) {
    return { ok: false, reason: 'classic-map-out-of-range', fallback: 'vanilla' };
  }

  const revision = p.revision;
  if (typeof revision !== 'number' || !Number.isInteger(revision) || revision < 0) {
    return { ok: false, reason: 'invalid-revision', fallback: 'vanilla' };
  }

  const rawTiles = Array.isArray(p.tileOverrides) ? p.tileOverrides : [];
  const tileOverrides: TileOverride[] = [];
  for (const item of rawTiles) {
    if (!item || typeof item !== 'object') {
      return { ok: false, reason: 'invalid-tile-entry', fallback: 'vanilla' };
    }
    const t = item as Record<string, unknown>;
    if (
      !isValidTileCoord(t.x1)
      || !isValidTileCoord(t.y1)
      || !isValidTileCoord(t.x2)
      || !isValidTileCoord(t.y2)
      || typeof t.flag !== 'string'
      || !VALID_FLAGS.has(t.flag)
    ) {
      return { ok: false, reason: 'invalid-tile-bounds-or-flag', fallback: 'vanilla' };
    }
    tileOverrides.push({
      x1: Math.min(t.x1, t.x2),
      y1: Math.min(t.y1, t.y2),
      x2: Math.max(t.x1, t.x2),
      y2: Math.max(t.y1, t.y2),
      flag: t.flag as MapOverrideTileFlag,
      ...(t.borderOnly === true ? { borderOnly: true } : {}),
    });
  }

  const rawObjects = Array.isArray(p.objectOverrides) ? p.objectOverrides : [];
  const objectOverrides: ObjectOverride[] = [];
  for (const item of rawObjects) {
    if (!item || typeof item !== 'object') {
      return { ok: false, reason: 'invalid-object-entry', fallback: 'vanilla' };
    }
    const o = item as Record<string, unknown>;
    if (
      typeof o.op !== 'string'
      || !VALID_OPS.has(o.op)
      || typeof o.instanceRef !== 'string'
      || o.instanceRef.trim().length === 0
      || typeof o.objectId !== 'number'
      || !Number.isInteger(o.objectId)
      || o.objectId < 0
    ) {
      return { ok: false, reason: 'invalid-object-header', fallback: 'vanilla' };
    }

    if (context.allowedObjectIds && !context.allowedObjectIds.has(o.objectId)) {
      return { ok: false, reason: 'object-not-allowlisted', fallback: 'vanilla' };
    }

    const scale = o.scale;
    if (scale !== undefined) {
      if (typeof scale !== 'number' || !Number.isFinite(scale) || scale < OBJECT_SCALE_MIN || scale > OBJECT_SCALE_MAX) {
        return { ok: false, reason: 'invalid-object-scale', fallback: 'vanilla' };
      }
    }

    if (o.position !== undefined && !isValidVec3(o.position)) {
      return { ok: false, reason: 'invalid-object-position', fallback: 'vanilla' };
    }
    if (o.rotation !== undefined && !isValidVec3(o.rotation)) {
      return { ok: false, reason: 'invalid-object-rotation', fallback: 'vanilla' };
    }
    if (o.tintRgb !== undefined && (typeof o.tintRgb !== 'string' || !HEX_COLOR_RE.test(o.tintRgb))) {
      return { ok: false, reason: 'invalid-object-tint', fallback: 'vanilla' };
    }

    objectOverrides.push({
      op: o.op as MapOverrideObjectOp,
      instanceRef: o.instanceRef.trim(),
      objectId: o.objectId,
      ...(o.position !== undefined ? { position: o.position as Vec3 } : {}),
      ...(o.rotation !== undefined ? { rotation: o.rotation as Vec3 } : {}),
      ...(scale !== undefined ? { scale } : {}),
      ...(o.tintRgb !== undefined ? { tintRgb: (o.tintRgb as string).toUpperCase() } : {}),
    });
  }

  return {
    ok: true,
    byteSize,
    payload: {
      schemaVersion: 1,
      domain: MAP_OVERRIDE_DOMAIN,
      mapId,
      revision,
      seasonCode: context.seasonCode,
      ...(typeof p.presetId === 'string' ? { presetId: p.presetId } : {}),
      ...(typeof p.sha256 === 'string' ? { sha256: p.sha256 } : {}),
      tileOverrides,
      objectOverrides,
    },
  };
}

/**
 * Applies verified PK/Safezone/Wall tile overrides onto a COPY of the base
 * 256x256 terrain flag array so reverting to vanilla never loses base data.
 */
export function applyTileOverrides(
  baseFlags: Uint8Array,
  tileOverrides: readonly TileOverride[],
  bits: TerrainFlagBits,
): Uint8Array {
  const out = new Uint8Array(baseFlags);
  for (const ov of tileOverrides) {
    if (ov.flag === 'restore_vanilla') continue;
    const bit = ov.flag === 'safezone'
      ? bits.SAFEZONE
      : (ov.flag === 'wall' || ov.flag === 'wall_blocked')
        ? bits.WALL
        : bits.PK_FREE;
    for (let y = ov.y1; y <= ov.y2; y++) {
      for (let x = ov.x1; x <= ov.x2; x++) {
        if (ov.borderOnly && x !== ov.x1 && x !== ov.x2 && y !== ov.y1 && y !== ov.y2) {
          continue;
        }
        const idx = y * MAP_GRID_SIZE + x;
        if (idx >= 0 && idx < out.length) {
          out[idx] |= bit;
        }
      }
    }
  }
  return out;
}

/**
 * Applies verified hide/swap/place 3D object overrides on map enter.
 * In Office PC / Low-Spec mode, optional tintRgb lighting is dropped while
 * geometry placement and safezone/PK truth remain intact.
 */
export function applyObjectOverrides(
  baseObjects: readonly MapObjectInstance[],
  objectOverrides: readonly ObjectOverride[],
  options: { lowSpec?: boolean } = {},
): MapObjectInstance[] {
  const lowSpec = options.lowSpec === true;
  const hidden = new Set<string>();
  const swaps = new Map<string, ObjectOverride>();
  const placed: MapObjectInstance[] = [];

  for (const ov of objectOverrides) {
    if (ov.op === 'hide') {
      hidden.add(ov.instanceRef);
    } else if (ov.op === 'swap') {
      swaps.set(ov.instanceRef, ov);
    } else if (ov.op === 'place') {
      placed.push({
        instanceRef: ov.instanceRef,
        objectId: ov.objectId,
        position: ov.position ? { ...ov.position } : { x: 0, y: 0, z: 0 },
        rotation: ov.rotation ? { ...ov.rotation } : { x: 0, y: 0, z: 0 },
        scale: ov.scale ?? 1,
        ...(!lowSpec && ov.tintRgb ? { tintRgb: ov.tintRgb } : {}),
      });
    }
  }

  const result: MapObjectInstance[] = [];
  for (const obj of baseObjects) {
    if (hidden.has(obj.instanceRef)) continue;
    const swap = swaps.get(obj.instanceRef);
    if (swap) {
      result.push({
        instanceRef: obj.instanceRef,
        objectId: swap.objectId,
        position: swap.position ? { ...swap.position } : { ...obj.position },
        rotation: swap.rotation ? { ...swap.rotation } : { ...obj.rotation },
        scale: swap.scale ?? obj.scale,
        ...(!lowSpec && swap.tintRgb ? { tintRgb: swap.tintRgb } : {}),
      });
    } else {
      result.push({ ...obj, position: { ...obj.position }, rotation: { ...obj.rotation } });
    }
  }

  return result.concat(placed);
}

export type TupleOrVec3 = [number, number, number] | Vec3;

function toVec3(v: TupleOrVec3): Vec3 {
  return Array.isArray(v) ? { x: v[0], y: v[1], z: v[2] } : { ...v };
}

function fromVec3(v: Vec3, asTuple: boolean): TupleOrVec3 {
  return asTuple ? [v.x, v.y, v.z] : { ...v };
}

export interface WorldDataLike {
  flags: Uint16Array;
  objects: {
    type: number;
    position: TupleOrVec3;
    angle: TupleOrVec3;
    scale: number;
  }[];
}

const DEFAULT_TERRAIN_BITS: TerrainFlagBits = {
  SAFEZONE: 0x01,
  WALL: 0x04,
  PK_FREE: 0x20,
};

/** Applies a verified Map Studio payload onto loaded WorldData in place (fail-closed copy on tiles). */
export function applyMapOverrideToWorldData(
  data: WorldDataLike,
  payload: VerifiedMapOverridePayload,
  options: { lowSpec?: boolean } = {},
): boolean {
  let changed = false;
  if (payload.tileOverrides.length > 0 && data.flags.length >= MAP_GRID_SIZE * MAP_GRID_SIZE) {
    const baseBytes = new Uint8Array(data.flags.length);
    for (let i = 0; i < baseBytes.length; i++) baseBytes[i] = data.flags[i] & 0xff;
    const nextBytes = applyTileOverrides(baseBytes, payload.tileOverrides, DEFAULT_TERRAIN_BITS);
    for (let i = 0; i < nextBytes.length; i++) {
      data.flags[i] = (data.flags[i] & ~0xff) | nextBytes[i];
    }
    changed = true;
  }

  if (payload.objectOverrides.length > 0) {
    const useTuple = data.objects.length === 0 || Array.isArray(data.objects[0]?.position);
    const baseObjects: MapObjectInstance[] = data.objects.map((o, i) => ({
      instanceRef: `obj_${String(i).padStart(6, '0')}`,
      objectId: o.type,
      position: toVec3(o.position),
      rotation: toVec3(o.angle),
      scale: o.scale,
    }));
    const updated = applyObjectOverrides(baseObjects, payload.objectOverrides, options);
    data.objects = updated.map((o) => ({
      type: o.objectId,
      position: fromVec3(o.position, useTuple),
      angle: fromVec3(o.rotation, useTuple),
      scale: o.scale,
    }));
    changed = true;
  }

  return changed;
}

/** Fetches and applies verified Map Studio overrides for a map; falls back silently to vanilla. */
export async function fetchAndApplyMapOverride(
  mapNumber: number,
  seasonCode: string,
  data: WorldDataLike,
  options: { lowSpec?: boolean } = {},
): Promise<boolean> {
  try {
    const res = await fetch(
      `/portal/maps/${Math.trunc(mapNumber)}/override.json?season=${encodeURIComponent(seasonCode)}`,
      { cache: 'no-store', credentials: 'same-origin' },
    );
    if (!res.ok) return false;
    const raw = await res.text();
    let enabled = true;
    try {
      const probe = JSON.parse(raw) as { enabled?: boolean; isVanilla?: boolean };
      if (probe.enabled === false || probe.isVanilla === true) return false;
    } catch {
      return false;
    }
    const parsed = parseMapOverridePayload(raw, {
      enabled,
      expectedMapId: mapNumber,
      seasonCode,
    });
    if (!parsed.ok) return false;
    return applyMapOverrideToWorldData(data, parsed.payload, options);
  } catch {
    return false;
  }
}
