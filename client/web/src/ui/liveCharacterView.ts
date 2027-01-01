// "Watch live" / "Xem trực tiếp" on the account page: state, bag, loot, map, history and safe controls of a character (i311).

import { buildLiveItemTooltipLines, createLiveItemTile, formatLiveItemTitle, liveInventoryBackUrl, type LiveItemSnapshot, type LiveLanguage } from './liveItemArt.js';
import { createLiveMap, type LiveMapEntity, type LiveMapState } from './liveMap.js';
import { mountLivePushAlertsControl, type LiveAlertKind } from './livePushAlerts.js';
import { createLiveTabs } from './liveTabs.js';

export type LiveLootFilter = 'all' | 'rare' | 'excellent' | 'ancient' | 'jewels';

export type LivePortalEndpoint =
  | 'state'
  | 'control'
  | 'minimap'
  | 'loot'
  | 'history'
  | 'alerts/state'
  | 'alerts/subscribe'
  | 'alerts/unsubscribe'
  | 'spectate'
  | 'stream';

/** Builds the canonical Portal.cs `/portal/account/live/*` URL with optional `season` and `character` query params. */
export function buildLivePortalUrl(
  endpoint: LivePortalEndpoint,
  options: { season?: string | null; characterName?: string | null } = {},
): string {
  const params = new URLSearchParams();
  const season = options.season?.trim();
  if (season) params.set('season', season);
  if (endpoint === 'stream' || endpoint === 'spectate') {
    const characterName = options.characterName?.trim();
    if (characterName) params.set('character', characterName);
  }
  const query = params.toString();
  return query ? `/portal/account/live/${endpoint}?${query}` : `/portal/account/live/${endpoint}`;
}

export interface LiveApiItemSnapshot {
  slot?: number;
  gridX?: number;
  gridY?: number;
  width?: number;
  height?: number;
  group: number;
  index?: number;
  number?: number;
  level?: number;
  durability?: number;
  maxDurability?: number;
  isStackable?: boolean;
  hasSkill?: boolean;
  hasLuck?: boolean;
  optionLevel?: number;
  additionalLevel?: number;
  excellentFlags?: number;
  isExcellent?: boolean;
  ancientSet?: string | null;
  ancientBonus?: number;
  isAncient?: boolean;
  harmonyOption?: string | null;
  harmonyEn?: string | null;
  harmonyVi?: string | null;
  socketCount?: number;
  socketOptions?: readonly string[];
  socketsEn?: readonly string[];
  socketsVi?: readonly string[];
  isJewel?: boolean;
  rarity?: string;
  nameEn?: string;
  nameVi?: string | null;
  options?: readonly string[];
  optionsEn?: readonly string[];
  optionsVi?: readonly string[];
  serial?: string | null;
  dataPack?: string;
}

export interface LiveApiStateResponse {
  realm?: string;
  character: {
    characterName: string;
    realm?: string;
    mode?: 'offlevel' | 'offtrade' | 'online' | 'offline' | string;
    level: number;
    masterLevel?: number;
    mapId?: number;
    mapName?: string;
    mapNameVi?: string | null;
    x?: number;
    y?: number;
    currentHealth: number;
    maxHealth: number;
    currentMana: number;
    maxMana: number;
    currentZen: number;
    pickupEnabled?: boolean;
    expGained?: number;
    expPerHour?: number;
    zenGained?: number;
    zenSpent?: number;
    kills?: number;
    deaths?: number;
    timeRemainingSeconds?: number | null;
    timeRemainingSource?: string;
    offlineTimeEnding?: boolean;
    updatedUtc?: string;
    rareDrops?: number;
    healingPotions?: number;
    experiencePercent?: number | null;
    huntingArea?: { x: number; y: number; range: number } | null;
  };
  bag?: {
    cols?: number;
    rows?: number;
    usedSlots?: number;
    totalSlots?: number;
    full?: boolean;
    items?: readonly LiveApiItemSnapshot[];
  } | null;
  isAlive?: boolean;
  vipLevel?: number;
  offline?: { pickupEnabled?: boolean } | null;
}

export interface LiveApiMinimapResponse {
  mapId?: number;
  mapName?: string;
  mapNameVi?: string | null;
  centerX?: number;
  centerY?: number;
  markers?: readonly { kind: string; x: number; y: number; label?: string | null; labelVi?: string | null }[];
  updatedUtc?: string;
}

export interface LiveApiLootResponse {
  filter?: string;
  items?: readonly LiveApiLootEntry[];
}

export interface LiveApiLootEntry {
  timestampUtc?: string;
  filterTags?: readonly string[];
  item: LiveApiItemSnapshot;
  sequence?: number;
}

export interface LiveApiAlert {
  type: string;
  titleEn: string;
  titleVi: string;
  bodyEn: string;
  bodyVi: string;
}

export interface LiveApiHistoryResponse {
  realm?: string;
  characterName?: string;
  days?: readonly {
    dateSydney: string;
    expGained: number;
    zenGained?: number;
    zenSpent: number;
    kills?: number;
    deaths?: number;
    rareDrops?: number;
    activeSeconds: number;
  }[];
}

export interface LiveLootEntry {
  atIso: string;
  item: LiveItemSnapshot;
  sequence?: number;
  filterTags?: readonly string[];
}

export interface LiveHistorySession {
  startedAtIso: string;
  endedAtIso?: string | null;
  dateSydney?: string;
  season: string;
  characterName: string;
  durationMinutes: number;
  expGained: number;
  zenGained?: number;
  zenSpent: number;
  kills?: number;
  deaths?: number;
  rareDrops?: number;
}

export interface LiveCharacterStateSnapshot {
  enabled: boolean;
  season: string;
  characterName: string;
  mode?: 'offlevel' | 'offtrade' | 'online' | 'offline' | string;
  isAlive?: boolean;
  vipLevel?: number;
  isOffLevel: boolean;
  pickupEnabled: boolean;
  level: number;
  masterLevel?: number;
  resets?: number;
  className?: string;
  classNameVi?: string;
  hp: number;
  maxHp: number;
  mp: number;
  maxMp: number;
  expPerHour: number;
  expGained?: number;
  kills?: number;
  deaths?: number;
  zenGained?: number;
  rareDrops?: number;
  healingPotions?: number;
  experiencePercent?: number | null;
  zen: number;
  zenRunwaySeconds: number | null;
  offlineTimeEnding?: boolean;
  vapidPublicKey?: string | null;
  canControl?: boolean;
  canSeeMap?: boolean;
  canPush?: boolean;
  bagCols?: number;
  bagRows?: number;
  bagUsedSlots?: number;
  bagTotalSlots?: number;
  bagFull?: boolean;
  lootFilter?: LiveLootFilter;
  initialAlertEvents?: readonly string[];
  disabledReasonEn?: string;
  disabledReasonVi?: string;
  /** The error code behind the reason. */
  disabledCode?: string;
  map: LiveMapState;
  inventory: readonly LiveItemSnapshot[];
  lootRing: readonly LiveLootEntry[];
  history30d: readonly LiveHistorySession[];
}

