import { deviceId } from './deviceId.js';
import { appendSeasonToUrl, readLaunchParamsFromUrl } from './launchSeason.js';
import { isPerSeasonPortalRequest, isWebsiteSessionRequest, websiteSessionBody } from './websiteSessionRequest.js';

export type PortalSeasonKey = 's6' | 's9' | 'classic' | 'arena';

function normalizePortalSeason(value: string | null | undefined): PortalSeasonKey | null {
  const normalized = value?.trim().toLowerCase();
  return normalized === 's6' || normalized === 's9' || normalized === 'classic' || normalized === 'arena'
    ? normalized
    : null;
}

const originalFetch = window.fetch.bind(window);
let installed = false;
let activePortalSeason: PortalSeasonKey | null = normalizePortalSeason(new URLSearchParams(location.search).get('season'));
let sessionEvents: BroadcastChannel | undefined;
try {
  sessionEvents = new BroadcastChannel('hnmo.website.session');
  sessionEvents.onmessage = event => { if (event.data === 'changed') window.dispatchEvent(new Event('hnmo-website-session-changed')); };
} catch { /* The cookie remains authoritative when cross-tab messaging is unavailable. */ }

export function getWebsitePortalSeason(): PortalSeasonKey | null {
  return activePortalSeason;
}

export function setWebsitePortalSeason(season: string | null | undefined): void {
  activePortalSeason = normalizePortalSeason(season);
}

/** Adapt existing widgets to the HttpOnly bridge session without copying a password into each form/request. */
export function installSessionTransport(): void {
  if (installed) return;
  installed = true;
  window.fetch = async (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    const url = new URL(input instanceof Request ? input.url : String(input), location.href);
    const account = isWebsiteSessionRequest(url, location.origin);
    if (!account) return originalFetch(input, init);
    if (activePortalSeason && isPerSeasonPortalRequest(url, location.origin) && !url.searchParams.has('season')) {
      url.searchParams.set('season', activePortalSeason);
    }
    const headers = new Headers(init?.headers ?? (input instanceof Request ? input.headers : undefined));
    headers.set('X-HNMO-Session', '1');
    const body = websiteSessionBody(init?.body);
    const response = await originalFetch(input instanceof Request ? new Request(url.toString(), input) : url.toString(), { ...init, headers, body, credentials: 'same-origin', cache: 'no-store' });
    if (response.status === 401 && !init?.signal?.aborted) { sessionEvents?.postMessage('changed'); window.dispatchEvent(new Event('hnmo-session-expired')); }
    return response;
  };
}

/** Whether the account page and the game can be opened without the password; a session of a Google sign-in only shows the live view. */
export async function hasWebsiteSession(): Promise<boolean> {
  const response = await originalFetch('/portal/session', { credentials: 'same-origin', cache: 'no-store', signal: AbortSignal.timeout(15000) });
  if (!response.ok) throw new Error('Session availability could not be checked.');
  const body: unknown = await response.json();
  if (!body || typeof body !== 'object' || !('authenticated' in body) || typeof body.authenticated !== 'boolean') throw new Error('Session availability could not be checked.');
  return body.authenticated && !('authMethod' in body && body.authMethod === 'google');
}

/** The 15 s limit of a website call, with the caller's own abort (Cancel) on top. */
function withTimeout(signal?: AbortSignal): AbortSignal {
  const timeout = AbortSignal.timeout(15000);
  return signal ? AbortSignal.any([timeout, signal]) : timeout;
}

function throwIfAborted(signal?: AbortSignal): void {
  if (signal?.aborted) throw signal.reason instanceof Error ? signal.reason : new DOMException('Aborted', 'AbortError');
}

export async function signInWebsite(loginName: string, password: string, signal?: AbortSignal): Promise<Response> {
  const response = await originalFetch('/portal/session', { method: 'POST', credentials: 'same-origin', cache: 'no-store', headers: { 'Content-Type': 'application/json', 'X-HNMO-Session': '1' }, body: JSON.stringify({ loginName, password }), signal: withTimeout(signal) });
  // The cookie changed whatever happens next: other tabs hear it even when this caller no longer wants the answer.
  if (response.ok) sessionEvents?.postMessage('changed');
  throwIfAborted(signal);
  return response;
}

export async function signOutWebsite(): Promise<void> {
  const response = await originalFetch('/portal/session', { method: 'DELETE', keepalive: true, credentials: 'same-origin', headers: { 'X-HNMO-Session': '1' }, cache: 'no-store' });
  if (!response.ok) throw new Error('Sign-out was not confirmed.');
  sessionEvents?.postMessage('changed');
}

/** A one-time game login ticket of the website session ('signed-out' when there is none); throws when it can't be had now or `signal` aborts. */
export async function requestLoginTicket(signal?: AbortSignal): Promise<{ ticket: string; loginName: string } | 'signed-out'> {
  const response = await fetch('/portal/login-ticket', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-HNMO-Session': '1' }, credentials: 'same-origin', cache: 'no-store', body: JSON.stringify({ deviceId: deviceId() }), signal: withTimeout(signal) });
  throwIfAborted(signal);
  if (response.status === 401) return 'signed-out';
  const body: unknown = await response.json();
  throwIfAborted(signal);
  if (response.status === 403 && body && typeof body === 'object' && 'error' in body && body.error === 'password_required') return 'signed-out';
  if (!response.ok || !body || typeof body !== 'object' || !('ticket' in body) || typeof body.ticket !== 'string' || !('loginName' in body) || typeof body.loginName !== 'string') throw new Error('Game entry was not confirmed.');
  return { ticket: body.ticket, loginName: body.loginName };
}

export async function enterGame(): Promise<void> {
  const season = readLaunchParamsFromUrl(location.hash ?? '', location.search ?? '').season;
  const loginUrl = appendSeasonToUrl('/account.html?play=1', season);
  if (!await hasWebsiteSession()) { location.href = loginUrl; return; }
  const entry = await requestLoginTicket();
  const selectedCardSeason = typeof document !== 'undefined'
    ? normalizePortalSeason(document.getElementById('playRealmCards')?.getAttribute('data-selected-realm'))
    : null;
  const targetSeason = selectedCardSeason ?? activePortalSeason ?? season;
  const targetLoginUrl = appendSeasonToUrl('/account.html?play=1', targetSeason ?? undefined);
  if (entry === 'signed-out') { location.href = targetLoginUrl; return; }
  const hashParams = new URLSearchParams({ ticket: entry.ticket, account: entry.loginName });
  if (targetSeason) {
    hashParams.set('season', targetSeason);
  }
  const hash = hashParams.toString();
  if (location.pathname === '/index.html' || location.pathname === '/') {
    location.hash = hash;
    location.reload();
    return;
  }
  location.href = `/index.html#${hash}`;
}
