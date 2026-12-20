// My Account "Watch live" / "Xem live" phone-first spectator & OffLevel control panel (i311).

import { createLiveItemTile, formatLiveItemTitle, type LiveItemSnapshot, type LiveLanguage } from './liveItemArt.js';
import { mountLivePushAlertsControl, type LiveAlertKind } from './livePushAlerts.js';
import { createLiveSpectatorViewport, type SpectatorEntity, type SpectatorFrameState } from './liveSpectatorCanvas.js';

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
  | 'stream'
  | 'spectate';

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
  centerX?: number;
  centerY?: number;
  markers?: readonly { kind: string; x: number; y: number; label?: string | null }[];
  updatedUtc?: string;
}

export interface LiveApiLootResponse {
  filter?: string;
  items?: readonly {
    timestampUtc?: string;
    atIso?: string;
    pickedUp?: boolean;
    filterTags?: readonly string[];
    item: LiveApiItemSnapshot;
  }[];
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
  pickedUp: boolean;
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
  beta?: boolean;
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
  sd: number;
  maxSd: number;
  ag: number;
  maxAg: number;
  expPerHour: number;
  expGained?: number;
  kills?: number;
  deaths?: number;
  zen: number;
  zenRunwaySeconds: number | null;
  offlineTimeEnding?: boolean;
  vapidPublicKey?: string | null;
  canControl?: boolean;
  canSpectate?: boolean;
  canPush?: boolean;
  bagUsedSlots?: number;
  bagTotalSlots?: number;
  bagFull?: boolean;
  lootFilter?: LiveLootFilter;
  initialAlertEvents?: readonly string[];
  disabledReasonEn?: string;
  disabledReasonVi?: string;
  frame: SpectatorFrameState;
  equipped: readonly LiveItemSnapshot[];
  inventory: readonly LiveItemSnapshot[];
  lootRing: readonly LiveLootEntry[];
  history30d: readonly LiveHistorySession[];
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
  subscribeStream?: (
    season: string,
    characterName: string,
    onState: (raw: LiveApiStateResponse) => void,
    onError?: (errorCode?: string) => void,
  ) => () => void;
  openSpectate?: (
    season: string,
    characterName: string,
    onUnavailable: (messageEn: string, messageVi: string) => void,
  ) => () => void;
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
    width: raw.width,
    height: raw.height,
    durability: raw.durability,
    maxDurability: raw.maxDurability,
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
  fallbackCharacter?: LiveApiStateResponse['character'],
): SpectatorFrameState {
  const entities: SpectatorEntity[] = [];
  const markers = minimap?.markers ?? [];
  for (let i = 0; i < markers.length; i++) {
    const m = markers[i];
    const kindLower = String(m.kind ?? '').toLowerCase();
    const kind: SpectatorEntity['kind'] = kindLower === 'monster' || kindLower === 'drop' || kindLower === 'npc'
      ? kindLower
      : 'player';
    entities.push({
      id: i + 1,
      kind,
      x: m.x ?? 0,
      y: m.y ?? 0,
      name: m.label ?? undefined,
    });
  }
  const mapNumber = minimap?.mapId ?? fallbackCharacter?.mapId ?? 0;
  const mapName = minimap?.mapName || fallbackCharacter?.mapName || `Map ${mapNumber}`;
  return {
    mapNumber,
    mapNameEn: mapName,
    mapNameVi: mapName,
    heroX: minimap?.centerX ?? fallbackCharacter?.x ?? 0,
    heroY: minimap?.centerY ?? fallbackCharacter?.y ?? 0,
    entities,
  };
}

