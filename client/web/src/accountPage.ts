import { enterGame, getWebsitePortalSeason, hasWebsiteSession, installSessionTransport, setWebsitePortalSeason, signInWebsite, signOutWebsite } from './websiteSession.js';
import { appendSeasonToUrl, type LaunchSeasonKey } from './launchSeason.js';
import { getHostTimeZone } from './hostTimeZone.js';
import { communityLinks, gameName, loadGameName } from './gameName.js';
import { mapName } from './mapNames.js';
import { accountSections, onAccountSectionsChanged, registerAccountSection, type AccountSectionContext } from './accountSections.js';
import { accountPageTexts, type AccountTextKey } from './accountPageTexts.js';
import { guardCredentialInput, hasRejectedCredentialInput } from './credentialInput.js';
import type { AccountIntegrations } from './accountIntegrations.js';
import type { AccountMissions } from './accountMissions.js';
import type { AccountEmail } from './accountEmail.js';
import type { AccountVip } from './accountVip.js';
import type { AccountGiftBox } from './accountGiftBox.js';
import { AccountMobileNavigation } from './accountMobileNavigation.js';
import type { EscrowAccountHandle } from './escrowAccount.js';
import type { AccountTransactionHistory } from './accountHistory.js';
import type { AccountAfkCompanionHandle } from './accountAfkCompanion.js';
import { coinRewardsShown } from './ui/coinRewards.js';
import type {
  LiveApiAlert,
  LiveApiHistoryResponse,
  LiveApiLootEntry,
  LiveApiLootResponse,
  LiveApiMinimapResponse,
  LiveApiStateResponse,
  mountLiveCharacterView,
} from './ui/liveCharacterView.js';

interface Credentials { loginName: string; password: string }
interface StoredItem {
  character: string | null;
  slot: number;
  level: number;
  name: string;
  nameVi?: string;
  serial: string | null;
}
interface StoredItems {
  truncated: boolean;
  items: readonly StoredItem[];
}
interface AccountSnapshot {
  loginName: string;
  accountOnline: boolean;
  balances: { wCoinC: number; wCoinP: number; goblinPoints: number };
  vipLevel: number;
  vipEnabled?: boolean;
  cashShopEnabled?: boolean;
  escrowShown?: boolean;
  giftCodesEnabled?: boolean;
  resetsEnabled?: boolean;
  accountSafetyEnabled?: boolean;
  topUpShown?: boolean;
  vipNameEn?: string;
  vipNameVi?: string;
  storedItems?: { inventory: StoredItems; vault: StoredItems };
  characters: readonly { name: string; className: string; classNameVi?: string; level: number; resets: number; map: number | null; online?: boolean | null }[];
  history: readonly { id: string; coinType: string; amount: number; reason: string | null; purchase?: { nameEn: string; nameVi: string; giftRecipient: string | null } | null; balanceChange?: { action: string; otherCharacter: string | null } | null; vipPurchase?: { nameEn: string; nameVi: string; days: number } | null; vipDaily?: { nameEn: string; nameVi: string } | null; vipRemoved?: boolean; giftBox?: { titleEn: string; titleVi: string } | null; createdAt: string; pending: boolean }[];
  bankRequests?: readonly { id: string; code: string; amountVnd: number; coins: number; status: string; createdUtc: string; expiresUtc: string; doneUtc: string | null }[];
  page: number;
  hasMore: boolean;
}

let language: 'en' | 'vi' = navigator.language.toLowerCase().startsWith('vi') ? 'vi' : 'en';
try { const saved = localStorage.getItem('hnmo.language'); if (saved === 'en' || saved === 'vi') language = saved; } catch { /* Storage is optional. */ }
// Non-secret adapter identity for existing widgets; the bridge cookie supplies actual credentials.
let credentials: Credentials | null = null;
installSessionTransport();
let snapshot: AccountSnapshot | null = null;
let active = 'overview';
let vipRealm = ((): string => {
  try {
    const raw = new URLSearchParams(location.search).get('season');
    if (raw === null) return 's6';
    const q = raw.trim().toLowerCase();
    return q || 's6';
  } catch { /* ignore */ }
  return 's6';
})();
const VIP_REALMS = [
  { id: 's6', labelEn: 'Season 6.3', labelVi: 'Season 6.3' },
  { id: 's9', labelEn: 'Season 9', labelVi: 'Season 9' },
  { id: 'arena', labelEn: 'Arena', labelVi: 'Arena' },
  { id: 'classic', labelEn: 'Classic 0.97d', labelVi: 'Classic 0.97d' },
] as const;
let generation = 0;
let loading = false;
let authEpoch = 0;
let signInNotice: AccountTextKey | null = null;
const loadedLegacy = new Set<string>();
let integrations: AccountIntegrations | null = null;
let integrationsPromise: Promise<AccountIntegrations> | null = null;
let missions: AccountMissions | null = null;
let missionsPromise: Promise<AccountMissions> | null = null;
let email: AccountEmail | null = null;
let vip: AccountVip | null = null;
let giftBox: AccountGiftBox | null = null;
let securityPromise: Promise<void> | null = null;
let vipPromise: Promise<AccountVip> | null = null;
let rewardsPromise: Promise<AccountGiftBox> | null = null;
let escrowPromise: Promise<EscrowAccountHandle> | null = null;
let txHistoryPromise: Promise<AccountTransactionHistory> | null = null;
let playModulePromise: Promise<unknown> | null = null;
let playModuleLoaded = false;
const mobileNavigation = new AccountMobileNavigation(() => language, id => { void openSection(id); });
let escrow: EscrowAccountHandle | null = null;
type LiveCharacterViewHandle = ReturnType<typeof mountLiveCharacterView>;
let liveView: LiveCharacterViewHandle | null = null;
let liveViewPromise: Promise<LiveCharacterViewHandle> | null = null;
let afkCompanion: AccountAfkCompanionHandle | null = null;
let afkCompanionPromise: Promise<AccountAfkCompanionHandle> | null = null;
let afkCompanionHidden = true;
let txHistory: AccountTransactionHistory | null = null;

const failedModuleLoads = new Map<string, number>();

/** Loads a part of the page. The browser remembers a module whose download failed and doesn't ask for it again, so every further try needs an address of its own. */
async function loadModule<T>(path: string, firstTry: () => Promise<T>): Promise<T> {
  const failed = failedModuleLoads.get(path) ?? 0;
  try {
    return failed === 0 ? await firstTry() : await import(`${path}?retry=${failed}`) as T;
  } catch (error) {
    failedModuleLoads.set(path, failed + 1);
    throw error;
  }
}

function ensurePlayModule(): Promise<unknown> {
  return playModulePromise ??= loadModule('./accountPlay.js', () => import('./accountPlay.js')).then((module) => { playModuleLoaded = true; return module; }, (error) => {
    playModulePromise = null;
    throw error;
  });
}

function ensureIntegrations(): Promise<AccountIntegrations> {
  if (integrations) return Promise.resolve(integrations);
  return integrationsPromise ??= loadModule('./accountIntegrations.js', () => import('./accountIntegrations.js')).then(({ AccountIntegrations }) => {
    const instance = new AccountIntegrations({ getCredentials: () => credentials, getLanguage: () => language }, logOut);
    integrations = instance;
    instance.refreshLanguage();
    if (snapshot) {
      renderOverview();
      renderCoins();
      renderCommunity();
    }
    return instance;
  }).catch((error) => {
    integrationsPromise = null;
    throw error;
  });
}

function ensureMissions(): Promise<AccountMissions> {
  if (missions) return Promise.resolve(missions);
  return missionsPromise ??= loadModule('./accountMissions.js', () => import('./accountMissions.js')).then(({ AccountMissions }) => {
    const instance = new AccountMissions({ language: () => language, request, error: showError });
    missions = instance;
    instance.updateCharacters(snapshot?.characters.map(c => c.name) ?? []);
    const rewardsPanel = document.getElementById('account-rewards');
    if (rewardsPanel && !instance.rewards.parentElement) {
      const giftEl = document.getElementById('gift');
      if (giftEl && giftEl.parentElement === rewardsPanel) rewardsPanel.insertBefore(instance.rewards, giftEl);
      else rewardsPanel.append(instance.rewards);
    }
    if (snapshot) renderCommunity();
    return instance;
  }).catch((error) => {
    missionsPromise = null;
    throw error;
  });
}

