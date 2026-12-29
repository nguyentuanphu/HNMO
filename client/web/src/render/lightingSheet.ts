// C3 declarative lighting sheet & world overlay loader/validator (CL-110w).
// Matches audits-and-designs/scaffolding-110/contracts/client-lighting-and-shows.schema.json
// ($defs/lightingSheet & $defs/worldOverlay). Presentation-layer only.

export type RgbTuple = [number, number, number];
export type TileBox = [number, number, number, number];
export type HallWhere = 'any' | 'safe' | 'indoors' | 'safe_indoors';
export type WeatherKind = 'clear' | 'rain' | 'snow' | 'ash' | 'leaves' | 'fog';

export interface LightingSheet {
  schemaVersion?: 1;
  azimuth?: number;
  elevation?: number;
  sun_colour?: RgbTuple;
  sun_strength?: number;
  sky_colour?: RgbTuple;
  horizon_paleness?: number;
  ground_colour?: RgbTuple;
  ambient_strength?: number;
  exposure?: number;
  dust_colour?: RgbTuple;
  dust_density?: number;
  shadow_range?: number;
  shadow_bias_metres?: number;
  shadow_normal_bias?: number;
  lamp_strength?: number;
  glow_strength?: number;
  flame_strength?: number;
  metal_gain?: number;
  bloom_threshold?: number;
  bloom_knee?: number;
  bloom_strength?: number;
  ssao_radius?: number;
  ssao_strength?: number;
  contrast?: number;
  saturation?: number;
  vibrance?: number;
  vignette?: number;
  sharpen?: number;
  split?: number;
  tint_low?: RgbTuple;
  tint_high?: RgbTuple;
  water_flow?: number;
  ground_wet?: number;
  ground_cracks?: number;
  lava_light?: number;
  grass_root_colour?: RgbTuple;
  grass_tip_colour?: RgbTuple;
  grass_through_colour?: RgbTuple;
}

export interface HallZone {
  name: string;
  box: TileBox;
  lightingOverlay?: string;
  music?: string;
  dim?: number;
  reverb?: boolean;
  where?: HallWhere;
}

export interface WeatherOverlay {
  kind: WeatherKind;
  peak?: number;
  u_groundWet?: number;
  u_grassWake?: number;
  lightingOverlay?: string;
}

export interface AbyssOverlay {
  enabled?: boolean;
  u_abyssCut?: number;
  rimStrength?: number;
  colour?: RgbTuple;
}

export interface WorldOverlay {
  schemaVersion?: 1;
  world: string;
  map: number;
  weather?: WeatherOverlay;
  halls?: HallZone[];
  abyss?: AbyssOverlay;
}

export interface ValidationResult<T> {
  ok: boolean;
  value?: T;
  errors: string[];
}

const LIGHTING_ALLOWED_KEYS = new Set([
  'schemaVersion',
  'azimuth', 'elevation',
  'sun_colour', 'sun_strength',
  'sky_colour', 'horizon_paleness',
  'ground_colour', 'ambient_strength',
  'exposure',
  'dust_colour', 'dust_density',
  'shadow_range', 'shadow_bias_metres', 'shadow_normal_bias',
  'lamp_strength', 'glow_strength', 'flame_strength', 'metal_gain',
  'bloom_threshold', 'bloom_knee', 'bloom_strength',
  'ssao_radius', 'ssao_strength',
  'contrast', 'saturation', 'vibrance', 'vignette', 'sharpen', 'split',
  'tint_low', 'tint_high',
  'water_flow', 'ground_wet', 'ground_cracks', 'lava_light',
  'grass_root_colour', 'grass_tip_colour', 'grass_through_colour',
]);

const RGB_KEYS = new Set([
  'sun_colour', 'sky_colour', 'ground_colour', 'dust_colour',
  'tint_low', 'tint_high',
  'grass_root_colour', 'grass_tip_colour', 'grass_through_colour',
]);

const NUMBER_RANGES: Record<string, [number, number]> = {
  azimuth: [-Infinity, Infinity],
  elevation: [-90, 90],
  sun_strength: [0, Infinity],
  horizon_paleness: [0, 1],
  ambient_strength: [0, Infinity],
  exposure: [0.05, 16],
  dust_density: [0, Infinity],
  shadow_range: [1, Infinity],
  shadow_bias_metres: [0, Infinity],
  shadow_normal_bias: [0, Infinity],
  lamp_strength: [0, Infinity],
  glow_strength: [0, Infinity],
  flame_strength: [0, Infinity],
  metal_gain: [0, Infinity],
  bloom_threshold: [0, Infinity],
  bloom_knee: [0, 1],
  bloom_strength: [0, Infinity],
  ssao_radius: [0, Infinity],
  ssao_strength: [0, Infinity],
  contrast: [-Infinity, Infinity],
  saturation: [0, Infinity],
  vibrance: [-Infinity, Infinity],
  vignette: [0, 1],
  sharpen: [0, 2],
  split: [0, 1],
  water_flow: [0, Infinity],
  ground_wet: [0, 1],
  ground_cracks: [0, 1],
  lava_light: [0, Infinity],
};

