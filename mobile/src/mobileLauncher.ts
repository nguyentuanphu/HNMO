import {
  installMobileBridge,
  isAllowedNativeServerOrigin,
  normalizeOriginUrl,
  parseHnmoDeepLink,
  type ParsedDeepLink,
} from './mobileBridge.js';

export interface SavedServerEntry {
  id: string;
  url: string;
  name: string;
  note?: string;
  lastPlayedAt?: number;
  pinned?: boolean;
}

export interface ServerProbeResult {
  reachable: boolean;
  latencyMs: number;
  serverName: string;
  requireWebsiteLogin?: boolean;
  seasons?: string[];
  error?: string;
}

const SAVED_SERVERS_KEY = 'hnmo.mobile.savedServers.v1';
const OFFICIAL_SERVER_ORIGIN = 'https://play.hnmo.au';

const REALM_LABELS: Readonly<Record<string, string>> = {
  classic: 'Classic 0.97d',
  s6: 'Season 6.3',
  s9: 'Season 9',
  arena: 'Arena',
};

const DEFAULT_SERVERS: SavedServerEntry[] = [
  {
    id: 'hnmo-official',
    url: OFFICIAL_SERVER_ORIGIN,
    name: 'HNMO Official',
    note: 'Official community cluster (HTTPS)',
    pinned: true,
  },
];

interface ProbeElements {
  list: HTMLElement;
  input: HTMLInputElement;
  nameInput: HTMLInputElement;
  probeBtn: HTMLButtonElement;
  connectBtn: HTMLButtonElement;
  qrBtn: HTMLButtonElement;
  statusBox: HTMLElement;
  statusTitle: HTMLElement;
  statusMeta: HTMLElement;
  realmsBox: HTMLElement;
  accountBtn: HTMLButtonElement;
  lanWarning: HTMLElement | null;
}

const LAN_HTTP_WARNING_TEXT = 'LAN connection, not encrypted · Kết nối LAN, không mã hóa';

function loadSavedServers(isNative: boolean): SavedServerEntry[] {
  try {
    const raw = window.localStorage.getItem(SAVED_SERVERS_KEY);
    if (!raw) return [...DEFAULT_SERVERS];
    const parsed = JSON.parse(raw) as unknown;
    if (!Array.isArray(parsed) || parsed.length === 0) return [...DEFAULT_SERVERS];
    const filtered = parsed.filter((item): item is SavedServerEntry => {
      if (!item || typeof item !== 'object' || typeof (item as SavedServerEntry).url !== 'string') return false;
      const origin = normalizeOriginUrl((item as SavedServerEntry).url);
      if (!origin) return false;
      if (isNative && !isAllowedNativeServerOrigin(origin)) return false;
      return true;
    });
    return filtered.length > 0 ? filtered : [...DEFAULT_SERVERS];
  } catch {
    return [...DEFAULT_SERVERS];
  }
}

function syncSavedHostsToNative(servers: readonly SavedServerEntry[]): void {
  try {
    if (window.self !== window.top) return;
  } catch {
    return;
  }
  const allowedOrigins = servers
    .map((s) => normalizeOriginUrl(s.url))
    .filter((u): u is string => Boolean(u && isAllowedNativeServerOrigin(u)));
  const payload = JSON.stringify(allowedOrigins);
  try {
    if (window.HNMONative?.syncSavedHosts) {
      window.HNMONative.syncSavedHosts(payload);
      return;
    }
    window.hnmoNativeChannel?.postMessage?.(
      JSON.stringify({ action: 'syncSavedHosts', originsJson: payload }),
    );
  } catch {
    // Ignore on web or older native hosts.
  }
}

function saveServers(servers: SavedServerEntry[]): void {
  try {
    window.localStorage.setItem(SAVED_SERVERS_KEY, JSON.stringify(servers));
  } catch {
    // Ignore storage quota errors.
  }
  syncSavedHostsToNative(servers);
}