export interface LiveStreamEvents {
  onState: (state: LiveApiStateResponse) => void;
  onMinimap: (minimap: LiveApiMinimapResponse) => void;
  onLoot: (loot: readonly LiveApiLootEntry[]) => void;
  onAlert: (alert: LiveApiAlert) => void;
  onEnd: (errorCode?: string) => void;
}

const MAX_LOOT = 200;

/** A character without live data, with the reason. The history and the alerts still work for one which isn't in the game. */
export function emptyLiveSnapshot(season: string, characterName: string, reasonEn: string, reasonVi: string, code?: string): LiveCharacterStateSnapshot {
  return {
    enabled: false,
    season,
    characterName,
    isOffLevel: false,
    pickupEnabled: false,
    level: 0,
    hp: 0,
    maxHp: 1,
    mp: 0,
    maxMp: 1,
    expPerHour: 0,
    zen: 0,
    zenRunwaySeconds: null,
    canPush: false,
    map: { mapNumber: 0, mapNameEn: '', mapNameVi: '', heroX: 0, heroY: 0, entities: [] },
    inventory: [],
    lootRing: [],
    history30d: [],
    disabledReasonEn: reasonEn,
    disabledReasonVi: reasonVi,
    disabledCode: code,
  };
}

export interface LiveCharacterTransport {
  getLanguage: () => LiveLanguage;
  getCharacters?: () => readonly string[];
  fetchState: (season?: string, characterName?: string) => Promise<LiveCharacterStateSnapshot | null>;
  fetchLoot?: (season: string, characterName: string, filter: LiveLootFilter) => Promise<LiveLootEntry[]>;
  sendSafeControl: (payload: {
    season: string;
    characterName: string;
    action: 'toggle_pickup' | 'return_to_town' | 'stop_offlevel';
    pickupEnabled?: boolean;
    confirm?: boolean;
  }) => Promise<{ ok: boolean; errorCode?: string; messageEn?: string; messageVi?: string }>;
  subscribePush: (payload: {
    season: string;
    characterName: string;
    endpoint: string;
    p256dh: string;
    auth: string;
    language: LiveLanguage;
    events: LiveAlertKind[];
  }) => Promise<void>;
  unsubscribePush: (endpoint: string, characterName?: string, season?: string) => Promise<void>;
  subscribeStream?: (season: string, characterName: string, events: LiveStreamEvents) => () => void;
  confirmAction?: (text: string) => boolean;
  /** The name which the host gave the season. */
  getSeasonName?: (season: string) => string;
  /** The open tab in the address of the page, so that it stays open after a reload. */
  readTab?: () => string;
  writeTab?: (tab: string) => void;
  /** Asks whether the live picture may be opened; a browser doesn't say why a WebSocket was refused. */
  checkWatch?: (season: string, characterName: string) => Promise<{ ok: boolean; messageEn?: string; messageVi?: string }>;
  /** Loads the live picture; only called when its tab is opened. */
  loadWatch?: () => Promise<{ mountLiveWatch: MountLiveWatch }>;
}

/** Shows the live picture of a character. It calls `onEnd` once when the view ends by itself, never after `dispose`. */
export type MountLiveWatch = (host: HTMLElement, options: {
  realm: string;
  character: string;
  getLanguage: () => LiveLanguage;
  onEnd: (errorCode?: string) => void;
}) => { dispose: () => void };

/** Normalizes a backend `LiveItemSnapshot` (using `index`, `optionLevel`, `options`, etc.) into UI artwork metadata. */
export function normalizeLiveApiItem(raw: LiveApiItemSnapshot): LiveItemSnapshot {
  const optLevel = raw.additionalLevel ?? (
    raw.optionLevel && raw.optionLevel > 0
      ? (raw.optionLevel <= 7 ? raw.optionLevel * 4 : raw.optionLevel)
      : 0
  );
  const rarity = (raw.rarity ?? '').toLowerCase();
  const isExcellent = Boolean(raw.isExcellent ?? ((raw.excellentFlags ?? 0) > 0 || rarity === 'excellent'));
  const isAncient = Boolean(raw.isAncient ?? (raw.ancientSet || (raw.ancientBonus ?? 0) > 0 || rarity === 'ancient'));
  return {
    group: raw.group ?? 0,
    number: raw.index ?? raw.number ?? 0,
    level: raw.level ?? 0,
    slot: raw.slot,
    gridX: raw.gridX,
    gridY: raw.gridY,
    width: raw.width,
    height: raw.height,
    durability: raw.durability,
    maxDurability: raw.maxDurability,
    isStackable: Boolean(raw.isStackable),
    nameEn: raw.nameEn || `Item ${raw.group}:${raw.index ?? raw.number ?? 0}`,
    nameVi: raw.nameVi ?? null,
    isAncient,
    isExcellent,
    hasSkill: Boolean(raw.hasSkill),
    hasLuck: Boolean(raw.hasLuck),
    additionalLevel: optLevel,
    optionsEn: raw.optionsEn ?? raw.options ?? [],
    optionsVi: raw.optionsVi,
    socketsEn: raw.socketsEn ?? raw.socketOptions ?? [],
    socketsVi: raw.socketsVi,
    harmonyEn: raw.harmonyEn ?? raw.harmonyOption ?? null,
    harmonyVi: raw.harmonyVi ?? null,
    serial: raw.serial ?? null,
  };
}

export function normalizeLiveMinimap(
  minimap: LiveApiMinimapResponse | null | undefined,
  character?: LiveApiStateResponse['character'],
): LiveMapState {
  const mapNumber = minimap?.mapId ?? character?.mapId ?? 0;
  const mapNameEn = minimap?.mapName || character?.mapName || String(mapNumber);
  // The server also sends the character itself as a player, at the centre.
  const markers = [...minimap?.markers ?? []];
  const self = markers.findIndex(marker => marker.kind.toLowerCase() === 'player' && marker.x === minimap?.centerX && marker.y === minimap?.centerY);
  if (self >= 0) markers.splice(self, 1);
  return {
    mapNumber,
    mapNameEn,
    mapNameVi: minimap?.mapNameVi || character?.mapNameVi || mapNameEn,
    heroX: minimap?.centerX ?? character?.x ?? 0,
    heroY: minimap?.centerY ?? character?.y ?? 0,
    entities: markers
      .map(marker => {
        const kind = marker.kind.toLowerCase();
        return {
          kind: (kind === 'monster' || kind === 'drop' ? kind : 'player') as LiveMapEntity['kind'],
          x: marker.x,
          y: marker.y,
          nameEn: marker.label ?? undefined,
          nameVi: marker.labelVi ?? marker.label ?? undefined,
        };
      }),
  };
}

export function normalizeLiveLootEntries(loot: readonly LiveApiLootEntry[] | null | undefined): LiveLootEntry[] {
  return (loot ?? []).map(entry => ({
    atIso: entry.timestampUtc ?? '',
    filterTags: entry.filterTags,
    sequence: entry.sequence,
    item: normalizeLiveApiItem(entry.item),
  }));
}

