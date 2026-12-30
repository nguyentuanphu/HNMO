// Deterministic Guild War and Castle Siege HUD formatter (EN + VI) with safe
// null/unknown guild-name handling, score clamping (0..100), seal countdown, and
// XSS-safe HTML text escaping. Zero deps, strict TS.

export type SiegeLocale = 'en' | 'vi';

export type SiegePhase =
  | 'idle'
  | 'registration'
  | 'sealMark'
  | 'battle'
  | 'ended';

export type SiegeAllianceRole = 'attacker' | 'defender' | 'neutral';

export interface GuildWarHudInput {
  guildA?: string | null;
  guildB?: string | null;
  scoreA?: number;
  scoreB?: number;
  maxScore?: number;
}

export interface FormattedGuildWarHud {
  guildA: string;
  guildB: string;
  scoreA: number;
  scoreB: number;
  scoreText: string;
}

export interface CastleSiegeHudInput {
  phase: SiegePhase;
  crownHolder?: string | null;
  sealRemainingMs?: number;
  playerRole?: SiegeAllianceRole;
  attackerCount?: number;
  defenderCount?: number;
}

export interface FormattedCastleSiegeHud {
  phaseLabel: string;
  crownHolderText: string;
  sealTimerText: string;
  roleBadge: string;
  countsText: string;
}

const PHASE_LABELS: Readonly<Record<SiegePhase, { en: string; vi: string }>> = Object.freeze({
  idle: { en: 'Peacetime', vi: 'Thời bình' },
  registration: { en: 'Registration', vi: 'Đăng ký' },
  sealMark: { en: 'Seal Mark', vi: 'Đăng ký Ấn' },
  battle: { en: 'Siege Active', vi: 'Đang Công Thành' },
  ended: { en: 'Siege Ended', vi: 'Kết thúc' },
});

const ROLE_BADGES: Readonly<Record<SiegeAllianceRole, { en: string; vi: string }>> =
  Object.freeze({
    attacker: { en: 'Attacker', vi: 'Công Thành' },
    defender: { en: 'Defender', vi: 'Thủ Thành' },
    neutral: { en: 'Neutral', vi: 'Trung lập' },
  });

export function escapeHudText(raw: string): string {
  return raw
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}

export function sanitizeGuildName(
  raw: string | null | undefined,
  locale: SiegeLocale,
): string {
  const trimmed = (raw ?? '').trim();
  if (trimmed.length === 0) {
    return locale === 'vi' ? 'Chưa có hội' : 'Unclaimed';
  }
  return escapeHudText(trimmed);
}

export function clampScore(value: number | undefined, maxScore = 100): number {
  const cap = Number.isFinite(maxScore) ? Math.min(100, Math.max(1, Math.trunc(maxScore))) : 100;
  if (value === undefined || !Number.isFinite(value)) {
    return 0;
  }
  return Math.min(cap, Math.max(0, Math.trunc(value)));
}

export function formatSealTimer(remainingMs: number | undefined): string {
  if (remainingMs === undefined || !Number.isFinite(remainingMs) || remainingMs <= 0) {
    return '00:00';
  }
  const totalSec = Math.ceil(remainingMs / 1000);
  const minutes = Math.floor(totalSec / 60);
  const seconds = totalSec % 60;
  return `${String(minutes).padStart(2, '0')}:${String(seconds).padStart(2, '0')}`;
}

export function formatGuildWarHud(
  input: GuildWarHudInput,
  locale: SiegeLocale = 'en',
): FormattedGuildWarHud {
  const guildA = sanitizeGuildName(input.guildA, locale);
  const guildB = sanitizeGuildName(input.guildB, locale);
  const cap = input.maxScore ?? 100;
  const scoreA = clampScore(input.scoreA, cap);
  const scoreB = clampScore(input.scoreB, cap);

  return {
    guildA,
    guildB,
    scoreA,
    scoreB,
    scoreText: `${guildA} ${scoreA} - ${scoreB} ${guildB}`,
  };
}

export function formatCastleSiegeHud(
  input: CastleSiegeHudInput,
  locale: SiegeLocale = 'en',
): FormattedCastleSiegeHud {
  const isVi = locale === 'vi';
  const phaseLabel = PHASE_LABELS[input.phase][locale];
  const crownName = sanitizeGuildName(input.crownHolder, locale);
  const crownHolderText = isVi ? `Giữ Vương Miện: ${crownName}` : `Crown Holder: ${crownName}`;
  const sealTimerText = formatSealTimer(input.sealRemainingMs);
  const roleBadge = ROLE_BADGES[input.playerRole ?? 'neutral'][locale];
  const attackers = Math.max(0, Number.isFinite(input.attackerCount) ? Math.trunc(input.attackerCount as number) : 0);
  const defenders = Math.max(0, Number.isFinite(input.defenderCount) ? Math.trunc(input.defenderCount as number) : 0);
  const countsText = isVi
    ? `Công: ${attackers} · Thủ: ${defenders}`
    : `ATK: ${attackers} · DEF: ${defenders}`;

  return {
    phaseLabel,
    crownHolderText,
    sealTimerText,
    roleBadge,
    countsText,
  };
}
