export interface AfkLootItem {
  itemName: string;
  tooltipSummary?: string;
  level: number;
  isExcellent?: boolean;
  isAncient?: boolean;
  isRare?: boolean;
  droppedAtUtc?: string;
}

export interface AfkAlertItem {
  type: string;
  message: string;
  createdAtUtc?: string;
}

export interface AfkCompanionStatus {
  enabled?: boolean;
  realmKey: string;
  characterName: string;
  level: number;
  reset: number;
  expPerHour?: number;
  hp: number;
  maxHp: number;
  mp?: number;
  maxMp?: number;
  sd?: number;
  maxSd?: number;
  mapId?: number;
  mapName: string;
  x: number;
  y: number;
  potionsLeft?: number;
  freeBagSlots?: number;
  autoPlayEnabled: boolean;
  offLevelEnabled: boolean;
  activeLootFilter?: string;
  savedLootFilters?: readonly string[];
  summary?: {
    durationSeconds?: number;
    levelsGained?: number;
    resetsGained?: number;
    rareDrops?: readonly string[];
    deaths?: number;
    zenDelta?: number;
  };
  lootFeed?: readonly AfkLootItem[];
  alerts?: readonly AfkAlertItem[];
}

export interface AccountAfkCompanionOptions {
  getLanguage: () => 'en' | 'vi';
  getRealm: () => string;
  getCharacters: () => readonly string[];
  onAvailabilityChange?: (available: boolean) => void;
}

export interface AccountAfkCompanionHandle {
  readonly root: HTMLElement;
  probe: () => Promise<boolean>;
  open: () => Promise<void>;
  refresh: () => Promise<void>;
  stopPolling: () => void;
  setLanguage: (lang: 'en' | 'vi') => void;
  reset: () => void;
}

const TEXTS = {
  en: {
    character: 'Character',
    refresh: 'Refresh',
    loading: 'Checking AFK status…',
    disabled: 'AFK watch is turned off on this server.',
    offline: 'This character is not online or AFK right now.',
    rateLimited: 'Too many requests. Waiting before refreshing again.',
    error: 'Could not load AFK status right now.',
    level: 'Level',
    reset: 'Reset',
    map: 'Map',
    health: 'Health (HP)',
    mana: 'Mana (MP)',
    shield: 'Shield (SD)',
    potions: 'Potions left',
    bagFree: 'Free bag slots',
    expHour: 'EXP / hour',
    autoPlayOn: 'Auto Play: ON',
    autoPlayOff: 'Auto Play: OFF',
    offLevelOn: 'Auto Play after leaving: ON',
    offLevelOff: 'Auto Play after leaving: OFF',
    stopOffLevel: 'Stop Auto Play',
    stopAutoPlay: 'Stop Auto Play',
    stopIdle: 'Not AFK',
    safeTown: 'Return to safe town',
    stopping: 'Stopping…',
    recalling: 'Returning to safe town…',
    foundTitle: 'Items found',
    foundEmpty: 'No items found yet in this session.',
    alertsTitle: 'Alerts',
    actionFailed: 'Action failed.',
    stoppedOk: 'Stopped.',
    safeTownOk: 'Returned to safe town.',
    lootFilterLabel: 'Loot filter',
    lootFilterActive: 'Active',
    lootFilterApply: 'Apply filter',
    lootFilterSwitching: 'Switching loot filter…',
    lootFilterSwitchedOk: 'Loot filter updated.',
    lootFilterEmpty: 'No saved loot filters yet.',
    unreachable: "Can't reach the server. Retrying…",
  },
  vi: {
    character: 'Nhân vật',
    refresh: 'Làm mới',
    loading: 'Đang kiểm tra trạng thái treo máy…',
    disabled: 'Tính năng theo dõi treo máy đang tắt trên server này.',
    offline: 'Nhân vật này hiện không trực tuyến hoặc chưa treo máy.',
    rateLimited: 'Gửi quá nhiều yêu cầu. Đang chờ trước khi tải lại.',
    error: 'Không thể tải trạng thái treo máy lúc này.',
    level: 'Cấp độ',
    reset: 'Reset',
    map: 'Bản đồ',
    health: 'Máu (HP)',
    mana: 'Mana (MP)',
    shield: 'Giáp (SD)',
    potions: 'Bình máu còn',
    bagFree: 'Ô túi trống',
    expHour: 'EXP / giờ',
    autoPlayOn: 'Auto Play: BẬT',
    autoPlayOff: 'Auto Play: TẮT',
    offLevelOn: 'Tự động chơi khi đã thoát: BẬT',
    offLevelOff: 'Tự động chơi khi đã thoát: TẮT',
    stopOffLevel: 'Dừng tự động chơi',
    stopAutoPlay: 'Dừng Auto Play',
    stopIdle: 'Đang dừng',
    safeTown: 'Về thành an toàn',
    stopping: 'Đang dừng…',
    recalling: 'Đang đưa về thành…',
    foundTitle: 'Đồ đã nhặt',
    foundEmpty: 'Chưa nhặt được món nào trong phiên này.',
    alertsTitle: 'Cảnh báo',
    actionFailed: 'Thao tác không thành công.',
    stoppedOk: 'Đã dừng.',
    safeTownOk: 'Đã đưa về thành an toàn.',
    lootFilterLabel: 'Bộ lọc nhặt đồ',
    lootFilterActive: 'Đang dùng',
    lootFilterApply: 'Áp dụng bộ lọc',
    lootFilterSwitching: 'Đang đổi bộ lọc nhặt đồ…',
    lootFilterSwitchedOk: 'Đã đổi bộ lọc nhặt đồ.',
    lootFilterEmpty: 'Chưa có bộ lọc nhặt đồ nào được lưu.',
    unreachable: 'Không kết nối được server. Đang thử lại…',
  },
} as const;