function ensureVip(): Promise<AccountVip> {
  if (vip) return Promise.resolve(vip);
  return vipPromise ??= loadModule('./accountVip.js', () => import('./accountVip.js')).then(({ AccountVip }) => {
    const instance = new AccountVip({
      language: () => language,
      accountKey: () => snapshot?.loginName ?? '',
      realm: () => getWebsitePortalSeason(),
      request,
      changed: () => { void refresh(snapshot?.page ?? 0); },
      error: showError,
      realms: VIP_REALMS,
      selectedRealm: () => vipRealm,
      onSelectRealm: (realm) => { vipRealm = realm; setWebsitePortalSeason(realm); void instance.open(); },
    });
    vip = instance;
    document.getElementById('account-vip')?.append(instance.root);
    instance.refreshLanguage(snapshot !== null);
    return instance;
  }).catch((error) => {
    vipPromise = null;
    throw error;
  });
}

function ensureGiftBox(): Promise<AccountGiftBox> {
  if (giftBox) return Promise.resolve(giftBox);
  return rewardsPromise ??= loadModule('./accountGiftBox.js', () => import('./accountGiftBox.js')).then(({ AccountGiftBox }) => {
    const instance = new AccountGiftBox({ language: () => language, request, changed: () => { void refresh(snapshot?.page ?? 0); }, error: () => showMessage('serverError') });
    giftBox = instance;
    const rewardsPanel = document.getElementById('account-rewards');
    if (rewardsPanel && !instance.root.parentElement) {
      const anchor = rewardsPanel.querySelector(':scope > p, #gift');
      if (anchor) rewardsPanel.insertBefore(instance.root, anchor.nextSibling);
      else rewardsPanel.append(instance.root);
    }
    instance.refreshLanguage(snapshot !== null && active === 'rewards');
    return instance;
  }).catch((error) => {
    rewardsPromise = null;
    throw error;
  });
}

function ensureSecurityModules(): Promise<void> {
  return securityPromise ??= Promise.all([
    loadModule('./accountPassword.js', () => import('./accountPassword.js')),
    loadModule('./accountEmail.js', () => import('./accountEmail.js')),
  ]).then(([{ mountAccountPasswordForm }, { AccountEmail }]) => {
    const security = element('account-security');
    mountAccountPasswordForm(security, { text: t, request, message: showMessage, error: showError, changed: passwordChanged });
    email = new AccountEmail({ text: t, language: () => language, request, message: showMessage, error: showError });
    security.append(email.root);
    email.refreshLanguage(snapshot !== null);
    element('accountPasswordChange').hidden = !snapshot;
  }).catch((error) => {
    securityPromise = null;
    throw error;
  });
}

function ensureEscrow(): Promise<EscrowAccountHandle> {
  if (escrow) return Promise.resolve(escrow);
  return escrowPromise ??= loadModule('./escrowAccount.js', () => import('./escrowAccount.js')).then(({ mountEscrowContractsSection }) => {
    const escrowSection = element('account-escrow');
    const escrowHost = node('div');
    escrowSection.append(escrowHost);
    const handle = mountEscrowContractsSection(escrowHost, { loginName: '', password: 'session', request });
    escrow = handle;
    handle.refreshLanguage();
    return handle;
  }).catch((error) => {
    escrowPromise = null;
    throw error;
  });
}

function ensureTxHistory(): Promise<AccountTransactionHistory> {
  if (txHistory) return Promise.resolve(txHistory);
  return txHistoryPromise ??= loadModule('./accountHistory.js', () => import('./accountHistory.js')).then(({ AccountTransactionHistory }) => {
    const instance = new AccountTransactionHistory({
      language: () => language,
      loginName: () => snapshot?.loginName ?? '',
      request,
      accountHistory: () => (Array.isArray(snapshot?.history) ? snapshot.history : []),
      accountBankRequests: () => (Array.isArray(snapshot?.bankRequests) ? snapshot.bankRequests : []),
      showCoinLedger: () => snapshot?.cashShopEnabled !== false && coinRewardsShown(),
    });
    txHistory = instance;
    element('account-history').append(instance.root);
    instance.refreshLanguage();
    return instance;
  }).catch((error) => {
    txHistoryPromise = null;
    throw error;
  });
}

function setAfkCompanionHidden(hidden: boolean): void {
  if (afkCompanionHidden === hidden) return;
  afkCompanionHidden = hidden;
  if (hidden && active === 'afk-companion') active = 'overview';
  renderNavigation();
}

function ensureAfkCompanion(): Promise<AccountAfkCompanionHandle> {
  if (afkCompanion) return Promise.resolve(afkCompanion);
  return afkCompanionPromise ??= loadModule('./accountAfkCompanion.js', () => import('./accountAfkCompanion.js')).then(({ mountAfkCompanion }) => {
    const instance = mountAfkCompanion(element('account-afk-companion'), {
      getLanguage: () => language,
      getRealm: () => getWebsitePortalSeason() ?? 's6',
      getCharacters: () => (snapshot?.characters ?? []).map(c => c.name),
      onAvailabilityChange: (available) => { setAfkCompanionHidden(!available); },
    });
    afkCompanion = instance;
    return instance;
  }).catch((error) => {
    afkCompanionPromise = null;
    throw error;
  });
}