export function normalizeLiveHistoryDays(
  history: LiveApiHistoryResponse | null | undefined,
  fallbackSeason: string,
  fallbackCharacterName: string,
): LiveHistorySession[] {
  const realm = history?.realm || fallbackSeason;
  const characterName = history?.characterName || fallbackCharacterName;
  return (history?.days ?? []).map(day => ({
    startedAtIso: day.dateSydney,
    dateSydney: day.dateSydney,
    season: realm,
    characterName,
    durationMinutes: Math.round((day.activeSeconds ?? 0) / 60),
    expGained: day.expGained ?? 0,
    zenGained: day.zenGained ?? 0,
    zenSpent: day.zenSpent ?? 0,
    kills: day.kills ?? 0,
    deaths: day.deaths ?? 0,
    rareDrops: day.rareDrops ?? 0,
  }));
}

/** Joins the answers of the server into what the page shows. */
export function normalizeLivePortalState(params: {
  state: LiveApiStateResponse;
  minimap?: LiveApiMinimapResponse | null;
  loot?: LiveApiLootResponse | null;
  history?: LiveApiHistoryResponse | null;
  seasonFallback?: string;
  resets?: number;
  className?: string;
  classNameVi?: string;
  vapidPublicKey?: string | null;
  canControl?: boolean;
  canSeeMap?: boolean;
  canPush?: boolean;
  lootFilter?: LiveLootFilter;
  initialAlertEvents?: readonly string[];
}): LiveCharacterStateSnapshot {
  const { state } = params;
  const ch = state.character;
  const season = state.realm || ch.realm || params.seasonFallback || 's6';
  const mode = (ch.mode ?? 'offline').toLowerCase();
  const isOffLevel = mode === 'offlevel' || mode === 'offtrade';

  return {
    enabled: true,
    season,
    characterName: ch.characterName,
    mode,
    isAlive: state.isAlive ?? true,
    vipLevel: state.vipLevel ?? 0,
    isOffLevel,
    pickupEnabled: Boolean(state.offline?.pickupEnabled ?? ch.pickupEnabled ?? true),
    level: ch.level ?? 0,
    masterLevel: ch.masterLevel ?? 0,
    resets: params.resets,
    className: params.className,
    classNameVi: params.classNameVi,
    hp: ch.currentHealth ?? 0,
    maxHp: Math.max(1, ch.maxHealth ?? 1),
    mp: ch.currentMana ?? 0,
    maxMp: Math.max(1, ch.maxMana ?? 1),
    expPerHour: ch.expPerHour ?? 0,
    expGained: ch.expGained ?? 0,
    kills: ch.kills ?? 0,
    deaths: ch.deaths ?? 0,
    zenGained: ch.zenGained ?? 0,
    rareDrops: ch.rareDrops ?? 0,
    healingPotions: ch.healingPotions ?? 0,
    experiencePercent: ch.experiencePercent ?? null,
    zen: ch.currentZen ?? 0,
    zenRunwaySeconds: ch.timeRemainingSeconds ?? null,
    offlineTimeEnding: Boolean(ch.offlineTimeEnding),
    vapidPublicKey: params.vapidPublicKey ?? null,
    canControl: params.canControl ?? true,
    canSeeMap: params.canSeeMap ?? true,
    canPush: params.canPush ?? true,
    bagCols: state.bag?.cols,
    bagRows: state.bag?.rows,
    bagUsedSlots: state.bag?.usedSlots,
    bagTotalSlots: state.bag?.totalSlots,
    bagFull: state.bag?.full,
    lootFilter: params.lootFilter ?? 'all',
    initialAlertEvents: params.initialAlertEvents,
    map: { ...normalizeLiveMinimap(params.minimap, ch), hunting: ch.huntingArea ?? null },
    inventory: (state.bag?.items ?? []).map(normalizeLiveApiItem),
    lootRing: normalizeLiveLootEntries(params.loot?.items),
    history30d: normalizeLiveHistoryDays(params.history, season, ch.characterName),
  };
}

/** Translates canonical `LiveErrorCodes` and Portal.cs error tokens into clear EN/VI messages. */
export function formatLiveErrorMessage(
  errorCode: string | undefined,
  lang: LiveLanguage,
  extra: { requiredVipLevel?: number; currentVipLevel?: number; retryAfterSeconds?: number; fallbackMessage?: string } = {},
): string {
  const tx = (en: string, vi: string) => (lang === 'vi' ? vi : en);
  switch ((errorCode ?? '').toLowerCase()) {
    case 'login':
    case 'google_auth_required':
      return tx(
        'Sign in to your account to use Live Character View.',
        'Hãy đăng nhập tài khoản để sử dụng Xem trực tiếp nhân vật.',
      );
    case 'vip_tier_required': {
      const req = extra.requiredVipLevel ?? 1;
      const cur = extra.currentVipLevel ?? 0;
      return tx(
        `VIP ${req} is required for this Live View feature (current: VIP ${cur}).`,
        `Tính năng Xem trực tiếp này yêu cầu VIP ${req} (hiện tại: VIP ${cur}).`,
      );
    }
    case 'feature_not_licensed':
      return tx(
        'This server does not offer the live view.',
        'Server này không có phần xem trực tiếp.',
      );
    case 'live_view_disabled':
      return tx(
        'Live Character View is currently turned off by the host.',
        'Tính năng Xem trực tiếp hiện đang được chủ server tắt.',
      );
    case 'not_offlevel':
      return tx(
        'Controls are only allowed while the character is in /offlevel or /offtrade.',
        'Chỉ điều khiển được khi nhân vật đang treo /offlevel hoặc /offtrade.',
      );
    case 'confirm_required':
      return tx(
        'Confirmation is required for this control action.',
        'Cần xác nhận trước khi thực hiện thao tác này.',
      );
    case 'spectator_limit_reached':
      return tx(
        'Too many people are watching this character or this server right now. Please try again later.',
        'Đang có quá nhiều người xem nhân vật hoặc server này. Vui lòng thử lại sau.',
      );
    case 'spectator_stream_unavailable':
      return tx(
        'This character cannot be watched right now.',
        'Hiện không xem trực tiếp được nhân vật này.',
      );
    case 'invalid_request':
      return tx(
        'Invalid character name or request parameters.',
        'Tên nhân vật hoặc tham số yêu cầu không hợp lệ.',
      );
    case 'character_not_found':
      return tx(
        'Character is currently offline or not found on this server.',
        'Nhân vật hiện đang ngoại tuyến hoặc không tìm thấy trên server này.',
      );
    case 'rate_limited': {
      const sec = extra.retryAfterSeconds ?? 3;
      return tx(
        `Too many control commands. Please wait ${sec}s and try again.`,
        `Thao tác quá nhanh. Vui lòng đợi ${sec} giây rồi thử lại.`,
      );
    }
    case 'invalid_push_endpoint':
      return tx(
        'Browser push endpoint is invalid or not on the host allowlist.',
        'Địa chỉ Push của trình duyệt không hợp lệ hoặc không được hỗ trợ.',
      );
    case 'subscription_limit_reached':
      return tx(
        'Maximum push alert subscriptions reached for this account.',
        'Tài khoản đã đạt giới hạn số lượng đăng ký thông báo đẩy.',
      );
    case 'control_busy':
      return tx(
        'Another control command is already running for this character.',
        'Đang có một lệnh điều khiển khác đang chạy cho nhân vật này.',
      );
    case 'character_dead':
      return tx(
        'The character is dead. Please wait until it is back.',
        'Nhân vật đang chết. Vui lòng đợi nhân vật sống lại.',
      );
    case 'character_in_event':
      return tx(
        'The character is in an event. Try again when the event is over.',
        'Nhân vật đang ở trong sự kiện. Hãy thử lại khi sự kiện kết thúc.',
      );
    case 'duration_limit':
      return tx(
        'The live view has paused after a long time. Press Refresh to go on.',
        'Xem trực tiếp đã tạm dừng sau thời gian dài. Bấm Làm mới để xem tiếp.',
      );
    case 'time_over':
      return tx('The time for one view is over. You can open it again.', 'Đã hết thời gian của một lượt xem. Bạn có thể mở lại.');
    case 'switched_off':
      return tx('The host has switched off the live picture.', 'Chủ server đã tắt hình trực tiếp.');
    case 'vip_ended':
      return tx('Your VIP has ended, and with it the live picture.', 'VIP của bạn đã hết hạn nên hình trực tiếp dừng lại.');
    case 'character_left':
      return tx('The character has left the game.', 'Nhân vật đã rời game.');
    case 'too_slow':
      return tx('Your connection is too slow for the live picture.', 'Kết nối của bạn quá chậm để xem hình trực tiếp.');
    case 'error':
    case 'closed':
      return tx('The live picture has stopped. Please try again.', 'Hình trực tiếp đã dừng. Vui lòng thử lại.');
    case 'season-not-connected':
    case 'invalid-season':
      return tx(
        'Selected server is unavailable for Live Character View right now.',
        'Server đã chọn hiện không khả dụng cho Xem trực tiếp.',
      );
    case 'session_expired':
      return tx(
        'Your website session expired. Sign in again.',
        'Phiên đăng nhập website đã hết hạn. Vui lòng đăng nhập lại.',
      );
    case 'setup':
    case 'temporary':
    case 'forbidden':
    case 'server':
      return tx(
        'Live server connection is temporarily unavailable. Please try again.',
        'Kết nối server Live tạm thời gián đoạn. Vui lòng thử lại.',
      );
    default:
      return extra.fallbackMessage || tx('Unable to complete Live View request.', 'Không thể thực hiện yêu cầu Xem trực tiếp.');
  }
}