async function httpGetJson<T>(url: string, timeoutMs = 4500): Promise<{ ok: boolean; status: number; data?: T }> {
  const capHttp = typeof window !== 'undefined' ? window.Capacitor?.Plugins?.CapacitorHttp : undefined;
  if (capHttp?.request) {
    try {
      const res = await capHttp.request({
        url,
        method: 'GET',
        connectTimeout: timeoutMs,
        readTimeout: timeoutMs,
      });
      let parsed: unknown = res.data;
      if (typeof parsed === 'string') {
        try {
          parsed = JSON.parse(parsed);
        } catch {
          // Leave raw text when reading /health.
        }
      }
      return { ok: res.status >= 200 && res.status < 300, status: res.status, data: parsed as T };
    } catch {
      return { ok: false, status: 0 };
    }
  }

  const controller = new AbortController();
  const timer = globalThis.setTimeout(() => controller.abort(), timeoutMs);
  try {
    const res = await fetch(url, { method: 'GET', signal: controller.signal, cache: 'no-store' });
    if (!res.ok) return { ok: false, status: res.status };
    const text = await res.text();
    try {
      return { ok: true, status: res.status, data: JSON.parse(text) as T };
    } catch {
      return { ok: true, status: res.status, data: text as unknown as T };
    }
  } catch {
    return { ok: false, status: 0 };
  } finally {
    globalThis.clearTimeout(timer);
  }
}

interface SeasonsJsonPayload {
  s6?: boolean;
  s9?: boolean;
  classic?: boolean;
  arena?: boolean;
  realms?: Record<string, unknown>;
  connect?: Record<string, unknown>;
}

function isRealmEntryEnabled(value: unknown): boolean {
  if (typeof value === 'boolean') return value;
  if (typeof value !== 'object' || value === null) return false;
  const entry = value as { enabled?: unknown; state?: unknown; ready?: unknown };
  if (typeof entry.enabled === 'boolean') return entry.enabled;
  if (typeof entry.state === 'string' && entry.state.trim().toLowerCase() === 'off') return false;
  if (typeof entry.ready === 'boolean') return entry.ready;
  if (typeof entry.state === 'string') return entry.state.trim().length > 0;
  return false;
}

export function extractEnabledRealms(data?: SeasonsJsonPayload): string[] | undefined {
  if (!data) return undefined;
  if (data.realms && typeof data.realms === 'object') {
    const realmKeys = Object.keys(data.realms);
    if (realmKeys.length > 0) {
      const enabled = realmKeys.filter((k) => isRealmEntryEnabled(data.realms?.[k]));
      return enabled.length > 0 ? enabled : undefined;
    }
  }
  const connect = data.connect;
  const order = ['classic', 's6', 's9', 'arena'];
  const keys = new Set<string>([
    ...order,
    ...(connect ? Object.keys(connect) : []),
  ]);
  const enabled: string[] = [];
  for (const key of keys) {
    if (connect && Object.prototype.hasOwnProperty.call(connect, key)) {
      const port = connect[key];
      if (typeof port === 'number' && port > 0) {
        enabled.push(key);
      }
      continue;
    }
    const outerFlag = (data as Record<string, unknown>)[key];
    if (outerFlag === true) {
      enabled.push(key);
    }
  }
  return enabled.length ? enabled : undefined;
}

export function isValidHealthPayload(data: unknown): boolean {
  if (typeof data === 'string') {
    return data.trim().toLowerCase() === 'ok';
  }
  if (typeof data === 'object' && data !== null) {
    return (data as { ok?: unknown }).ok !== false;
  }
  return false;
}

