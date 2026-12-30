// Read-only Server Info & Rules Summary Card model (EN + VI) displaying the
// host's active Difficulty Preset (Easy / Medium / Hard / Custom), Exp/Drop/Reset
// summary, AutoPlay policy tier (Classic / Standard / Ultimate), and Hub-driven
// Community Links (Discord / Zalo). Zero deps, strict TS.

import {
  formatCommunityLinksBanner,
  type CommunityLinksConfig,
  type FormattedCommunityBanner,
} from './communityLinksBanner.js';

export type ServerCardLocale = 'en' | 'vi';

export type DifficultyPreset = 'Easy' | 'Medium' | 'Hard' | 'Custom';

export type ServerAutoPlayTier = 'Classic' | 'Standard' | 'Ultimate';

export interface ServerRulesSummaryInput {
  serverName: string;
  difficultyPreset: DifficultyPreset | string;
  expRate: number;
  dropRatePercent: number;
  resetEnabled: boolean;
  maxResets?: number | null;
  autoPlayTier: ServerAutoPlayTier | string;
  realmKey?: string;
  communityLinks?: CommunityLinksConfig | null;
}

export interface ServerRulesSummaryCard {
  readOnly: true;
  title: string;
  difficultyPreset: DifficultyPreset;
  difficultyBadge: string;
  ratesSummary: string;
  resetSummary: string;
  autoPlayBadge: string;
  autoPlayLockedOff: boolean;
  community: FormattedCommunityBanner;
}

const VALID_DIFFICULTIES: readonly DifficultyPreset[] = ['Easy', 'Medium', 'Hard', 'Custom'];

const DIFFICULTY_LABELS: Readonly<Record<DifficultyPreset, { en: string; vi: string }>> =
  Object.freeze({
    Easy: { en: 'Easy', vi: 'Dễ' },
    Medium: { en: 'Medium', vi: 'Trung bình' },
    Hard: { en: 'Hard', vi: 'Khó' },
    Custom: { en: 'Custom', vi: 'Tùy chỉnh' },
  });

function normalizeDifficulty(raw: string): DifficultyPreset {
  const lower = raw.trim().toLowerCase();
  const match = VALID_DIFFICULTIES.find((d) => d.toLowerCase() === lower);
  return match ?? 'Custom';
}

function normalizeAutoPlayTier(raw: string, realmKey?: string): ServerAutoPlayTier {
  if ((realmKey ?? '').trim().toLowerCase() === 'classic') {
    return 'Classic';
  }
  const lower = raw.trim().toLowerCase();
  if (lower === 'ultimate') return 'Ultimate';
  if (lower === 'standard') return 'Standard';
  return 'Classic';
}

function clampPositive(value: number, max: number, fallback: number): number {
  if (!Number.isFinite(value)) {
    return fallback;
  }
  return Math.min(max, Math.max(0, Math.round(value)));
}

export function buildServerRulesSummaryCard(
  input: ServerRulesSummaryInput,
  locale: ServerCardLocale = 'en',
): ServerRulesSummaryCard {
  const isVi = locale === 'vi';
  const difficultyPreset = normalizeDifficulty(input.difficultyPreset);
  const difficultyBadge = DIFFICULTY_LABELS[difficultyPreset][locale];

  const exp = clampPositive(input.expRate, 99_999, 1);
  const drop = clampPositive(input.dropRatePercent, 100, 0);
  const ratesSummary = isVi
    ? `EXP: x${exp} · Tỉ lệ rơi: ${drop}%`
    : `EXP: x${exp} · Drop: ${drop}%`;

  let resetSummary: string;
  if (!input.resetEnabled) {
    resetSummary = isVi ? 'Reset: Tắt' : 'Reset: Disabled';
  } else if (
    input.maxResets !== undefined &&
    input.maxResets !== null &&
    Number.isFinite(input.maxResets) &&
    input.maxResets > 0
  ) {
    const maxR = Math.trunc(input.maxResets);
    resetSummary = isVi ? `Reset: Bật (tối đa ${maxR})` : `Reset: Enabled (max ${maxR})`;
  } else {
    resetSummary = isVi ? 'Reset: Bật (không giới hạn)' : 'Reset: Enabled (unlimited)';
  }

  const tier = normalizeAutoPlayTier(input.autoPlayTier, input.realmKey);
  const autoPlayLockedOff = tier === 'Classic';
  const autoPlayBadge = isVi
    ? tier === 'Classic'
      ? 'AutoPlay: Tắt (Classic)'
      : `AutoPlay: ${tier}`
    : tier === 'Classic'
      ? 'AutoPlay: Locked OFF (Classic)'
      : `AutoPlay: ${tier}`;

  const community = formatCommunityLinksBanner(input.communityLinks, locale);

  return {
    readOnly: true,
    title: input.serverName.trim() || (isVi ? 'Máy chủ HNMO' : 'HNMO Realm'),
    difficultyPreset,
    difficultyBadge,
    ratesSummary,
    resetSummary,
    autoPlayBadge,
    autoPlayLockedOff,
    community,
  };
}
