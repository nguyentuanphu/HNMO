// Deterministic mapper and validator (EN + VI) for 1.1.0 Ultimate Auto-Play
// per-feature host policy (Free, VIP, HigherVIP, Disabled).
// Enforces server-authoritative defaults, clamps invalid tiers, and safely
// ignores unknown future flags. Zero deps, strict TS.

export type AutoPlayLocale = 'en' | 'vi';

export type AutoPlayTierPolicy = 'Free' | 'VIP' | 'HigherVIP' | 'Disabled';

export type PlayerVipTier = 0 | 1 | 2;

export type AutoPlayFeatureKey =
  | 'autoHunt'
  | 'autoPotion'
  | 'autoLoot'
  | 'autoBuff'
  | 'autoRepair'
  | 'autoReturnSpot'
  | 'autoParty'
  | 'offAttack';

export interface AutoPlayPolicyEvaluation {
  feature: AutoPlayFeatureKey;
  policy: AutoPlayTierPolicy;
  allowed: boolean;
  lockedReason?: 'requires-vip' | 'requires-higher-vip' | 'disabled-by-host';
  tooltip: string;
}

export type AutoPlayPolicyMap = Readonly<Record<AutoPlayFeatureKey, AutoPlayTierPolicy>>;

export const DEFAULT_AUTO_PLAY_POLICY: AutoPlayPolicyMap = Object.freeze({
  autoHunt: 'Free',
  autoPotion: 'Free',
  autoLoot: 'Free',
  autoBuff: 'Free',
  autoRepair: 'VIP',
  autoReturnSpot: 'VIP',
  autoParty: 'VIP',
  offAttack: 'HigherVIP',
});

const KNOWN_FEATURES: readonly AutoPlayFeatureKey[] = Object.freeze(
  Object.keys(DEFAULT_AUTO_PLAY_POLICY) as AutoPlayFeatureKey[],
);

const VALID_POLICIES: readonly AutoPlayTierPolicy[] = ['Free', 'VIP', 'HigherVIP', 'Disabled'];

const FEATURE_LABELS: Readonly<Record<AutoPlayFeatureKey, { en: string; vi: string }>> =
  Object.freeze({
    autoHunt: { en: 'Auto-Hunt', vi: 'Tự đánh' },
    autoPotion: { en: 'Auto-Potion', vi: 'Tự bơm máu/mana' },
    autoLoot: { en: 'Auto-Loot', vi: 'Tự nhặt đồ' },
    autoBuff: { en: 'Auto-Buff', vi: 'Tự buff' },
    autoRepair: { en: 'Auto-Repair', vi: 'Tự sửa đồ' },
    autoReturnSpot: { en: 'Auto-Return to Spot', vi: 'Tự quay lại bãi' },
    autoParty: { en: 'Auto-Party', vi: 'Tự tổ đội' },
    offAttack: { en: 'Offline Attack', vi: 'Treo máy ngoại tuyến' },
  });

function normalizePolicy(raw: unknown, fallback: AutoPlayTierPolicy): AutoPlayTierPolicy {
  if (typeof raw !== 'string') {
    return fallback;
  }
  const lower = raw.trim().toLowerCase();
  const match = VALID_POLICIES.find((p) => p.toLowerCase() === lower);
  return match ?? fallback;
}

export function clampPlayerVipTier(rawTier: number | undefined | null): PlayerVipTier {
  if (rawTier === undefined || rawTier === null || !Number.isFinite(rawTier)) {
    return 0;
  }
  const t = Math.trunc(rawTier);
  if (t >= 2) {
    return 2;
  }
  if (t >= 1) {
    return 1;
  }
  return 0;
}

export function mapHostAutoPlayPolicy(
  rawHostFlags: Readonly<Record<string, unknown>> | null | undefined,
): AutoPlayPolicyMap {
  const result: Record<AutoPlayFeatureKey, AutoPlayTierPolicy> = { ...DEFAULT_AUTO_PLAY_POLICY };
  if (!rawHostFlags || typeof rawHostFlags !== 'object') {
    return Object.freeze(result);
  }

  for (const key of KNOWN_FEATURES) {
    if (Object.prototype.hasOwnProperty.call(rawHostFlags, key)) {
      result[key] = normalizePolicy(rawHostFlags[key], DEFAULT_AUTO_PLAY_POLICY[key]);
    }
  }
  return Object.freeze(result);
}

export function evaluateAutoPlayFeature(
  feature: AutoPlayFeatureKey,
  policyMap: AutoPlayPolicyMap,
  rawVipTier: number | undefined | null,
  locale: AutoPlayLocale = 'en',
): AutoPlayPolicyEvaluation {
  const isVi = locale === 'vi';
  const label = FEATURE_LABELS[feature][locale];
  const policy = policyMap[feature] ?? DEFAULT_AUTO_PLAY_POLICY[feature];
  const vipTier = clampPlayerVipTier(rawVipTier);

  if (policy === 'Disabled') {
    return {
      feature,
      policy,
      allowed: false,
      lockedReason: 'disabled-by-host',
      tooltip: isVi
        ? `${label} đã bị máy chủ tắt.`
        : `${label} is disabled by the server.`,
    };
  }

  if (policy === 'VIP' && vipTier < 1) {
    return {
      feature,
      policy,
      allowed: false,
      lockedReason: 'requires-vip',
      tooltip: isVi
        ? `${label} yêu cầu gói VIP.`
        : `${label} requires VIP.`,
    };
  }

  if (policy === 'HigherVIP' && vipTier < 2) {
    return {
      feature,
      policy,
      allowed: false,
      lockedReason: 'requires-higher-vip',
      tooltip: isVi
        ? `${label} yêu cầu gói VIP cao cấp.`
        : `${label} requires Higher VIP.`,
    };
  }

  return {
    feature,
    policy,
    allowed: true,
    tooltip: isVi ? `${label} sẵn sàng sử dụng.` : `${label} is available.`,
  };
}

export function evaluateAllAutoPlayFeatures(
  rawHostFlags: Readonly<Record<string, unknown>> | null | undefined,
  rawVipTier: number | undefined | null,
  locale: AutoPlayLocale = 'en',
): AutoPlayPolicyEvaluation[] {
  const map = mapHostAutoPlayPolicy(rawHostFlags);
  return KNOWN_FEATURES.map((feature) => evaluateAutoPlayFeature(feature, map, rawVipTier, locale));
}
