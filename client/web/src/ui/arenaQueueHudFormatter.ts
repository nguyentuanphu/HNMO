// Deterministic formatter (EN + VI) for Arena Realm Battle Modes (1v1, 5v5,
// Battle Royale, Guild War): queue status, rank tier badge, match result summary,
// points earned/lost, and safe handling of unknown mode or null opponent.
// Zero deps, strict TS.

export type ArenaLocale = 'en' | 'vi';

export type ArenaMode = '1v1' | '5v5' | 'battleRoyale' | 'guildWar';

export type ArenaQueueState = 'idle' | 'queued' | 'matched' | 'inMatch';

export type ArenaMatchOutcome = 'victory' | 'defeat' | 'draw';

export type ArenaRankTier = 'bronze' | 'silver' | 'gold' | 'platinum' | 'diamond' | 'master';

export interface ArenaQueueHudInput {
  mode: string;
  state: ArenaQueueState;
  waitSeconds?: number;
  rating?: number;
}

export interface FormattedArenaQueueHud {
  modeLabel: string;
  stateText: string;
  waitText: string;
  rankTier: ArenaRankTier;
  rankBadge: string;
  isKnownMode: boolean;
}

export interface ArenaMatchResultInput {
  mode: string;
  outcome: ArenaMatchOutcome;
  opponentName?: string | null;
  pointsDelta: number;
  placement?: number;
}

export interface FormattedArenaMatchResult {
  modeLabel: string;
  outcomeLabel: string;
  opponentText: string;
  pointsText: string;
  summaryText: string;
}

const MODE_LABELS: Readonly<Record<ArenaMode, { en: string; vi: string }>> = Object.freeze({
  '1v1': { en: '1v1 Duel', vi: 'Đấu đơn 1v1' },
  '5v5': { en: '5v5 Team Arena', vi: 'Đấu đội 5v5' },
  battleRoyale: { en: 'Battle Royale', vi: 'Sinh tồn' },
  guildWar: { en: 'Guild War Arena', vi: 'Đấu trường Hội' },
});

const RANK_LABELS: Readonly<Record<ArenaRankTier, { en: string; vi: string }>> = Object.freeze({
  bronze: { en: 'Bronze', vi: 'Đồng' },
  silver: { en: 'Silver', vi: 'Bạc' },
  gold: { en: 'Gold', vi: 'Vàng' },
  platinum: { en: 'Platinum', vi: 'Bạch Kim' },
  diamond: { en: 'Diamond', vi: 'Kim Cương' },
  master: { en: 'Master', vi: 'Cao Thủ' },
});

const OUTCOME_LABELS: Readonly<Record<ArenaMatchOutcome, { en: string; vi: string }>> =
  Object.freeze({
    victory: { en: 'Victory', vi: 'Chiến thắng' },
    defeat: { en: 'Defeat', vi: 'Thất bại' },
    draw: { en: 'Draw', vi: 'Hòa' },
  });

const QUEUE_STATE_LABELS: Readonly<Record<ArenaQueueState, { en: string; vi: string }>> =
  Object.freeze({
    idle: { en: 'Ready', vi: 'Sẵn sàng' },
    queued: { en: 'Searching for match…', vi: 'Đang tìm trận…' },
    matched: { en: 'Match found!', vi: 'Đã tìm thấy trận!' },
    inMatch: { en: 'In match', vi: 'Đang thi đấu' },
  });

function isKnownMode(mode: string): mode is ArenaMode {
  return Object.prototype.hasOwnProperty.call(MODE_LABELS, mode);
}

export function resolveRankTier(rating: number | undefined): ArenaRankTier {
  const safe = Number.isFinite(rating) ? Math.max(0, Math.trunc(rating as number)) : 0;
  if (safe >= 2200) return 'master';
  if (safe >= 1900) return 'diamond';
  if (safe >= 1600) return 'platinum';
  if (safe >= 1300) return 'gold';
  if (safe >= 1000) return 'silver';
  return 'bronze';
}

function formatWaitDuration(seconds: number | undefined): string {
  if (seconds === undefined || !Number.isFinite(seconds) || seconds <= 0) {
    return '00:00';
  }
  const s = Math.trunc(seconds);
  const mins = Math.floor(s / 60);
  const rem = s % 60;
  return `${String(mins).padStart(2, '0')}:${String(rem).padStart(2, '0')}`;
}

export function formatArenaQueueHud(
  input: ArenaQueueHudInput,
  locale: ArenaLocale = 'en',
): FormattedArenaQueueHud {
  const known = isKnownMode(input.mode);
  const modeLabel = known
    ? MODE_LABELS[input.mode as ArenaMode][locale]
    : locale === 'vi'
      ? 'Chế độ khác'
      : 'Unknown Mode';
  const rankTier = resolveRankTier(input.rating);
  const rankBadge = RANK_LABELS[rankTier][locale];

  return {
    modeLabel,
    stateText: QUEUE_STATE_LABELS[input.state][locale],
    waitText: formatWaitDuration(input.waitSeconds),
    rankTier,
    rankBadge,
    isKnownMode: known,
  };
}

export function formatArenaMatchResult(
  input: ArenaMatchResultInput,
  locale: ArenaLocale = 'en',
): FormattedArenaMatchResult {
  const isVi = locale === 'vi';
  const known = isKnownMode(input.mode);
  const modeLabel = known
    ? MODE_LABELS[input.mode as ArenaMode][locale]
    : isVi
      ? 'Chế độ khác'
      : 'Unknown Mode';
  const outcomeLabel = OUTCOME_LABELS[input.outcome][locale];

  const rawOpponent = (input.opponentName ?? '').trim();
  const opponentText =
    rawOpponent.length > 0
      ? rawOpponent
      : input.mode === 'battleRoyale' && Number.isFinite(input.placement)
        ? `#${Math.max(1, Math.trunc(input.placement as number))}`
        : isVi
          ? 'Đối thủ ẩn danh'
          : 'Unknown Opponent';

  const safeDelta = Number.isFinite(input.pointsDelta) ? Math.trunc(input.pointsDelta) : 0;
  const pointsText = safeDelta >= 0 ? `+${safeDelta} pts` : `${safeDelta} pts`;
  const summaryText = `${modeLabel} · ${outcomeLabel} vs ${opponentText} (${pointsText})`;

  return {
    modeLabel,
    outcomeLabel,
    opponentText,
    pointsText,
    summaryText,
  };
}