export function normalizeLiveLootEntries(loot: LiveApiLootResponse | null | undefined): LiveLootEntry[] {
  return (loot?.items ?? []).map(entry => ({
    atIso: entry.timestampUtc ?? entry.atIso ?? new Date().toISOString(),
    pickedUp: entry.pickedUp ?? true,
    filterTags: entry.filterTags,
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

/** Merges AN's `Portal.cs` / `WebsiteAccountLiveController.cs` JSON responses into `LiveCharacterStateSnapshot`. */
export function normalizeLivePortalState(params: {
  state: LiveApiStateResponse;
  minimap?: LiveApiMinimapResponse | null;
  loot?: LiveApiLootResponse | null;
  history?: LiveApiHistoryResponse | null;
  seasonFallback?: string;
  resets?: number;
  vapidPublicKey?: string | null;
  canControl?: boolean;
  canSpectate?: boolean;
  canPush?: boolean;
  lootFilter?: LiveLootFilter;
  initialAlertEvents?: readonly string[];
}): LiveCharacterStateSnapshot {
  const { state } = params;
  const ch = state.character;
  const season = state.realm || ch.realm || params.seasonFallback || 's6';
  const mode = (ch.mode ?? 'offline').toLowerCase();
  const isOffLevel = mode === 'offlevel' || mode === 'offtrade';
  const allItems = (state.bag?.items ?? []).map(normalizeLiveApiItem);
  const equipped = allItems.filter(it => it.slot !== undefined && it.slot >= 0 && it.slot <= 11);
  const inventory = allItems.filter(it => it.slot === undefined || it.slot >= 12);

  return {
    enabled: true,
    beta: true,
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
    sd: 0,
    maxSd: 0,
    ag: 0,
    maxAg: 0,
    expPerHour: ch.expPerHour ?? 0,
    expGained: ch.expGained ?? 0,
    kills: ch.kills ?? 0,
    deaths: ch.deaths ?? 0,
    zen: ch.currentZen ?? 0,
    zenRunwaySeconds: ch.timeRemainingSeconds ?? null,
    offlineTimeEnding: Boolean(ch.offlineTimeEnding),
    vapidPublicKey: params.vapidPublicKey ?? null,
    canControl: params.canControl ?? true,
    canSpectate: params.canSpectate ?? true,
    canPush: params.canPush ?? true,
    bagUsedSlots: state.bag?.usedSlots,
    bagTotalSlots: state.bag?.totalSlots,
    bagFull: state.bag?.full,
    lootFilter: params.lootFilter ?? 'all',
    initialAlertEvents: params.initialAlertEvents,
    frame: normalizeLiveMinimap(params.minimap, ch),
    equipped,
    inventory,
    lootRing: normalizeLiveLootEntries(params.loot),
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
        'Live Character View add-on is not licensed on this realm.',
        'Cụm máy chủ này chưa kích hoạt gói Live Character View.',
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
    case 'spectator_stream_unavailable':
      return tx(
        'Live 3D binary spectator stream is not bridged on this host yet — showing 2D/WebGL minimap.',
        'Luồng xem 3D nhị phân chưa được bật trên máy chủ này — đang hiển thị bản đồ 2D/WebGL.',
      );
    case 'season-not-connected':
    case 'invalid-season':
      return tx(
        'Selected realm is unavailable for Live Character View right now.',
        'Máy chủ đã chọn hiện không khả dụng cho Xem trực tiếp.',
      );
    case 'login':
      return tx(
        'Your website session expired. Sign in again.',
        'Phiên đăng nhập website đã hết hạn. Vui lòng đăng nhập lại.',
      );
    case 'setup':
    case 'temporary':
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
  let statusMessage = '';
  let statusIsError = false;
  let inspectedItem: LiveItemSnapshot | null = null;
  let selectedCharacter = '';
  let activeLootFilter: LiveLootFilter = 'all';
  let closeStream: (() => void) | null = null;
  let closeSpectate: (() => void) | null = null;
  let streamKey = '';

  const stopStream = () => {
    if (closeStream) {
      closeStream();
      closeStream = null;
    }
    if (closeSpectate) {
      closeSpectate();
      closeSpectate = null;
    }
    streamKey = '';
  };

  const spectator = createLiveSpectatorViewport(transport.getLanguage(), {
    onModeChange(mode) {
      if (mode === 'webgl' && latest && latest.enabled && transport.openSpectate) {
        closeSpectate?.();
        closeSpectate = transport.openSpectate(latest.season, latest.characterName, (en, vi) => {
          spectator.setNote(transport.getLanguage() === 'vi' ? vi : en);
        });
      } else if (mode === '2d') {
        closeSpectate?.();
        closeSpectate = null;
      }
    },
  });

  const pushHost = document.createElement('div');
  const pushCtrl = mountLivePushAlertsControl(pushHost, {
    getLanguage: transport.getLanguage,
    getVapidPublicKey: () => latest?.vapidPublicKey ?? '',
    subscribe: async (payload) => {
      if (!latest) return;
      await transport.subscribePush({
        season: latest.season,
        characterName: latest.characterName,
        ...payload,
      });
    },
    unsubscribe: async (endpoint) => {
      await transport.unsubscribePush(endpoint, latest?.characterName, latest?.season);
    },
  });

  const render = () => {
    const lang = transport.getLanguage();
    const tx = (en: string, vi: string) => (lang === 'vi' ? vi : en);
    spectator.setLanguage(lang);
    container.replaceChildren();

    const header = document.createElement('div');
    header.className = 'gift-head';
    const heading = document.createElement('div');
    heading.className = 'hnmo-live-heading';
    const beta = document.createElement('span');
    beta.className = 'hnmo-beta-badge';
    beta.textContent = tx('Beta', 'Thử nghiệm');
    const summary = document.createElement('strong');
    if (latest && latest.characterName) {
      const resetPart = latest.resets !== undefined ? ` · Reset ${latest.resets}` : '';
      const modePart = latest.mode ? ` · ${latest.mode.toUpperCase()}` : '';
      const alivePart = latest.isAlive === false ? ` · ${tx('Dead', 'Tử vong')}` : '';
      summary.textContent = `${latest.characterName} · ${latest.season.toUpperCase()} · Lv.${latest.level}${latest.masterLevel ? `+M${latest.masterLevel}` : ''}${resetPart}${modePart}${alivePart}`;
    } else {
      summary.textContent = tx('No active OffLevel / character stream selected', 'Chưa chọn nhân vật đang treo OffLevel / trực tuyến');
    }
    heading.append(beta, summary);

    const headerActions = document.createElement('div');
    headerActions.className = 'hnmo-live-heading';

    const charList = transport.getCharacters?.() ?? [];
    if (charList.length > 0) {
      const select = document.createElement('select');
      select.setAttribute('aria-label', tx('Select character', 'Chọn nhân vật'));
      const currentChar = selectedCharacter || latest?.characterName || charList[0];
      for (const name of charList) {
        const opt = document.createElement('option');
        opt.value = name;
        opt.textContent = name;
        opt.selected = name === currentChar;
        select.append(opt);
      }
      select.addEventListener('change', () => {
        selectedCharacter = select.value;
        void refresh(latest?.season, selectedCharacter);
      });
      headerActions.append(select);
    }

    const refreshBtn = document.createElement('button');
    refreshBtn.type = 'button';
    refreshBtn.className = 'secondary';
    refreshBtn.textContent = tx('Refresh Live', 'Làm mới Live');
    refreshBtn.addEventListener('click', () => { void refresh(latest?.season, selectedCharacter || latest?.characterName); });
    headerActions.append(refreshBtn);
    header.append(heading, headerActions);
    container.append(header);

    if (!latest || !latest.enabled) {
      const note = document.createElement('p');
      note.textContent = (lang === 'vi' ? latest?.disabledReasonVi : latest?.disabledReasonEn)
        || tx(
          'Watch live is turned off or requires the Live Character View entitlement / VIP tier on this realm.',
          'Tính năng Xem trực tiếp hiện đang tắt hoặc yêu cầu gói Live Character View / cấp VIP trên máy chủ này.',
        );
      container.append(note);
      return;
    }

    // Vitals + Zen runway grid
    const vitals = document.createElement('div');
    vitals.className = 'hnmo-live-vitals';
    const bars: Array<[string, number, number, string]> = [
      ['HP', latest.hp, latest.maxHp, '#d9534f'],
      ['MP', latest.mp, latest.maxMp, '#428bca'],
    ];
    if (latest.maxSd > 0 || latest.sd > 0) bars.push(['SD', latest.sd, latest.maxSd, '#e0a93b']);
    if (latest.maxAg > 0 || latest.ag > 0) bars.push(['AG', latest.ag, latest.maxAg, '#8c6be6']);

    for (const [label, cur, max, col] of bars) {
      const card = document.createElement('div');
      card.className = 'hnmo-live-stat-card';
      const cap = document.createElement('div');
      cap.className = 'hnmo-live-stat-head';
      const nm = document.createElement('span'); nm.textContent = label;
      const vl = document.createElement('strong'); vl.textContent = `${cur.toLocaleString()} / ${Math.max(1, max).toLocaleString()}`;
      cap.append(nm, vl);
      const track = document.createElement('div');
      track.className = 'hnmo-live-bar-track';
      const fill = document.createElement('div');
      fill.className = 'hnmo-live-bar-fill';
      fill.style.background = col;
      fill.style.width = `${Math.max(0, Math.min(100, Math.round((cur / Math.max(1, max)) * 100)))}%`;
      track.append(fill);
      card.append(cap, track);
      vitals.append(card);
    }

    const metrics = document.createElement('div');
    metrics.className = 'hnmo-live-metrics';
    const addMetric = (k: string, v: string) => {
      const box = document.createElement('div');
      box.className = 'coin';
      const st = document.createElement('strong'); st.textContent = v;
      const sp = document.createElement('span'); sp.textContent = k;
      box.append(st, sp);
      metrics.append(box);
    };
    addMetric(tx('EXP / hr', 'EXP / giờ'), latest.expPerHour.toLocaleString());
    addMetric('Zen', latest.zen.toLocaleString());
    addMetric(tx('Zen Runway', 'Thời gian còn Zen'), formatZenRunway(latest.zenRunwaySeconds, lang));
    if (latest.kills !== undefined || latest.deaths !== undefined) {
      addMetric(tx('Kills / Deaths', 'Tiêu diệt / Tử vong'), `${latest.kills ?? 0} / ${latest.deaths ?? 0}`);
    }
    container.append(vitals, metrics);

    if (latest.offlineTimeEnding) {
      const warn = document.createElement('p');
      warn.className = 'message error';
      warn.textContent = tx(
        'Zen runway is below 30 minutes — top up Zen or stop OffLevel soon.',
        'Thời gian còn Zen dưới 30 phút — hãy bổ sung Zen hoặc dừng OffLevel sớm.',
      );
      container.append(warn);
    }

    // Safe OffLevel controls
    const ctrlWrap = document.createElement('div');
    ctrlWrap.className = 'account-actions hnmo-live-controls';
    const runControl = async (action: 'toggle_pickup' | 'return_to_town' | 'stop_offlevel', needsConfirm: boolean, confirmText: string) => {
      if (!latest) return;
      if (needsConfirm) {
        const askFn = transport.confirmAction ?? ((msg: string) => (typeof window !== 'undefined' && typeof window.confirm === 'function' ? window.confirm(msg) : true));
        if (!askFn(confirmText)) return;
      }
      const res = await transport.sendSafeControl({
        season: latest.season,
        characterName: latest.characterName,
        action,
        pickupEnabled: action === 'toggle_pickup' ? !latest.pickupEnabled : undefined,
        confirm: needsConfirm,
      });
      statusIsError = !res.ok;
      statusMessage = res.ok
        ? tx('OffLevel command applied.', 'Đã thực thi lệnh OffLevel.')
        : ((lang === 'vi' ? res.messageVi || res.messageEn : res.messageEn) || res.errorCode || tx('Control refused.', 'Không thể thực hiện thao tác.'));
      await refresh(latest.season, latest.characterName);
    };

    const pickupBtn = document.createElement('button');
    pickupBtn.type = 'button';
    pickupBtn.className = 'secondary';
    pickupBtn.disabled = latest.canControl === false || !latest.isOffLevel;
    pickupBtn.textContent = latest.pickupEnabled
      ? tx('Auto Pickup: ON', 'Tự Nhặt Đồ: BẬT')
      : tx('Auto Pickup: OFF', 'Tự Nhặt Đồ: TẮT');
    pickupBtn.addEventListener('click', () => { void runControl('toggle_pickup', false, ''); });

    const townBtn = document.createElement('button');
    townBtn.type = 'button';
    townBtn.className = 'secondary';
    townBtn.disabled = latest.canControl === false || !latest.isOffLevel;
    townBtn.textContent = tx('Return to Town & Stop', 'Về Thành & Dừng OffLevel');
    townBtn.addEventListener('click', () => {
      void runControl(
        'return_to_town',
        true,
        tx('Warp character back to safe town and stop OffLevel?', 'Đưa nhân vật về thành an toàn và dừng treo OffLevel?'),
      );
    });

    const stopBtn = document.createElement('button');
    stopBtn.type = 'button';
    stopBtn.disabled = latest.canControl === false || !latest.isOffLevel;
    stopBtn.textContent = tx('Stop OffLevel', 'Dừng Treo OffLevel');
    stopBtn.addEventListener('click', () => {
      void runControl(
        'stop_offlevel',
        true,
        tx('Stop OffLevel session for this character now?', 'Dừng phiên treo OffLevel của nhân vật này ngay?'),
      );
    });

    ctrlWrap.append(pickupBtn, townBtn, stopBtn);
    container.append(ctrlWrap);

    if (statusMessage) {
      const st = document.createElement('p');
      st.className = statusIsError ? 'message error' : 'message ok';
      st.setAttribute('role', 'status');
      st.textContent = statusMessage;
      container.append(st);
    }

    // 2D / WebGL spectator viewport
    if (latest.canSpectate !== false) {
      spectator.updateFrame(latest.frame);
      container.append(spectator.root);
    }

    // Equipped + Inventory artwork with EN/VI inspection
    const gearSection = document.createElement('div');
    gearSection.className = 'hnmo-live-gear';
    const eqTitle = document.createElement('h3');
    const bagCapSuffix = latest.bagTotalSlots
      ? ` (${latest.bagUsedSlots ?? 0}/${latest.bagTotalSlots}${latest.bagFull ? ` · ${tx('Full', 'Đầy')}` : ''})`
      : '';
    eqTitle.textContent = tx('Equipped & Bag Artwork', 'Trang Bị & Túi Đồ') + bagCapSuffix;
    const tileGrid = document.createElement('div');
    tileGrid.className = 'hnmo-live-item-grid';
    const inspect = (it: LiveItemSnapshot) => {
      inspectedItem = it;
      render();
    };
    for (const it of [...latest.equipped, ...latest.inventory]) {
      tileGrid.append(createLiveItemTile(it, lang, { season: latest.season, onInspect: inspect }));
    }
    gearSection.append(eqTitle, tileGrid);

    if (inspectedItem) {
      const box = document.createElement('div');
      box.className = 'reset-card hnmo-live-inspect';
      const itemTitle = document.createElement('strong');
      itemTitle.textContent = formatLiveItemTitle(inspectedItem, lang);
      const pre = document.createElement('pre');
      pre.className = 'hnmo-live-tooltip-pre';
      pre.textContent = createLiveItemTile(inspectedItem, lang, { season: latest.season }).title;
      box.append(itemTitle, pre);
      gearSection.append(box);
    }
    container.append(gearSection);

    // 200-entry Loot Ring (latest 25 displayed cleanly on mobile)
    const lootSec = document.createElement('div');
    const lootHead = document.createElement('div');
    lootHead.className = 'hnmo-live-spectator-bar';
    const lootTitle = document.createElement('h3');
    lootTitle.textContent = tx(`Recent Loot Log (${latest.lootRing.length})`, `Nhật Ký Nhặt Đồ (${latest.lootRing.length})`);
    lootHead.append(lootTitle);

    if (transport.fetchLoot) {
      const filtersBar = document.createElement('div');
      filtersBar.className = 'langs';
      const filterLabels: ReadonlyArray<[LiveLootFilter, string, string]> = [
        ['all', 'All', 'Tất cả'],
        ['rare', 'Rare', 'Hiếm'],
        ['excellent', 'Excellent', 'Hoàn Hảo'],
        ['ancient', 'Ancient', 'Thần'],
        ['jewels', 'Jewels', 'Ngọc'],
      ];
      for (const [key, en, vi] of filterLabels) {
        const fBtn = document.createElement('button');
        fBtn.type = 'button';
        fBtn.textContent = lang === 'vi' ? vi : en;
        fBtn.setAttribute('aria-pressed', String(activeLootFilter === key));
        fBtn.addEventListener('click', async () => {
          if (!latest || !transport.fetchLoot) return;
          activeLootFilter = key;
          try {
            const nextLoot = await transport.fetchLoot(latest.season, latest.characterName, key);
            latest = { ...latest, lootFilter: key, lootRing: nextLoot };
          } catch { /* keep existing loot list */ }
          render();
        });
        filtersBar.append(fBtn);
      }
      lootHead.append(filtersBar);
    }
    lootSec.append(lootHead);

    const lootList = document.createElement('ul');
    lootList.className = 'hnmo-live-loot-list';
    for (const entry of latest.lootRing.slice(0, 25)) {
      const li = document.createElement('li');
      const time = new Date(entry.atIso).toLocaleTimeString(lang === 'vi' ? 'vi-VN' : 'en-AU', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
      const status = entry.pickedUp ? tx('Picked', 'Đã nhặt') : tx('Dropped', 'Rơi');
      li.textContent = `${time} · [${status}] ${formatLiveItemTitle(entry.item, lang)}`;
      lootList.append(li);
    }
    if (!latest.lootRing.length) {
      const p = document.createElement('p');
      p.textContent = tx('No drops recorded yet in this session.', 'Chưa ghi nhận vật phẩm rơi trong phiên này.');
      lootSec.append(p);
    } else {
      lootSec.append(lootList);
    }
    container.append(lootSec);

    // 30-day Sydney History
    const histSec = document.createElement('div');
    const histTitle = document.createElement('h3');
    histTitle.textContent = tx(`30-Day OffLevel History (${latest.history30d.length})`, `Lịch Sử OffLevel 30 Ngày (${latest.history30d.length})`);
    histSec.append(histTitle);
    if (!latest.history30d.length) {
      const p = document.createElement('p');
      p.textContent = tx('No historical sessions recorded yet.', 'Chưa có lịch sử phiên treo máy nào.');
      histSec.append(p);
    } else {
      const scroll = document.createElement('div');
      scroll.className = 'account-scroll';
      const tbl = document.createElement('table');
      const thead = document.createElement('thead');
      const trH = document.createElement('tr');
      for (const col of [tx('Date / Character', 'Ngày / Nhân vật'), tx('Realm', 'Máy chủ'), tx('Duration', 'Thời lượng'), 'EXP', tx('Zen Spent', 'Zen đã dùng')]) {
        const th = document.createElement('th'); th.textContent = col; trH.append(th);
      }
      thead.append(trH);
      const tbody = document.createElement('tbody');
      for (const row of latest.history30d.slice(0, 30)) {
        const tr = document.createElement('tr');
        const label = row.dateSydney ? `${row.dateSydney} · ${row.characterName}` : row.characterName;
        for (const val of [label, row.season.toUpperCase(), `${row.durationMinutes}m`, row.expGained.toLocaleString(), row.zenSpent.toLocaleString()]) {
          const td = document.createElement('td'); td.textContent = val; tr.append(td);
        }
        tbody.append(tr);
      }
      tbl.append(thead, tbody);
      scroll.append(tbl);
      histSec.append(scroll);
    }
    container.append(histSec);

    if (latest.canPush !== false) {
      pushCtrl.render();
      container.append(pushHost);
    }
  };

  const ensureStream = (snap: LiveCharacterStateSnapshot | null) => {
    if (!snap || !snap.enabled || !snap.characterName || !transport.subscribeStream) {
      stopStream();
      return;
    }
    const nextKey = `${snap.season}:${snap.characterName}`;
    if (streamKey === nextKey && closeStream) return;
    stopStream();
    streamKey = nextKey;
    closeStream = transport.subscribeStream(
      snap.season,
      snap.characterName,
      (raw) => {
        if (!latest || latest.characterName !== raw.character.characterName) return;
        const merged = normalizeLivePortalState({
          state: raw,
          seasonFallback: latest.season,
          resets: latest.resets,
          vapidPublicKey: latest.vapidPublicKey,
          canControl: latest.canControl,
          canSpectate: latest.canSpectate,
          canPush: latest.canPush,
          lootFilter: latest.lootFilter,
          initialAlertEvents: latest.initialAlertEvents,
        });
        latest = {
          ...merged,
          frame: {
            ...latest.frame,
            heroX: raw.character.x ?? latest.frame.heroX,
            heroY: raw.character.y ?? latest.frame.heroY,
          },
          lootRing: latest.lootRing,
          history30d: latest.history30d,
        };
        render();
      },
      (errCode) => {
        if (errCode === 'duration_limit' || errCode === 'session_expired' || errCode === 'feature_not_licensed') {
          stopStream();
        }
      },
    );
  };

  const refresh = async (season?: string, characterName?: string) => {
    const targetChar = characterName ?? (selectedCharacter || undefined);
    if (targetChar) selectedCharacter = targetChar;
    try {
      latest = await transport.fetchState(season, targetChar);
      if (latest?.initialAlertEvents?.length) {
        pushCtrl.setSelectedEvents(latest.initialAlertEvents);
      }
    } catch {
      latest = null;
    }
    ensureStream(latest);
    render();
  };

  return {
    refresh,
    setLanguage() {
      render();
    },
    stopStream,
    dispose() {
      stopStream();
      spectator.dispose();
    },
  };
}
