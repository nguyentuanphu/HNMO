/**
 * HNMO 1.0.8+ Mobile Native Bridge (`mobileBridge.ts`)
 *
 * Works in TWO contexts without requiring a bundler or `@capacitor/*` entries in `index.html`'s importmap:
 * 1. Compiled inside Capacitor's local `public/launcher.html`.
 * 2. Loaded from `client/web` (`public/js/mobileBridge.js`) or injected at document-start when the
 *    native shell navigates the WebView to a self-hosted / official `HNMO.Web` origin.
 *
 * Transport resolution order for native APIs:
 *   1) `window.HNMONative` (top-frame interface injected by Android `MainActivity.kt` / iOS `HnmoBridgeViewController.swift`)
 *   2) `window.hnmoNativeChannel` (AndroidX `WebViewCompat.addWebMessageListener` origin+mainFrame-verified channel)
 *   3) `window.Capacitor?.Plugins` (Capacitor 6 registered JS proxy plugins)
 *   4) Standard Web APIs (`navigator.vibrate`, `screen.orientation`, `navigator.wakeLock`, `window.open`)
 */

export type MobilePlatform = 'android' | 'ios' | 'web';

export type HapticKind =
  | 'skill'
  | 'potion'
  | 'hit'
  | 'crit'
  | 'death'
  | 'click'
  | 'confirm'
  | 'error'
  | 'ui';

export interface SafeAreaInsets {
  top: number;
  right: number;
  bottom: number;
  left: number;
}

export interface ParsedDeepLink {
  rawUrl: string;
  action: 'join' | 'ticket' | 'unknown';
  serverUrl?: string;
  host?: string;
  port?: number;
  name?: string;
  season?: string;
  serverId?: string;
  user?: string;
  ticket?: string;
}

export interface MobileBridgeOptions {
  /** Optional explicit launcher path when returning from a remote server. Defaults to native goToLauncher(). */
  launcherFallbackUrl?: string;
  /** Disable haptic feedback cleanly. Defaults to reading `localStorage['hnmo.hapticsEnabled'] !== 'false'`. */
  hapticsEnabled?: boolean;
  /** Optional callback invoked instead of redirecting when `hnmo://join` or a Universal Link arrives. */
  onDeepLink?: (link: ParsedDeepLink) => void;
  /** Optional confirmation hook before saving/navigating to a cross-origin deep link host. */
  confirmDeepLink?: (link: ParsedDeepLink) => boolean | Promise<boolean>;
  /** Optional callback fired when OS connectivity transitions offline -> online. */
  onNetworkRestored?: () => void;
  /** Optional callback fired on native foreground/background transition. */
  onLifecycleChange?: (isActive: boolean) => void;
  /** Optional override for whether the current build runs in Store compliance mode (hide direct VietQR/Stripe). */
  storeMode?: boolean;
}

interface CapacitorPluginHandle {
  [method: string]: (...args: unknown[]) => Promise<unknown>;
}

interface CapacitorGlobal {
  isNativePlatform?: () => boolean;
  getPlatform?: () => string;
  Plugins?: {
    App?: CapacitorPluginHandle & {
      exitApp?: () => Promise<void>;
      getLaunchUrl?: () => Promise<{ url?: string } | undefined>;
      addListener?: (event: string, cb: (payload: Record<string, unknown>) => void) => Promise<{ remove: () => void }>;
    };
    Browser?: CapacitorPluginHandle & {
      open?: (opts: { url: string; presentationStyle?: string; toolbarColor?: string }) => Promise<void>;
      close?: () => Promise<void>;
    };
    Haptics?: CapacitorPluginHandle & {
      impact?: (opts: { style: 'HEAVY' | 'MEDIUM' | 'LIGHT' }) => Promise<void>;
      notification?: (opts: { type: 'SUCCESS' | 'WARNING' | 'ERROR' }) => Promise<void>;
      selectionChanged?: () => Promise<void>;
    };
    Keyboard?: CapacitorPluginHandle & {
      hide?: () => Promise<void>;
      addListener?: (event: string, cb: (info: { keyboardHeight?: number }) => void) => Promise<{ remove: () => void }>;
    };
    Network?: CapacitorPluginHandle & {
      getStatus?: () => Promise<{ connected?: boolean; connectionType?: string }>;
      addListener?: (
        event: string,
        cb: (status: { connected?: boolean; connectionType?: string }) => void,
      ) => Promise<{ remove: () => void }>;
    };
    ScreenOrientation?: CapacitorPluginHandle & {
      lock?: (opts: { orientation: string }) => Promise<void>;
      unlock?: () => Promise<void>;
    };
    StatusBar?: CapacitorPluginHandle & {
      hide?: () => Promise<void>;
      setOverlaysWebView?: (opts: { overlay: boolean }) => Promise<void>;
    };
    CapacitorHttp?: {
      request?: (opts: {
        url: string;
        method?: string;
        headers?: Record<string, string>;
        connectTimeout?: number;
        readTimeout?: number;
      }) => Promise<{ status: number; data: unknown; headers: Record<string, string> }>;
    };
  };
}

export interface HNMONativeInterface {
  platform?: 'android' | 'ios';
  isTablet?: boolean;
  storeMode?: boolean;
  appVersion?: string;
  haptic?: (style: string) => void;
  openExternalBrowser?: (url: string) => void;
  setKeepAwake?: (enabled: boolean) => void;
  setOrientationMode?: (mode: 'phone-landscape' | 'tablet-free') => void;
  hideKeyboard?: () => void;
  goToLauncher?: () => void;
  exitApp?: () => void;
  getSafeAreaInsets?: () => string | SafeAreaInsets;
  scanQrCode?: () => Promise<string | null> | void;
  syncSavedHosts?: (originsJson: string) => void;
}

interface BridgeGameState {
  sysMenu?: { isOpen?: boolean; open?: () => Promise<void>; close?: () => void };
  windowMenu?: { isOpen?: boolean; close?: () => void };
  chat?: { isOpen?: boolean };
  mobileHud?: unknown;
}

export interface HnmoNativeMessageChannel {
  postMessage: (message: string) => void;
  onmessage?: ((event: { data: string }) => void) | null;
}

declare global {
  interface Window {
    Capacitor?: CapacitorGlobal;
    HNMONative?: HNMONativeInterface;
    hnmoNativeChannel?: HnmoNativeMessageChannel;
    HNMOMobileBridge?: MobileBridge;
    __hnmoHandleBackButton?: () => boolean;
    __hnmoOnDeepLink?: (url: string) => void;
  }
}

/**
 * Persistent HUD / passive RmlUi documents mirrored from `client/web/src/ui/rml.ts` (`PASSIVE_DOCUMENTS`).
 * Kept in sync across pre- and post-`mobile-tablet-fixes` merges so passive docs never count as closable modals.
 */
export const PERSISTENT_HUD_DOCS = new Set([
  'rml-main_frame',
  'rml-mu_helper_bar',
  'rml-buff_strip',
  'rml-hud_status',
  'rml-map_name',
  'rml-party_list',
  'rml-tooltip',
  'rml-loading',
  'rml-server_select',
  'rml-char_sel_main',
  'rml-hnmo_onboarding',
  'rml-doppelganger_frame',
  'rml-empire_guardian_timer',
  'rml-cursed_temple_system',
  'rml-chat_log',
  'rml-chat_input',
  'rml-system_log',
  'rml-master_level_band',
  'rml-ultimate_autoplay_window',
  'rml-blood_castle_time',
  'rml-chaos_castle_time',
  'rml-duel_window',
  'rml-duel_watch_frame',
  'rml-duel_watch_spectators',
  'rml-siege_warfare',
  'rml-crywolf',
]);

