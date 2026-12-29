// Season-aware chat slash-command registry and autocomplete helper (EN + VI).
// Zero deps, strict TS. Hides S9-only commands (/muun, /pentagram) on Classic/S6.3
// and Master commands (/clearmaster) on Classic.

export type ChatCommandSeason = 'classic' | 's6.3' | 's9';
export type ChatCommandLocale = 'en' | 'vi';

export interface ChatCommandDefinition {
  readonly command: string;
  readonly minSeason: ChatCommandSeason;
  readonly usageEn: string;
  readonly usageVi: string;
  readonly descriptionEn: string;
  readonly descriptionVi: string;
}

export interface ChatCommandSuggestion {
  command: string;
  usage: string;
  description: string;
}

const SEASON_RANK: Readonly<Record<ChatCommandSeason, number>> = Object.freeze({
  classic: 0,
  's6.3': 1,
  s9: 2,
});

export const CHAT_COMMANDS: readonly ChatCommandDefinition[] = Object.freeze([
  {
    command: '/post',
    minSeason: 'classic',
    usageEn: '/post <message>',
    usageVi: '/post <nội dung>',
    descriptionEn: 'Broadcast a message to the realm chat.',
    descriptionVi: 'Gửi thông báo tới toàn bộ máy chủ.',
  },
  {
    command: '/trade',
    minSeason: 'classic',
    usageEn: '/trade <player>',
    usageVi: '/trade <tên nhân vật>',
    descriptionEn: 'Send a trade request to a nearby player.',
    descriptionVi: 'Gửi lời mời giao dịch tới người chơi ở gần.',
  },
  {
    command: '/party',
    minSeason: 'classic',
    usageEn: '/party <player>',
    usageVi: '/party <tên nhân vật>',
    descriptionEn: 'Invite a player to your party.',
    descriptionVi: 'Mời người chơi vào tổ đội.',
  },
  {
    command: '/war',
    minSeason: 'classic',
    usageEn: '/war <guild>',
    usageVi: '/war <tên hội>',
    descriptionEn: 'Declare a guild war against another guild.',
    descriptionVi: 'Tuyên chiến hội với một hội khác.',
  },
  {
    command: '/reset',
    minSeason: 'classic',
    usageEn: '/reset',
    usageVi: '/reset',
    descriptionEn: 'Reset your character when eligible.',
    descriptionVi: 'Reset nhân vật khi đủ điều kiện.',
  },
  {
    command: '/pkclear',
    minSeason: 'classic',
    usageEn: '/pkclear',
    usageVi: '/pkclear',
    descriptionEn: 'Clear your PK status for a Zen fee.',
    descriptionVi: 'Xóa trạng thái PK bằng Zen.',
  },
  {
    command: '/clearmaster',
    minSeason: 's6.3',
    usageEn: '/clearmaster',
    usageVi: '/clearmaster',
    descriptionEn: 'Reset your Master Skill Tree points.',
    descriptionVi: 'Tẩy điểm Bảng Kỹ Năng Master.',
  },
  {
    command: '/muun',
    minSeason: 's9',
    usageEn: '/muun',
    usageVi: '/muun',
    descriptionEn: 'Open your Muun companion inventory.',
    descriptionVi: 'Mở kho thú đồng hành Muun.',
  },
  {
    command: '/pentagram',
    minSeason: 's9',
    usageEn: '/pentagram',
    usageVi: '/pentagram',
    descriptionEn: 'Open your Pentagram and Errtel window.',
    descriptionVi: 'Mở cửa sổ Pentagram và Errtel.',
  },
]);

export function isCommandAvailableInSeason(
  def: ChatCommandDefinition,
  season: ChatCommandSeason,
): boolean {
  return SEASON_RANK[season] >= SEASON_RANK[def.minSeason];
}

export function getCommandsForSeason(season: ChatCommandSeason): ChatCommandDefinition[] {
  return CHAT_COMMANDS.filter((def) => isCommandAvailableInSeason(def, season));
}

export function autocompleteChatCommands(
  rawInput: string,
  season: ChatCommandSeason,
  locale: ChatCommandLocale,
  limit = 6,
): ChatCommandSuggestion[] {
  const trimmed = rawInput.trimStart();
  if (!trimmed.startsWith('/')) {
    return [];
  }

  const token = trimmed.split(/\s+/)[0].toLowerCase();
  const maxItems = Math.max(0, Math.trunc(limit));
  if (maxItems === 0) {
    return [];
  }

  const isVi = locale === 'vi';
  return getCommandsForSeason(season)
    .filter((def) => def.command.startsWith(token))
    .slice(0, maxItems)
    .map((def) => ({
      command: def.command,
      usage: isVi ? def.usageVi : def.usageEn,
      description: isVi ? def.descriptionVi : def.descriptionEn,
    }));
}

export function resolveChatCommand(
  rawInput: string,
  season: ChatCommandSeason,
): ChatCommandDefinition | null {
  const trimmed = rawInput.trimStart();
  if (!trimmed.startsWith('/')) {
    return null;
  }
  const token = trimmed.split(/\s+/)[0].toLowerCase();
  const found = getCommandsForSeason(season).find((def) => def.command === token);
  return found ?? null;
}