const WEATHER_KINDS = new Set<WeatherKind>(['clear', 'rain', 'snow', 'ash', 'leaves', 'fog']);
const HALL_WHERE = new Set<HallWhere>(['any', 'safe', 'indoors', 'safe_indoors']);
const WORLD_PATTERN = /^[a-z0-9_-]{1,48}$/;

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isFiniteNumber(value: unknown): value is number {
  return typeof value === 'number' && Number.isFinite(value);
}

function checkRgb(value: unknown, path: string, errors: string[]): void {
  if (!Array.isArray(value) || value.length !== 3) {
    errors.push(`${path}: must be a 3-number [r, g, b] array`);
    return;
  }
  for (let i = 0; i < 3; i++) {
    if (!isFiniteNumber(value[i]) || value[i] < 0) {
      errors.push(`${path}[${i}]: must be a finite number >= 0`);
    }
  }
}

function checkTileBox(value: unknown, path: string, errors: string[]): void {
  if (!Array.isArray(value) || value.length !== 4) {
    errors.push(`${path}: must be a 4-integer [x0, y0, x1, y1] array`);
    return;
  }
  for (let i = 0; i < 4; i++) {
    const n = value[i];
    if (!Number.isInteger(n) || (n as number) < 0 || (n as number) > 255) {
      errors.push(`${path}[${i}]: must be an integer in [0, 255]`);
    }
  }
}

/** Validates a parsed JSON object against `$defs/lightingSheet`. */
export function validateLightingSheet(raw: unknown): ValidationResult<LightingSheet> {
  const errors: string[] = [];
  if (!isPlainObject(raw)) {
    return { ok: false, errors: ['root: lighting sheet must be a JSON object'] };
  }

  for (const key of Object.keys(raw)) {
    if (!LIGHTING_ALLOWED_KEYS.has(key)) {
      errors.push(`${key}: unknown property (additionalProperties is false)`);
      continue;
    }
    const val = raw[key];
    if (key === 'schemaVersion') {
      if (val !== 1) errors.push('schemaVersion: must equal 1');
    } else if (RGB_KEYS.has(key)) {
      checkRgb(val, key, errors);
    } else if (key in NUMBER_RANGES) {
      const [min, max] = NUMBER_RANGES[key];
      if (!isFiniteNumber(val)) {
        errors.push(`${key}: must be a finite number`);
      } else if (val < min || val > max) {
        errors.push(`${key}: must be in [${min}, ${max}]`);
      }
    }
  }

  return errors.length === 0 ? { ok: true, value: raw as LightingSheet, errors } : { ok: false, errors };
}