export async function probeHnmoServer(originUrl: string): Promise<ServerProbeResult> {
  const origin = normalizeOriginUrl(originUrl);
  if (!origin) {
    return { reachable: false, latencyMs: 0, serverName: 'Invalid URL', error: 'Enter an https:// host or hnmo:// link' };
  }

  const t0 = performance.now();
  const health = await httpGetJson<string>(`${origin}/health`);
  const latencyMs = Math.max(1, Math.round(performance.now() - t0));
  if (!health.ok || !isValidHealthPayload(health.data)) {
    return {
      reachable: false,
      latencyMs,
      serverName: new URL(origin).hostname,
      error: health.ok
        ? 'Unexpected /health payload (captive portal or non-HNMO host)'
        : health.status
          ? `Server returned HTTP ${health.status}`
          : 'Unreachable (check host port, Tailscale, or firewall)',
    };
  }

  const [nameRes, settingsRes, seasonsRes] = await Promise.all([
    httpGetJson<{ name?: string }>(`${origin}/game-name.json`),
    httpGetJson<{ requireWebsiteLogin?: boolean }>(`${origin}/website/settings`),
    httpGetJson<SeasonsJsonPayload>(`${origin}/data/seasons.json`),
  ]);

  return {
    reachable: true,
    latencyMs,
    serverName: nameRes.data?.name?.trim() || new URL(origin).hostname,
    requireWebsiteLogin: settingsRes.data?.requireWebsiteLogin,
    seasons: extractEnabledRealms(seasonsRes.data),
  };
}

export function buildTargetGameUrl(origin: string, deepLink?: ParsedDeepLink | null, selectedSeason?: string): string {
  const target = new URL('/index.html', origin);
  const hash = new URLSearchParams();
  if (deepLink?.ticket) {
    hash.set('ticket', deepLink.ticket);
    if (deepLink.user) hash.set('account', deepLink.user);
    if (deepLink.serverId) hash.set('serverId', deepLink.serverId);
  }
  const effectiveSeason = deepLink?.season || selectedSeason;
  if (effectiveSeason) hash.set('season', effectiveSeason);
  const encoded = hash.toString();
  if (encoded) target.hash = encoded;
  return target.toString();
}

export function buildTargetAccountUrl(origin: string, selectedSeason?: string): string {
  const target = new URL('/account.html', origin);
  target.searchParams.set('from', 'launcher');
  if (selectedSeason) target.searchParams.set('season', selectedSeason);
  return target.toString();
}

async function promptHostConfirmation(origin: string, name?: string, season?: string): Promise<boolean> {
  const dialog = document.getElementById('deepLinkConfirmDialog') as (HTMLDialogElement | HTMLElement) | null;
  const titleEl = document.getElementById('confirmHostTitle');
  const originEl = document.getElementById('confirmHostOrigin');
  const metaEl = document.getElementById('confirmHostMeta');
  const acceptBtn = document.getElementById('confirmHostAccept');
  const cancelBtn = document.getElementById('confirmHostCancel');

  const label = name && name !== origin ? `${name} (${origin})` : origin;
  const lanNote = origin.startsWith('http://') ? ` ${LAN_HTTP_WARNING_TEXT}.` : '';
  if (dialog && titleEl && originEl && metaEl && acceptBtn && cancelBtn) {
    titleEl.textContent = name ? `Connect to "${name}"?` : 'Connect to unrecognized server?';
    originEl.textContent = origin;
    metaEl.textContent = season
      ? `This invite wants to save and open ${origin} (realm: ${REALM_LABELS[season] ?? season}).${lanNote} Only continue if you trust this host.`
      : `This invite wants to save and open ${origin}.${lanNote} Only continue if you trust this host.`;
    return new Promise<boolean>((resolve) => {
      let settled = false;
      const finish = (accepted: boolean): void => {
        if (settled) return;
        settled = true;
        acceptBtn.removeEventListener('click', onAccept);
        cancelBtn.removeEventListener('click', onCancel);
        dialog.removeEventListener('cancel', onCancel);
        if ('close' in dialog && typeof dialog.close === 'function' && (dialog as HTMLDialogElement).open) {
          dialog.close();
        }
        dialog.hidden = true;
        resolve(accepted);
      };
      const onAccept = (): void => finish(true);
      const onCancel = (): void => finish(false);
      acceptBtn.addEventListener('click', onAccept);
      cancelBtn.addEventListener('click', onCancel);
      dialog.addEventListener('cancel', onCancel);
      dialog.hidden = false;
      if ('showModal' in dialog && typeof dialog.showModal === 'function') {
        try {
          dialog.showModal();
        } catch {
          // Non-modal fallback when already open or unsupported in minimal DOMs.
        }
      }
    });
  }

  if (typeof window.confirm === 'function') {
    return window.confirm(`Save and connect to unrecognized server ${label}?${lanNote}`);
  }
  return false;
}

