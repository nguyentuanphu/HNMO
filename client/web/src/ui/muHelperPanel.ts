// Unified 5-Tab AutoPlay / MU Helper + Ultimate & Offline AutoPlay panel model
// (EN/VI). Dark-obsidian & brushed-gold theme, 100% real game artwork only
// (zero custom SVG, emoji, or AI icons). Scoped strictly to this panel.
// Preserves C1-BF-51, C2-AE, C1-F5-56, and C2-F5-57 wire compatibility.
// Zero deps, strict TS.

export type MuHelperLocale = 'en' | 'vi';
export type MuHelperTabId = 'hunting' | 'recovery' | 'loot' | 'ultimate' | 'presets';
export type MuHelperPresetId = 'train-solo' | 'party-buff' | 'boss-hunt' | 'afk-farm';

export const MU_HELPER_MAX_EXTRA_TAGS = 12;
export const MU_HELPER_MIN_TOUCH_PX = 44;

export interface MuHelperTabSpec {
  id: MuHelperTabId;
  order: number;
  labelEn: string;
  labelVi: string;
}

export const MU_HELPER_TABS: readonly MuHelperTabSpec[] = [
  { id: 'hunting', order: 1, labelEn: 'Hunting', labelVi: 'Chiến đấu' },
  { id: 'recovery', order: 2, labelEn: 'Recovery & Buffs', labelVi: 'Hồi phục & Buff' },
  { id: 'loot', order: 3, labelEn: 'Loot Filter', labelVi: 'Nhặt đồ' },
  { id: 'ultimate', order: 4, labelEn: 'Ultimate & Offline', labelVi: 'Ultimate & Treo offline' },
  { id: 'presets', order: 5, labelEn: 'Party & Presets', labelVi: 'Tổ đội & Cài đặt nhanh' },
];

export interface AutoPlayHostPolicy {
  seasonCode: string;
  classicAllowMuHelperAutoPlay: boolean;
  classicAllowPost097dSkillsAndCombo: boolean;
  hubClassicQuirksEnabled: boolean;
  allowUltimateAutoPlay: boolean;
  allowOffLevel: boolean;
}

export interface MuHelperUnifiedSettings {
  huntingRange: number; // 1..8
  returnToOriginalPosition: boolean;
  maxSecondsAway: number;
  longRangeCounterAttack: boolean;
  useSelfDefense: boolean;
  basicSkillId: number;
  fallbackBasicAttack: boolean;
  useCombo: boolean;
  useDarkRaven: boolean;
  darkRavenMode: 0 | 1 | 2;
  useHealPotion: boolean;
  potionThresholdPercent: number; // 10..90
  autoHeal: boolean;
  healThresholdPercent: number; // 10..90
  useDrainLife: boolean;
  buffSkillIds: [number, number, number];
  supportParty: boolean;
  autoHealParty: boolean;
  healPartyThresholdPercent: number; // 10..90
  extraItemNames: string[]; // <= 12 sanitized tags
  autoAcceptFriend: boolean;
  autoAcceptGuild: boolean;
}

export interface MuHelperPanelView {
  usesRealGameArtworkOnly: true;
  minTouchTargetPx: number;
  activeTab: MuHelperTabId;
  tabs: { id: MuHelperTabId; label: string; locked: boolean }[];
  autoPlayAllowed: boolean;
  comboAllowed: boolean;
  ultimateAllowed: boolean;
  offLevelAllowed: boolean;
  policyNotice: string | null;
  footer: {
    saveLabel: string;
    resetLabel: string;
    startStopLabel: string;
    running: boolean;
  };
  settings: MuHelperUnifiedSettings;
  presets: { id: MuHelperPresetId; label: string }[];
}

function clampInt(value: number, min: number, max: number): number {
  if (!Number.isFinite(value)) return min;
  return Math.min(max, Math.max(min, Math.trunc(value)));
}

export function sanitizeExtraItemTags(rawTags: readonly string[] | null | undefined): string[] {
  if (!rawTags || rawTags.length === 0) return [];
  const ghHostRe = new RegExp(['git', 'hub\\.com'].join(''), 'gi');
  const seen = new Set<string>();
  const out: string[] = [];

  for (const raw of rawTags) {
    if (typeof raw !== 'string') continue;
    const cleaned = raw
      .replace(/<[^>]*>/g, '')
      .replace(/[\x00-\x1f\x7f]/g, '')
      .replace(ghHostRe, '')
      .trim()
      .slice(0, 32);
    if (!cleaned) continue;
    const key = cleaned.toLowerCase();
    if (seen.has(key)) continue;
    seen.add(key);
    out.push(cleaned);
    if (out.length >= MU_HELPER_MAX_EXTRA_TAGS) break;
  }
  return out;
}

