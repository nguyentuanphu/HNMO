// Pure view-model and AE #1509 API contract types for MAFK-AM-01 Mobile AFK Companion (zero 3D canvas, EN/VI).

export type AfkLocale = 'en' | 'vi';
export type AfkActionName = 'ToggleAutoPlay' | 'SafeTown' | 'ToggleOffLevel' | 'SwitchLootFilter';

/** Matches AE #1509 MobileAfkCompanionEndpoints.cs AfkLootFeedItemDto. */
export interface AfkLootFeedItemDto {
  itemName: string;
  tooltipSummary: string;
  level: number;
  isExcellent: boolean;
  isAncient: boolean;
  isRare: boolean;
  droppedAtUtc: string;
}

/** Matches AE #1509 MobileAfkCompanionEndpoints.cs AfkAlertDto. */
export interface AfkAlertDto {
  type: 'death' | 'bag_full' | 'low_potions' | 'rare_drop' | 'upcoming_event' | string;
  message: string;
  createdAtUtc: string;
}

/** Matches AE #1509 MobileAfkCompanionEndpoints.cs AfkCompanionSummaryDto. */
export interface AfkCompanionSummaryDto {
  durationSeconds: number;
  levelsGained: number;
  resetsGained: number;
  rareDrops: string[];
  deaths: number;
  zenDelta: number;
}

/** Matches AE #1509 MobileAfkCompanionEndpoints.cs AfkCompanionStatusDto. */
export interface AfkCompanionStatusDto {
  schemaVersion: number;
  realmKey: string;
  characterName: string;
  level: number;
  reset: number;
  expPerHour: number;
  hp: number;
  maxHp: number;
  mp: number;
  maxMp: number;
  sd: number;
  maxSd: number;
  mapId: number;
  mapName: string;
  x: number;
  y: number;
  potionsLeft: number;
  freeBagSlots: number;
  autoPlayEnabled: boolean;
  offLevelEnabled: boolean;
  activeLootFilter: string;
  savedLootFilters: string[];
  summary: AfkCompanionSummaryDto;
  lootFeed: AfkLootFeedItemDto[];
  alerts: AfkAlertDto[];
}

/** Matches AE #1509 MobileAfkCompanionEndpoints.cs AfkQuickActionRequestDto. */
export interface AfkQuickActionRequestDto {
  realm: string;
  characterName?: string;
  action: AfkActionName;
  lootFilterPreset?: string;
}

/** Matches AE #1509 MobileAfkCompanionEndpoints.cs AfkQuickActionResultDto. */
export interface AfkQuickActionResultDto {
  success: boolean;
  action: string;
  appliedState: boolean;
  message: string;
}

/** Matches AE #1509 MobileAfkCompanionEndpoints.cs AfkCompanionErrorDto. */
export interface AfkCompanionErrorDto {
  error: string;
  feature?: string | null;
}

export type AfkLootFilterKey = 'all' | 'jewels' | 'excellent' | 'ancient' | 'rare';

export interface AfkCompanionLabels {
  title: string;
  subtitle: string;
  loading: string;
  refresh: string;
  signInTitle: string;
  signInBody: string;
  signInButton: string;
  unavailableTitle: string;
  noAnswer: string;
  retry: string;
  hp: string;
  mp: string;
  sd: string;
  expHr: string;
  potions: string;
  bagFree: string;
  levelLabel: string;
  autoPlayOn: string;
  autoPlayOff: string;
  offLevelOn: string;
  offLevelOff: string;
  btnToggleAuto: string;
  btnSafeTown: string;
  btnToggleOffLevel: string;
  btnLootFilter: string;
  actionSending: string;
  actionOk: string;
  actionFailed: string;
  lootFeedTitle: string;
  emptyLoot: string;
  alertsTitle: string;
  alertsEmpty: string;
  alertsPageOpenNote: string;
  tooltipClose: string;
  errorMessages: Record<string, string>;
}