function ensureLiveView(): Promise<LiveCharacterViewHandle> {
  if (liveView) return Promise.resolve(liveView);
  return liveViewPromise ??= loadModule('./ui/liveCharacterView.js', () => import('./ui/liveCharacterView.js')).then(({
    buildLivePortalUrl,
    emptyLiveSnapshot,
    formatLiveErrorMessage,
    mountLiveCharacterView,
    normalizeLiveHistoryDays,
    normalizeLiveLootEntries,
    normalizeLivePortalState,
  }) => {
    const liveSection = element('account-live-view');
    const liveHost = node('div');
    liveSection.append(liveHost);
    const handle = mountLiveCharacterView(liveHost, {
      loadWatch: () => loadModule('./ui/liveWatch.js', () => import('./ui/liveWatch.js')),
      getLanguage: () => language,
      getCharacters: () => (snapshot?.characters ?? []).map(c => c.name),
      fetchState: async (season, characterName) => {
        if (!credentials) return null;
        const effectiveSeason = season ?? getWebsitePortalSeason() ?? undefined;
        const shownSeason = effectiveSeason ?? 's6';
        const effectiveChar = (characterName ?? snapshot?.characters[0]?.name ?? '').trim();
        if (!effectiveChar) {
          return emptyLiveSnapshot(shownSeason, '', 'Create a character in the game first.', 'Hãy tạo nhân vật trong game trước.');
        }

        const ask = <T>(endpoint: Parameters<typeof buildLivePortalUrl>[0], body: Readonly<Record<string, unknown>> = {}) => requestLiveJson<T>(
          buildLivePortalUrl(endpoint, { season: effectiveSeason }),
          { characterName: effectiveChar, ...body },
        );
        const [stateRes, historyRes, alertsRes] = await Promise.all([
          ask<LiveApiStateResponse>('state'),
          ask<LiveApiHistoryResponse>('history'),
          ask<{ subscriptions?: readonly { characterName?: string; events?: readonly string[] }[]; vapidPublicKey?: string | null }>('alerts/state'),
        ]);
        const isSameName = (name: string | undefined) => (name ?? '').toLowerCase() === effectiveChar.toLowerCase();
        const alerts = {
          vapidPublicKey: alertsRes.ok ? alertsRes.data.vapidPublicKey ?? null : null,
          canPush: alertsRes.ok,
          initialAlertEvents: alertsRes.ok ? alertsRes.data.subscriptions?.find(s => isSameName(s.characterName))?.events : undefined,
        };
        if (!stateRes.ok) {
          return {
            ...emptyLiveSnapshot(shownSeason, effectiveChar, formatLiveErrorMessage(stateRes.errorCode, 'en', stateRes), formatLiveErrorMessage(stateRes.errorCode, 'vi', stateRes), stateRes.errorCode),
            ...alerts,
            history30d: historyRes.ok ? normalizeLiveHistoryDays(historyRes.data, shownSeason, effectiveChar) : [],
          };
        }

        const [minimapRes, lootRes] = await Promise.all([
          ask<LiveApiMinimapResponse>('minimap'),
          ask<LiveApiLootResponse>('loot', { filter: 'all', limit: 200 }),
        ]);
        const own = snapshot?.characters.find(c => isSameName(c.name));
        return normalizeLivePortalState({
          ...alerts,
          state: stateRes.data,
          minimap: minimapRes.ok ? minimapRes.data : null,
          loot: lootRes.ok ? lootRes.data : null,
          history: historyRes.ok ? historyRes.data : null,
          seasonFallback: shownSeason,
          resets: own?.resets,
          className: own?.className,
          classNameVi: own?.classNameVi,
          canSeeMap: minimapRes.ok || minimapRes.status !== 403,
        });
      },
      fetchLoot: async (season, characterName, filter) => {
        const res = await requestLiveJson<LiveApiLootResponse>(
          buildLivePortalUrl('loot', { season }),
          { characterName, filter, limit: 200 },
        );
        return res.ok ? normalizeLiveLootEntries(res.data.items) : [];
      },
      sendSafeControl: async (payload) => {
        try {
          const res = await requestLiveJson<{ ok?: boolean; pickupEnabled?: boolean; stopped?: boolean; message?: string }>(
            buildLivePortalUrl('control', { season: payload.season }),
            {
              characterName: payload.characterName,
              action: payload.action,
              confirm: Boolean(payload.confirm),
              ...(payload.pickupEnabled !== undefined ? { pickupEnabled: payload.pickupEnabled } : {}),
            },
          );
          if (res.ok) return { ok: true };
          return {
            ok: false,
            errorCode: res.errorCode,
            messageEn: formatLiveErrorMessage(res.errorCode, 'en', res),
            messageVi: formatLiveErrorMessage(res.errorCode, 'vi', res),
          };
        } catch {
          return {
            ok: false,
            errorCode: 'server',
            messageEn: accountPageTexts.serverError[0],
            messageVi: accountPageTexts.serverError[1],
          };
        }
      },
      subscribePush: async (payload) => {
        const res = await requestLiveJson<{ ok?: boolean }>(
          buildLivePortalUrl('alerts/subscribe', { season: payload.season }),
          {
            characterName: payload.characterName,
            endpoint: payload.endpoint,
            p256dh: payload.p256dh,
            auth: payload.auth,
            language: payload.language,
            events: payload.events,
          },
        );
        if (!res.ok) {
          throw new Error(formatLiveErrorMessage(res.errorCode, language, res));
        }
      },
      unsubscribePush: async (endpoint, characterName, season) => {
        const res = await requestLiveJson<{ ok?: boolean; removed?: number }>(
          buildLivePortalUrl('alerts/unsubscribe', { season: season ?? getWebsitePortalSeason() ?? undefined }),
          {
            ...(characterName ? { characterName } : {}),
            endpoint,
          },
        );
        if (!res.ok) {
          throw new Error(formatLiveErrorMessage(res.errorCode, language, res));
        }
      },
      getSeasonName: season => dashboardRealmNames.get(season) ?? '',
      readTab: readLiveTab,
      writeTab: writeLiveTab,
      checkWatch: async (season, characterName) => {
        const res = await requestLiveJson<{ ok?: boolean }>(buildLivePortalUrl('spectate', { season, characterName }));
        return res.ok ? { ok: true } : {
          ok: false,
          messageEn: formatLiveErrorMessage(res.errorCode, 'en', res),
          messageVi: formatLiveErrorMessage(res.errorCode, 'vi', res),
        };
      },
      subscribeStream: (season, characterName, events) => {
        if (typeof EventSource !== 'function') return () => {};
        const es = new EventSource(buildLivePortalUrl('stream', { season, characterName }), { withCredentials: true });
        const listen = <T>(name: string, run: (data: T) => void) => es.addEventListener(name, event => {
          let data: T;
          try { data = JSON.parse((event as MessageEvent<string>).data) as T; } catch { return; }
          run(data);
        });
        listen<LiveApiStateResponse>('state', events.onState);
        listen<LiveApiMinimapResponse>('minimap', events.onMinimap);
        listen<readonly LiveApiLootEntry[]>('loot', events.onLoot);
        listen<LiveApiAlert>('alert', events.onAlert);
        es.addEventListener('error', event => {
          // With data it is the last word of the server; without, the browser lost the connection and tries again by itself unless it was refused.
          const data = (event as MessageEvent<string>).data;
          if (typeof data !== 'string' && es.readyState !== EventSource.CLOSED) return;
          es.close();
          let error = 'server';
          try { error = (JSON.parse(data) as { error?: string }).error ?? error; } catch { /* no reason given */ }
          events.onEnd(error);
        });
        return () => { es.close(); };
      },
    });
    liveView = handle;
    handle.setLanguage(language);
    return handle;
  }).catch((error) => {
    liveViewPromise = null;
    throw error;
  });
}

function element<T extends HTMLElement>(id: string): T {
  const found = document.getElementById(id);
  if (!found) throw new Error(`Missing account element: ${id}`);
  return found as T;
}

function t(key: AccountTextKey): string { return accountPageTexts[key][language === 'vi' ? 1 : 0]; }

function node<K extends keyof HTMLElementTagNameMap>(tag: K, text = ''): HTMLElementTagNameMap[K] {
  const result = document.createElement(tag);
  result.textContent = text;
  return result;
}

function button(label: AccountTextKey, hint: AccountTextKey, action: () => void): HTMLButtonElement {
  const result = node('button', t(label));
  result.type = 'button';
  result.title = t(hint);
  result.addEventListener('click', action);
  return result;
}

function link(label: AccountTextKey, hint: AccountTextKey, url: string): HTMLAnchorElement {
  const result = node('a', t(label));
  result.href = url;
  result.title = t(hint);
  return result;
}

function panel(id: string, label: AccountTextKey, note?: AccountTextKey): HTMLElement {
  const result = node('section');
  result.id = `account-${id}`;
  result.className = 'panel account-panel';
  result.dataset.accountPanel = id;
  result.setAttribute('aria-labelledby', `account-title-${id}`);
  const title = node('h2', t(label));
  title.id = `account-title-${id}`;
  title.dataset.at = label;
  result.append(title);
  if (note) { const paragraph = node('p', t(note)); paragraph.dataset.at = note; result.append(paragraph); }
  element('accountPanels').append(result);
  registerAccountSection({ id, element: result, label: { en: accountPageTexts[label][0], vi: accountPageTexts[label][1] } });
  return result;
}

type LiveRequestResult<T> =
  | { ok: true; data: T }
  | {
    ok: false;
    status: number;
    errorCode?: string;
    requiredVipLevel?: number;
    currentVipLevel?: number;
    retryAfterSeconds?: number;
    fallbackMessage?: string;
  };

async function requestLiveJson<T>(path: string, body: Readonly<Record<string, unknown>> = {}): Promise<LiveRequestResult<T>> {
  if (!credentials) return { ok: false, status: 401, errorCode: 'login' };
  if (!path.startsWith('/portal/account/live/') || path.includes('..') || path.includes('\\')) {
    throw new Error('Live View must use a same-origin /portal/account/live/ endpoint.');
  }
  const response = await fetch(path, {
    method: 'POST',
    cache: 'no-store',
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ ...body, ...credentials }),
  });
  const parsed = await response.json().catch(() => null) as Record<string, unknown> | null;
  if (!response.ok) {
    return {
      ok: false,
      status: response.status,
      errorCode: typeof parsed?.error === 'string'
        ? parsed.error
        : response.status === 401
          ? 'login'
          : response.status === 429
            ? 'rate_limited'
            : response.status === 503
              ? 'temporary'
              : 'server',
      requiredVipLevel: typeof parsed?.requiredVipLevel === 'number' ? parsed.requiredVipLevel : undefined,
      currentVipLevel: typeof parsed?.currentVipLevel === 'number' ? parsed.currentVipLevel : undefined,
      retryAfterSeconds: typeof parsed?.retryAfterSeconds === 'number' ? parsed.retryAfterSeconds : undefined,
      fallbackMessage: typeof parsed?.message === 'string' ? parsed.message : undefined,
    };
  }
  return { ok: true, data: parsed as T };
}

