export interface WorldRateRangeSource {
  season?: string;
  experienceMultiplier: number;
  experienceMultiplierMax?: number | null;
  dropMultiplier: number;
  dropMultiplierMax?: number | null;
  zenMultiplier: number;
  zenMultiplierMax?: number | null;
  servers: { id: number }[];
}

export interface ServerRateSource {
  id: number;
  season?: string;
  experienceRate: number;
  dropRate?: number;
  zenRate?: number;
}

export interface ResolvedWorldRates {
  expMin: number;
  expMax: number;
  dropMin: number;
  dropMax: number;
  zenMin: number;
  zenMax: number;
}

function formatRateNumber(value: number): string {
  if (!Number.isFinite(value)) return "1";
  return Number.isInteger(value) ? String(value) : String(Number(value.toFixed(2)));
}

/** Formats a single rate (`×900`) or a differing range (`×100 to ×900` / `×100 đến ×900`). */
export function formatWorldRateRange(min: number, max: number | null | undefined, language: "en" | "vi"): string {
  if (max == null || !Number.isFinite(max) || Math.abs(max - min) <= 0.0001) {
    return `×${formatRateNumber(min)}`;
  }
  const low = Math.min(min, max);
  const high = Math.max(min, max);
  const joiner = language === "vi" ? " đến " : " to ";
  return `×${formatRateNumber(low)}${joiner}×${formatRateNumber(high)}`;
}

/** Resolves live min/max EXP, Drop, and Zen rates for a world card from its servers, falling back to world fields. */
export function resolveWorldCardRates(
  world: WorldRateRangeSource,
  servers: readonly ServerRateSource[] | undefined,
): ResolvedWorldRates {
  const worldSeason = world.season ?? "s6";
  const matched = (world.servers ?? [])
    .map((srv) => servers?.find((s) => s.id === srv.id && (s.season ?? "s6") === worldSeason))
    .filter((s): s is ServerRateSource => Boolean(s));

  if (matched.length > 0) {
    const exps = matched.map((r) => r.experienceRate);
    const drops = matched.map((r) => r.dropRate ?? 1);
    const zens = matched.map((r) => r.zenRate ?? 1);
    return {
      expMin: Math.min(...exps),
      expMax: Math.max(...exps),
      dropMin: Math.min(...drops),
      dropMax: Math.max(...drops),
      zenMin: Math.min(...zens),
      zenMax: Math.max(...zens),
    };
  }

  return {
    expMin: world.experienceMultiplier,
    expMax: world.experienceMultiplierMax ?? world.experienceMultiplier,
    dropMin: world.dropMultiplier,
    dropMax: world.dropMultiplierMax ?? world.dropMultiplier,
    zenMin: world.zenMultiplier,
    zenMax: world.zenMultiplierMax ?? world.zenMultiplier,
  };
}