function decodeHtmlText(raw: string): string {
  return raw
    .replace(/&amp;/g, '&')
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&#39;/g, "'")
    .replace(/&#x27;/gi, "'");
}

function el<K extends keyof HTMLElementTagNameMap>(tag: K, text?: string, className?: string): HTMLElementTagNameMap[K] {
  const node = document.createElement(tag);
  if (text !== undefined) node.textContent = text;
  if (className) node.className = className;
  return node;
}

export function mountAfkCompanion(host: HTMLElement, options: AccountAfkCompanionOptions): AccountAfkCompanionHandle {
  const root = el('div', undefined, 'hnmo-afk-wrap');
  const toolbar = el('div', undefined, 'hnmo-afk-toolbar');
  const charSelect = el('select');
  const refreshBtn = el('button', '', 'secondary');
  refreshBtn.type = 'button';
  toolbar.append(charSelect, refreshBtn);

  const message = el('p', undefined, 'message');
  message.setAttribute('role', 'status');
  message.setAttribute('aria-live', 'polite');

  const body = el('div', undefined, 'hnmo-afk-wrap');
  body.hidden = true;

  root.append(toolbar, message, body);
  host.append(root);

  let language: 'en' | 'vi' = options.getLanguage();
  let lastStatus: AfkCompanionStatus | null = null;
  let lastMessageKey: keyof typeof TEXTS.en | null = null;
  let lastMessageTone: 'neutral' | 'ok' | 'error' = 'neutral';
  let customMessage: string | null = null;
  let available = false;
  let active = false;
  let busy = false;
  let pollTimer: number | null = null;

  const txt = () => TEXTS[language];

  function syncCharacters(): void {
    const names = options.getCharacters();
    const prev = charSelect.value;
    charSelect.replaceChildren();
    for (const name of names) {
      const opt = el('option', name);
      opt.value = name;
      charSelect.append(opt);
    }
    if (prev && names.includes(prev)) charSelect.value = prev;
    else if (names[0]) charSelect.value = names[0];
    charSelect.hidden = names.length <= 1;
    charSelect.setAttribute('aria-label', txt().character);
  }

  function setStatusMessage(key: keyof typeof TEXTS.en | null, tone: 'neutral' | 'ok' | 'error' = 'neutral', raw?: string): void {
    lastMessageKey = key;
    lastMessageTone = tone;
    customMessage = raw ?? null;
    if (!key && !raw) {
      message.textContent = '';
      message.className = 'message';
      return;
    }
    message.textContent = raw ?? (key ? txt()[key] : '');
    message.className = tone === 'error' ? 'message error' : tone === 'ok' ? 'message ok' : 'message';
  }

  function setAvailable(next: boolean): void {
    if (available === next) return;
    available = next;
    options.onAvailabilityChange?.(next);
  }

  function renderStatus(data: AfkCompanionStatus | null): void {
    refreshBtn.textContent = txt().refresh;
    charSelect.setAttribute('aria-label', txt().character);
    if (!data) {
      body.hidden = true;
      body.replaceChildren();
      return;
    }
    body.hidden = false;

    const badges = el('div', undefined, 'hnmo-afk-status-row');
    const autoBadge = el('span', data.autoPlayEnabled ? txt().autoPlayOn : txt().autoPlayOff, `hnmo-afk-badge${data.autoPlayEnabled ? ' is-on' : ''}`);
    const offBadge = el('span', data.offLevelEnabled ? txt().offLevelOn : txt().offLevelOff, `hnmo-afk-badge${data.offLevelEnabled ? ' is-on' : ''}`);
    badges.append(autoBadge, offBadge);

    const grid = el('div', undefined, 'hnmo-afk-grid');

    const levelCard = el('div', undefined, 'hnmo-afk-card');
    levelCard.append(el('div', txt().level, 'hnmo-afk-label'));
    const levelText = data.reset > 0 ? `${data.level} (${txt().reset} ${data.reset})` : String(data.level);
    levelCard.append(el('div', levelText, 'hnmo-afk-value'));

    const mapCard = el('div', undefined, 'hnmo-afk-card');
    mapCard.append(el('div', txt().map, 'hnmo-afk-label'));
    const mapText = `${decodeHtmlText(data.mapName || '')} (${data.x}, ${data.y})`;
    mapCard.append(el('div', mapText, 'hnmo-afk-value'));

    const barCard = (label: string, value: number, max: number, kind: 'hp' | 'mp' | 'sd'): HTMLElement => {
      const card = el('div', undefined, 'hnmo-afk-card');
      const pct = Math.max(0, Math.min(100, Math.round((value / Math.max(1, max || 1)) * 100)));
      const track = el('div', undefined, 'hnmo-afk-hp-track');
      const fill = el('div', undefined, `hnmo-afk-hp-fill is-${kind}`);
      fill.style.width = `${pct}%`;
      track.append(fill);
      card.append(el('div', label, 'hnmo-afk-label'), el('div', `${value} / ${max} (${pct}%)`, 'hnmo-afk-value'), track);
      return card;
    };

    grid.append(levelCard, mapCard, barCard(txt().health, data.hp, data.maxHp, 'hp'));
    // A season without shield (Classic 0.97d) reports 0 as the most; it gets no bar.
    if (data.maxMp) grid.append(barCard(txt().mana, data.mp ?? 0, data.maxMp, 'mp'));
    if (data.maxSd) grid.append(barCard(txt().shield, data.sd ?? 0, data.maxSd, 'sd'));

    if (typeof data.potionsLeft === 'number') {
      const potCard = el('div', undefined, 'hnmo-afk-card');
      potCard.append(el('div', txt().potions, 'hnmo-afk-label'), el('div', String(data.potionsLeft), 'hnmo-afk-value'));
      grid.append(potCard);
    }
    if (typeof data.freeBagSlots === 'number') {
      const bagCard = el('div', undefined, 'hnmo-afk-card');
      bagCard.append(el('div', txt().bagFree, 'hnmo-afk-label'), el('div', String(data.freeBagSlots), 'hnmo-afk-value'));
      grid.append(bagCard);
    }
    if (typeof data.expPerHour === 'number' && data.expPerHour > 0) {
      const expCard = el('div', undefined, 'hnmo-afk-card');
      expCard.append(el('div', txt().expHour, 'hnmo-afk-label'), el('div', data.expPerHour.toLocaleString(), 'hnmo-afk-value'));
      grid.append(expCard);
    }

    const actions = el('div', undefined, 'hnmo-afk-actions');
    const stopAction = data.offLevelEnabled ? 'ToggleOffLevel' : 'ToggleAutoPlay';
    const stopLabel = data.offLevelEnabled ? txt().stopOffLevel : data.autoPlayEnabled ? txt().stopAutoPlay : txt().stopIdle;
    const stopBtn = el('button', stopLabel, 'hnmo-afk-stop');
    stopBtn.type = 'button';
    stopBtn.disabled = busy || (!data.offLevelEnabled && !data.autoPlayEnabled);
    stopBtn.addEventListener('click', () => { void sendAction(stopAction, 'stopping', 'stoppedOk'); });

    const townBtn = el('button', txt().safeTown, 'secondary');
    townBtn.type = 'button';
    townBtn.disabled = busy;
    townBtn.addEventListener('click', () => { void sendAction('SafeTown', 'recalling', 'safeTownOk'); });
    actions.append(stopBtn, townBtn);

    const filterRow = el('div', undefined, 'hnmo-afk-filter-row');
    const savedFilters = data.savedLootFilters ?? [];
    if (savedFilters.length > 0) {
      const filterLabel = el('span', `${txt().lootFilterLabel}${data.activeLootFilter ? ` (${txt().lootFilterActive}: ${data.activeLootFilter})` : ''}:`, 'hnmo-afk-label');
      const filterSelect = document.createElement('select');
      filterSelect.className = 'hnmo-afk-filter-select';
      filterSelect.setAttribute('aria-label', txt().lootFilterLabel);
      for (const name of savedFilters) {
        const opt = document.createElement('option');
        opt.value = name;
        opt.textContent = name;
        if (data.activeLootFilter && data.activeLootFilter.toLowerCase() === name.toLowerCase()) {
          opt.selected = true;
        }
        filterSelect.append(opt);
      }
      const applyFilterBtn = el('button', txt().lootFilterApply, 'secondary');
      applyFilterBtn.type = 'button';
      applyFilterBtn.disabled = busy;
      applyFilterBtn.addEventListener('click', () => {
        const chosen = filterSelect.value.trim();
        if (chosen) {
          void sendAction('SwitchLootFilter', 'lootFilterSwitching', 'lootFilterSwitchedOk', chosen);
        }
      });
      filterRow.append(filterLabel, filterSelect, applyFilterBtn);
    } else {
      filterRow.append(el('span', `${txt().lootFilterLabel}: ${txt().lootFilterEmpty}`, 'hnmo-afk-loot-meta'));
    }

    const foundHeading = el('h3', txt().foundTitle);
    const items = data.lootFeed ?? [];
    let foundContent: HTMLElement;
    if (items.length === 0 && !(data.summary?.rareDrops?.length)) {
      foundContent = el('p', txt().foundEmpty, 'hnmo-afk-loot-meta');
    } else {
      const list = el('ul', undefined, 'hnmo-afk-loot-list');
      for (const item of items) {
        const cls = item.isAncient ? ' is-ancient' : item.isExcellent ? ' is-excellent' : item.isRare ? ' is-rare' : '';
        const li = el('li', undefined, `hnmo-afk-loot-item${cls}`);
        const name = `${decodeHtmlText(item.itemName)}${item.level > 0 ? ` +${item.level}` : ''}`;
        li.append(el('strong', name));
        if (item.tooltipSummary) {
          li.append(el('span', decodeHtmlText(item.tooltipSummary), 'hnmo-afk-loot-meta'));
        }
        list.append(li);
      }
      foundContent = list;
    }

    const nodes: HTMLElement[] = [badges, grid, actions, filterRow, foundHeading, foundContent];
    if (data.alerts && data.alerts.length > 0) {
      nodes.push(el('h3', txt().alertsTitle));
      const alertList = el('ul', undefined, 'hnmo-afk-loot-list');
      for (const alert of data.alerts) {
        const li = el('li', undefined, 'hnmo-afk-loot-item');
        li.append(el('span', decodeHtmlText(alert.message)));
        alertList.append(li);
      }
      nodes.push(alertList);
    }

    body.replaceChildren(...nodes);
  }

  async function fetchStatus(silentProbe = false): Promise<boolean> {
    syncCharacters();
    const realm = options.getRealm() || 's6';
    const character = charSelect.value.trim();
    const params = new URLSearchParams({ realm });
    if (character) params.set('character', character);
    if (!silentProbe && !lastStatus) setStatusMessage('loading', 'neutral');

    try {
      const response = await fetch(`/portal/afk-companion/status?${params.toString()}`, {
        method: 'GET',
        cache: 'no-store',
        credentials: 'same-origin',
      });
      const parsed = await response.json().catch(() => null) as (AfkCompanionStatus & { error?: string; feature?: string }) | null;

      if (response.status === 401) {
        setAvailable(false);
        stopPolling();
        lastStatus = null;
        renderStatus(null);
        return false;
      }
      if (response.status === 403 && (parsed?.error === 'feature_disabled' || parsed?.feature === 'mobile_afk_companion')) {
        setAvailable(false);
        stopPolling();
        lastStatus = null;
        renderStatus(null);
        setStatusMessage('disabled', 'error');
        return false;
      }
      if (parsed && parsed.enabled === false) {
        if (!silentProbe && lastStatus) {
          setStatusMessage('unreachable', 'error');
          startPolling(30_000);
          return true;
        }
        setAvailable(false);
        stopPolling();
        lastStatus = null;
        renderStatus(null);
        setStatusMessage('disabled', 'error');
        return false;
      }
      if (response.status === 404 && !parsed?.error) {
        setAvailable(false);
        stopPolling();
        lastStatus = null;
        renderStatus(null);
        setStatusMessage('disabled', 'error');
        return false;
      }
      if (response.status === 503 || response.status === 502 || (silentProbe && response.status === 401)) {
        if (!silentProbe && lastStatus && response.status !== 401) {
          setStatusMessage('unreachable', 'error');
          startPolling(30_000);
          return true;
        }
        setAvailable(false);
        stopPolling();
        lastStatus = null;
        renderStatus(null);
        return false;
      }

      setAvailable(true);
      if (silentProbe) return true;

      if (response.status === 404) {
        lastStatus = null;
        renderStatus(null);
        setStatusMessage('offline', 'neutral');
        return true;
      }
      if (response.status === 429) {
        setStatusMessage('rateLimited', 'error');
        return true;
      }
      if (!response.ok || !parsed || !parsed.characterName) {
        lastStatus = null;
        renderStatus(null);
        setStatusMessage('error', 'error');
        return true;
      }

      lastStatus = parsed;
      setStatusMessage(null);
      renderStatus(parsed);
      if (active) startPolling(5000);
      return true;
    } catch {
      if (!silentProbe) {
        if (lastStatus) {
          setStatusMessage('unreachable', 'error');
          startPolling(30_000);
        } else {
          setStatusMessage('error', 'error');
        }
      }
      return available;
    }
  }

  async function sendAction(
    action: 'ToggleAutoPlay' | 'ToggleOffLevel' | 'SafeTown' | 'SwitchLootFilter',
    pendingKey: keyof typeof TEXTS.en,
    okKey: keyof typeof TEXTS.en,
    lootFilterPreset?: string,
  ): Promise<void> {
    if (busy) return;
    busy = true;
    renderStatus(lastStatus);
    setStatusMessage(pendingKey, 'neutral');
    try {
      const response = await fetch('/portal/afk-companion/action', {
        method: 'POST',
        cache: 'no-store',
        credentials: 'same-origin',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          realm: options.getRealm() || 's6',
          characterName: lastStatus?.characterName || charSelect.value.trim() || undefined,
          action,
          ...(lootFilterPreset ? { lootFilterPreset } : {}),
        }),
      });
      const parsed = await response.json().catch(() => null) as { success?: boolean; error?: string; message?: string } | null;
      if (response.status === 403 && parsed?.error === 'feature_disabled') {
        setAvailable(false);
        stopPolling();
        lastStatus = null;
        renderStatus(null);
        setStatusMessage('disabled', 'error');
        return;
      }
      if (!response.ok || parsed?.success === false) {
        setStatusMessage('actionFailed', 'error', parsed?.message || parsed?.error);
        return;
      }
      setStatusMessage(okKey, 'ok');
      await fetchStatus(false);
    } catch {
      setStatusMessage('actionFailed', 'error');
    } finally {
      busy = false;
      renderStatus(lastStatus);
    }
  }

  let pollIntervalMs = 5000;
  function startPolling(intervalMs = 5000): void {
    if (pollTimer !== null && pollIntervalMs === intervalMs && active) return;
    stopPolling();
    active = true;
    pollIntervalMs = intervalMs;
    pollTimer = window.setInterval(() => {
      if (!active || document.hidden) return;
      void fetchStatus(false);
    }, intervalMs);
  }

  function stopPolling(): void {
    active = false;
    if (pollTimer !== null) {
      window.clearInterval(pollTimer);
      pollTimer = null;
    }
  }

  refreshBtn.addEventListener('click', () => { void fetchStatus(false); });
  charSelect.addEventListener('change', () => {
    lastStatus = null;
    void fetchStatus(false);
  });

  renderStatus(null);

  return {
    root,
    probe: () => fetchStatus(true),
    open: async () => {
      active = true;
      await fetchStatus(false);
      if (available) startPolling();
    },
    refresh: () => fetchStatus(false).then(() => undefined),
    stopPolling,
    setLanguage: (lang) => {
      language = lang;
      if (lastMessageKey || customMessage) setStatusMessage(lastMessageKey, lastMessageTone, customMessage ?? undefined);
      renderStatus(lastStatus);
    },
    reset: () => {
      stopPolling();
      lastStatus = null;
      available = true;
      setStatusMessage(null);
      renderStatus(null);
    },
  };
}