class AccountRequestError extends Error {
  constructor(readonly key: AccountTextKey) { super(key); }
}

async function classifyServiceError(response: Response): Promise<AccountTextKey> {
  if (response.status === 503) {
    const problem: unknown = await response.json().catch(() => null);
    if (problem && typeof problem === 'object' && 'error' in problem && problem.error === 'setup') return 'setupError';
    return 'serverBusy';
  }
  if (response.status === 502 || response.status === 504) return 'serverBusy';
  return response.status === 401 ? 'loginError' : response.status === 429 ? 'rateError' : 'serverError';
}

async function request<T>(path: string, body: Readonly<Record<string, unknown>> = {}): Promise<T> {
  if (!credentials) throw new AccountRequestError('loginError');
  if (!path.startsWith('/portal/') || path.includes('..') || path.includes('\\')) throw new Error('Account features must use a same-origin portal endpoint.');
  let response: Response;
  try {
    response = await fetch(path, {
      method: 'POST', cache: 'no-store', credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ ...body, ...credentials }),
    });
  } catch {
    throw new AccountRequestError('serverBusy');
  }
  if (!response.ok) {
    if (path.startsWith('/portal/account/email/')) {
      const problem: unknown = await response.json().catch(() => null);
      const messages: Readonly<Record<string, AccountTextKey>> = { online: 'emailOnline', email: 'emailInvalid', 'email-taken': 'emailTaken', code: 'emailCodeInvalid', 'mail-off': 'emailOff', 'mail-wait': 'emailWait', 'mail-send': 'emailSendFailed' };
      if (problem && typeof problem === 'object' && 'error' in problem && typeof problem.error === 'string' && messages[problem.error]) throw new AccountRequestError(messages[problem.error]);
    }
    if (path === '/portal/account/password' && response.status === 409) throw new AccountRequestError('passwordOnline');
    if (path === '/portal/account/password' && response.status === 400) throw new AccountRequestError('passwordInvalid');
    throw new AccountRequestError(await classifyServiceError(response));
  }
  return await response.json() as T;
}

function toneForMessageKey(key: AccountTextKey): 'neutral' | 'ok' | 'error' {
  if (key === 'checkingSession' || key === 'loadingAccount' || key === 'loggingOut') return 'neutral';
  if (key === 'passwordChanged' || key === 'emailSent' || key === 'emailChanged') return 'ok';
  return 'error';
}

function clearMessage(): void {
  const message = element('accountMessage');
  message.textContent = '';
  delete message.dataset.at;
  message.className = 'message';
}

function showError(error: unknown): void {
  showMessage(error instanceof AccountRequestError ? error.key : 'serverError');
}

function showMessage(key: AccountTextKey): void {
  const message = element('accountMessage');
  const tone = toneForMessageKey(key);
  message.dataset.at = key;
  message.textContent = t(key);
  message.className = tone === 'error' ? 'message error' : tone === 'ok' ? 'message ok' : 'message';
}

const expandedAccountTables = new Set<string>();

function table(headers: readonly string[], rows: readonly (readonly string[])[], tableKey?: string): HTMLElement {
  const scroll = node('div'); scroll.className = 'account-scroll';
  const grid = node('table');
  const head = node('thead'); const heading = node('tr');
  for (const label of headers) { const cell = node('th', label); cell.scope = 'col'; heading.append(cell); }
  head.append(heading); grid.append(head);
  const body = node('tbody');
  const extraRows: HTMLTableRowElement[] = [];
  let expanded = tableKey ? expandedAccountTables.has(tableKey) : false;
  rows.forEach((values, rowIndex) => {
    const row = node('tr');
    values.forEach((value, colIndex) => {
      const cell = node('td', value);
      if (headers[colIndex] && String(value).trim().length > 0) cell.dataset.label = headers[colIndex];
      row.append(cell);
    });
    if (rowIndex >= 5) {
      row.hidden = !expanded;
      extraRows.push(row);
    }
    body.append(row);
  });
  grid.append(body); scroll.append(grid);
  if (extraRows.length > 0) {
    const label = () => expanded ? (language === 'vi' ? 'Thu gọn' : 'Show less') : (language === 'vi' ? 'Xem thêm' : 'See more');
    const btn = node('button', label());
    btn.type = 'button';
    btn.title = label();
    btn.className = 'secondary table-more';
    btn.addEventListener('click', () => {
      expanded = !expanded;
      if (tableKey) {
        if (expanded) expandedAccountTables.add(tableKey); else expandedAccountTables.delete(tableKey);
      }
      for (const r of extraRows) r.hidden = !expanded;
      const next = label();
      btn.textContent = next;
      btn.title = next;
    });
    scroll.append(btn);
  }
  return scroll;
}

function sydney(value: string): string {
  const date = new Date(value);
  return Number.isNaN(date.valueOf()) ? t('unknown') : new Intl.DateTimeFormat(language === 'vi' ? 'vi-VN' : 'en-AU', {
    timeZone: getHostTimeZone(), dateStyle: 'medium', timeStyle: 'short', hourCycle: 'h23',
  }).format(date);
}

function balances(): HTMLElement {
  const result = node('dl'); result.className = 'account-balances';
  for (const [label, value] of [['WCoin (C)', snapshot?.balances.wCoinC], ['WCoin (P)', snapshot?.balances.wCoinP], ['Goblin Points', snapshot?.balances.goblinPoints]] as const) {
    const coin = node('div'); coin.append(node('dt', label), node('dd', String(value ?? 0))); result.append(coin);
  }
  return result;
}

function renderOverview(): void {
  if (!snapshot) return;
  const root = element('account-overview');
  const activeElement = document.activeElement;
  const focusedId = activeElement instanceof HTMLElement && root.contains(activeElement) ? activeElement.id : '';
  const playPanel = integrations?.play ?? document.getElementById('play');
  const header = node('div');
  header.className = 'account-profile-banner';
  const realm = node('p', gameName());
  realm.dataset.gameName = '';
  const title = node('h2', `${t('overview')} — ${snapshot.loginName}`);
  title.id = 'account-title-overview';
  header.append(realm, title, node('p', t(snapshot.accountOnline ? 'accountOnline' : 'accountOffline')));
  root.replaceChildren(header, node('p', t('saved')), balances());
  const quick = node('div'); quick.className = 'account-actions';
  // The existing ticket feature owns #play and #playNowButton; this link leads to it.
  const play = link('play', 'playHint', appendSeasonToUrl('/account.html?play=1', getWebsitePortalSeason() ?? undefined)); play.dataset.enterGame = ''; play.id = 'accountPlaySlot';
  const liveQuick = button('liveView', 'liveViewHint', () => { void openSection('live-view'); });
  const topupQuick = link('topup', 'topupHint', '/topup.html'); topupQuick.dataset.hnmoTopupEntry = '1';
  topupQuick.hidden = snapshot.topUpShown === false;
  quick.append(play, liveQuick, topupQuick, link('itemHistory', 'itemHistoryHint', '/tracker.html'));
  const characters = node('h3', t('characters'));
  characters.id = 'accountCharactersHeading';
  characters.tabIndex = -1;
  root.append(quick, characters);
  root.append(snapshot.characters.length ? table([t('character'), t('className'), t('level'), t('resetCount'), t('map'), t('status')],
    snapshot.characters.map(c => [c.name, (language === 'vi' ? c.classNameVi || c.className : c.className) || t('unknown'), String(c.level), String(c.resets), c.map === null ? t('unknown') : mapName(c.map), t(c.online === true ? 'online' : c.online === false ? 'offline' : 'presenceUnknown')]), 'overview-characters') : node('p', t('noCharacters')));
  const vipLabel = snapshot.vipLevel > 0
    ? ((language === 'vi' ? snapshot.vipNameVi : snapshot.vipNameEn) || `VIP ${snapshot.vipLevel}`)
    : (language === 'vi' ? 'Không' : 'None');
  root.append(node('p', t('lastSeenNote')), node('p', `VIP: ${vipLabel}`));
  if (credentials) {
    const marketHost = node('section');
    marketHost.id = 'account-market';
    marketHost.hidden = true;
    const luckyHost = node('section');
    luckyHost.id = 'account-lucky-number';
    luckyHost.hidden = true;
    root.append(marketHost, luckyHost);
    const activeCreds = { loginName: credentials.loginName, password: credentials.password, language };
    void import('./ui/marketWidget.js').then(({ mountMarketWidget }) => mountMarketWidget(marketHost, activeCreds)).catch(() => { marketHost.hidden = true; });
    void import('./ui/luckyNumberWidget.js').then(({ mountLuckyNumberWidget }) => mountLuckyNumberWidget(luckyHost, () => activeCreds)).catch(() => { luckyHost.hidden = true; });
  }
  if (playPanel) root.append(playPanel);
  if (focusedId) document.getElementById(focusedId)?.focus({ preventScroll: true });
}

