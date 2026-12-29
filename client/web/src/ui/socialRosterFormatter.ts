// Deterministic Party and Guild roster status formatter (EN + VI) with safe
// code-point truncation so multi-byte Vietnamese names and emoji never split.
// Zero deps, strict TS.

export type RosterLocale = 'en' | 'vi';
export type GuildRank = 'master' | 'assistant' | 'battleMaster' | 'member';

export interface PartyMemberInput {
  name: string;
  hp: number;
  maxHp: number;
  mp: number;
  maxMp: number;
  mapName?: string;
  x?: number;
  y?: number;
  isLeader?: boolean;
  online: boolean;
}

export interface FormattedPartyMember {
  displayName: string;
  badge: string;
  hpPercent: number;
  mpPercent: number;
  locationText: string;
  statusText: string;
  online: boolean;
  isLeader: boolean;
}

export interface GuildMemberInput {
  name: string;
  rank: GuildRank;
  online: boolean;
  level?: number;
  mapName?: string;
}

export interface FormattedGuildMember {
  displayName: string;
  rank: GuildRank;
  rankLabel: string;
  statusText: string;
  online: boolean;
}

export interface FormattedGuildRoster {
  onlineCount: number;
  totalCount: number;
  summaryText: string;
  members: FormattedGuildMember[];
}

const GUILD_RANK_LABELS: Readonly<Record<GuildRank, { en: string; vi: string }>> = Object.freeze({
  master: { en: 'Guild Master', vi: 'Chủ Hội' },
  assistant: { en: 'Assistant', vi: 'Phó Hội' },
  battleMaster: { en: 'Battle Master', vi: 'Lãnh Đạo Trận' },
  member: { en: 'Member', vi: 'Thành Viên' },
});

const GUILD_RANK_ORDER: Readonly<Record<GuildRank, number>> = Object.freeze({
  master: 0,
  assistant: 1,
  battleMaster: 2,
  member: 3,
});

export function truncateCodePoints(value: string, maxCodePoints: number): string {
  const safeMax = Math.max(0, Math.trunc(maxCodePoints));
  const points = Array.from(value.trim());
  if (points.length <= safeMax) {
    return points.join('');
  }
  if (safeMax <= 1) {
    return safeMax === 1 ? '…' : '';
  }
  return `${points.slice(0, safeMax - 1).join('')}…`;
}

export function computePercent(current: number, max: number): number {
  if (!Number.isFinite(current) || !Number.isFinite(max) || max <= 0) {
    return 0;
  }
  const pct = Math.round((current / max) * 100);
  return Math.min(100, Math.max(0, pct));
}

export function formatPartyRoster(
  members: readonly PartyMemberInput[],
  locale: RosterLocale,
  maxNameLength = 16,
): FormattedPartyMember[] {
  const isVi = locale === 'vi';
  return members.map((member) => {
    const isLeader = Boolean(member.isLeader);
    const displayName = truncateCodePoints(member.name, maxNameLength);
    const badge = isLeader ? (isVi ? '[Đội trưởng]' : '[Leader]') : '';
    const hpPercent = member.online ? computePercent(member.hp, member.maxHp) : 0;
    const mpPercent = member.online ? computePercent(member.mp, member.maxMp) : 0;

    let locationText: string;
    if (!member.online) {
      locationText = isVi ? 'Ngoại tuyến' : 'Offline';
    } else if (
      member.mapName &&
      Number.isFinite(member.x) &&
      Number.isFinite(member.y)
    ) {
      const x = Math.max(0, Math.trunc(member.x as number));
      const y = Math.max(0, Math.trunc(member.y as number));
      locationText = `${member.mapName.trim()} (${x}, ${y})`;
    } else if (member.mapName) {
      locationText = member.mapName.trim();
    } else {
      locationText = isVi ? 'Không rõ vị trí' : 'Unknown location';
    }

    const statusText = member.online
      ? `HP ${hpPercent}% · MP ${mpPercent}% · ${locationText}`
      : isVi
        ? 'Ngoại tuyến'
        : 'Offline';

    return {
      displayName,
      badge,
      hpPercent,
      mpPercent,
      locationText,
      statusText,
      online: member.online,
      isLeader,
    };
  });
}

export function formatGuildRoster(
  members: readonly GuildMemberInput[],
  locale: RosterLocale,
  maxNameLength = 16,
): FormattedGuildRoster {
  const isVi = locale === 'vi';
  const sorted = [...members].sort((a, b) => {
    if (a.online !== b.online) {
      return a.online ? -1 : 1;
    }
    const rankDiff = GUILD_RANK_ORDER[a.rank] - GUILD_RANK_ORDER[b.rank];
    if (rankDiff !== 0) {
      return rankDiff;
    }
    return a.name.localeCompare(b.name);
  });

  const onlineCount = sorted.reduce((acc, m) => acc + (m.online ? 1 : 0), 0);
  const totalCount = sorted.length;
  const summaryText = isVi
    ? `Trực tuyến: ${onlineCount}/${totalCount}`
    : `Online: ${onlineCount}/${totalCount}`;

  const formattedMembers: FormattedGuildMember[] = sorted.map((m) => {
    const rankLabel = GUILD_RANK_LABELS[m.rank][locale];
    const displayName = truncateCodePoints(m.name, maxNameLength);
    let statusText: string;
    if (!m.online) {
      statusText = isVi ? 'Ngoại tuyến' : 'Offline';
    } else if (m.mapName) {
      statusText = m.level !== undefined
        ? `Lv.${Math.max(1, Math.trunc(m.level))} · ${m.mapName.trim()}`
        : m.mapName.trim();
    } else {
      statusText = isVi ? 'Trực tuyến' : 'Online';
    }
    return {
      displayName,
      rank: m.rank,
      rankLabel,
      statusText,
      online: m.online,
    };
  });

  return {
    onlineCount,
    totalCount,
    summaryText,
    members: formattedMembers,
  };
}
