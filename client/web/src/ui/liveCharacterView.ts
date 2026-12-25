// "Watch live" / "Xem trực tiếp" on the account page: state, bag, loot, map, history and safe controls of a character (i311).

import { buildLiveItemTooltipLines, createLiveItemTile, formatLiveItemTitle, liveInventoryBackUrl, type LiveItemSnapshot, type LiveLanguage } from './liveItemArt.js';
import { createLiveMap, type LiveMapEntity, type LiveMapState } from './liveMap.js';
import { mountLivePushAlertsControl, type LiveAlertKind } from './livePushAlerts.js';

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
  | 'stream';

/** Builds the canonical Portal.cs `/portal/account/live/*` URL with optional `season` and `character` query params. */
export function buildLivePortalUrl(
  endpoint: LivePortalEndpoint,
  options: { season?: string | null; characterName?: string | null } = {},
): string {
  const params = new URLSearchParams();
  const season = options.season?.trim();
  if (season) params.set('season', season);
  if (endpoint === 'stream') {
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
  hp: number;
  maxHp: number;
  mp: number;
  maxMp: number;
  expPerHour: number;
  expGained?: number;
  kills?: number;
  deaths?: number;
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
export function emptyLiveSnapshot(season: string, characterName: string, reasonEn: string, reasonVi: string): LiveCharacterStateSnapshot {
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
}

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
    hp: ch.currentHealth ?? 0,
    maxHp: Math.max(1, ch.maxHealth ?? 1),
    mp: ch.currentMana ?? 0,
    maxMp: Math.max(1, ch.maxMana ?? 1),
    expPerHour: ch.expPerHour ?? 0,
    expGained: ch.expGained ?? 0,
    kills: ch.kills ?? 0,
    deaths: ch.deaths ?? 0,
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
    map: normalizeLiveMinimap(params.minimap, ch),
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
    case 'google_auth_required':
      return tx(
        'Sign in with Google to use Live Character View.',
        'Hãy đăng nhập bằng Google để sử dụng Xem trực tiếp nhân vật.',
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
        'Máy chủ này không có phần xem trực tiếp.',
      );
    case 'live_view_disabled':
      return tx(
        'Live Character View is currently turned off by the host.',
        'Tính năng Xem trực tiếp hiện đang được chủ máy chủ tắt.',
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
        'Maximum simultaneous live streams reached for this character or realm.',
        'Đã đạt giới hạn số luồng xem trực tiếp cùng lúc cho nhân vật hoặc máy chủ.',
      );
    case 'invalid_request':
      return tx(
        'Invalid character name or request parameters.',
        'Tên nhân vật hoặc tham số yêu cầu không hợp lệ.',
      );
    case 'character_not_found':
      return tx(
        'Character is currently offline or not found on this realm.',
        'Nhân vật hiện đang ngoại tuyến hoặc không tìm thấy trên máy chủ này.',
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
    case 'season-not-connected':
    case 'invalid-season':
      return tx(
        'Selected realm is unavailable for Live Character View right now.',
        'Máy chủ đã chọn hiện không khả dụng cho Xem trực tiếp.',
      );
    case 'login':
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
        'Kết nối máy chủ Live tạm thời gián đoạn. Vui lòng thử lại.',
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

export function mountLiveCharacterView(container: HTMLElement, transport: LiveCharacterTransport): {
  refresh: (season?: string, characterName?: string) => Promise<void>;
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
    reason: element('div'),
    vitals: element('div', 'hnmo-live-vitals'),
    metrics: element('div', 'hnmo-live-metrics'),
    warning: element('div'),
    controls: element('div', 'account-actions hnmo-live-controls'),
    status: element('div'),
    map: element('div'),
    bag: element('div'),
    loot: element('div'),
    history: element('div'),
    push: element('div'),
  };
  container.classList.add('hnmo-live');
  container.replaceChildren(...Object.values(parts));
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
    if (latest?.enabled) {
      const facts = [
        latest.characterName,
        `${tx('Level', 'Cấp')} ${latest.level}${latest.masterLevel ? ` + ${latest.masterLevel}` : ''}`,
        latest.resets === undefined ? '' : `Reset ${latest.resets}`,
        modeText(latest.mode ?? ''),
        latest.isAlive === false ? tx('Dead', 'Đã chết') : '',
      ];
      heading.append(element('strong', '', facts.filter(Boolean).join(' · ')));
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

  const buildBar = (label: string, current: number, maximum: number, color: string): HTMLElement => {
    const card = element('div', 'hnmo-live-stat-card');
    const head = element('div', 'hnmo-live-stat-head');
    head.append(element('span', '', label), element('strong', '', `${count(current)} / ${count(maximum)}`));
    const track = element('div', 'hnmo-live-bar-track');
    const fill = element('div', 'hnmo-live-bar-fill');
    fill.style.background = color;
    fill.style.width = `${Math.max(0, Math.min(100, Math.round((current / Math.max(1, maximum)) * 100)))}%`;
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
    grid.style.gridTemplateColumns = `repeat(${cols}, 1fr)`;
    grid.style.aspectRatio = `${cols} / ${rows}`;
    grid.style.backgroundImage = `url("${liveInventoryBackUrl(snapshot.season)}")`;
    grid.style.backgroundSize = `${100 / cols}% ${100 / rows}%`;
    grid.style.gridTemplateRows = `repeat(${rows}, 1fr)`;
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
      const filters = element('div', 'langs');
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
    const title = element('h3', '', tx('The last 30 days', '30 ngày gần nhất'));
    if (!snapshot.history30d.length) return [title, element('p', '', tx('No offline levelling yet.', 'Chưa có phiên treo máy nào.'))];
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
    return [title, scroll];
  };

  const render = () => {
    const snapshot = latest;
    const isLive = Boolean(snapshot?.enabled);
    draw(parts.head, [transport.getCharacters?.() ?? [], selectedCharacter, isLive && [snapshot!.characterName, snapshot!.level, snapshot!.masterLevel, snapshot!.resets, snapshot!.mode, snapshot!.isAlive]], buildHead);
    draw(parts.reason, isLive ? null : [snapshot?.disabledReasonEn], () => isLive ? [] : [element('p', '', tx(
      snapshot?.disabledReasonEn || 'The live view is not available right now.',
      snapshot?.disabledReasonVi || 'Hiện không xem trực tiếp được.',
    ))]);
    for (const part of [parts.vitals, parts.metrics, parts.warning, parts.controls, parts.bag, parts.loot]) part.hidden = !isLive;
    parts.map.hidden = !isLive || snapshot!.canSeeMap === false;
    parts.history.hidden = !snapshot || (!isLive && !snapshot.history30d.length);
    parts.push.hidden = !snapshot || snapshot.canPush === false;
    draw(parts.status, status, () => {
      if (!status) return [];
      const message = element('p', status.isError ? 'message error' : 'message ok', tx(status.en, status.vi));
      message.setAttribute('role', 'status');
      return [message];
    });
    if (!snapshot) return;
    draw(parts.history, snapshot.history30d, () => buildHistory(snapshot));
    if (!isLive) return;

    draw(parts.vitals, [snapshot.hp, snapshot.maxHp, snapshot.mp, snapshot.maxMp], () => [
      buildBar('HP', snapshot.hp, snapshot.maxHp, '#d9534f'),
      buildBar('MP', snapshot.mp, snapshot.maxMp, '#428bca'),
    ]);
    const metrics: ReadonlyArray<[string, string]> = [
      [tx('EXP per hour', 'EXP mỗi giờ'), count(snapshot.expPerHour)],
      ['Zen', count(snapshot.zen)],
      [tx('Time until the Zen runs out', 'Thời gian đến khi hết Zen'), formatZenRunway(snapshot.zenRunwaySeconds, transport.getLanguage())],
      [tx('Kills / deaths', 'Hạ quái / chết'), `${count(snapshot.kills ?? 0)} / ${count(snapshot.deaths ?? 0)}`],
    ];
    draw(parts.metrics, metrics, () => metrics.map(([name, value]) => {
      const box = element('div', 'coin');
      box.append(element('strong', '', value), element('span', '', name));
      return box;
    }));
    draw(parts.warning, Boolean(snapshot.offlineTimeEnding), () => snapshot.offlineTimeEnding
      ? [element('p', 'message error', tx('The Zen lasts for less than 30 minutes.', 'Zen chỉ còn đủ cho dưới 30 phút.'))]
      : []);
    const isLocked = snapshot.canControl === false || !snapshot.isOffLevel;
    draw(parts.controls, [isLocked, snapshot.pickupEnabled], () => {
      const buttons = [
        button(snapshot.pickupEnabled ? tx('Stop picking up items', 'Ngừng nhặt đồ') : tx('Pick up items', 'Nhặt đồ'), tx('Switches picking up items on or off.', 'Bật hoặc tắt nhặt đồ.'), () => { void runControl('toggle_pickup'); }),
        button(tx('Return to town and stop', 'Về thành và dừng treo'), tx('Moves the character to town and stops it.', 'Đưa nhân vật về thành và dừng treo.'), () => { void runControl('return_to_town', tx('Move the character to town and stop it?', 'Đưa nhân vật về thành và dừng treo?')); }),
        button(tx('Stop', 'Dừng treo'), tx('Stops the offline character.', 'Dừng nhân vật đang treo.'), () => { void runControl('stop_offlevel', tx('Stop this character now?', 'Dừng treo nhân vật này ngay?')); }, ''),
      ];
      for (const created of buttons) created.disabled = isLocked;
      return isLocked
        ? [...buttons, element('p', '', tx('These work while the character is offline levelling or has an offline store.', 'Dùng được khi nhân vật đang treo máy hoặc treo cửa hàng.'))]
        : buttons;
    });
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
      onMinimap: minimap => change(current => ({ ...current, map: normalizeLiveMinimap(minimap) })),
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
  };

  return {
    refresh,
    setLanguage() {
      render();
      push.render();
    },
    stopStream,
    dispose() {
      request++;
      stopStream();
    },
  };
}