function renderStoredItems(): void {
  const root = element('account-items');
  const title = node('h2', t('storedItems'));
  title.id = 'account-title-items';
  root.replaceChildren(title);
  if (!snapshot) return;
  const saved = snapshot.storedItems;
  if (!saved) {
    root.append(node('p', t('storedItemsUnavailable')));
    return;
  }

  const search = node('input');
  search.type = 'search';
  search.autocomplete = 'off';
  const label = node('label', t('storedItemsSearch'));
  label.append(search);
  const details = node('dialog');
  details.className = 'account-item-details';
  details.setAttribute('aria-labelledby', 'account-item-details-title');
  const results = node('div');
  const inventory = node('section');
  const vault = node('section');
  results.append(inventory, vault);
  const showMatches = () => {
    const query = search.value.trim().toLowerCase();
    renderStorage(inventory, 'storedInventory', saved.inventory, query, details);
    renderStorage(vault, 'storedVault', saved.vault, query, details);
  };
  search.addEventListener('input', showMatches);
  showMatches();
  root.append(node('p', t('storedItemsNote')), label, results, details);
}

function renderStorage(root: HTMLElement, label: AccountTextKey, storage: StoredItems, query: string, details: HTMLDialogElement): void {
  const groups = new Map<string, StoredItem[]>();
  for (const item of storage.items) {
    const terms = [item.name, item.nameVi, item.character, item.serial];
    if (query && !terms.some(value => value?.toLowerCase().includes(query))) continue;
    const owner = item.character ?? '';
    let bucket = groups.get(owner);
    if (!bucket) { bucket = []; groups.set(owner, bucket); }
    bucket.push(item);
  }
  const nodes: HTMLElement[] = [node('h3', t(label))];
  if (!groups.size) {
    nodes.push(node('p', t(query && storage.items.length ? 'noMatchingStoredItems' : 'noStoredItems')));
  } else {
    for (const [owner, items] of groups) {
      if (owner) {
        const heading = node('h4', owner);
        heading.className = 'account-storage-owner';
        nodes.push(heading);
      }
      const list = node('ul');
      list.className = 'account-storage-list';
      for (const item of items) {
        const display = language === 'vi' ? item.nameVi || item.name : item.name;
        const name = `${display || t('unknown')}${item.level > 0 ? ` +${item.level}` : ''}`;
        const serial = validItemSerial(item.serial);
        const row = node('li');
        row.className = 'account-storage-row';
        const title = node('span');
        title.className = 'account-storage-name';
        title.append(serial ? itemHistoryLink(name, serial) : document.createTextNode(name));
        const open = button('storedItemDetails', 'storedItemDetailsHint', () => showStoredItem(details, label, name, item, serial));
        open.setAttribute('aria-label', `${t('storedItemDetails')} · ${name}`);
        row.append(title, open);
        list.append(row);
      }
      nodes.push(list);
    }
  }
  root.replaceChildren(...nodes);
  if (storage.truncated) root.append(node('p', t('storedItemsTruncated')));
}

function validItemSerial(value: string | null): string | null {
  return value && /^[a-f0-9]{32}$/i.test(value) && value !== '0'.repeat(32) ? value : null;
}

function itemHistoryLink(name: string, serial: string): HTMLAnchorElement {
  const history = node('a', name);
  history.href = `/tracker.html?serial=${encodeURIComponent(serial)}`;
  history.title = t('itemHistoryHint');
  return history;
}

function showStoredItem(dialog: HTMLDialogElement, location: AccountTextKey, name: string, item: StoredItem, serial: string | null): void {
  const title = node('h3', name);
  title.id = 'account-item-details-title';
  const facts = node('dl');
  const fields = [[t('storedItemLocation'), t(location)], [t('storedItemSlot'), String(item.slot)]];
  if (item.character) fields.push([t('character'), item.character]);
  for (const [label, value] of fields) facts.append(node('dt', label), node('dd', value));
  const close = button('storedItemClose', 'storedItemCloseHint', () => dialog.close());
  close.autofocus = true;
  dialog.replaceChildren(title, facts);
  if (serial) {
    const value = node('dd');
    value.append(node('code', serial));
    facts.append(node('dt', t('storedItemSerial')), value);
    dialog.append(node('p', t('storedItemHistoryLimit')), itemHistoryLink(t('itemHistory'), serial));
    void loadModule('./accountStoredItemHistory.js', () => import('./accountStoredItemHistory.js')).then(({ appendStoredItemHistory }) => {
      appendStoredItemHistory(dialog, serial, language);
    });
  } else {
    dialog.append(node('p', t('storedItemNoSerial')));
  }
  const actions = node('div');
  actions.className = 'account-actions';
  actions.append(close);
  dialog.append(actions);
  dialog.showModal();
}

function renderCoins(): void {
  if (!snapshot) return;
  const root = element('account-coins');
  const topupLink = link('topup', 'topupHint', '/topup.html'); topupLink.dataset.hnmoTopupEntry = '1';
  topupLink.hidden = snapshot.topUpShown === false;
  root.replaceChildren(node('h2', t('coins')), balances(), topupLink, node('h3', t('history')), node('p', t('historyNote')));
  root.append(snapshot.history.length ? table([t('date'), t('coins'), t('amount'), t('reason'), t('status')], snapshot.history.map(g =>
    [sydney(g.createdAt), g.coinType, String(g.amount), historyReason(g), t(g.pending ? 'pending' : 'applied')])) : node('p', t('noHistory')));
  const actions = node('div'); actions.className = 'account-actions';
  const previous = button('previous', 'previousHint', () => { void refresh((snapshot?.page ?? 0) - 1); });
  const next = button('next', 'nextHint', () => { void refresh((snapshot?.page ?? 0) + 1); });
  previous.disabled = loading || snapshot.page === 0; next.disabled = loading || !snapshot.hasMore;
  actions.append(previous, node('span', String(snapshot.page + 1)), next); root.append(actions, node('h3', t('milestones')));
  if (integrations) root.append(integrations.milestones);
}

function historyReason(entry: AccountSnapshot['history'][number]): string {
  if (entry.giftBox) return t('giftBoxHistoryReason').replace('{0}', language === 'vi' ? entry.giftBox.titleVi : entry.giftBox.titleEn);
  if (entry.vipRemoved) return t('vipRemovalReason');
  if (entry.vipPurchase) return t('vipPurchaseReason').replace('{0}', language === 'vi' ? entry.vipPurchase.nameVi : entry.vipPurchase.nameEn).replace('{1}', String(entry.vipPurchase.days));
  if (entry.vipDaily) return t('vipDailyReason').replace('{0}', language === 'vi' ? entry.vipDaily.nameVi : entry.vipDaily.nameEn);
  if (entry.balanceChange) {
    const keys: Readonly<Record<string, AccountTextKey>> = { ExtraVault: 'coinExtraVault', MarketPurchase: 'coinMarketPurchase', MarketSale: 'coinMarketSale', PlayerStorePurchase: 'coinPlayerStorePurchase', PlayerStoreSale: 'coinPlayerStoreSale', Reset: 'coinReset', Relife: 'coinRelife', ClearStats: 'coinClearStats', ClearMaster: 'coinClearMaster', PlayTime: 'coinPlayTime', StackUnlock: 'coinStackUnlock', MarketAccess: 'coinMarketAccess', Trade: 'coinTrade', Escrow: 'coinEscrow', PackageBonus: 'coinPackageBonus' };
    const key = keys[entry.balanceChange.action];
    if (key) return t(key).replace('{0}', entry.balanceChange.otherCharacter || t('unknown'));
  }
  if (!entry.purchase) return entry.reason || '—';
  const name = (language === 'vi' ? entry.purchase.nameVi || entry.purchase.nameEn : entry.purchase.nameEn) || t('unknown');
  return entry.purchase.giftRecipient
    ? t('giftPurchaseReason').replace('{0}', entry.purchase.giftRecipient).replace('{1}', name)
    : t('purchaseReason').replace('{0}', name);
}

