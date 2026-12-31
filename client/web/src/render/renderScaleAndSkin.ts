// C4 decoupled render scale (0.50/0.67/0.85/1.00) with 1.0x UI, vector/steel HUD skin
// token validator ($defs/hudSkin), and selection outline gating (CL-111w).

export const RENDER_SCALE_TIERS = [0.5, 0.67, 0.85, 1.0] as const;
export type RenderScaleTier = (typeof RENDER_SCALE_TIERS)[number];
export type HudSkinTheme = 'vector' | 'steel';

export interface DecoupledTargetSize {
  /** Scaled 3D scene backing-store width (always >= 1). */
  sceneWidth: number;
  /** Scaled 3D scene backing-store height (always >= 1). */
  sceneHeight: number;
  /** Clamped tier actually applied to the 3D target. */
  renderScale: RenderScaleTier;
  /** Native UI overlay width (always 1.0x). */
  uiWidth: number;
  /** Native UI overlay height (always 1.0x). */
  uiHeight: number;
  /** Always 1.0 — UI never blurs with render scale. */
  uiScale: 1;
}

export interface HudSkinTokens {
  version: 1;
  theme: HudSkinTheme;
  tokens: Record<string, string>;
}

export interface SelectionOutlineDecision {
  draw: boolean;
  colour: readonly [number, number, number, number];
  widthPx: number;
}

const RGBA_HEX_PATTERN = /^#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?$/;
const HUD_SKIN_THEMES = new Set<HudSkinTheme>(['vector', 'steel']);

/** Snaps any requested render scale to the nearest supported C4 tier. */
export function snapRenderScale(requested: number): RenderScaleTier {
  if (!Number.isFinite(requested)) return 1.0;
  let best: RenderScaleTier = 1.0;
  let bestDist = Infinity;
  for (const tier of RENDER_SCALE_TIERS) {
    const dist = Math.abs(requested - tier);
    if (dist < bestDist) {
      bestDist = dist;
      best = tier;
    }
  }
  return best;
}

/** Computes decoupled 3D target pixels while keeping HUD/UI at exact 1.0x native pixels. */
export function computeDecoupledTargetSize(
  nativeWidth: number,
  nativeHeight: number,
  requestedScale: number,
  devicePixelRatio = 1,
): DecoupledTargetSize {
  const dpr = Number.isFinite(devicePixelRatio) && devicePixelRatio > 0 ? devicePixelRatio : 1;
  const uiWidth = Math.max(1, Math.round(Math.max(1, nativeWidth) * dpr));
  const uiHeight = Math.max(1, Math.round(Math.max(1, nativeHeight) * dpr));
  const renderScale = snapRenderScale(requestedScale);
  return {
    sceneWidth: Math.max(1, Math.round(uiWidth * renderScale)),
    sceneHeight: Math.max(1, Math.round(uiHeight * renderScale)),
    renderScale,
    uiWidth,
    uiHeight,
    uiScale: 1,
  };
}

/** Validates vector/steel HUD skin tokens against `$defs/hudSkin`. */
export function validateHudSkinTokens(raw: unknown): { ok: boolean; value?: HudSkinTokens; errors: string[] } {
  const errors: string[] = [];
  if (typeof raw !== 'object' || raw === null || Array.isArray(raw)) {
    return { ok: false, errors: ['root: hud skin must be a JSON object'] };
  }
  const obj = raw as Record<string, unknown>;
  if (obj.version !== 1) errors.push('version: must equal 1');
  if (typeof obj.theme !== 'string' || !HUD_SKIN_THEMES.has(obj.theme as HudSkinTheme)) {
    errors.push('theme: must be "vector" or "steel"');
  }
  if (typeof obj.tokens !== 'object' || obj.tokens === null || Array.isArray(obj.tokens)) {
    errors.push('tokens: must be an object mapping token names to #RRGGBB[AA] hex strings');
  } else {
    for (const [k, v] of Object.entries(obj.tokens as Record<string, unknown>)) {
      if (typeof v !== 'string' || !RGBA_HEX_PATTERN.test(v)) {
        errors.push(`tokens.${k}: must match ^#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?$`);
      }
    }
  }
  return errors.length === 0 ? { ok: true, value: obj as unknown as HudSkinTokens, errors } : { ok: false, errors };
}

/** Gates C4 selection outline: drawn only when enabled AND entity is hovered or targeted. */
export function resolveSelectionOutline(options: {
  enabled: boolean;
  hovered: boolean;
  targeted: boolean;
  hostile?: boolean;
  widthPx?: number;
}): SelectionOutlineDecision {
  const active = options.enabled && (options.hovered || options.targeted);
  const widthPx = Math.max(1, Math.min(4, options.widthPx ?? (options.targeted ? 2.5 : 1.5)));
  if (!active) {
    return { draw: false, colour: [0, 0, 0, 0], widthPx };
  }
  // Hostile targets highlight warm red-amber; neutral/NPC/friendly highlight gold.
  const colour: readonly [number, number, number, number] = options.hostile
    ? [1.0, 0.32, 0.24, 0.95]
    : [0.95, 0.78, 0.38, 0.9];
  return { draw: true, colour, widthPx };
}