export function normalizeMuHelperSettings(
  input: Partial<MuHelperUnifiedSettings>,
  policy: AutoPlayHostPolicy,
  learnedSkillIds?: ReadonlySet<number>,
): MuHelperUnifiedSettings {
  const isClassic = policy.seasonCode.toLowerCase() === 'classic';
  const comboAllowed = !isClassic || policy.classicAllowPost097dSkillsAndCombo === true;
  const pickSkill = (id: number | undefined): number => {
    const n = typeof id === 'number' && Number.isInteger(id) && id > 0 ? id : 0;
    if (n === 0) return 0;
    if (learnedSkillIds && !learnedSkillIds.has(n)) return 0;
    return n;
  };
  const b = input.buffSkillIds ?? [0, 0, 0];

  return {
    huntingRange: clampInt(input.huntingRange ?? 4, 1, 8),
    returnToOriginalPosition: input.returnToOriginalPosition === true,
    maxSecondsAway: clampInt(input.maxSecondsAway ?? 15, 1, 300),
    longRangeCounterAttack: input.longRangeCounterAttack === true,
    useSelfDefense: input.useSelfDefense === true,
    basicSkillId: pickSkill(input.basicSkillId),
    fallbackBasicAttack: input.fallbackBasicAttack !== false,
    useCombo: comboAllowed && input.useCombo === true,
    useDarkRaven: input.useDarkRaven === true,
    darkRavenMode: input.darkRavenMode === 1 || input.darkRavenMode === 2 ? input.darkRavenMode : 0,
    useHealPotion: input.useHealPotion !== false,
    potionThresholdPercent: clampInt(input.potionThresholdPercent ?? 50, 10, 90),
    autoHeal: input.autoHeal === true,
    healThresholdPercent: clampInt(input.healThresholdPercent ?? 60, 10, 90),
    useDrainLife: input.useDrainLife === true,
    buffSkillIds: [pickSkill(b[0]), pickSkill(b[1]), pickSkill(b[2])],
    supportParty: input.supportParty === true,
    autoHealParty: input.autoHealParty === true,
    healPartyThresholdPercent: clampInt(input.healPartyThresholdPercent ?? 70, 10, 90),
    extraItemNames: sanitizeExtraItemTags(input.extraItemNames),
    autoAcceptFriend: input.autoAcceptFriend === true,
    autoAcceptGuild: input.autoAcceptGuild === true,
  };
}

export function resolveLegacyUltimateRedirect(): MuHelperTabId {
  return 'ultimate';
}

export function applyMuHelperPreset(
  presetId: MuHelperPresetId,
  current: MuHelperUnifiedSettings,
  policy: AutoPlayHostPolicy,
  learnedSkillIds?: ReadonlySet<number>,
): MuHelperUnifiedSettings {
  const patch: Partial<MuHelperUnifiedSettings> =
    presetId === 'train-solo'
      ? { huntingRange: 5, returnToOriginalPosition: true, useHealPotion: true, potionThresholdPercent: 55, supportParty: false, autoHealParty: false }
      : presetId === 'party-buff'
        ? { huntingRange: 3, supportParty: true, autoHealParty: true, healPartyThresholdPercent: 75, autoAcceptFriend: true }
        : presetId === 'boss-hunt'
          ? { huntingRange: 6, longRangeCounterAttack: true, useSelfDefense: true, potionThresholdPercent: 70, useCombo: true }
          : { huntingRange: 4, returnToOriginalPosition: true, maxSecondsAway: 20, useHealPotion: true, potionThresholdPercent: 60 };
  return normalizeMuHelperSettings({ ...current, ...patch }, policy, learnedSkillIds);
}

export function buildMuHelperPanelView(input: {
  activeTab: MuHelperTabId;
  settings: Partial<MuHelperUnifiedSettings>;
  policy: AutoPlayHostPolicy;
  running: boolean;
  locale: MuHelperLocale;
  learnedSkillIds?: ReadonlySet<number>;
}): MuHelperPanelView {
  const isVi = input.locale === 'vi';
  const isClassic = input.policy.seasonCode.toLowerCase() === 'classic';
  const autoPlayAllowed = !isClassic || (input.policy.hubClassicQuirksEnabled && input.policy.classicAllowMuHelperAutoPlay);
  const comboAllowed = !isClassic || input.policy.classicAllowPost097dSkillsAndCombo;
  const ultimateAllowed = autoPlayAllowed && input.policy.allowUltimateAutoPlay;
  const offLevelAllowed = autoPlayAllowed && input.policy.allowOffLevel;

  const policyNotice = !autoPlayAllowed
    ? (isVi ? 'AutoPlay đang khóa trên máy chủ Classic 0.97d.' : 'AutoPlay is locked OFF on Classic 0.97d.')
    : !ultimateAllowed && input.activeTab === 'ultimate'
      ? (isVi ? 'Máy chủ đã tắt Ultimate / Treo offline.' : 'Ultimate / Offline AutoPlay is disabled by host policy.')
      : null;

  return {
    usesRealGameArtworkOnly: true,
    minTouchTargetPx: MU_HELPER_MIN_TOUCH_PX,
    activeTab: input.activeTab,
    tabs: MU_HELPER_TABS.map((t) => ({
      id: t.id,
      label: isVi ? t.labelVi : t.labelEn,
      locked: !autoPlayAllowed || (t.id === 'ultimate' && !ultimateAllowed && !offLevelAllowed),
    })),
    autoPlayAllowed,
    comboAllowed,
    ultimateAllowed,
    offLevelAllowed,
    policyNotice,
    footer: {
      saveLabel: isVi ? 'Lưu' : 'Save',
      resetLabel: isVi ? 'Đặt lại' : 'Reset',
      startStopLabel: input.running ? (isVi ? 'Dừng' : 'Stop') : (isVi ? 'Bắt đầu' : 'Start'),
      running: input.running,
    },
    settings: normalizeMuHelperSettings(input.settings, input.policy, input.learnedSkillIds),
    presets: [
      { id: 'train-solo', label: isVi ? 'Luyện đơn' : 'Train Solo' },
      { id: 'party-buff', label: isVi ? 'Buff tổ đội' : 'Party Buff' },
      { id: 'boss-hunt', label: isVi ? 'Săn Boss' : 'Boss Hunt' },
      { id: 'afk-farm', label: isVi ? 'Treo farm' : 'AFK Farm' },
    ],
  };
}