function renderCommunity(): void {
  const root = element('account-community');
  root.replaceChildren(node('h2', t('community')), node('p', t('communityNote')));
  const entries = Object.entries(communityLinks());
  if (!entries.length) root.append(node('p', t('noLinks')));
  for (const [kind, url] of entries) {
    const anchor = node('a', { discord: 'Discord', zalo: 'Zalo', facebook: 'Facebook' }[kind] ?? kind);
    anchor.href = url; anchor.target = '_blank'; anchor.rel = 'noopener noreferrer'; anchor.title = t('linkHint'); root.append(anchor);
  }
  if (missions) root.append(missions.referrals);
  root.append(node('h3', t('eventAlerts')));
  if (integrations) root.append(integrations.alerts);
}

function translate(): void {
  const statusKey = element('accountMessage').dataset.at as AccountTextKey | undefined;
  if (statusKey && statusKey in accountPageTexts) showMessage(statusKey);
  element('accountRetrySession').textContent = t('tryAgain'); element('accountRetrySession').title = t('tryAgainHint');
  element('accountRetryLogout').textContent = t('logout'); element('accountRetryLogout').title = t('logoutHint');
  element('accountDashboard').lang = language;
  element('accountLoginPanel').lang = language;
  for (const root of [element('accountDashboard'), element('accountLoginPanel')]) {
    for (const entry of root.querySelectorAll<HTMLElement>('[data-at]')) {
      const key = entry.dataset.at as AccountTextKey;
      if (key in accountPageTexts) entry.textContent = t(key);
    }
    for (const entry of root.querySelectorAll<HTMLElement>('[data-at-title]')) {
      const key = entry.dataset.atTitle as AccountTextKey;
      if (key in accountPageTexts) entry.title = t(key);
    }
  }
  for (const item of document.querySelectorAll<HTMLElement>('[data-account-language]')) item.setAttribute('aria-pressed', String(item.dataset.accountLanguage === language));
  for (const prefix of ['reset', 'safety', 'play']) document.querySelector<HTMLButtonElement>(`[data-${prefix}-lang="${language}"]`)?.click();
  window.dispatchEvent(new CustomEvent('hnmo:account-language', { detail: language }));
  integrations?.refreshLanguage();
  email?.refreshLanguage(snapshot !== null);
  vip?.refreshLanguage(snapshot !== null);
  giftBox?.refreshLanguage(snapshot !== null && active === 'rewards');
  escrow?.refreshLanguage();
  liveView?.setLanguage(language);
  afkCompanion?.setLanguage(language);
  txHistory?.refreshLanguage();
  missions?.updateCharacters(snapshot?.characters.map(c => c.name) ?? []);
  document.title = `${gameName()} — ${t('account')}`;
  renderOverview(); renderCoins(); renderCommunity(); renderStoredItems(); renderNavigation();
  const pwdForm = document.getElementById('accountPasswordChange');
  if (pwdForm) pwdForm.hidden = !snapshot;
}

function sectionIsHidden(id: string): boolean {
  if (id === 'vip' && snapshot?.vipEnabled === false) return true;
  if (id === 'escrow' && snapshot?.escrowShown === false) return true;
  if (id === 'resets' && snapshot?.resetsEnabled === false) return true;
  if (id === 'security' && snapshot?.accountSafetyEnabled === false) return true;
  if (id === 'afk-companion' && afkCompanionHidden) return true;
  return false;
}

function visibleAccountSections() {
  return accountSections().filter(s => !sectionIsHidden(s.id));
}

function applyLegacySectionVisibility(): void {
  const giftEl = document.getElementById('gift');
  if (giftEl) giftEl.hidden = !snapshot || snapshot.giftCodesEnabled === false;
  const resetsEl = document.getElementById('resets');
  if (resetsEl) resetsEl.hidden = !snapshot || snapshot.resetsEnabled === false;
  const safetyEl = document.getElementById('safety');
  if (safetyEl) safetyEl.hidden = !snapshot || snapshot.accountSafetyEnabled === false;
}

function renderNavigation(): void {
  const nav = element('accountNav');
  nav.hidden = !snapshot; nav.replaceChildren();
  const sections = accountSections();
  const visibleSections = visibleAccountSections();
  if (!visibleSections.some(s => s.id === active)) active = visibleSections[0]?.id ?? 'overview';
  for (const section of sections) {
    if (section.element.parentElement !== element('accountPanels')) element('accountPanels').append(section.element);
    section.element.dataset.accountPanel = section.id;
    const item = node('button', section.label[language]); item.type = 'button'; item.title = t('sectionHint');
    item.dataset.accountSection = section.id;
    const isHidden = sectionIsHidden(section.id);
    item.hidden = isHidden;
    item.setAttribute('aria-controls', section.element.id);
    item.setAttribute('aria-current', String(section.id === active));
    item.addEventListener('click', () => { void openSection(section.id); }); nav.append(item);
    section.element.hidden = !snapshot || section.id !== active || isHidden;
  }
  applyLegacySectionVisibility();
  mobileNavigation.update(visibleSections, active, snapshot !== null);
}

function loadLegacy(id: string): void {
  if (id === 'overview') return;
  const prefix = { overview: 'play', rewards: 'gift', resets: 'resets', security: 'safety' }[id];
  if (!prefix || !credentials || !snapshot || loadedLegacy.has(prefix)) return;
  const form = element<HTMLFormElement>(`${prefix}Login`);
  if (form.hidden) return;
  element<HTMLInputElement>(`${prefix}Account`).value = credentials.loginName;
  element<HTMLInputElement>(`${prefix}Password`).value = credentials.password;
  form.requestSubmit(); form.hidden = true;
  loadedLegacy.add(prefix);
}

const isLiveAddress = () => /^#live-view(\/|$)/.test(location.hash);
const readLiveTab = () => (isLiveAddress() ? location.hash.split('/')[1] ?? '' : '');
const writeLiveTab = (tab: string) => { history.replaceState(null, '', `${location.pathname}${location.search}#live-view${tab ? `/${tab}` : ''}`); };

function clearSectionLoadError(id: string): void {
  document.getElementById(`account-${id}`)?.querySelector('.account-section-load-error')?.remove();
}

function renderSectionLoadError(id: string): void {
  const host = document.getElementById(`account-${id}`);
  if (!host) return;
  clearSectionLoadError(id);
  const box = node('div');
  box.className = 'account-section-load-error message error';
  box.setAttribute('role', 'alert');
  box.append(node('p', language === 'vi' ? 'Không tải được mục này.' : 'This section could not be loaded.'));
  const retry = node('button', t('tryAgain')) as HTMLButtonElement;
  retry.type = 'button';
  retry.className = 'secondary';
  retry.addEventListener('click', () => { void openSection(id); });
  box.append(retry);
  host.append(box);
}