/** Validates a parsed JSON object against `$defs/worldOverlay`. */
export function validateWorldOverlay(raw: unknown): ValidationResult<WorldOverlay> {
  const errors: string[] = [];
  if (!isPlainObject(raw)) {
    return { ok: false, errors: ['root: world overlay must be a JSON object'] };
  }

  const allowed = new Set(['schemaVersion', 'world', 'map', 'weather', 'halls', 'abyss']);
  for (const key of Object.keys(raw)) {
    if (!allowed.has(key)) errors.push(`${key}: unknown property (additionalProperties is false)`);
  }

  if ('schemaVersion' in raw && raw.schemaVersion !== 1) {
    errors.push('schemaVersion: must equal 1');
  }
  if (typeof raw.world !== 'string' || !WORLD_PATTERN.test(raw.world)) {
    errors.push('world: must match ^[a-z0-9_-]{1,48}$');
  }
  if (!Number.isInteger(raw.map) || (raw.map as number) < 0) {
    errors.push('map: must be an integer >= 0');
  }

  if ('weather' in raw) {
    const w = raw.weather;
    if (!isPlainObject(w)) {
      errors.push('weather: must be an object');
    } else {
      const wKeys = new Set(['kind', 'peak', 'u_groundWet', 'u_grassWake', 'lightingOverlay']);
      for (const k of Object.keys(w)) {
        if (!wKeys.has(k)) errors.push(`weather.${k}: unknown property`);
      }
      if (typeof w.kind !== 'string' || !WEATHER_KINDS.has(w.kind as WeatherKind)) {
        errors.push('weather.kind: must be one of clear|rain|snow|ash|leaves|fog');
      }
      if ('peak' in w && (!isFiniteNumber(w.peak) || w.peak < 0 || w.peak > 1)) {
        errors.push('weather.peak: must be in [0, 1]');
      }
      if ('u_groundWet' in w && (!isFiniteNumber(w.u_groundWet) || w.u_groundWet < 0 || w.u_groundWet > 1)) {
        errors.push('weather.u_groundWet: must be in [0, 1]');
      }
      if ('u_grassWake' in w && (!isFiniteNumber(w.u_grassWake) || w.u_grassWake < 0 || w.u_grassWake > 2)) {
        errors.push('weather.u_grassWake: must be in [0, 2]');
      }
    }
  }

  if ('halls' in raw) {
    if (!Array.isArray(raw.halls)) {
      errors.push('halls: must be an array');
    } else {
      const hKeys = new Set(['name', 'box', 'lightingOverlay', 'music', 'dim', 'reverb', 'where']);
      for (let i = 0; i < raw.halls.length; i++) {
        const h = raw.halls[i];
        const p = `halls[${i}]`;
        if (!isPlainObject(h)) {
          errors.push(`${p}: must be an object`);
          continue;
        }
        for (const k of Object.keys(h)) {
          if (!hKeys.has(k)) errors.push(`${p}.${k}: unknown property`);
        }
        if (typeof h.name !== 'string' || h.name.length < 1 || h.name.length > 64) {
          errors.push(`${p}.name: must be a non-empty string (<= 64 chars)`);
        }
        checkTileBox(h.box, `${p}.box`, errors);
        if ('dim' in h && (!isFiniteNumber(h.dim) || h.dim < 0 || h.dim > 1)) {
          errors.push(`${p}.dim: must be in [0, 1]`);
        }
        if ('reverb' in h && typeof h.reverb !== 'boolean') {
          errors.push(`${p}.reverb: must be a boolean`);
        }
        if ('where' in h && (typeof h.where !== 'string' || !HALL_WHERE.has(h.where as HallWhere))) {
          errors.push(`${p}.where: must be one of any|safe|indoors|safe_indoors`);
        }
      }
    }
  }

  if ('abyss' in raw) {
    const a = raw.abyss;
    if (!isPlainObject(a)) {
      errors.push('abyss: must be an object');
    } else {
      const aKeys = new Set(['enabled', 'u_abyssCut', 'rimStrength', 'colour']);
      for (const k of Object.keys(a)) {
        if (!aKeys.has(k)) errors.push(`abyss.${k}: unknown property`);
      }
      if ('enabled' in a && typeof a.enabled !== 'boolean') errors.push('abyss.enabled: must be a boolean');
      if ('u_abyssCut' in a && !isFiniteNumber(a.u_abyssCut)) errors.push('abyss.u_abyssCut: must be a finite number');
      if ('rimStrength' in a && (!isFiniteNumber(a.rimStrength) || a.rimStrength < 0 || a.rimStrength > 1)) {
        errors.push('abyss.rimStrength: must be in [0, 1]');
      }
      if ('colour' in a) checkRgb(a.colour, 'abyss.colour', errors);
    }
  }

  return errors.length === 0 ? { ok: true, value: raw as unknown as WorldOverlay, errors } : { ok: false, errors };
}

/** Merges a base lighting sheet with an optional overlay (e.g. hall or weather override). */
export function mergeLightingSheet(base: LightingSheet, overlay?: LightingSheet | null): LightingSheet {
  if (!overlay) return { ...base };
  return { ...base, ...overlay };
}

/** Parses and validates a JSON string as a `LightingSheet`. */
export function parseLightingSheetJson(jsonText: string): ValidationResult<LightingSheet> {
  try {
    return validateLightingSheet(JSON.parse(jsonText));
  } catch (err) {
    return { ok: false, errors: [`json: ${(err as Error).message}`] };
  }
}

/** Checks whether tile coordinate (x, y) falls inside a hall zone box [x0, y0, x1, y1]. */
export function findActiveHall(overlay: WorldOverlay | null | undefined, tileX: number, tileY: number): HallZone | null {
  if (!overlay?.halls?.length) return null;
  for (const hall of overlay.halls) {
    const [x0, y0, x1, y1] = hall.box;
    if (tileX >= x0 && tileX <= x1 && tileY >= y0 && tileY <= y1) return hall;
  }
  return null;
}