const HAPTICS_PREF_KEY = 'hnmo.hapticsEnabled';
const PENDING_JOIN_KEY = 'hnmo.pendingJoin';

const HAPTIC_COOLDOWN_MS: Record<HapticKind, number> = {
  hit: 95,
  skill: 85,
  crit: 120,
  potion: 150,
  death: 500,
  click: 40,
  ui: 40,
  confirm: 80,
  error: 120,
};

/**
 * Hostnames that open in Chrome Custom Tabs / SFSafariViewController rather than replacing the game WebView.
 * Keep `accounts.google.com` out of this list so GIS popup/callback + SameSite=Strict session cookies stay intact
 * until external PKCE + `hnmo://` single-use ticket handoff lands.
 */
const EXTERNAL_PAYMENT_OR_SOCIAL_HOSTS = [
  'checkout.stripe.com',
  'discord.gg',
  'discord.com',
  'facebook.com',
  'm.facebook.com',
  'zalo.me',
  'youtube.com',
  'youtu.be',
  'pay.payos.vn',
];

function matchesHostDomain(hostname: string, domains: readonly string[]): boolean {
  const lower = hostname.toLowerCase();
  return domains.some((domain) => lower === domain || lower.endsWith(`.${domain}`));
}

export function isExternalRoutingHost(hostname: string): boolean {
  return matchesHostDomain(hostname, EXTERNAL_PAYMENT_OR_SOCIAL_HOSTS);
}

const BRIDGE_RUNTIME_CSS = `
html.hnmo-store-mode [data-hnmo-topup-entry],
html.hnmo-store-mode a[href*="topup.html"],
html.hnmo-store-mode #topup,
html.hnmo-store-mode #testPackages,
html.hnmo-store-mode #milestones,
html.hnmo-store-mode #topup-milestones-section,
html.hnmo-store-mode #mobileHud [data-menu-event="hnmo-topup-milestones-open"],
html.hnmo-store-mode #touchMore [data-event="hnmo-topup-milestones-open"] {
  display: none !important;
}
html.hnmo-store-mode #storeModeTopupNotice {
  display: grid !important;
}
html.hnmo-native #mobileHud .mh-hero,
html.hnmo-native #mobileHud .mh-buffs {
  left: max(8px, var(--hnmo-safe-left, env(safe-area-inset-left, 0px)));
}
html.hnmo-native #mobileHud .mh-hero,
html.hnmo-native #mobileHud .mh-topright,
html.hnmo-native #mobileHud .mh-minimap,
html.hnmo-native #mobileHud .mh-targetbar,
html.hnmo-native #touchBar {
  top: max(6px, var(--hnmo-safe-top, env(safe-area-inset-top, 0px)));
}
html.hnmo-native #mobileHud .mh-minimap {
  right: max(8px, var(--hnmo-safe-right, env(safe-area-inset-right, 0px)));
}
html.hnmo-native #mobileHud .mh-topright {
  right: calc(max(8px, var(--hnmo-safe-right, env(safe-area-inset-right, 0px))) + 44px);
}
html.hnmo-native body.hnmo-modern-hud #touchBar {
  right: calc(max(8px, var(--hnmo-safe-right, env(safe-area-inset-right, 0px))) + 124px) !important;
}
html.hnmo-native.hnmo-keyboard-open #mobileChatBox {
  bottom: max(12px, var(--hnmo-keyboard-inset, 0px)) !important;
}
html.hnmo-native.hnmo-keyboard-open body[data-website-page] {
  padding-bottom: max(80px, var(--hnmo-keyboard-inset, 0px));
}
`;

const STRICT_IPV4_OCTET_RE = /^(0|[1-9][0-9]{0,2})$/;