async function openSection(id: string): Promise<void> {
  const sections = visibleAccountSections();
  if (!sections.some(s => s.id === id)) id = sections[0]?.id ?? 'overview';
  active = id; renderNavigation(); loadLegacy(id);
  // A reload opens the live view again, with its tab.
  if (id === 'live-view') writeLiveTab(readLiveTab()); else if (isLiveAddress()) history.replaceState(null, '', `${location.pathname}${location.search}#${id}`);
  if (credentials && snapshot) {
    clearSectionLoadError(id);
    if (id === 'overview' || id === 'coins' || id === 'rewards' || id === 'community') {
      try { const intg = await ensureIntegrations(); await intg.refresh(id); } catch { renderSectionLoadError(id); }
    }
    if (id === 'rewards' || id === 'community') {
      try { const m = await ensureMissions(); await m.open(id); } catch { renderSectionLoadError(id); }
    }
    if (id === 'security') {
      try {
        await ensureSecurityModules();
        try { await email?.open(); } catch (error) { showError(error); }
      } catch {
        renderSectionLoadError(id);
      }
    }
    if (id === 'vip') {
      try { const v = await ensureVip(); await v.open(); } catch { renderSectionLoadError(id); }
    }
    if (id === 'rewards') {
      try { const g = await ensureGiftBox(); await g.open(); } catch { renderSectionLoadError(id); }
    }
    if (id === 'escrow') {
      try { const e = await ensureEscrow(); await e.refresh(); } catch { renderSectionLoadError(id); }
    }
    if (id === 'history') {
      try { const h = await ensureTxHistory(); await h.open(); } catch { renderSectionLoadError(id); }
    }
    if (id !== 'live-view') liveView?.stopStream();
    if (id !== 'afk-companion') afkCompanion?.stopPolling();
    if (id === 'afk-companion') {
      try {
        const companion = await ensureAfkCompanion();
        if (active === 'afk-companion' && credentials) await companion.open();
      } catch {
        renderSectionLoadError(id);
      }
    }
    if (id === 'live-view') {
      try {
        const lv = await ensureLiveView();
        if (active === 'live-view' && credentials) await lv.refresh(getWebsitePortalSeason() ?? undefined);
      } catch {
        renderSectionLoadError(id);
      }
    }
  }
  const section = sections.find(s => s.id === id);
  if (credentials && snapshot && section?.open) {
    const context: AccountSectionContext = { language, request };
    try { await section.open(context); } catch (error) { showError(error); }
  }
}

async function refresh(page = 0): Promise<boolean> {
  const current = ++generation; loading = true; renderCoins();
  try {
    const data = await request<AccountSnapshot>('/portal/account/overview', { page });
    if (current !== generation) return false;
    snapshot = data; signInNotice = null; clearMessage(); element('accountRetrySession').hidden = true;
    document.body?.classList?.toggle('hnmo-no-cash-shop', data.cashShopEnabled === false);
    const vipDisabled = data.vipEnabled === false;
    for (const vipTab of document.querySelectorAll<HTMLElement>('[data-account-section="vip"], [data-mobile-section="vip"]')) {
      vipTab.hidden = vipDisabled;
    }
    if (vipDisabled && active === 'vip') active = 'overview';
    const escrowHidden = data.escrowShown === false;
    for (const escrowTab of document.querySelectorAll<HTMLElement>('[data-account-section="escrow"], [data-mobile-section="escrow"]')) {
      escrowTab.hidden = escrowHidden;
    }
    if (sectionIsHidden(active)) active = 'overview';
    applyLegacySectionVisibility();
    void loadDashboardRealms();
    translate(); return true;
  } catch (error) {
    if (current === generation) {
      showError(error);
      if (error instanceof AccountRequestError && error.key === 'serverBusy') element('accountRetrySession').hidden = false;
    }
    return false;
  }
  finally { if (current === generation) { loading = false; renderCoins(); } }
}

function sectionFromHash(): string {
  const hash = isLiveAddress() ? 'live-view' : location.hash.slice(1);
  const querySection = (() => {
    try { return (new URLSearchParams(location.search).get('section') ?? '').trim().toLowerCase(); } catch { return ''; }
  })();
  const raw = hash || querySection;
  const requested = ({ gift: 'rewards', safety: 'security', play: 'overview' } as Readonly<Record<string, string>>)[raw] ?? raw;
  return visibleAccountSections().some(s => s.id === requested) ? requested : 'overview';
}

async function showSignedIn(): Promise<void> {
  element('accountLoginPanel').hidden = true; element('accountRegistration').hidden = true;
  element('play').hidden = false;
  applyLegacySectionVisibility();
  element('accountDashboard').hidden = false; element('accountPanels').hidden = false; element('accountToolbar').hidden = false;
  element('accountDashboard').classList.add('authenticated');
  element('registerForm').hidden = true;
  element('playLogin').hidden = true; element('playSignedIn').hidden = false; element('playSignedName').textContent = snapshot?.loginName ?? '';
  void ensurePlayModule();
  void ensureIntegrations();
  const wantsAfkCompanion = /^#afk-companion(\/|$)/.test(location.hash) || new URLSearchParams(location.search).get('section') === 'afk-companion';
  const afkProbe = (credentials && snapshot?.loginName)
    ? ensureAfkCompanion().then(c => c.probe()).catch(() => {})
    : null;
  if (wantsAfkCompanion && afkProbe) await afkProbe;
  if (new URLSearchParams(location.search).get('play') === '1') { await enterGame().catch(() => showMessage('serverError')); return; }
  await openSection(sectionFromHash());
}

async function restoreSession(): Promise<void> {
  const epoch = authEpoch;
  element('accountLoginPanel').hidden = true; element('accountRetrySession').hidden = true; element('accountRetryLogout').hidden = true;
  showMessage(signInNotice ?? 'checkingSession');
  try {
    const authenticated = await hasWebsiteSession();
    if (epoch !== authEpoch) return;
    if (!authenticated) {
      element('accountLoginPanel').hidden = false;
      if (signInNotice) showMessage(signInNotice); else clearMessage();
      return;
    }
    credentials = { loginName: '', password: 'session' };
    showMessage('loadingAccount');
    if (await refresh()) { credentials.loginName = snapshot!.loginName; await showSignedIn(); }
    else { credentials = null; element('accountRetrySession').hidden = !element('accountLoginPanel').hidden; }
  } catch {
    if (epoch !== authEpoch) return;
    showMessage('serverBusy'); element('accountRetrySession').hidden = false;
  }
}