/** Formats remaining OffLevel Zen runtime in clear EN/VI strings without inventing negative durations. */
export function formatZenRunway(seconds: number | null | undefined, lang: LiveLanguage): string {
  if (seconds === null || seconds === undefined || !Number.isFinite(seconds)) {
    return lang === 'vi' ? 'Chưa có ước tính' : 'Not available';
  }
  if (seconds <= 0) {
    return lang === 'vi' ? 'Đã hết Zen' : 'Depleted (0m)';
  }
  const totalMin = Math.floor(seconds / 60);
  const days = Math.floor(totalMin / 1440);
  const hours = Math.floor((totalMin % 1440) / 60);
  const mins = totalMin % 60;
  if (days > 0) return lang === 'vi' ? `~${days} ngày ${hours} giờ` : `~${days}d ${hours}h`;
  if (hours > 0) return lang === 'vi' ? `~${hours} giờ ${mins} phút` : `~${hours}h ${mins}m`;
  return lang === 'vi' ? `~${Math.max(1, mins)} phút` : `~${Math.max(1, mins)}m`;
}

/** The last days as the server counts them, the newest last. */
export function lastSydneyDays(days: number, now = new Date()): string[] {
  const parts = new Intl.DateTimeFormat('en-US', { timeZone: 'Australia/Sydney', year: 'numeric', month: 'numeric', day: 'numeric' }).formatToParts(now);
  const part = (type: string) => Number(parts.find(entry => entry.type === type)?.value);
  return Array.from({ length: days }, (_, index) =>
    new Date(Date.UTC(part('year'), part('month') - 1, part('day') - (days - 1 - index))).toISOString().slice(0, 10));
}

const shortDay = (date: string) => `${date.slice(8, 10)}/${date.slice(5, 7)}`;