function hasAmbiguousNumericHost(rawUrlOrAuthority: string): boolean {
  const trimmed = rawUrlOrAuthority.trim();
  const match = /^[a-zA-Z][a-zA-Z0-9+.-]*:\/\/([^/?#]+)/.exec(trimmed);
  const authority = match ? match[1] : trimmed.split('/')[0].split('?')[0].split('#')[0];
  if (!authority || authority.includes('@')) return true;
  if (authority.startsWith('[')) return false;
  const rawHost = authority.replace(/:\d+$/, '');
  if (!rawHost) return true;
  const segments = rawHost.split('.');
  const looksNumericOrSigned = segments.every((seg) => /^[+-]?(?:0[xX][0-9a-fA-F]+|[0-9]+)$/.test(seg));
  if (!looksNumericOrSigned) return false;
  if (segments.length !== 4) return true;
  return !segments.every((seg) => STRICT_IPV4_OCTET_RE.test(seg) && Number(seg) <= 255);
}

export function parseHnmoDeepLink(rawUrl: string): ParsedDeepLink | null {
  const trimmed = rawUrl.trim();
  if (!trimmed) return null;

  let parsed: URL;
  try {
    parsed = new URL(trimmed);
  } catch {
    return null;
  }

  // 1) Custom URI scheme emitted by public/account.html (`launchDesktopAsync`):
  //    hnmo://join?host=...&port=...&name=...&season=...&url=https://...&serverId=...&user=...&ticket=...
  if (parsed.protocol === 'hnmo:') {
    const actionHost = (parsed.hostname || parsed.pathname.replace(/^\/+/, '')).toLowerCase();
    const q = parsed.searchParams;
    const serverUrl = q.get('url') ?? undefined;
    const portRaw = q.get('port');
    const port = portRaw && /^\d+$/.test(portRaw) ? Number(portRaw) : undefined;
    return {
      rawUrl: trimmed,
      action: actionHost === 'join' ? 'join' : 'unknown',
      serverUrl: normalizeOriginUrl(serverUrl),
      host: q.get('host') ?? undefined,
      port,
      name: q.get('name') ?? undefined,
      season: q.get('season') ?? undefined,
      serverId: q.get('serverId') ?? undefined,
      user: q.get('user') ?? undefined,
      ticket: q.get('ticket') ?? undefined,
    };
  }

  // 2) HTTPS App Links / Universal Links pointing directly to an HNMO server origin
  if (parsed.protocol === 'http:' || parsed.protocol === 'https:') {
    const hashParams = new URLSearchParams(parsed.hash.startsWith('#') ? parsed.hash.slice(1) : '');
    const ticket = parsed.searchParams.get('ticket') ?? hashParams.get('ticket') ?? undefined;
    const user =
      parsed.searchParams.get('account') ??
      parsed.searchParams.get('user') ??
      hashParams.get('account') ??
      hashParams.get('user') ??
      undefined;
    const explicitUrl = parsed.searchParams.get('url') ?? undefined;
    if (!explicitUrl && hasAmbiguousNumericHost(trimmed)) {
      return null;
    }
    return {
      rawUrl: trimmed,
      action: ticket ? 'ticket' : 'join',
      serverUrl: normalizeOriginUrl(explicitUrl ?? parsed.origin),
      name: parsed.searchParams.get('name') ?? hashParams.get('name') ?? parsed.hostname,
      season: parsed.searchParams.get('season') ?? hashParams.get('season') ?? undefined,
      serverId: parsed.searchParams.get('serverId') ?? hashParams.get('serverId') ?? undefined,
      user,
      ticket,
    };
  }

  return null;
}

/**
 * Returns `true` only for RFC1918 private LAN IPv4 ranges (`10/8`, `172.16/12`, `192.168/16`),
 * Tailscale CGNAT (`100.64/10`), `.local` mDNS hosts (excluding bundled `app.hnmo.local`),
 * and loopback addresses (`localhost`, `127.0.0.0/8`, `::1`).
 */
export function isPrivateOrLanHostname(hostname: string): boolean {
  const cleaned = hostname.trim().replace(/^\[|\]$/g, '').replace(/\.+$/, '').toLowerCase();
  if (!cleaned) return false;
  if (cleaned.endsWith('.local')) {
    const prefix = cleaned.slice(0, -'.local'.length);
    return Boolean(prefix) && cleaned !== 'app.hnmo.local' && !prefix.endsWith('.');
  }
  if (cleaned === 'localhost' || cleaned.endsWith('.localhost') || cleaned === '::1' || cleaned === '0:0:0:0:0:0:0:1') {
    return true;
  }
  const parts = cleaned.split('.');
  if (parts.length !== 4 || !parts.every((part) => STRICT_IPV4_OCTET_RE.test(part))) return false;
  const a = Number(parts[0]);
  const b = Number(parts[1]);
  const c = Number(parts[2]);
  const d = Number(parts[3]);
  if ([a, b, c, d].some((oct) => oct < 0 || oct > 255)) return false;
  if (a === 10) return true; // 10.0.0.0/8
  if (a === 172 && b >= 16 && b <= 31) return true; // 172.16.0.0/12
  if (a === 192 && b === 168) return true; // 192.168.0.0/16
  if (a === 100 && b >= 64 && b <= 127) return true; // 100.64.0.0/10 (Tailscale CGNAT)
  if (a === 127) return true; // 127.0.0.0/8 loopback
  return false;
}

/**
 * Validates whether a server origin is permitted inside the native mobile shell:
 * - `https://`: allowed for official and verified community hosts.
 * - `http://`: permitted ONLY for private/LAN/Tailscale-CGNAT/mDNS `.local`/loopback hosts;
 *   all public hosts and public IPs MUST use `https://`.
 */
export function isAllowedNativeServerOrigin(originUrl: string | undefined): boolean {
  if (!originUrl) return false;
  const trimmed = originUrl.trim();
  if (!trimmed || hasAmbiguousNumericHost(trimmed)) return false;
  try {
    const u = new URL(trimmed);
    if (u.username || u.password || !u.hostname) return false;
    if (u.protocol === 'https:') return true;
    if (u.protocol === 'http:') return isPrivateOrLanHostname(u.hostname);
    return false;
  } catch {
    return false;
  }
}

export function isAllowedNativeNetworkUrl(rawUrl: string, baseUrl?: string): boolean {
  const trimmed = String(rawUrl ?? '').trim();
  if (!trimmed) return false;
  if (/^[a-zA-Z][a-zA-Z0-9+.-]*:\/\//.test(trimmed) && hasAmbiguousNumericHost(trimmed)) {
    return false;
  }
  try {
    const fallbackBase = typeof window !== 'undefined' && window.location?.href ? window.location.href : 'https://app.hnmo.local/';
    const u = new URL(trimmed, baseUrl ?? fallbackBase);
    if (u.protocol === 'https:' || u.protocol === 'wss:' || u.protocol === 'data:' || u.protocol === 'blob:' || u.protocol === 'capacitor:') {
      return true;
    }
    if (u.protocol === 'http:' || u.protocol === 'ws:') {
      return !u.username && !u.password && isPrivateOrLanHostname(u.hostname);
    }
    return false;
  } catch {
    return false;
  }
}

export function normalizeOriginUrl(candidate: string | undefined): string | undefined {
  if (!candidate) return undefined;
  const trimmed = candidate.trim();
  if (!trimmed) return undefined;
  const bareHostPort = trimmed.split('/')[0].split('?')[0].split('#')[0];
  const bareHost = bareHostPort.replace(/:\d+$/, '').toLowerCase();
  const isBareLanLike =
    /^(\d{1,3}\.){3}\d{1,3}(:\d+)?$/.test(trimmed) ||
    trimmed.startsWith('localhost') ||
    trimmed.startsWith('[::1]') ||
    (bareHost.endsWith('.local') && bareHost !== 'app.hnmo.local');
  const withScheme = /^[a-zA-Z][a-zA-Z0-9+.-]*:\/\//.test(trimmed)
    ? trimmed
    : isBareLanLike
      ? `http://${trimmed}`
      : `https://${trimmed}`;
  if (hasAmbiguousNumericHost(withScheme)) return undefined;
  try {
    const u = new URL(withScheme);
    if (u.protocol !== 'http:' && u.protocol !== 'https:') return undefined;
    if (u.username || u.password || !u.hostname) return undefined;
    return u.origin;
  } catch {
    return undefined;
  }
}

export class MobileBridge {
  readonly platform: MobilePlatform;
  readonly isNative: boolean;
  readonly isTablet: boolean;
  private _storeMode: boolean;

  private readonly options: MobileBridgeOptions;
  private readonly lastHapticAt = new Map<HapticKind, number>();
  private installed = false;
  private wasOffline = false;
  private lastLauncherBackPressMs = 0;
  private keyboardHeightPx = 0;
  private rawWindowOpen: typeof window.open | null = null;
  private cleanups: Array<() => void> = [];

  constructor(options: MobileBridgeOptions = {}) {
    this.options = { ...options };
    this.platform = this.detectPlatform();
    this.isNative = this.detectIsNative();
    this.isTablet = this.detectIsTablet();
    const docHasStoreClass = typeof document !== 'undefined' && Boolean(document.documentElement?.classList?.contains('hnmo-store-mode'));
    this._storeMode = options.storeMode ?? (Boolean(window.HNMONative?.storeMode) || docHasStoreClass);
  }

  get storeMode(): boolean {
    return this._storeMode;
  }

  configure(options: MobileBridgeOptions): void {
    for (const [key, value] of Object.entries(options) as Array<[keyof MobileBridgeOptions, unknown]>) {
      if (value !== undefined) {
        (this.options as Record<string, unknown>)[key] = value;
      }
    }
    if (options.storeMode !== undefined) {
      this._storeMode = options.storeMode;
      this.applyStoreModeCompliance();
    }
  }

  install(): () => void {
    if (this.installed) {
      this.applyStoreModeCompliance();
      return () => this.uninstall();
    }
    this.installed = true;

    const root = document.documentElement;
    root.classList.add('hnmo-mobile-shell');
    if (this.isNative) root.classList.add('hnmo-native');
    root.classList.add(`hnmo-platform-${this.platform}`);
    root.classList.add(this.isTablet ? 'hnmo-tablet' : 'hnmo-phone');

    window.HNMOMobileBridge = this;
    window.__hnmoHandleBackButton = () => this.handleBackButton();
    window.__hnmoOnDeepLink = (url: string) => {
      void this.dispatchIncomingUrl(url);
    };

    this.injectRuntimeStyles();
    this.setupNativeMessageChannel();
    this.applyStoreModeCompliance();
    this.applySafeAreaCssVars();
    this.enforceOrientationPolicy();
    void this.hideSystemBars();
    this.setupKeyboardTracking();
    this.setupLifecycleHooks();
    this.setupNetworkMonitoring();
    this.setupDeepLinkListeners();
    this.setupBackButtonListener();
    this.setupExternalLinkInterceptor();
    this.setupCleartextNetworkGuards();
    this.setupGameplayAndTouchHaptics();
    this.enforceKeepAwakeForGameplay();

    return () => this.uninstall();
  }

  private injectRuntimeStyles(): void {
    if (typeof document === 'undefined' || !document.head || document.getElementById('hnmoMobileBridgeStyles')) {
      return;
    }
    const style = document.createElement('style');
    style.id = 'hnmoMobileBridgeStyles';
    style.textContent = BRIDGE_RUNTIME_CSS;
    document.head.append(style);
  }

  private applyStoreModeCompliance(): void {
    if (typeof document === 'undefined' || !document.documentElement) return;
    const root = document.documentElement;
    const active = this.storeMode || root.classList.contains('hnmo-store-mode') || Boolean(window.HNMONative?.storeMode);
    if (!active) return;
    root.classList.add('hnmo-store-mode');
    for (const id of ['topup', 'testPackages', 'milestones', 'topup-milestones-section']) {
      const node = document.getElementById(id);
      if (node) node.hidden = true;
    }
    const notice = document.getElementById('storeModeTopupNotice');
    if (notice) notice.hidden = false;
  }

  uninstall(): void {
    for (const cleanup of this.cleanups.splice(0)) {
      try {
        cleanup();
      } catch {
        // Ignore teardown noise during page unload.
      }
    }
    this.installed = false;
  }

  isHapticsEnabled(): boolean {
    if (typeof this.options.hapticsEnabled === 'boolean') {
      return this.options.hapticsEnabled;
    }
    try {
      return window.localStorage?.getItem(HAPTICS_PREF_KEY) !== 'false';
    } catch {
      return true;
    }
  }

  setHapticsEnabled(enabled: boolean): void {
    try {
      window.localStorage?.setItem(HAPTICS_PREF_KEY, enabled ? 'true' : 'false');
    } catch {
      // Ignore private browsing quota errors.
    }
  }

  /** Trigger rate-limited tactile feedback matched to HNMO combat/UI events (native shell only). */
  haptic(kind: HapticKind): void {
    if (!this.isNative || !this.isHapticsEnabled()) return;

    const now = performance.now();
    const last = this.lastHapticAt.get(kind) ?? -Infinity;
    const minInterval = HAPTIC_COOLDOWN_MS[kind] ?? 50;
    if (now - last < minInterval) return;
    this.lastHapticAt.set(kind, now);

    const native = this.isTopLevelFrame() ? window.HNMONative : undefined;
    if (native?.haptic) {
      native.haptic(kind);
      return;
    }
    if (this.postNativeChannel('haptic', { kind })) {
      return;
    }

    const capHaptics = window.Capacitor?.Plugins?.Haptics;
    if (capHaptics) {
      switch (kind) {
        case 'death':
        case 'error':
          void capHaptics.notification?.({ type: 'ERROR' });
          return;
        case 'confirm':
          void capHaptics.notification?.({ type: 'SUCCESS' });
          return;
        case 'potion':
          void capHaptics.notification?.({ type: 'WARNING' });
          return;
        case 'crit':
          void capHaptics.impact?.({ style: 'HEAVY' });
          return;
        case 'skill':
        case 'hit':
          void capHaptics.impact?.({ style: 'MEDIUM' });
          return;
        case 'click':
        case 'ui':
        default:
          void capHaptics.impact?.({ style: 'LIGHT' });
          return;
      }
    }

    if (typeof navigator !== 'undefined' && typeof navigator.vibrate === 'function') {
      const durationMs = kind === 'death' || kind === 'crit' ? 28 : kind === 'skill' || kind === 'potion' ? 14 : 8;
      navigator.vibrate(durationMs);
    }
  }

  /** Lock phones strictly to landscape; unlock tablets for landscape + portrait (native shell only). */
  enforceOrientationPolicy(): void {
    if (!this.isNative) return;
    const mode = this.isTablet ? 'tablet-free' : 'phone-landscape';
    try {
      if (this.isTopLevelFrame() && window.HNMONative?.setOrientationMode) {
        window.HNMONative.setOrientationMode(mode);
      } else {
        this.postNativeChannel('setOrientationMode', { mode });
      }
    } catch {
      // Ignore if native host hasn't bound yet.
    }

    const capOrientation = window.Capacitor?.Plugins?.ScreenOrientation;
    if (capOrientation) {
      if (this.isTablet) {
        void capOrientation.unlock?.().catch(() => undefined);
      } else {
        void capOrientation.lock?.({ orientation: 'landscape' }).catch(() => undefined);
      }
      return;
    }

    const rawOrientation = typeof screen !== 'undefined' ? screen?.orientation : undefined;
    const webOrientation = rawOrientation as (ScreenOrientation & { lock?: (o: string) => Promise<void>; unlock?: () => void }) | undefined;
    if (webOrientation) {
      if (this.isTablet) {
        try {
          webOrientation.unlock?.();
        } catch {
          // Ignore unsupported unlock.
        }
      } else if (typeof webOrientation.lock === 'function') {
        void webOrientation.lock('landscape').catch(() => undefined);
      }
    }
  }

  async hideSystemBars(): Promise<void> {
    const statusBar = window.Capacitor?.Plugins?.StatusBar;
    if (!statusBar) return;
    try {
      await statusBar.setOverlaysWebView?.({ overlay: true });
      await statusBar.hide?.();
    } catch {
      // Ignore on web/desktop browsers.
    }
  }

  applySafeAreaCssVars(explicit?: SafeAreaInsets): void {
    const style = document.documentElement.style;
    let insets = explicit;
    if (!insets && window.HNMONative?.getSafeAreaInsets) {
      try {
        const raw = window.HNMONative.getSafeAreaInsets();
        insets = typeof raw === 'string' ? (JSON.parse(raw) as SafeAreaInsets) : raw;
      } catch {
        insets = undefined;
      }
    }

    if (insets) {
      style.setProperty('--hnmo-safe-top', `${Math.max(0, Math.round(insets.top))}px`);
      style.setProperty('--hnmo-safe-right', `${Math.max(0, Math.round(insets.right))}px`);
      style.setProperty('--hnmo-safe-bottom', `${Math.max(0, Math.round(insets.bottom))}px`);
      style.setProperty('--hnmo-safe-left', `${Math.max(0, Math.round(insets.left))}px`);
      return;
    }

    style.setProperty('--hnmo-safe-top', 'env(safe-area-inset-top, 0px)');
    style.setProperty('--hnmo-safe-right', 'env(safe-area-inset-right, 0px)');
    style.setProperty('--hnmo-safe-bottom', 'env(safe-area-inset-bottom, 0px)');
    style.setProperty('--hnmo-safe-left', 'env(safe-area-inset-left, 0px)');
  }

  /** Open external URL (Google OAuth, Stripe checkout, VietQR instructions, Discord, Zalo, Facebook) safely outside game WebView. */
  async openExternalUrl(url: string): Promise<void> {
    const normalized = url.trim();
    if (!normalized) return;

    let parsed: URL;
    try {
      parsed = new URL(normalized, window.location.href);
    } catch {
      return;
    }

    // Strict allowlist: https: ONLY (reject javascript:, file:, intent:, tel:, http:, data:, custom schemes).
    if (parsed.protocol !== 'https:' || !parsed.hostname || parsed.username || parsed.password) {
      return;
    }
    const safeUrl = parsed.toString();

    if (this.isTopLevelFrame() && window.HNMONative?.openExternalBrowser) {
      window.HNMONative.openExternalBrowser(safeUrl);
      return;
    }
    if (this.postNativeChannel('openExternalBrowser', { url: safeUrl })) {
      return;
    }

    const capBrowser = window.Capacitor?.Plugins?.Browser;
    if (capBrowser?.open) {
      await capBrowser.open({
        url: safeUrl,
        presentationStyle: 'fullscreen',
        toolbarColor: '#0e131d',
      });
      return;
    }

    const openFn = this.rawWindowOpen ?? (typeof window.open === 'function' ? window.open.bind(window) : null);
    openFn?.(safeUrl, '_blank', 'noopener,noreferrer');
  }

  /** Return cleanly from a remote HNMO.Web origin back to the local bundled `launcher.html` server picker. */
  returnToServerPicker(): void {
    if (this.isTopLevelFrame() && window.HNMONative?.goToLauncher) {
      window.HNMONative.goToLauncher();
      return;
    }
    if (this.postNativeChannel('goToLauncher')) {
      return;
    }
    const target = this.options.launcherFallbackUrl ?? 'launcher.html';
    window.location.assign(target);
  }

  /** Deterministic Android Hardware Back button handler. */
  handleBackButton(): boolean {
    const path = window.location.pathname.toLowerCase();

    if (path.endsWith('/launcher.html') || path === '/launcher.html') {
      const now = Date.now();
      if (now - this.lastLauncherBackPressMs < 2000) {
        if (this.isTopLevelFrame() && window.HNMONative?.exitApp) {
          window.HNMONative.exitApp();
          return true;
        }
        if (this.postNativeChannel('exitApp')) {
          return true;
        }
        void window.Capacitor?.Plugins?.App?.exitApp?.();
        return false;
      }
      this.lastLauncherBackPressMs = now;
      this.showTransientToast('Press Back again to exit HenryN Mu Online');
      return true;
    }

    const active = document.activeElement as HTMLElement | null;
    if (active && (active.matches('input, textarea, select') || active.isContentEditable)) {
      active.blur();
      if (this.isTopLevelFrame() && window.HNMONative?.hideKeyboard) {
        window.HNMONative.hideKeyboard();
      } else {
        this.postNativeChannel('hideKeyboard');
      }
      void window.Capacitor?.Plugins?.Keyboard?.hide?.();
      return true;
    }

    const touchAssign = document.getElementById('hnmoTouchAssign') as HTMLElement | null;
    if (touchAssign && !touchAssign.hidden && getComputedStyle(touchAssign).display !== 'none') {
      touchAssign.hidden = true;
      touchAssign.style.display = 'none';
      this.haptic('ui');
      return true;
    }

    const mobileSheet = document.getElementById('mobileHudSheet') as HTMLElement | null;
    if (mobileSheet && !mobileSheet.hidden) {
      mobileSheet.hidden = true;
      this.haptic('ui');
      return true;
    }

    const touchMore = document.getElementById('touchMore');
    if (touchMore?.classList.contains('open')) {
      touchMore.classList.remove('open');
      this.haptic('ui');
      return true;
    }

    const shareDialog = document.getElementById('hnmoShare');
    if (shareDialog?.classList.contains('open')) {
      shareDialog.classList.remove('open');
      this.haptic('ui');
      return true;
    }

    const guide = document.getElementById('guide') as HTMLElement | null;
    if (guide && !guide.hidden && getComputedStyle(guide).display !== 'none') {
      guide.hidden = true;
      this.haptic('ui');
      return true;
    }

    const stage = document.getElementById('stage') as HTMLElement | null;
    const isInGame = Boolean(stage && getComputedStyle(stage).display !== 'none') || Boolean(this.gameState());

    if (!isInGame) {
      if (this.hasClosableModalInDom()) {
        this.dispatchEscapeKey();
        return true;
      }
      if (window.history.length > 1 && !path.endsWith('/index.html')) {
        window.history.back();
        return true;
      }
      this.returnToServerPicker();
      return true;
    }

    this.dispatchEscapeKey();
    this.haptic('ui');
    return true;
  }

  private gameState(): BridgeGameState | undefined {
    return (window as unknown as { __game?: BridgeGameState }).__game;
  }

  private hasClosableModalInDom(): boolean {
    const game = this.gameState();
    if (game?.sysMenu?.isOpen || game?.windowMenu?.isOpen || game?.chat?.isOpen) {
      return true;
    }
    if (document.querySelector('dialog[open], .confirm-dialog, .game-dialog')) return true;

    for (const el of document.querySelectorAll<HTMLElement>('.hnmo-panel-backdrop, .hnmo-modal')) {
      const cs = getComputedStyle(el);
      if (!el.hidden && cs.display !== 'none' && cs.visibility !== 'hidden') return true;
    }

    for (const el of document.querySelectorAll<HTMLElement>('.rml-document')) {
      if (el.dataset?.passive === 'true' || [...el.classList].some((cls) => PERSISTENT_HUD_DOCS.has(cls))) continue;
      const cs = getComputedStyle(el);
      if (!el.hidden && cs.display !== 'none' && cs.visibility !== 'hidden') return true;
    }
    return false;
  }

  private dispatchEscapeKey(): void {
    const ev = new KeyboardEvent('keydown', {
      key: 'Escape',
      code: 'Escape',
      keyCode: 27,
      which: 27,
      bubbles: true,
      cancelable: true,
    });
    document.dispatchEvent(ev);
  }

  private async confirmDeepLinkNavigation(parsed: ParsedDeepLink, targetOrigin: string): Promise<boolean> {
    if (this.options.confirmDeepLink) {
      try {
        return Boolean(await this.options.confirmDeepLink(parsed));
      } catch {
        return false;
      }
    }
    if (typeof window.confirm === 'function') {
      const label = parsed.name && parsed.name !== targetOrigin ? `${parsed.name} (${targetOrigin})` : targetOrigin;
      const lanSuffix = targetOrigin.startsWith('http://')
        ? ' (LAN connection, not encrypted / Kết nối LAN, không mã hóa)'
        : '';
      return window.confirm(`Connect to server ${label}?${lanSuffix}`);
    }
    return false;
  }

  private async dispatchIncomingUrl(rawUrl: string): Promise<void> {
    const parsed = parseHnmoDeepLink(rawUrl);
    if (!parsed || parsed.action === 'unknown') return;

    if (this.isNative && parsed.serverUrl && !isAllowedNativeServerOrigin(parsed.serverUrl)) {
      this.showTransientToast('HTTPS is required for public servers in the mobile shell.');
      return;
    }

    if (this.options.onDeepLink) {
      window.dispatchEvent(new CustomEvent<ParsedDeepLink>('hnmo-deep-link-join', { detail: parsed }));
      this.options.onDeepLink(parsed);
      return;
    }

    if (!parsed.serverUrl) return;
    const target = new URL('/index.html', parsed.serverUrl);
    const hash = new URLSearchParams();
    if (parsed.ticket) {
      hash.set('ticket', parsed.ticket);
      if (parsed.user) hash.set('account', parsed.user);
      if (parsed.serverId) hash.set('serverId', parsed.serverId);
    }
    if (parsed.season) {
      hash.set('season', parsed.season);
    }
    const encodedHash = hash.toString();
    if (encodedHash) {
      target.hash = encodedHash;
    }

    const isCrossOrigin = window.location.origin !== target.origin;
    if (isCrossOrigin) {
      const confirmed = await this.confirmDeepLinkNavigation(parsed, target.origin);
      if (!confirmed) return;
    }

    try {
      window.localStorage?.setItem(PENDING_JOIN_KEY, JSON.stringify(parsed));
    } catch {
      // Ignore storage failures.
    }
    window.dispatchEvent(new CustomEvent<ParsedDeepLink>('hnmo-deep-link-join', { detail: parsed }));

    if (isCrossOrigin || parsed.ticket || (parsed.season && window.location.hash !== target.hash)) {
      window.location.assign(target.toString());
    }
  }

  private setupKeyboardTracking(): void {
    const setKeyboardHeight = (height: number): void => {
      const px = Math.max(0, Math.round(height));
      if (px === this.keyboardHeightPx) return;
      this.keyboardHeightPx = px;
      document.documentElement.style.setProperty('--hnmo-keyboard-inset', `${px}px`);
      document.documentElement.classList.toggle('hnmo-keyboard-open', px > 0);
      if (px > 0 && document.activeElement instanceof HTMLElement) {
        document.activeElement.scrollIntoView({ block: 'center', behavior: 'smooth' });
      }
    };

    const capKeyboard = window.Capacitor?.Plugins?.Keyboard;
    if (capKeyboard?.addListener) {
      void capKeyboard.addListener('keyboardWillShow', (info) => setKeyboardHeight(Number(info.keyboardHeight ?? 0)));
      void capKeyboard.addListener('keyboardDidShow', (info) => setKeyboardHeight(Number(info.keyboardHeight ?? 0)));
      void capKeyboard.addListener('keyboardWillHide', () => setKeyboardHeight(0));
      void capKeyboard.addListener('keyboardDidHide', () => setKeyboardHeight(0));
    }

    const vv = window.visualViewport;
    if (vv) {
      const onViewportResize = (): void => {
        const active = document.activeElement;
        const inputFocused = Boolean(active?.matches('input, textarea, select'));
        const delta = window.innerHeight - vv.height;
        setKeyboardHeight(inputFocused && delta > 80 ? delta : 0);
      };
      vv.addEventListener('resize', onViewportResize);
      this.cleanups.push(() => vv.removeEventListener('resize', onViewportResize));
    }
  }

  private setupLifecycleHooks(): void {
    const notify = (active: boolean): void => {
      document.documentElement.classList.toggle('hnmo-app-background', !active);
      window.dispatchEvent(new CustomEvent('hnmo-native-lifecycle', { detail: { active } }));
      this.options.onLifecycleChange?.(active);
      if (active) {
        void this.hideSystemBars();
        window.dispatchEvent(new Event('resize'));
      }
    };

    const capApp = window.Capacitor?.Plugins?.App;
    if (capApp?.addListener) {
      void capApp.addListener('appStateChange', (state) => {
        notify(Boolean(state.isActive));
      });
    }

    const onVisibility = (): void => notify(!document.hidden);
    document.addEventListener('visibilitychange', onVisibility);
    this.cleanups.push(() => document.removeEventListener('visibilitychange', onVisibility));

    const onNativeInsetUpdate = (event: Event): void => {
      const detail = (event as CustomEvent<SafeAreaInsets>).detail;
      if (detail) this.applySafeAreaCssVars(detail);
    };
    window.addEventListener('hnmo-safe-area-changed', onNativeInsetUpdate);
    this.cleanups.push(() => window.removeEventListener('hnmo-safe-area-changed', onNativeInsetUpdate));
  }

  private setupNetworkMonitoring(): void {
    const emitRestored = (): void => {
      this.wasOffline = false;
      window.dispatchEvent(new CustomEvent('hnmo-network-restored'));
      this.options.onNetworkRestored?.();
    };

    const capNetwork = window.Capacitor?.Plugins?.Network;
    if (capNetwork?.addListener) {
      void capNetwork.addListener('networkStatusChange', (status) => {
        const connected = Boolean(status.connected);
        if (!connected) {
          this.wasOffline = true;
          document.documentElement.classList.add('hnmo-offline');
        } else {
          document.documentElement.classList.remove('hnmo-offline');
          if (this.wasOffline) emitRestored();
        }
      });
    }

    const onOffline = (): void => {
      this.wasOffline = true;
      document.documentElement.classList.add('hnmo-offline');
    };
    const onOnline = (): void => {
      document.documentElement.classList.remove('hnmo-offline');
      if (this.wasOffline) emitRestored();
    };
    window.addEventListener('offline', onOffline);
    window.addEventListener('online', onOnline);
    this.cleanups.push(() => {
      window.removeEventListener('offline', onOffline);
      window.removeEventListener('online', onOnline);
    });
  }

  private setupDeepLinkListeners(): void {
    if (!this.isNative) return;
    const capApp = window.Capacitor?.Plugins?.App;
    if (capApp?.addListener) {
      void capApp.addListener('appUrlOpen', (event) => {
        if (typeof event.url === 'string') {
          void this.dispatchIncomingUrl(event.url);
        }
      });
    }
    if (capApp?.getLaunchUrl) {
      void capApp
        .getLaunchUrl()
        .then((res) => {
          if (res?.url) void this.dispatchIncomingUrl(res.url);
        })
        .catch(() => undefined);
    }

    const onCustomDeepLink = (ev: Event): void => {
      const detail = (ev as CustomEvent<{ url?: string } | string>).detail;
      const url = typeof detail === 'string' ? detail : detail?.url;
      if (url) void this.dispatchIncomingUrl(url);
    };
    window.addEventListener('hnmo-deep-link', onCustomDeepLink);
    this.cleanups.push(() => window.removeEventListener('hnmo-deep-link', onCustomDeepLink));
  }

  private setupBackButtonListener(): void {
    if (!this.isNative) return;
    const capApp = window.Capacitor?.Plugins?.App;
    if (capApp?.addListener) {
      void capApp.addListener('backButton', () => {
        this.handleBackButton();
      });
    }
  }

  private shouldRouteExternal(parsed: URL, targetBlank: boolean): boolean {
    if (parsed.protocol !== 'https:') return false;
    if (parsed.origin === window.location.origin) return false;
    const host = parsed.hostname.toLowerCase();
    if (host === 'accounts.google.com' || host.endsWith('.accounts.google.com')) return false;
    return targetBlank || isExternalRoutingHost(host);
  }

  private setupExternalLinkInterceptor(): void {
    // Only intercept <a> target="_blank" / external hosts and window.open inside native mobile shells;
    // leave plain desktop and mobile browsers unmodified.
    if (!this.isNative) return;
    const onClickCapture = (event: MouseEvent): void => {
      if (event.defaultPrevented || event.button !== 0) return;
      const target = event.target instanceof Element ? event.target.closest('a[href]') : null;
      if (!(target instanceof HTMLAnchorElement)) return;
      const rawHref = target.getAttribute('href') ?? '';
      if (!rawHref || rawHref.startsWith('#') || rawHref.startsWith('/')) return;

      let parsed: URL;
      try {
        parsed = new URL(rawHref, window.location.href);
      } catch {
        return;
      }

      if (parsed.protocol === 'hnmo:') {
        event.preventDefault();
        void this.dispatchIncomingUrl(parsed.toString());
        return;
      }

      if (this.shouldRouteExternal(parsed, target.target === '_blank')) {
        event.preventDefault();
        void this.openExternalUrl(parsed.toString());
      }
    };

    document.addEventListener('click', onClickCapture, true);
    this.cleanups.push(() => document.removeEventListener('click', onClickCapture, true));

    if (this.isNative && typeof window.open === 'function') {
      const originalOpen = window.open.bind(window);
      this.rawWindowOpen = originalOpen;
      const wrappedOpen: typeof window.open = (url?: string | URL, target?: string, features?: string): WindowProxy | null => {
        if (url) {
          try {
            const parsed = new URL(String(url), window.location.href);
            if (parsed.protocol === 'hnmo:') {
              void this.dispatchIncomingUrl(parsed.toString());
              return null;
            }
            if (this.shouldRouteExternal(parsed, true)) {
              void this.openExternalUrl(parsed.toString());
              return null;
            }
          } catch {
            // Fall through to default window.open on unparseable URLs.
          }
        }
        return originalOpen(url, target, features);
      };
      window.open = wrappedOpen;
      this.cleanups.push(() => {
        if (window.open === wrappedOpen) {
          window.open = originalOpen;
        }
        if (this.rawWindowOpen === originalOpen) {
          this.rawWindowOpen = null;
        }
      });
    }
  }

  private securityError(message: string): Error {
    return typeof DOMException === 'function' ? new DOMException(message, 'SecurityError') : new Error(`SecurityError: ${message}`);
  }

  private setupCleartextNetworkGuards(): void {
    // Only enforce inside native shells; leave plain desktop/mobile web browsers unchanged.
    if (!this.isNative || typeof window === 'undefined') return;
    const baseHref = () => window.location?.href;

    if (typeof window.WebSocket === 'function') {
      const OrigWebSocket = window.WebSocket;
      const createError = (msg: string) => this.securityError(msg);
      const GuardedWebSocket = function (this: unknown, url: string | URL, protocols?: string | string[]) {
        const raw = String(url);
        if (!isAllowedNativeNetworkUrl(raw, baseHref())) {
          throw createError('Blocked insecure public ws:// WebSocket in HNMO mobile shell; use wss:// or a private/LAN host.');
        }
        const instance = protocols !== undefined ? new OrigWebSocket(url, protocols) : new OrigWebSocket(url);
        try {
          if (typeof Object.setPrototypeOf === 'function' && instance && typeof instance === 'object') {
            Object.setPrototypeOf(instance, GuardedWebSocket.prototype);
          }
        } catch {
          // Ignore if host WebSocket instance rejects prototype updates.
        }
        return instance;
      } as unknown as typeof WebSocket;
      GuardedWebSocket.prototype = Object.create(OrigWebSocket.prototype);
      Object.defineProperty(GuardedWebSocket.prototype, 'constructor', {
        value: GuardedWebSocket,
        writable: true,
        configurable: true,
      });
      if (typeof Object.setPrototypeOf === 'function') {
        try {
          Object.setPrototypeOf(GuardedWebSocket, OrigWebSocket);
        } catch {
          // Ignore if constructor prototype update is disallowed.
        }
      }
      for (const constantName of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED'] as const) {
        if (constantName in OrigWebSocket) {
          Object.defineProperty(GuardedWebSocket, constantName, { value: OrigWebSocket[constantName] });
        }
      }
      window.WebSocket = GuardedWebSocket;
      this.cleanups.push(() => {
        if (window.WebSocket === GuardedWebSocket) {
          window.WebSocket = OrigWebSocket;
        }
      });
    }

    if (typeof window.EventSource === 'function') {
      const OrigEventSource = window.EventSource;
      const createError = (msg: string) => this.securityError(msg);
      const GuardedEventSource = function (this: unknown, url: string | URL, eventSourceInitDict?: EventSourceInit) {
        if (!isAllowedNativeNetworkUrl(String(url), baseHref())) {
          throw createError('Blocked insecure public http:// EventSource in HNMO mobile shell.');
        }
        const instance =
          eventSourceInitDict !== undefined ? new OrigEventSource(url, eventSourceInitDict) : new OrigEventSource(url);
        try {
          if (typeof Object.setPrototypeOf === 'function' && instance && typeof instance === 'object') {
            Object.setPrototypeOf(instance, GuardedEventSource.prototype);
          }
        } catch {
          // Ignore if host EventSource instance rejects prototype updates.
        }
        return instance;
      } as unknown as typeof EventSource;
      GuardedEventSource.prototype = Object.create(OrigEventSource.prototype);
      Object.defineProperty(GuardedEventSource.prototype, 'constructor', {
        value: GuardedEventSource,
        writable: true,
        configurable: true,
      });
      if (typeof Object.setPrototypeOf === 'function') {
        try {
          Object.setPrototypeOf(GuardedEventSource, OrigEventSource);
        } catch {
          // Ignore if constructor prototype update is disallowed.
        }
      }
      window.EventSource = GuardedEventSource;
      this.cleanups.push(() => {
        if (window.EventSource === GuardedEventSource) {
          window.EventSource = OrigEventSource;
        }
      });
    }

    const xhrProto = typeof window.XMLHttpRequest === 'function' ? window.XMLHttpRequest.prototype : undefined;
    if (xhrProto && typeof xhrProto.open === 'function') {
      const origXhrOpen = xhrProto.open;
      const createError = (msg: string) => this.securityError(msg);
      const guardedXhrOpen = function (this: XMLHttpRequest, method: string, url: string | URL, ...rest: unknown[]) {
        if (!isAllowedNativeNetworkUrl(String(url), baseHref())) {
          throw createError('Blocked insecure public http:// XMLHttpRequest in HNMO mobile shell.');
        }
        return origXhrOpen.apply(this, [method, url, ...rest] as Parameters<typeof origXhrOpen>);
      };
      xhrProto.open = guardedXhrOpen as typeof xhrProto.open;
      this.cleanups.push(() => {
        if (xhrProto.open === guardedXhrOpen) {
          xhrProto.open = origXhrOpen;
        }
      });
    }

    if (typeof window.fetch === 'function') {
      const origFetch = window.fetch;
      const createError = (msg: string) => this.securityError(msg);
      const guardedFetch: typeof window.fetch = (input: RequestInfo | URL, init?: RequestInit) => {
        const targetUrl =
          typeof input === 'string'
            ? input
            : input && typeof input === 'object' && 'url' in input
              ? input.url
              : String(input);
        if (!isAllowedNativeNetworkUrl(targetUrl, baseHref())) {
          return Promise.reject(createError('Blocked insecure public http:// fetch in HNMO mobile shell.'));
        }
        return origFetch.call(window, input, init);
      };
      window.fetch = guardedFetch;
      this.cleanups.push(() => {
        if (window.fetch === guardedFetch) {
          window.fetch = origFetch;
        }
      });
    }
  }

  private setupGameplayAndTouchHaptics(): void {
    if (!this.isNative) return;
    const onPointerDown = (event: PointerEvent): void => {
      const target = event.target instanceof Element ? event.target : null;
      if (!target) return;
      if (target.closest('#touchFight')) {
        this.haptic('skill');
        return;
      }
      if (target.closest('#touchBar button, #mobileHud button, #touchMore button, .hnmo-btn')) {
        this.haptic('click');
      }
    };

    const onCombatEvent = (ev: Event): void => {
      const detail = (ev as CustomEvent<{ kind?: HapticKind; isCrit?: boolean }>).detail;
      if (ev.type === 'hnmo-hero-died') {
        this.haptic('death');
      } else if (ev.type === 'hnmo-item-used') {
        this.haptic('potion');
      } else if (ev.type === 'hnmo-combat-hit') {
        this.haptic(detail?.isCrit ? 'crit' : 'hit');
      } else if (ev.type === 'hnmo-combat-skill') {
        this.haptic('skill');
      } else if (detail?.kind) {
        this.haptic(detail.kind);
      }
    };

    document.addEventListener('pointerdown', onPointerDown, { passive: true, capture: true });
    for (const evName of ['hnmo-combat-skill', 'hnmo-combat-hit', 'hnmo-item-used', 'hnmo-hero-died', 'hnmo-haptic']) {
      window.addEventListener(evName, onCombatEvent);
    }

    this.cleanups.push(() => {
      document.removeEventListener('pointerdown', onPointerDown, true);
      for (const evName of ['hnmo-combat-skill', 'hnmo-combat-hit', 'hnmo-item-used', 'hnmo-hero-died', 'hnmo-haptic']) {
        window.removeEventListener(evName, onCombatEvent);
      }
    });
  }

  private isTopLevelFrame(): boolean {
    try {
      return typeof window !== 'undefined' && window.self === window.top;
    } catch {
      return false;
    }
  }

  private postNativeChannel(action: string, payload?: Record<string, unknown>): boolean {
    if (!this.isTopLevelFrame()) return false;
    const channel = window.hnmoNativeChannel;
    if (!channel || typeof channel.postMessage !== 'function') return false;
    try {
      channel.postMessage(JSON.stringify(payload ? { action, ...payload } : { action }));
      return true;
    } catch {
      return false;
    }
  }

  private setupNativeMessageChannel(): void {
    if (!this.isTopLevelFrame()) return;
    const channel = window.hnmoNativeChannel;
    if (!channel) return;
    const previousHandler = channel.onmessage;
    channel.onmessage = (event: { data: string }) => {
      try {
        const parsed = JSON.parse(String(event?.data ?? '')) as Partial<SafeAreaInsets> | null;
        if (parsed && typeof parsed === 'object' && typeof parsed.top === 'number') {
          this.applySafeAreaCssVars({
            top: parsed.top ?? 0,
            right: parsed.right ?? 0,
            bottom: parsed.bottom ?? 0,
            left: parsed.left ?? 0,
          });
        }
      } catch {
        // Ignore malformed messages from native channel.
      }
      if (typeof previousHandler === 'function') {
        previousHandler(event);
      }
    };
    this.cleanups.push(() => {
      if (window.hnmoNativeChannel === channel) {
        channel.onmessage = previousHandler ?? null;
      }
    });
    this.postNativeChannel('getSafeAreaInsets');
  }

  private enforceKeepAwakeForGameplay(): void {
    if (!this.isNative) return;
    const syncWakeLock = (): void => {
      const stage = document.getElementById('stage');
      const activeGame = Boolean(stage && getComputedStyle(stage).display !== 'none') && !document.hidden;
      if (this.isTopLevelFrame() && window.HNMONative?.setKeepAwake) {
        window.HNMONative.setKeepAwake(activeGame);
      } else {
        this.postNativeChannel('setKeepAwake', { enabled: activeGame });
      }
    };

    const timer = window.setInterval(syncWakeLock, 5000);
    document.addEventListener('visibilitychange', syncWakeLock);
    this.cleanups.push(() => {
      window.clearInterval(timer);
      document.removeEventListener('visibilitychange', syncWakeLock);
    });
    syncWakeLock();
  }

  private showTransientToast(message: string): void {
    const existing = document.getElementById('hnmoNativeToast');
    existing?.remove();
    const el = document.createElement('div');
    el.id = 'hnmoNativeToast';
    el.textContent = message;
    el.style.cssText = [
      'position:fixed',
      'left:50%',
      'bottom:max(24px, var(--hnmo-safe-bottom, 0px))',
      'transform:translateX(-50%)',
      'z-index:2147483647',
      'padding:8px 14px',
      'border-radius:999px',
      'background:rgba(12,16,24,0.92)',
      'border:1px solid rgba(208,166,86,0.45)',
      'color:#f1e6c9',
      'font:600 12px/1.3 system-ui,-apple-system,sans-serif',
      'pointer-events:none',
    ].join(';');
    document.body?.append?.(el);
    const toastTimer = window.setTimeout(() => el.remove(), 1800);
    this.cleanups.push(() => {
      window.clearTimeout?.(toastTimer);
      el.remove();
    });
  }

  private detectPlatform(): MobilePlatform {
    const nativePlatform = window.HNMONative?.platform;
    if (nativePlatform === 'android' || nativePlatform === 'ios') return nativePlatform;
    if (window.hnmoNativeChannel) return 'android';

    const capPlat = window.Capacitor?.getPlatform?.();
    if (capPlat === 'android' || capPlat === 'ios') return capPlat;

    const ua = navigator.userAgent.toLowerCase();
    if (/android/.test(ua)) return 'android';
    if (/iphone|ipad|ipod/.test(ua) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1)) {
      return 'ios';
    }
    return 'web';
  }

  private detectIsNative(): boolean {
    return Boolean(window.HNMONative || window.hnmoNativeChannel || window.Capacitor?.isNativePlatform?.());
  }

  private detectIsTablet(): boolean {
    if (typeof window.HNMONative?.isTablet === 'boolean') {
      return window.HNMONative.isTablet;
    }
    const shortSide = Math.min(window.screen?.width || window.innerWidth, window.screen?.height || window.innerHeight);
    return shortSide >= 600;
  }
}

export function installMobileBridge(options: MobileBridgeOptions = {}): MobileBridge {
  const bridge = window.HNMOMobileBridge ?? new MobileBridge(options);
  bridge.configure(options);
  bridge.install();
  return bridge;
}

if (typeof window !== 'undefined' && typeof document !== 'undefined') {
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', () => {
      installMobileBridge();
    }, { once: true });
  } else {
    installMobileBridge();
  }
}