export function bootMobileLauncher(): void {
  let pendingHandler: ((link: ParsedDeepLink) => void) | null = null;
  const bridge = installMobileBridge({
    onDeepLink: (link) => {
      if (pendingHandler) pendingHandler(link);
    },
  });

  const el: ProbeElements = {
    list: requireEl<HTMLElement>('serverList'),
    input: requireEl<HTMLInputElement>('serverUrlInput'),
    nameInput: requireEl<HTMLInputElement>('serverNameInput'),
    probeBtn: requireEl<HTMLButtonElement>('probeServerBtn'),
    connectBtn: requireEl<HTMLButtonElement>('connectServerBtn'),
    qrBtn: requireEl<HTMLButtonElement>('scanQrBtn'),
    statusBox: requireEl<HTMLElement>('probeStatus'),
    statusTitle: requireEl<HTMLElement>('probeTitle'),
    statusMeta: requireEl<HTMLElement>('probeMeta'),
    realmsBox: requireEl<HTMLElement>('probeRealms'),
    accountBtn: requireEl<HTMLButtonElement>('openAccountBtn'),
    lanWarning: document.getElementById('lanHttpWarning'),
  };

  let servers = loadSavedServers(bridge.isNative);
  let selectedId = servers[0]?.id ?? '';
  let activeProbeUrl = servers[0]?.url ?? '';
  let selectedSeason: string | undefined;

  function updateLanWarning(rawCandidate?: string): void {
    if (!el.lanWarning) return;
    const raw = rawCandidate ?? el.input.value;
    const deep = parseHnmoDeepLink(raw);
    const origin = deep?.serverUrl ?? normalizeOriginUrl(raw);
    const show = Boolean(origin && origin.startsWith('http://') && isAllowedNativeServerOrigin(origin));
    el.lanWarning.textContent = LAN_HTTP_WARNING_TEXT;
    el.lanWarning.hidden = !show;
  }

  syncSavedHostsToNative(servers);
  el.input.addEventListener('input', () => updateLanWarning());

  function isRecognizedHost(origin: string): boolean {
    if (origin === OFFICIAL_SERVER_ORIGIN) return true;
    return servers.some((s) => normalizeOriginUrl(s.url) === origin && s.id !== 'local-lan');
  }

  function upsertServer(url: string, label?: string): SavedServerEntry {
    const origin = normalizeOriginUrl(url) ?? url.trim();
    const existing = servers.find((s) => s.url === origin);
    if (existing) {
      if (label && label.trim()) existing.name = label.trim();
      existing.lastPlayedAt = Date.now();
      saveServers(servers);
      return existing;
    }
    const created: SavedServerEntry = {
      id: `srv-${Date.now().toString(36)}`,
      url: origin,
      name: label?.trim() || new URL(origin).hostname,
      lastPlayedAt: Date.now(),
    };
    servers = [created, ...servers];
    saveServers(servers);
    return created;
  }

  function renderServers(): void {
    el.list.innerHTML = '';
    for (const srv of servers) {
      const card = document.createElement('button');
      card.type = 'button';
      card.className = `server-card${srv.id === selectedId ? ' active' : ''}`;

      const head = document.createElement('div');
      head.className = 'server-card-head';

      const title = document.createElement('span');
      title.className = 'server-card-name';
      title.textContent = srv.name;
      head.appendChild(title);

      if (!srv.pinned) {
        const removeBtn = document.createElement('span');
        removeBtn.className = 'server-card-remove';
        removeBtn.textContent = '×';
        removeBtn.title = 'Remove server';
        removeBtn.addEventListener('click', (ev) => {
          ev.stopPropagation();
          servers = servers.filter((x) => x.id !== srv.id);
          if (servers.length === 0) servers = [...DEFAULT_SERVERS];
          if (selectedId === srv.id) selectedId = servers[0].id;
          saveServers(servers);
          selectServer(servers.find((x) => x.id === selectedId) ?? servers[0]);
        });
        head.appendChild(removeBtn);
      }

      const urlLine = document.createElement('div');
      urlLine.className = 'server-card-url';
      urlLine.textContent = srv.url;

      card.append(head, urlLine);
      const noteText = srv.url.startsWith('http://')
        ? (srv.note ? `${srv.note} · ${LAN_HTTP_WARNING_TEXT}` : LAN_HTTP_WARNING_TEXT)
        : srv.note;
      if (noteText) {
        const noteLine = document.createElement('div');
        noteLine.className = 'server-card-note';
        noteLine.textContent = noteText;
        card.appendChild(noteLine);
      }

      card.addEventListener('click', () => {
        bridge.haptic('click');
        selectServer(srv);
      });
      el.list.appendChild(card);
    }
  }

  async function runProbe(rawInput: string, persistName?: string): Promise<void> {
    const deep = parseHnmoDeepLink(rawInput);
    const resolvedOrigin = deep?.serverUrl ?? normalizeOriginUrl(rawInput);
    el.realmsBox.hidden = true;
    el.realmsBox.innerHTML = '';
    if (!resolvedOrigin) {
      el.statusBox.dataset.state = 'error';
      el.statusTitle.textContent = 'Invalid server URL or invite link';
      el.statusMeta.textContent = 'Use https://your-host.ts.net or paste an hnmo://join?... link.';
      return;
    }
    if (bridge.isNative && !isAllowedNativeServerOrigin(resolvedOrigin)) {
      updateLanWarning(resolvedOrigin);
      el.statusBox.dataset.state = 'error';
      el.statusTitle.textContent = 'HTTPS required for public hosts';
      el.statusMeta.textContent = 'Public hosts require https://. Unencrypted http:// is allowed only for private/LAN hosts (10/8, 172.16–31/12, 192.168/16, 100.64–127/10, .local).';
      return;
    }
    updateLanWarning(resolvedOrigin);

    activeProbeUrl = resolvedOrigin;
    el.statusBox.dataset.state = 'loading';
    el.statusTitle.textContent = `Checking ${resolvedOrigin}...`;
    el.statusMeta.textContent = 'Probing /health, /game-name.json, /website/settings, and /data/seasons.json';

    const result = await probeHnmoServer(resolvedOrigin);
    if (!result.reachable) {
      el.statusBox.dataset.state = 'error';
      el.statusTitle.textContent = `${result.serverName} offline`;
      el.statusMeta.textContent = result.error ?? 'Could not connect to server';
      return;
    }

    const updated = upsertServer(resolvedOrigin, persistName || deep?.name || result.serverName);
    selectedId = updated.id;
    renderServers();

    const isHttp = resolvedOrigin.startsWith('http://');
    const authLabel = result.requireWebsiteLogin ? 'Website account sign-in' : 'Direct Realm login';
    const realmsLabel = result.seasons?.length
      ? `Realms: ${result.seasons.map((s) => REALM_LABELS[s] ?? s.toUpperCase()).join(', ')}`
      : 'Default realm';
    const tlsNote = isHttp ? ` · HTTP (${LAN_HTTP_WARNING_TEXT})` : ' · HTTPS';

    el.statusBox.dataset.state = 'ok';
    el.statusTitle.textContent = `${result.serverName} · Online (${result.latencyMs} ms)`;
    el.statusMeta.textContent = `${authLabel} · ${realmsLabel}${tlsNote}`;

    if (result.seasons?.length) {
      if (deep?.season && result.seasons.includes(deep.season)) {
        selectedSeason = deep.season;
      } else if (!selectedSeason || !result.seasons.includes(selectedSeason)) {
        selectedSeason = result.seasons.includes('s6') ? 's6' : result.seasons[0];
      }
      el.realmsBox.replaceChildren(
        ...result.seasons.map((seasonKey) => {
          const pill = document.createElement('button');
          pill.type = 'button';
          pill.className = `realm-pill ${seasonKey}`;
          pill.setAttribute('aria-pressed', String(seasonKey === selectedSeason));
          pill.textContent = REALM_LABELS[seasonKey] ?? seasonKey.toUpperCase();
          pill.addEventListener('click', () => {
            bridge.haptic('click');
            selectedSeason = seasonKey;
            for (const peer of el.realmsBox.querySelectorAll('button.realm-pill')) {
              peer.setAttribute('aria-pressed', String(peer === pill));
            }
          });
          return pill;
        }),
      );
      el.realmsBox.hidden = false;
    } else {
      selectedSeason = undefined;
    }
  }

  function selectServer(srv: SavedServerEntry, skipAutoProbe = false): void {
    selectedId = srv.id;
    el.input.value = srv.url;
    el.nameInput.value = srv.name;
    activeProbeUrl = srv.url;
    selectedSeason = undefined;
    updateLanWarning(srv.url);
    renderServers();
    if (skipAutoProbe) {
      el.statusBox.dataset.state = 'error';
      el.statusTitle.textContent = `${srv.name} offline`;
      el.statusMeta.textContent = 'Device is offline. Connect to Wi-Fi or mobile data, then tap Test Host.';
      return;
    }
    void runProbe(srv.url);
  }

  function launchTarget(pathType: 'game' | 'account', deepLink?: ParsedDeepLink | null): void {
    const raw = deepLink?.serverUrl ?? el.input.value ?? activeProbeUrl;
    const origin = normalizeOriginUrl(raw);
    if (!origin) {
      el.statusBox.dataset.state = 'error';
      el.statusTitle.textContent = 'Enter a valid HNMO server URL first';
      el.statusMeta.textContent = 'Example: https://play.hnmo.au or https://your-host.ts.net';
      return;
    }
    if (bridge.isNative && !isAllowedNativeServerOrigin(origin)) {
      updateLanWarning(origin);
      el.statusBox.dataset.state = 'error';
      el.statusTitle.textContent = 'HTTPS required for public hosts';
      el.statusMeta.textContent = 'Public hosts require https://. Unencrypted http:// is allowed only for private/LAN hosts (10/8, 172.16–31/12, 192.168/16, 100.64–127/10, .local).';
      return;
    }
    updateLanWarning(origin);
    bridge.haptic('confirm');
    const saved = upsertServer(origin, el.nameInput.value || deepLink?.name);
    selectedId = saved.id;
    renderServers();

    const destination =
      pathType === 'account'
        ? buildTargetAccountUrl(origin, deepLink?.season || selectedSeason)
        : buildTargetGameUrl(origin, deepLink, selectedSeason);
    window.location.assign(destination);
  }

  async function handleIncomingDeepLink(link: ParsedDeepLink): Promise<void> {
    if (!link.serverUrl || link.action === 'unknown') return;
    if (bridge.isNative && !isAllowedNativeServerOrigin(link.serverUrl)) {
      el.statusBox.dataset.state = 'error';
      el.statusTitle.textContent = 'Rejected insecure invite link';
      el.statusMeta.textContent = 'Public hosts require https://. Unencrypted http:// links are only accepted for private/LAN ranges.';
      return;
    }
    updateLanWarning(link.serverUrl);

    if (!isRecognizedHost(link.serverUrl)) {
      const confirmed = await promptHostConfirmation(link.serverUrl, link.name, link.season);
      if (!confirmed) {
        el.statusBox.dataset.state = 'error';
        el.statusTitle.textContent = 'Connection cancelled';
        el.statusMeta.textContent = `${link.serverUrl} was not saved or opened.`;
        return;
      }
    }

    el.input.value = link.serverUrl;
    if (link.name) el.nameInput.value = link.name;
    upsertServer(link.serverUrl, link.name);
    renderServers();
    if (link.ticket || link.action === 'join') {
      launchTarget('game', link);
    } else {
      void runProbe(link.serverUrl, link.name);
    }
  }

  pendingHandler = (link) => {
    void handleIncomingDeepLink(link);
  };

  el.probeBtn.addEventListener('click', () => {
    bridge.haptic('click');
    void runProbe(el.input.value, el.nameInput.value);
  });

  el.connectBtn.addEventListener('click', () => {
    const maybeDeep = parseHnmoDeepLink(el.input.value);
    if (maybeDeep && maybeDeep.serverUrl && !isRecognizedHost(maybeDeep.serverUrl)) {
      void handleIncomingDeepLink(maybeDeep);
      return;
    }
    launchTarget('game', maybeDeep);
  });

  el.accountBtn.addEventListener('click', () => {
    const maybeDeep = parseHnmoDeepLink(el.input.value);
    launchTarget('account', maybeDeep);
  });

  el.qrBtn.addEventListener('click', async () => {
    bridge.haptic('click');
    if (window.HNMONative?.scanQrCode) {
      try {
        const scanned = await window.HNMONative.scanQrCode();
        if (typeof scanned === 'string' && scanned.trim()) {
          const parsed = parseHnmoDeepLink(scanned);
          if (parsed) await handleIncomingDeepLink(parsed);
          else {
            el.input.value = scanned.trim();
            void runProbe(scanned.trim());
          }
          return;
        }
      } catch {
        // Fall through to prompt/clipboard.
      }
    }

    try {
      const clipText = await navigator.clipboard?.readText?.();
      if (clipText && (clipText.startsWith('https://') || clipText.startsWith('hnmo://'))) {
        const parsed = parseHnmoDeepLink(clipText);
        if (parsed && clipText.trim().startsWith('hnmo://')) {
          await handleIncomingDeepLink(parsed);
        } else {
          el.input.value = clipText.trim();
          void runProbe(clipText.trim());
        }
        return;
      }
    } catch {
      // Clipboard read requires user gesture / grant on some WebViews.
    }

    const pasted = window.prompt('Paste an HNMO invite link (hnmo://join?...) or Host HTTPS URL:');
    if (pasted) {
      const parsed = parseHnmoDeepLink(pasted);
      if (parsed && pasted.trim().startsWith('hnmo://')) {
        await handleIncomingDeepLink(parsed);
      } else {
        el.input.value = pasted.trim();
        void runProbe(pasted.trim());
      }
    }
  });

  try {
    const pendingJoinRaw = window.localStorage.getItem('hnmo.pendingJoin');
    const pendingRawUrl = window.localStorage.getItem('hnmo.pendingRawUrl');
    if (pendingJoinRaw) window.localStorage.removeItem('hnmo.pendingJoin');
    if (pendingRawUrl) window.localStorage.removeItem('hnmo.pendingRawUrl');

    const pending = pendingJoinRaw
      ? (JSON.parse(pendingJoinRaw) as ParsedDeepLink)
      : pendingRawUrl
        ? parseHnmoDeepLink(pendingRawUrl)
        : null;
    if (pending?.serverUrl) {
      renderServers();
      void handleIncomingDeepLink(pending);
      return;
    }
  } catch {
    // Ignore storage errors.
  }

  const initial = servers.find((s) => s.id === selectedId) ?? servers[0];
  renderServers();
  if (initial) selectServer(initial, typeof navigator !== 'undefined' && navigator.onLine === false);
}

function requireEl<T extends HTMLElement>(id: string): T {
  const found = document.getElementById(id);
  if (!found) {
    throw new Error(`launcher.html missing required element #${id}`);
  }
  return found as T;
}

if (typeof window !== 'undefined' && typeof document !== 'undefined') {
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', () => bootMobileLauncher(), { once: true });
  } else {
    bootMobileLauncher();
  }
}