export function mountLiveCharacterView(container: HTMLElement, transport: LiveCharacterTransport): {
  refresh: (season?: string, characterName?: string) => Promise<void>;
  selectTab: (tabId?: string) => void;
  setLanguage: (lang: LiveLanguage) => void;
  stopStream: () => void;
  dispose: () => void;
} {
  let latest: LiveCharacterStateSnapshot | null = null;
  let status: { en: string; vi: string; isError: boolean } | null = null;
  let inspectedItem: LiveItemSnapshot | null = null;
  let selectedCharacter = '';
  let lootFilter: LiveLootFilter = 'all';
  let closeStream: (() => void) | null = null;
  let streamKey = '';
  let request = 0;
  let watch: { dispose: () => void } | null = null;
  let watchKey = '';
  let watchRequest = 0;
  let watchState: { kind: 'opening' } | { kind: 'running' } | { kind: 'message'; en: string; vi: string; canRetry: boolean } | null = null;

  const tx = (en: string, vi: string) => (transport.getLanguage() === 'vi' ? vi : en);
  const count = (value: number) => Math.round(value).toLocaleString(transport.getLanguage() === 'vi' ? 'vi-VN' : 'en-AU');
  const element = <K extends keyof HTMLElementTagNameMap>(tag: K, className = '', text = ''): HTMLElementTagNameMap[K] => {
    const created = document.createElement(tag);
    if (className) created.className = className;
    if (text) created.textContent = text;
    return created;
  };
  const button = (text: string, hint: string, run: () => void, className = 'secondary'): HTMLButtonElement => {
    const created = element('button', className, text);
    created.type = 'button';
    created.title = hint;
    created.addEventListener('click', run);
    return created;
  };

  // The state comes about once a second. Only a part whose content has changed is drawn again,
  // otherwise a click or an open list would get lost between two updates.
  const drawn = new Map<HTMLElement, string>();
  const parts = {
    head: element('div', 'gift-head'),
    place: element('p', 'hnmo-live-place'),
    reason: element('div'),
    vitals: element('div', 'hnmo-live-vitals'),
    warning: element('div'),
    status: element('div'),
    metrics: element('div', 'hnmo-live-metrics'),
    chart: element('div'),
    history: element('div'),
    loot: element('div'),
    bag: element('div'),
    map: element('div'),
    watchText: element('div'),
    watchStage: element('div', 'hnmo-live-stage'),
    controls: element('div', 'hnmo-live-controls'),
    push: element('div'),
  };
  const historyBox = element('details', 'hnmo-live-days');
  const historyTitle = element('summary');
  historyBox.append(historyTitle, parts.history);
  const panel = (...content: HTMLElement[]) => {
    const created = element('div');
    created.append(...content);
    return created;
  };
  const top = element('div', 'reset-card hnmo-live-top');
  top.append(parts.head, parts.place, parts.vitals, parts.reason, parts.warning, parts.status);
  const mapPanel = panel(parts.map);
  // Without anything to click in it, the panel itself has to be reachable with the keyboard.
  mapPanel.tabIndex = 0;
  const tabs = createLiveTabs({
    getLanguage: transport.getLanguage,
    initial: transport.readTab?.(),
    tabs: [
      { id: 'stats', en: 'Stats', vi: 'Chỉ số', panel: panel(parts.metrics, parts.chart, historyBox) },
      { id: 'loot', en: 'Loot', vi: 'Đồ nhặt', panel: panel(parts.loot, parts.bag) },
      { id: 'map', en: 'Map', vi: 'Bản đồ', panel: mapPanel },
      { id: 'watch', en: 'Watch live', vi: 'Xem live', panel: panel(parts.watchText, parts.watchStage) },
      { id: 'controls', en: 'Controls', vi: 'Điều khiển', panel: panel(parts.controls) },
      { id: 'alerts', en: 'Alerts', vi: 'Thông báo', panel: panel(parts.push) },
    ],
    onChosen: id => {
      transport.writeTab?.(id);
      if (id === 'watch') void openWatch();
      else stopWatch();
      render();
    },
  });
  container.classList.add('hnmo-live');
  container.replaceChildren(top, tabs.root);
  const draw = (host: HTMLElement, content: unknown, build: () => HTMLElement[]) => {
    const key = JSON.stringify([transport.getLanguage(), content]);
    if (drawn.get(host) === key) return;
    drawn.set(host, key);
    host.replaceChildren(...build());
  };

  const map = createLiveMap();
  parts.map.append(map.root);
  const push = mountLivePushAlertsControl(parts.push, {
    getLanguage: transport.getLanguage,
    getVapidPublicKey: () => latest?.vapidPublicKey ?? '',
    getSeason: () => latest?.season ?? 's6',
    subscribe: async payload => {
      if (latest) await transport.subscribePush({ season: latest.season, characterName: latest.characterName, ...payload });
    },
    unsubscribe: endpoint => transport.unsubscribePush(endpoint, latest?.characterName, latest?.season),
  });

  const stopStream = () => {
    closeStream?.();
    closeStream = null;
    streamKey = '';
  };

  const runControl = async (action: 'toggle_pickup' | 'return_to_town' | 'stop_offlevel', question?: string) => {
    if (!latest) return;
    const { season, characterName, pickupEnabled } = latest;
    if (question && !(transport.confirmAction ?? (text => window.confirm(text)))(question)) return;
    const result = await transport.sendSafeControl({
      season,
      characterName,
      action,
      pickupEnabled: action === 'toggle_pickup' ? !pickupEnabled : undefined,
      confirm: Boolean(question),
    });
    status = result.ok
      ? { en: 'Done.', vi: 'Đã thực hiện.', isError: false }
      : {
        en: result.messageEn || formatLiveErrorMessage(result.errorCode, 'en'),
        vi: result.messageVi || formatLiveErrorMessage(result.errorCode, 'vi'),
        isError: true,
      };
    await refresh(season, characterName);
  };

  const modeText = (mode: string) => ({
    offlevel: tx('Offline levelling', 'Treo máy ngoại tuyến'),
    offtrade: tx('Offline store', 'Treo cửa hàng'),
    online: tx('In the game', 'Đang trong game'),
  } as Record<string, string>)[mode] ?? tx('Not in the game', 'Không ở trong game');

  const buildHead = (): HTMLElement[] => {
    const heading = element('div', 'hnmo-live-heading');
    heading.append(element('span', 'hnmo-beta-badge', tx('Beta', 'Thử nghiệm')));
    if (latest?.characterName) {
      heading.append(element('strong', 'hnmo-live-name', latest.characterName));
      const facts = latest.enabled ? [
        (transport.getLanguage() === 'vi' ? latest.classNameVi || latest.className : latest.className) ?? '',
        transport.getSeasonName?.(latest.season) ?? '',
        latest.resets === undefined ? '' : `Reset ${latest.resets}`,
      ].filter(Boolean) : [];
      if (facts.length) heading.append(element('span', '', facts.join(' · ')));
    }

    const actions = element('div', 'hnmo-live-heading');
    const names = transport.getCharacters?.() ?? [];
    if (names.length) {
      const select = element('select');
      select.setAttribute('aria-label', tx('Character', 'Nhân vật'));
      for (const name of names) {
        const option = element('option', '', name);
        option.value = name;
        option.selected = name === (selectedCharacter || latest?.characterName || names[0]);
        select.append(option);
      }
      select.addEventListener('change', () => { void refresh(latest?.season, select.value); });
      actions.append(select);
    }
    actions.append(button(tx('Refresh', 'Làm mới'), tx('Loads the character again.', 'Tải lại thông tin nhân vật.'), () => {
      status = null;
      void refresh(latest?.season, selectedCharacter || latest?.characterName);
    }));
    return [heading, actions];
  };

  const buildBar = (label: string, value: string, percent: number, color: string): HTMLElement => {
    const card = element('div', 'hnmo-live-stat-card');
    const head = element('div', 'hnmo-live-stat-head');
    head.append(element('span', '', label), element('strong', '', value));
    const track = element('div', 'hnmo-live-bar-track');
    const fill = element('div', 'hnmo-live-bar-fill');
    fill.style.background = color;
    fill.style.width = `${Math.max(0, Math.min(100, percent))}%`;
    track.append(fill);
    card.append(head, track);
    return card;
  };

  const buildBag = (snapshot: LiveCharacterStateSnapshot): HTMLElement[] => {
    const lang = transport.getLanguage();
    const cols = snapshot.bagCols ?? 8;
    const rows = snapshot.bagRows ?? 8;
    const used = snapshot.bagTotalSlots ? ` (${snapshot.bagUsedSlots ?? 0}/${snapshot.bagTotalSlots}${snapshot.bagFull ? `, ${tx('full', 'đầy')}` : ''})` : '';
    const grid = element('div', 'hnmo-live-bag');
    grid.style.gridTemplateColumns = `repeat(${cols}, minmax(0, 1fr))`;
    grid.style.aspectRatio = `${cols} / ${rows}`;
    grid.style.backgroundImage = `url("${liveInventoryBackUrl(snapshot.season)}")`;
    grid.style.backgroundSize = `${100 / cols}% ${100 / rows}%`;
    grid.style.gridTemplateRows = `repeat(${rows}, minmax(0, 1fr))`;
    for (const item of snapshot.inventory) {
      const tile = createLiveItemTile(item, lang, {
        season: snapshot.season,
        onInspect: chosen => {
          inspectedItem = chosen;
          render();
        },
      });
      tile.style.gridColumn = `${(item.gridX ?? 0) + 1} / span ${Math.max(1, item.width ?? 1)}`;
      tile.style.gridRow = `${(item.gridY ?? 0) + 1} / span ${Math.max(1, item.height ?? 1)}`;
      grid.append(tile);
    }
    const result: HTMLElement[] = [element('h3', '', tx('Bag', 'Túi đồ') + used), grid];
    if (inspectedItem) {
      const details = element('div', 'reset-card hnmo-live-inspect');
      const [title, ...lines] = buildLiveItemTooltipLines(inspectedItem, lang);
      details.append(element('strong', '', title));
      for (const line of lines) details.append(element('p', '', line));
      result.push(details);
    }
    return result;
  };

  const buildLoot = (snapshot: LiveCharacterStateSnapshot): HTMLElement[] => {
    const lang = transport.getLanguage();
    const head = element('div', 'hnmo-live-part-head');
    head.append(element('h3', '', `${tx('Picked up', 'Đồ đã nhặt')} (${snapshot.lootRing.length})`));
    if (transport.fetchLoot) {
      const filters = element('div', 'langs hnmo-live-loot-filters');
      const kinds: ReadonlyArray<[LiveLootFilter, string]> = [
        ['all', tx('All', 'Tất cả')],
        ['rare', tx('Rare', 'Hiếm')],
        ['excellent', tx('Excellent', 'Hoàn Hảo')],
        ['ancient', tx('Ancient', 'Thần')],
        ['jewels', tx('Jewels', 'Ngọc')],
      ];
      for (const [kind, text] of kinds) {
        const choice = button(text, tx('Shows only these items.', 'Chỉ hiện các món này.'), () => { void chooseLoot(kind); }, '');
        choice.setAttribute('aria-pressed', String(lootFilter === kind));
        filters.append(choice);
      }
      head.append(filters);
    }
    if (!snapshot.lootRing.length) return [head, element('p', '', tx('Nothing yet.', 'Chưa có món nào.'))];
    const list = element('ul', 'hnmo-live-loot-list');
    for (const entry of snapshot.lootRing.slice(0, 25)) {
      const row = element('li');
      const time = entry.atIso
        ? new Date(entry.atIso).toLocaleTimeString(lang === 'vi' ? 'vi-VN' : 'en-AU', { hour: '2-digit', minute: '2-digit', second: '2-digit' })
        : '';
      row.append(createLiveItemTile(entry.item, lang, { season: snapshot.season }), element('span', '', `${formatLiveItemTitle(entry.item, lang)} · ${time}`));
      list.append(row);
    }
    return [head, list];
  };

  const buildHistory = (snapshot: LiveCharacterStateSnapshot): HTMLElement[] => {
    if (!snapshot.history30d.length) return [element('p', '', tx('No offline levelling yet.', 'Chưa có phiên treo máy nào.'))];
    const table = element('table');
    const headRow = element('tr');
    const names = [tx('Day', 'Ngày'), tx('Minutes', 'Số phút'), 'EXP', tx('Zen gained', 'Zen nhận'), tx('Zen spent', 'Zen đã dùng'), tx('Kills', 'Hạ quái'), tx('Deaths', 'Số lần chết'), tx('Rare items', 'Đồ hiếm')];
    for (const text of names) {
      headRow.append(element('th', '', text));
    }
    const head = element('thead');
    head.append(headRow);
    const body = element('tbody');
    for (const day of snapshot.history30d.slice(0, 30)) {
      const row = element('tr');
      row.append(element('td', '', day.dateSydney ?? day.startedAtIso));
      const values = [day.durationMinutes, day.expGained, day.zenGained ?? 0, day.zenSpent, day.kills ?? 0, day.deaths ?? 0, day.rareDrops ?? 0];
      values.forEach((value, index) => {
        const cell = element('td', '', count(value));
        // On a phone the rows are boxes, and each value has its name in front.
        cell.setAttribute('data-label', names[index + 1]);
        row.append(cell);
      });
      body.append(row);
    }
    table.append(head, body);
    const scroll = element('div', 'account-scroll hnmo-live-history');
    scroll.append(table);
    return [scroll];
  };

  const buildChart = (snapshot: LiveCharacterStateSnapshot): HTMLElement[] => {
    const lang = transport.getLanguage();
    const compact = new Intl.NumberFormat(lang === 'vi' ? 'vi-VN' : 'en-AU', { notation: 'compact', maximumFractionDigits: 1 });
    const days = lastSydneyDays(7).map(date => ({ date, exp: snapshot.history30d.find(day => day.dateSydney === date)?.expGained ?? 0 }));
    const most = Math.max(...days.map(day => day.exp));
    const title = element('h3', '', tx('EXP of the last 7 days', 'EXP 7 ngày gần nhất'));
    if (most <= 0) return [title, element('p', '', tx('No EXP from offline levelling in these days.', 'Chưa có EXP từ treo máy trong các ngày này.'))];
    const chart = element('div', 'hnmo-live-chart');
    chart.setAttribute('role', 'img');
    chart.setAttribute('aria-label', days.map(day => `${shortDay(day.date)}: ${count(day.exp)}`).join(', '));
    const best = days.findIndex(day => day.exp === most);
    days.forEach((day, index) => {
      const column = element('div', 'hnmo-live-chart-day');
      column.title = `${shortDay(day.date)}: ${count(day.exp)} EXP`;
      const space = element('div', 'hnmo-live-chart-space');
      // Only the best day has its number: the others are in the table below and in the hint.
      if (index === best) space.append(element('span', '', compact.format(day.exp)));
      const bar = element('div', 'hnmo-live-chart-bar');
      bar.style.height = `${day.exp > 0 ? Math.max(2, Math.round((day.exp / most) * 100)) : 0}%`;
      space.append(bar);
      column.append(space, element('span', '', shortDay(day.date)));
      chart.append(column);
    });
    return [title, chart];
  };

  const buildWatchText = (): HTMLElement[] => {
    const state = watchState;
    if (!state || state.kind === 'running') return [];
    const text = element('p', '', state.kind === 'opening' ? tx('Opening the live picture…', 'Đang mở hình trực tiếp…') : tx(state.en, state.vi));
    text.setAttribute('role', 'status');
    if (state.kind === 'opening' || !state.canRetry) return [text];
    return [text, button(tx('Try again', 'Thử lại'), tx('Opens the live picture again.', 'Mở lại hình trực tiếp.'), () => { stopWatch(); void openWatch(); })];
  };

  const stopWatch = () => {
    watchRequest++;
    watch?.dispose();
    watch = null;
    watchKey = '';
    watchState = null;
    parts.watchStage.replaceChildren();
  };

  const openWatch = async () => {
    const shown = latest;
    if (!shown || tabs.selected() !== 'watch') return;
    const key = `${shown.season}:${shown.characterName}:${shown.enabled}`;
    if (key === watchKey) return;
    stopWatch();
    watchKey = key;
    const own = watchRequest;
    const tell = (en: string, vi: string, canRetry = true) => {
      watchState = { kind: 'message', en, vi, canRetry };
      render();
    };
    if (!shown.enabled) {
      tell('Nothing to watch: the character is not in the game now.', 'Chưa có gì để xem: nhân vật hiện không ở trong game.', false);
      return;
    }
    if (!transport.loadWatch) {
      tell('The live picture is not available here yet.', 'Hình trực tiếp chưa có ở đây.', false);
      return;
    }
    watchState = { kind: 'opening' };
    render();
    const failed = { ok: false, messageEn: undefined, messageVi: undefined };
    const allowed = transport.checkWatch ? await transport.checkWatch(shown.season, shown.characterName).catch(() => failed) : { ok: true };
    if (own !== watchRequest) return;
    if (!allowed.ok) {
      tell(allowed.messageEn || formatLiveErrorMessage('server', 'en'), allowed.messageVi || formatLiveErrorMessage('server', 'vi'));
      return;
    }
    const loaded = await transport.loadWatch().catch(() => null);
    if (own !== watchRequest) return;
    if (!loaded) {
      tell(formatLiveErrorMessage('server', 'en'), formatLiveErrorMessage('server', 'vi'));
      return;
    }
    watchState = { kind: 'running' };
    render();
    watch = loaded.mountLiveWatch(parts.watchStage, {
      realm: shown.season,
      character: shown.characterName,
      getLanguage: transport.getLanguage,
      onEnd: errorCode => {
        if (own !== watchRequest) return;
        stopWatch();
        // Stays closed until the player asks for it again.
        watchKey = key;
        if (errorCode === 'spectator_stream_unavailable' && transport.checkWatch) {
          const endOwn = watchRequest;
          watchState = { kind: 'opening' };
          render();
          void transport.checkWatch(shown.season, shown.characterName).then(
            probe => {
              if (endOwn !== watchRequest) return;
              if (!probe.ok && (probe.messageEn || probe.messageVi)) {
                tell(
                  probe.messageEn || formatLiveErrorMessage('spectator_stream_unavailable', 'en'),
                  probe.messageVi || formatLiveErrorMessage('spectator_stream_unavailable', 'vi'),
                );
                return;
              }
              tell(
                formatLiveErrorMessage('spectator_stream_unavailable', 'en'),
                formatLiveErrorMessage('spectator_stream_unavailable', 'vi'),
              );
            },
            () => {
              if (endOwn !== watchRequest) return;
              tell(
                formatLiveErrorMessage('spectator_stream_unavailable', 'en'),
                formatLiveErrorMessage('spectator_stream_unavailable', 'vi'),
              );
            },
          );
          return;
        }
        tell(errorCode ? formatLiveErrorMessage(errorCode, 'en') : 'The live picture has ended.', errorCode ? formatLiveErrorMessage(errorCode, 'vi') : 'Hình trực tiếp đã kết thúc.');
      },
    });
  };

  const buildControls = (snapshot: LiveCharacterStateSnapshot, isLocked: boolean): HTMLElement[] => {
    const rows: ReadonlyArray<[string, string, () => void, string]> = [
      [
        snapshot.pickupEnabled ? tx('Stop picking up items', 'Ngừng nhặt đồ') : tx('Pick up items', 'Nhặt đồ'),
        snapshot.pickupEnabled
          ? tx('The character goes on fighting but leaves items on the ground.', 'Nhân vật vẫn đánh quái nhưng không nhặt đồ dưới đất nữa.')
          : tx('The character picks up items again, as set in the auto play.', 'Nhân vật nhặt đồ trở lại, theo cài đặt tự động đánh.'),
        () => { void runControl('toggle_pickup'); },
        'secondary',
      ],
      [
        tx('Return to town and stop', 'Về thành và dừng treo'),
        tx('The character goes to the town and leaves the game there. Asks first.', 'Nhân vật về thành rồi rời game tại đó. Có hỏi lại trước khi làm.'),
        () => { void runControl('return_to_town', tx('Move the character to town and stop it?', 'Đưa nhân vật về thành và dừng treo?')); },
        'secondary',
      ],
      [
        tx('Stop', 'Dừng treo'),
        tx('The character leaves the game where it stands. Asks first.', 'Nhân vật rời game ngay tại chỗ đang đứng. Có hỏi lại trước khi làm.'),
        () => { void runControl('stop_offlevel', tx('Stop this character now?', 'Dừng treo nhân vật này ngay?')); },
        '',
      ],
    ];
    const result = rows.map(([text, explanation, run, className]) => {
      const row = element('div', 'hnmo-live-control');
      const created = button(text, explanation, run, className);
      created.disabled = isLocked;
      row.append(created, element('p', '', explanation));
      return row;
    });
    if (isLocked) result.unshift(element('p', '', tx('These work while the character is offline levelling or has an offline store.', 'Dùng được khi nhân vật đang treo máy hoặc treo cửa hàng.')));
    return result;
  };

  const render = () => {
    const snapshot = latest;
    const isLive = Boolean(snapshot?.enabled);
    draw(parts.head, [transport.getCharacters?.() ?? [], selectedCharacter, snapshot?.characterName, isLive && [snapshot!.className, transport.getSeasonName?.(snapshot!.season), snapshot!.resets]], buildHead);
    draw(parts.reason, isLive ? null : [snapshot?.disabledReasonEn], () => isLive ? [] : [element('p', '', tx(
      snapshot?.disabledReasonEn || 'The live view is not available right now.',
      snapshot?.disabledReasonVi || 'Hiện không xem trực tiếp được.',
    ))]);
    for (const part of [parts.place, parts.vitals, parts.warning, parts.metrics]) part.hidden = !isLive;
    draw(parts.status, status, () => {
      if (!status) return [];
      const message = element('p', status.isError ? 'message error' : 'message ok', tx(status.en, status.vi));
      message.setAttribute('role', 'status');
      return [message];
    });
    const hasHistory = Boolean(snapshot?.history30d.length);
    tabs.setAvailable([
      isLive || hasHistory ? 'stats' : '',
      isLive ? 'loot' : '',
      isLive && snapshot!.canSeeMap !== false ? 'map' : '',
      isLive || snapshot?.disabledCode === 'character_not_found' ? 'watch' : '',
      isLive ? 'controls' : '',
      snapshot && snapshot.canPush !== false ? 'alerts' : '',
    ].filter(Boolean));
    draw(parts.watchText, watchState, buildWatchText);
    parts.watchStage.hidden = watchState?.kind !== 'running';
    if (!snapshot) return;
    historyTitle.textContent = tx('The last 30 days', '30 ngày gần nhất');
    draw(parts.chart, [snapshot.history30d, lastSydneyDays(1)], () => buildChart(snapshot));
    draw(parts.history, snapshot.history30d, () => buildHistory(snapshot));
    if (!isLive) return;

    const place = [
      `${tx(snapshot.map.mapNameEn, snapshot.map.mapNameVi)} (${snapshot.map.heroX}, ${snapshot.map.heroY})`,
      snapshot.isAlive === false ? tx('Dead', 'Đã chết') : modeText(snapshot.mode ?? ''),
    ].join(' · ');
    if (parts.place.textContent !== place) parts.place.textContent = place;
    const percent = snapshot.experiencePercent;
    const percentText = typeof percent === 'number'
      ? `${percent.toLocaleString(transport.getLanguage() === 'vi' ? 'vi-VN' : 'en-AU', { maximumFractionDigits: 1 })}% EXP`
      : tx('Highest level', 'Cấp cao nhất');
    draw(parts.vitals, [snapshot.level, snapshot.masterLevel, percentText, snapshot.hp, snapshot.maxHp, snapshot.mp, snapshot.maxMp], () => [
      buildBar(`${tx('Level', 'Cấp')} ${snapshot.level}${snapshot.masterLevel ? ` + ${snapshot.masterLevel}` : ''}`, percentText, percent ?? 100, '#c9a24a'),
      buildBar('HP', `${count(snapshot.hp)} / ${count(snapshot.maxHp)}`, (snapshot.hp / snapshot.maxHp) * 100, '#d9534f'),
      buildBar('MP', `${count(snapshot.mp)} / ${count(snapshot.maxMp)}`, (snapshot.mp / snapshot.maxMp) * 100, '#428bca'),
    ]);
    const metrics: ReadonlyArray<[string, string]> = [
      [tx('EXP per hour', 'EXP mỗi giờ'), count(snapshot.expPerHour)],
      [tx('Zen picked up', 'Zen nhặt được'), count(snapshot.zenGained ?? 0)],
      [tx('Kills', 'Hạ quái'), count(snapshot.kills ?? 0)],
      [tx('Deaths', 'Số lần chết'), count(snapshot.deaths ?? 0)],
      [tx('Rare items', 'Đồ hiếm'), count(snapshot.rareDrops ?? 0)],
      [tx('Healing potions left', 'Bình máu còn lại'), count(snapshot.healingPotions ?? 0)],
      [tx('Zen on the character', 'Zen đang có'), count(snapshot.zen)],
      [
        snapshot.mode === 'offtrade' ? tx('Time left for the store', 'Thời gian treo cửa hàng còn lại') : tx('Time until the Zen runs out', 'Thời gian đến khi hết Zen'),
        formatZenRunway(snapshot.zenRunwaySeconds, transport.getLanguage()),
      ],
    ];
    draw(parts.metrics, metrics, () => metrics.map(([name, value]) => {
      const box = element('div', 'coin');
      box.append(element('strong', '', value), element('span', '', name));
      return box;
    }));
    draw(parts.warning, Boolean(snapshot.offlineTimeEnding) && snapshot.mode, () => snapshot.offlineTimeEnding
      ? [element('p', 'message error', snapshot.mode === 'offtrade'
        ? tx('The offline store closes in less than 30 minutes.', 'Cửa hàng treo sẽ đóng sau chưa đầy 30 phút.')
        : tx('The Zen lasts for less than 30 minutes.', 'Zen chỉ còn đủ cho dưới 30 phút.'))]
      : []);
    const isLocked = snapshot.canControl === false || !snapshot.isOffLevel;
    draw(parts.controls, [isLocked, snapshot.pickupEnabled], () => buildControls(snapshot, isLocked));
    if (snapshot.canSeeMap !== false) map.update(snapshot.map, snapshot.season, transport.getLanguage());
    draw(parts.bag, [snapshot.season, snapshot.inventory, snapshot.bagRows, snapshot.bagUsedSlots, inspectedItem], () => buildBag(snapshot));
    draw(parts.loot, [snapshot.season, snapshot.lootRing, lootFilter], () => buildLoot(snapshot));
  };

  const chooseLoot = async (filter: LiveLootFilter) => {
    const shown = latest;
    if (!shown || !transport.fetchLoot) return;
    lootFilter = filter;
    const loot = await transport.fetchLoot(shown.season, shown.characterName, filter).catch(() => null);
    if (loot && latest && latest.characterName === shown.characterName && lootFilter === filter) latest = { ...latest, lootRing: loot };
    render();
  };

  const openStream = (snapshot: LiveCharacterStateSnapshot | null) => {
    if (!snapshot?.enabled || !transport.subscribeStream) {
      stopStream();
      return;
    }
    const key = `${snapshot.season}:${snapshot.characterName}`;
    if (streamKey === key && closeStream) return;
    stopStream();
    streamKey = key;
    // Something which arrives after another character was chosen belongs to the old one.
    const change = (apply: (current: LiveCharacterStateSnapshot) => LiveCharacterStateSnapshot) => {
      if (streamKey !== key || !latest?.enabled) return;
      latest = apply(latest);
      render();
    };
    closeStream = transport.subscribeStream(snapshot.season, snapshot.characterName, {
      onState: state => change(current => {
        const next = normalizeLivePortalState({ ...current, state, seasonFallback: current.season });
        // An unchanged bag isn't sent again.
        const bag = state.bag ? {} : {
          inventory: current.inventory,
          bagCols: current.bagCols,
          bagRows: current.bagRows,
          bagUsedSlots: current.bagUsedSlots,
          bagTotalSlots: current.bagTotalSlots,
          bagFull: current.bagFull,
        };
        const isSameMap = next.map.mapNumber === current.map.mapNumber;
        return {
          ...next,
          ...bag,
          map: { ...next.map, entities: isSameMap ? current.map.entities : [] },
          lootRing: current.lootRing,
          history30d: current.history30d,
        };
      }),
      onMinimap: minimap => change(current => ({ ...current, map: { ...normalizeLiveMinimap(minimap), hunting: current.map.hunting } })),
      onLoot: entries => change(current => {
        const known = new Set(current.lootRing.map(entry => entry.sequence).filter(sequence => sequence !== undefined));
        const fresh = normalizeLiveLootEntries(entries)
          .filter(entry => lootFilter === 'all' || entry.filterTags?.some(tag => tag.toLowerCase() === lootFilter))
          .filter(entry => entry.sequence === undefined || !known.has(entry.sequence))
          .sort((a, b) => (b.sequence ?? 0) - (a.sequence ?? 0));
        return fresh.length ? { ...current, lootRing: [...fresh, ...current.lootRing].slice(0, MAX_LOOT) } : current;
      }),
      onAlert: alert => {
        if (streamKey !== key) return;
        status = { en: `${alert.titleEn}: ${alert.bodyEn}`, vi: `${alert.titleVi}: ${alert.bodyVi}`, isError: false };
        render();
      },
      onEnd: errorCode => {
        if (streamKey !== key) return;
        stopStream();
        status = { en: formatLiveErrorMessage(errorCode, 'en'), vi: formatLiveErrorMessage(errorCode, 'vi'), isError: true };
        render();
      },
    });
  };

  const refresh = async (season?: string, characterName?: string) => {
    const wanted = characterName || selectedCharacter || undefined;
    if (wanted !== selectedCharacter) {
      inspectedItem = null;
      if (selectedCharacter) status = null;
      lootFilter = 'all';
    }
    if (wanted) selectedCharacter = wanted;
    const own = ++request;
    const next = await transport.fetchState(season, wanted).catch(() => null);
    if (own !== request) return;
    latest = next && lootFilter !== 'all' && transport.fetchLoot
      ? { ...next, lootRing: next.lootRing.filter(entry => entry.filterTags?.some(tag => tag.toLowerCase() === lootFilter)) }
      : next;
    if (latest?.initialAlertEvents?.length) push.setSelectedEvents(latest.initialAlertEvents);
    openStream(latest);
    render();
    push.render();
    await openWatch();
  };

  return {
    refresh,
    selectTab(tabId?: string) {
      const target = tabId ?? transport.readTab?.() ?? '';
      const before = tabs.selected();
      tabs.select(target);
      const after = tabs.selected();
      if (after === before) return;
      if (after === 'watch') void openWatch();
      else stopWatch();
      render();
    },
    setLanguage() {
      tabs.relabel();
      render();
      push.render();
    },
    stopStream() {
      stopStream();
      stopWatch();
    },
    dispose() {
      request++;
      stopStream();
      stopWatch();
    },
  };
}
