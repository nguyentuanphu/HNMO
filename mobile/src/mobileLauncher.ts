import {
  installMobileBridge,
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

const REALM_LABELS: Readonly<Record<string, string>> = {
  classic: 'Classic 0.97d',
  s6: 'Season 6.3',
  s9: 'Season 9',
  arena: 'Arena',
};

const DEFAULT_SERVERS: SavedServerEntry[] = [
  {
    id: 'hnmo-official',
    url: 'https://play.hnmo.au',
    name: 'HNMO Official',
    note: 'Official community cluster (HTTPS)',
    pinned: true,
  },
  {
    id: 'local-lan',
    url: 'http://192.168.1.100:8080',
    name: 'Host-Your-Own LAN',
    note: 'Edit IP to your local PC hosting HNMO.Web',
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
}

function loadSavedServers(): SavedServerEntry[] {
  try {
    const raw = window.localStorage.getItem(SAVED_SERVERS_KEY);
    if (!raw) return [...DEFAULT_SERVERS];
    const parsed = JSON.parse(raw) as unknown;
    if (!Array.isArray(parsed) || parsed.length === 0) return [...DEFAULT_SERVERS];
    return parsed.filter(
      (item): item is SavedServerEntry =>
        Boolean(item && typeof item === 'object' && typeof (item as SavedServerEntry).url === 'string'),
    );
  } catch {
    return [...DEFAULT_SERVERS];
  }
}

function saveServers(servers: SavedServerEntry[]): void {
  try {
    window.localStorage.setItem(SAVED_SERVERS_KEY, JSON.stringify(servers));
  } catch {
    // Ignore storage quota errors.
  }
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

export function extractEnabledRealms(data?: SeasonsJsonPayload): string[] | undefined {
  if (!data) return undefined;
  if (data.realms) {
    return Object.keys(data.realms).filter((k) => {
      const value = data.realms?.[k];
      return typeof value === 'object' && value !== null
        ? (value as { enabled?: boolean }).enabled !== false
        : Boolean(value);
    });
  }
  const connect = data.connect;
  const order = ['classic', 's6', 's9', 'arena'];
  const keys = new Set<string>([
    ...order,
    ...(connect ? Object.keys(connect) : []),
  ]);
  const enabled: string[] = [];
  for (const key of keys) {
    const outerFlag = (data as Record<string, unknown>)[key];
    if (outerFlag === false) continue;
    const port = connect?.[key];
    const hasPort = typeof port === 'number' && port > 0;
    if (outerFlag === true || hasPort) {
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
    return { reachable: false, latencyMs: 0, serverName: 'Invalid URL', error: 'Enter an http(s):// host or hnmo:// link' };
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

export function bootMobileLauncher(): void {
  const bridge = installMobileBridge({
    onDeepLink: (link) => handleIncomingDeepLink(link),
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
  };

  let servers = loadSavedServers();
  let selectedId = servers[0]?.id ?? '';
  let activeProbeUrl = servers[0]?.url ?? '';
  let selectedSeason: string | undefined;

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
      if (srv.note) {
        const noteLine = document.createElement('div');
        noteLine.className = 'server-card-note';
        noteLine.textContent = srv.note;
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
      el.statusMeta.textContent = 'Use https://your-host.ts.net, http://192.168.x.x:8080, or paste an hnmo://join?... link.';
      return;
    }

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
    const tlsNote = isHttp ? ' · LAN/HTTP cleartext' : ' · HTTPS';

    el.statusBox.dataset.state = 'ok';
    el.statusTitle.textContent = `${result.serverName} · Online (${result.latencyMs} ms)`;
    el.statusMeta.textContent = `${authLabel} · ${realmsLabel}${tlsNote}`;

    if (result.seasons?.length) {
      if (!selectedSeason || !result.seasons.includes(selectedSeason)) {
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
      el.statusMeta.textContent = 'Example: https://play.hnmo.au or http://192.168.1.50:8080';
      return;
    }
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

  function handleIncomingDeepLink(link: ParsedDeepLink): void {
    if (!link.serverUrl) return;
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

  el.probeBtn.addEventListener('click', () => {
    bridge.haptic('click');
    void runProbe(el.input.value, el.nameInput.value);
  });

  el.connectBtn.addEventListener('click', () => {
    const maybeDeep = parseHnmoDeepLink(el.input.value);
    launchTarget('game', maybeDeep);
  });

  el.accountBtn.addEventListener('click', () => {
    launchTarget('account');
  });

  el.qrBtn.addEventListener('click', async () => {
    bridge.haptic('click');
    if (window.HNMONative?.scanQrCode) {
      try {
        const scanned = await window.HNMONative.scanQrCode();
        if (typeof scanned === 'string' && scanned.trim()) {
          const parsed = parseHnmoDeepLink(scanned);
          if (parsed) handleIncomingDeepLink(parsed);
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
      if (clipText && (clipText.startsWith('http') || clipText.startsWith('hnmo://'))) {
        el.input.value = clipText.trim();
        void runProbe(clipText.trim());
        return;
      }
    } catch {
      // Clipboard read requires user gesture / grant on some WebViews.
    }

    const pasted = window.prompt('Paste an HNMO invite link (hnmo://join?...) or Host Server URL:');
    if (pasted) {
      const parsed = parseHnmoDeepLink(pasted);
      if (parsed) handleIncomingDeepLink(parsed);
      else {
        el.input.value = pasted.trim();
        void runProbe(pasted.trim());
      }
    }
  });

  try {
    const pendingRaw = window.localStorage.getItem('hnmo.pendingJoin');
    if (pendingRaw) {
      window.localStorage.removeItem('hnmo.pendingJoin');
      const pending = JSON.parse(pendingRaw) as ParsedDeepLink;
      if (pending?.serverUrl) {
        handleIncomingDeepLink(pending);
        return;
      }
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