function mount(): void {
  panel('overview', 'overview'); panel('coins', 'coins');
  panel('vip', 'vip');
  panel('rewards', 'rewards', 'rewardsNote').append(element('gift'));
  panel('resets', 'resets').append(element('resets'));
  panel('security', 'security', 'securityNote').append(element('safety'));
  panel('community', 'community');
  panel('items', 'storedItems');
  panel('escrow', 'escrow', 'escrowNote');
  panel('history', 'txHistory', 'txHistoryNote');
  panel('live-view', 'liveView', 'liveViewNote');
  panel('afk-companion', 'afkCompanion', 'afkCompanionNote');
  onAccountSectionsChanged(() => { renderNavigation(); });
  if (new URLSearchParams(location.search).get('play') === '1' || location.hash === '#play') {
    void ensurePlayModule();
  }
  document.addEventListener('click', (event) => {
    const target = event.target;
    if (!(target instanceof Element)) return;
    // A click before the play part has arrived isn't lost: the button gets it again as soon as the part listens.
    const desktop = target.closest<HTMLElement>('#playDesktopButton');
    if (desktop && !playModuleLoaded) {
      event.stopImmediatePropagation();
      void ensurePlayModule().then(() => desktop.click(), () => showMessage('serverError'));
    } else if (desktop || target.closest('[data-enter-game]')) {
      void ensurePlayModule();
    }
  }, true);
  element('accountHelpButton').addEventListener('click', () => {
    const help = element('accountHelp'); help.hidden = !help.hidden;
    element('accountHelpButton').setAttribute('aria-expanded', String(!help.hidden));
  });
  element('accountRefresh').addEventListener('click', () => { void refresh(snapshot?.page ?? 0); });
  element('accountLogout').addEventListener('click', logOut);
  element('accountRetryLogout').addEventListener('click', logOut);
  element('accountRetrySession').addEventListener('click', () => { void restoreSession(); });
  element('playNowButton').addEventListener('click', event => { event.stopImmediatePropagation(); void enterGame().catch(() => showMessage('serverError')); }, { capture: true });
  for (const entry of document.querySelectorAll<HTMLElement>('[data-account-language]')) entry.addEventListener('click', () => {
    language = entry.dataset.accountLanguage === 'vi' ? 'vi' : 'en';
    try { localStorage.setItem('hnmo.language', language); } catch { /* Storage is optional. */ }
    translate();
    if (credentials) void openSection(active);
  });
  const accountUser = element<HTMLInputElement>('accountUser');
  const accountSecret = element<HTMLInputElement>('accountSecret');
  const warnCredentialRule = () => { signInNotice = 'credentialRule'; showMessage('credentialRule'); };
  const clearCredentialRule = () => {
    if (signInNotice === 'credentialRule' && !hasRejectedCredentialInput(accountUser.value, accountSecret.value)) {
      signInNotice = null;
      clearMessage();
    }
  };
  guardCredentialInput(accountUser, 'account', warnCredentialRule, false, clearCredentialRule);
  guardCredentialInput(accountSecret, 'password', warnCredentialRule, false, clearCredentialRule);
  element<HTMLFormElement>('accountSignIn').addEventListener('submit', async event => {
    event.preventDefault(); if (loading) return;
    const epoch = ++authEpoch;
    element<HTMLButtonElement>('accountSignInButton').disabled = true;
    try {
      const response = await signInWebsite(element<HTMLInputElement>('accountUser').value, element<HTMLInputElement>('accountSecret').value);
      if (epoch !== authEpoch) return;
      if (!response.ok) { showMessage(await classifyServiceError(response)); return; }
      credentials = { loginName: element<HTMLInputElement>('accountUser').value, password: 'session' };
      element('accountLoginPanel').hidden = true;
      showMessage('loadingAccount');
      if (!await refresh()) { credentials = null; snapshot = null; renderNavigation(); element('accountRetrySession').hidden = !element('accountLoginPanel').hidden; return; }
      element<HTMLFormElement>('accountSignIn').reset();
      translate(); await showSignedIn();
    } catch { showMessage('serverBusy'); }
    finally { element<HTMLButtonElement>('accountSignInButton').disabled = false; }

  });
  translate();
  try {
    const notice = sessionStorage.getItem('hnmo.account.notice');
    sessionStorage.removeItem('hnmo.account.notice');
    if (notice === 'passwordChanged') { signInNotice = 'passwordChanged'; showMessage('passwordChanged'); }
  } catch { /* The sign-in form still works when storage is unavailable. */ }
}

let loadedDashboardRealms = false;
const dashboardRealmNames = new Map<string, string>();

function syncEnterGameLinks(season: LaunchSeasonKey | undefined): void {
  for (const anchor of document.querySelectorAll<HTMLAnchorElement>('a[data-enter-game]')) {
    anchor.href = appendSeasonToUrl('/account.html?play=1', season);
  }
}

async function loadDashboardRealms(): Promise<void> {
  if (loadedDashboardRealms) return;
  loadedDashboardRealms = true;
  try {
    const res = await fetch('/api/website/launcher-info', { cache: 'no-store' });
    if (!res.ok) return;
    const info = await res.json() as { classicEnabled?: boolean; seasons?: { id?: string; name?: string; badge?: string }[] };
    const seasons = Array.isArray(info?.seasons) ? info.seasons.filter(s => s?.id) : [];
    for (const s of seasons) dashboardRealmNames.set(String(s.id).toLowerCase(), String(s.name || s.badge || ''));
    if (seasons.length < 2) return;
    const toolbar = document.getElementById('accountToolbar');
    if (!toolbar || document.getElementById('accountRealmSwitcher')) return;
    const switcher = document.createElement('div');
    switcher.id = 'accountRealmSwitcher';
    switcher.className = 'langs';
    switcher.setAttribute('role', 'group');
    switcher.setAttribute('aria-label', language === 'vi' ? 'Chọn server' : 'Choose server');
    const currentSeason = getWebsitePortalSeason() ?? 's6';
    syncEnterGameLinks(currentSeason);
    for (const s of seasons) {
      const id = String(s.id || 's6').toLowerCase();
      const btn = node('button', String(s.name || s.badge || id));
      btn.type = 'button';
      btn.dataset.accountRealm = id;
      btn.setAttribute('aria-pressed', String(id === currentSeason));
      btn.addEventListener('click', () => {
        vipRealm = id;
        setWebsitePortalSeason(id);
        syncEnterGameLinks((getWebsitePortalSeason() ?? undefined) as LaunchSeasonKey | undefined);
        for (const peer of switcher.querySelectorAll<HTMLButtonElement>('[data-account-realm]')) {
          peer.setAttribute('aria-pressed', String(peer.dataset.accountRealm === id));
        }
        loadedLegacy.clear();
        if (vip) vip.reset();
        giftBox?.reset();
        escrow?.reset();
        liveView?.stopStream();
        afkCompanion?.reset();
        setAfkCompanionHidden(false);
        txHistory?.reset();
        void refresh(0).then(ok => {
          if (ok && credentials) {
            if (credentials && snapshot?.loginName) void ensureAfkCompanion().then(c => c.probe()).catch(() => {});
            void openSection(active);
          }
        });
      });
      switcher.append(btn);
    }
    const help = document.getElementById('accountHelp');
    if (help) toolbar.insertBefore(switcher, help);
    else toolbar.append(switcher);
  } catch { /* Realm switcher is progressive when launcher-info responds. */ }
}

function logOut(): void {
  element('accountRetryLogout').hidden = true; element('accountRetrySession').hidden = true;
  showMessage('loggingOut');
  void signOutWebsite().then(() => location.replace('/account.html')).catch(() => {
    showMessage('logoutFailed');
    element('accountRetryLogout').hidden = false;
  });
  authEpoch++;
  element('accountDashboard').hidden = true; element('accountPanels').hidden = true; element('accountLoginPanel').hidden = true;
  vip?.reset();
  giftBox?.reset();
  escrow?.reset();
  liveView?.stopStream();
  afkCompanion?.reset();
  setAfkCompanionHidden(false);
  txHistory?.reset();
  document.body?.classList?.remove('hnmo-no-cash-shop');
  credentials = null; snapshot = null; renderStoredItems(); generation++; element<HTMLFormElement>('accountSignIn').reset();
  // Reload clears credentials retained by the existing gift/reset/safety modules as well.
}


function passwordChanged(): void {
  // Only the translated notice key survives the reload, never credentials or account data.
  try { sessionStorage.setItem('hnmo.account.notice', 'passwordChanged'); } catch { /* Storage is optional. */ }
  logOut();
}

mount();
window.addEventListener('hashchange', () => {
  if (!credentials || !snapshot) return;
  const next = sectionFromHash();
  if (next === 'live-view') liveView?.selectTab(readLiveTab());
  if (next !== active) void openSection(next);
});
window.addEventListener('hnmo-account-ready', () => { void restoreSession().catch(() => showMessage('serverError')); });
window.addEventListener('hnmo-session-expired', () => { escrow?.reset(); liveView?.stopStream(); txHistory?.reset(); credentials = null; snapshot = null; renderStoredItems(); generation++; element('accountDashboard').hidden = true; element('accountPanels').hidden = true; element('accountLoginPanel').hidden = false; showMessage('loginError'); });
window.addEventListener('hnmo-website-session-changed', () => {
  authEpoch++; generation++; snapshot = null; credentials = null; escrow?.reset(); liveView?.stopStream(); txHistory?.reset(); renderStoredItems();
  element('accountDashboard').hidden = true; element('accountPanels').hidden = true;
  location.reload();
});
window.addEventListener('pageshow', event => {
  if (!event.persisted) return;
  authEpoch++; generation++; snapshot = null; credentials = null; escrow?.reset(); liveView?.stopStream(); txHistory?.reset(); renderStoredItems(); loadedLegacy.clear();
  element('accountDashboard').hidden = true; element('accountPanels').hidden = true; element('accountLoginPanel').hidden = false;
  void restoreSession().catch(() => showMessage('serverError'));
});
void restoreSession().catch(() => showMessage('serverError'));
void loadGameName().then(() => {
  document.title = `${gameName()} — ${t('account')}`;
  renderCommunity();
});