export function getAfkCompanionLabels(locale: AfkLocale): AfkCompanionLabels {
  if (locale === 'vi') {
    return {
      title: 'Theo dõi Treo Máy',
      subtitle: 'Nhẹ · Không 3D · Dữ liệu trực tiếp',
      loading: 'Đang tải trạng thái nhân vật từ máy chủ…',
      refresh: 'Làm mới',
      signInTitle: 'Chưa đăng nhập',
      signInBody: 'Vui lòng đăng nhập trên website để xem nhân vật đang online và điều khiển treo máy.',
      signInButton: 'Đăng nhập trên website',
      unavailableTitle: 'Không thể lấy dữ liệu',
      noAnswer: 'Không nhận được phản hồi từ máy chủ. Không hiển thị số liệu cũ hoặc giả định.',
      retry: 'Thử lại',
      hp: 'HP',
      mp: 'MP',
      sd: 'SD',
      expHr: 'EXP/giờ',
      potions: 'Bình máu',
      bagFree: 'Ô trống',
      levelLabel: 'Cấp',
      autoPlayOn: 'Tự đánh: BẬT',
      autoPlayOff: 'Tự đánh: TẮT',
      offLevelOn: 'Treo offline: BẬT',
      offLevelOff: 'Treo offline: TẮT',
      btnToggleAuto: 'Bật/Tắt Tự đánh',
      btnSafeTown: 'Về thành an toàn',
      btnToggleOffLevel: 'Bật/Tắt Treo offline',
      btnLootFilter: 'Lọc nhặt đồ',
      actionSending: 'Đang gửi lệnh tới máy chủ…',
      actionOk: 'Máy chủ đã xác nhận:',
      actionFailed: 'Máy chủ từ chối lệnh:',
      lootFeedTitle: 'Vật phẩm vừa nhặt',
      emptyLoot: 'Chưa có vật phẩm nào được máy chủ gửi về.',
      alertsTitle: 'Cảnh báo từ máy chủ',
      alertsEmpty: 'Chưa có cảnh báo nào.',
      alertsPageOpenNote: 'Lưu ý: cảnh báo chỉ hiện khi trang này đang mở (chưa hỗ trợ thông báo đẩy khi đóng trang).',
      tooltipClose: 'Đóng',
      errorMessages: {
        unauthorized: 'Phiên đăng nhập đã hết hạn hoặc chưa đăng nhập.',
        feature_disabled: 'Tính năng Theo dõi Treo Máy đang tắt trên máy chủ này.',
        rate_limited: 'Bạn thao tác quá nhanh. Vui lòng đợi một lát rồi thử lại.',
        character_not_found: 'Không tìm thấy nhân vật đang online trên cõi này.',
        character_offline: 'Nhân vật hiện không online.',
        forbidden_other_character: 'Bạn chỉ có thể điều khiển nhân vật của chính mình.',
        offlevel_blocked_by_host_policy: 'Chủ máy chủ đã tắt treo offline ở cõi này.',
        invalid_loot_filter_preset: 'Bộ lọc nhặt đồ không hợp lệ.',
        invalid_action: 'Lệnh không được hỗ trợ.',
        unsupported_action: 'Lệnh không được hỗ trợ.',
        unavailable: 'Dịch vụ tạm thời không khả dụng.',
      },
    };
  }
  return {
    title: 'AFK Companion',
    subtitle: 'Lightweight · Zero 3D · Live data',
    loading: 'Loading character status from the server…',
    refresh: 'Refresh',
    signInTitle: 'Not signed in',
    signInBody: 'Please sign in on the website to view your online character and control AFK play.',
    signInButton: 'Sign in on website',
    unavailableTitle: 'Status unavailable',
    noAnswer: 'No answer from the server. Old or invented figures are never shown.',
    retry: 'Retry',
    hp: 'HP',
    mp: 'MP',
    sd: 'SD',
    expHr: 'EXP/hr',
    potions: 'Potions',
    bagFree: 'Free slots',
    levelLabel: 'Lv',
    autoPlayOn: 'AutoPlay: ON',
    autoPlayOff: 'AutoPlay: OFF',
    offLevelOn: 'Off-Level: ON',
    offLevelOff: 'Off-Level: OFF',
    btnToggleAuto: 'Toggle AutoPlay',
    btnSafeTown: 'Safe Town',
    btnToggleOffLevel: 'Toggle Off-Level',
    btnLootFilter: 'Loot Filter',
    actionSending: 'Waiting for server answer…',
    actionOk: 'Server confirmed:',
    actionFailed: 'Server rejected action:',
    lootFeedTitle: 'Live Loot Feed',
    emptyLoot: 'No items reported by the server yet.',
    alertsTitle: 'Server Alerts',
    alertsEmpty: 'No alerts yet.',
    alertsPageOpenNote: 'Note: alerts only appear while this page is open (background push when closed is not supported).',
    tooltipClose: 'Close',
    errorMessages: {
      unauthorized: 'Your session expired or you are not signed in.',
      feature_disabled: 'Mobile AFK Companion is turned off on this server.',
      rate_limited: 'Too many requests. Please wait a moment and try again.',
      character_not_found: 'No online character was found on this realm.',
      character_offline: 'Your character is currently offline.',
      forbidden_other_character: 'You can only control your own character.',
      offlevel_blocked_by_host_policy: 'Off-Level is disabled by the host policy for this realm.',
      invalid_loot_filter_preset: 'That loot filter preset is not valid.',
      invalid_action: 'That action is not supported.',
      unsupported_action: 'That action is not supported.',
      unavailable: 'The service is temporarily unavailable.',
    },
  };
}

export function describeAfkError(errorCode: string | null | undefined, locale: AfkLocale): string {
  const L = getAfkCompanionLabels(locale);
  if (!errorCode) return L.noAnswer;
  return L.errorMessages[errorCode] ?? errorCode;
}

export function percent(value: number, max: number): number {
  if (!Number.isFinite(value) || !Number.isFinite(max) || max <= 0) return 0;
  return Math.max(0, Math.min(100, Math.round((value / max) * 100)));
}

export function nextLootPreset(current: string, savedPresets: readonly string[]): string | null {
  const list = savedPresets.filter((p) => p && p.trim().length > 0);
  if (list.length === 0) return null;
  const idx = list.findIndex((p) => p.toLowerCase() === current.toLowerCase());
  return list[(idx + 1) % list.length];
}

export function formatExpPerHour(value: number): string {
  if (!Number.isFinite(value) || value <= 0) return '0';
  if (value >= 1_000_000) return `${(value / 1_000_000).toFixed(2)}M`;
  if (value >= 1_000) return `${(value / 1_000).toFixed(1)}K`;
  return String(Math.round(value));
}

export function buildStatusUrl(realm: string, character?: string | null): string {
  const params = new URLSearchParams();
  if (realm.trim()) params.set('realm', realm.trim().toLowerCase());
  if (character && character.trim()) params.set('character', character.trim());
  const q = params.toString();
  return q ? `/portal/afk-companion/status?${q}` : '/portal/afk-companion/status';
}
