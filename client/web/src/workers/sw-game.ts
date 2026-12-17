// Service Worker for HNMO PWA Mobile & Tablet Web App (/sw-game.js).
// Caches the static game shell for the offline notice, but never serves it while the network answers: the page and
// the module scripts are revalidated with the server on every load (the server sends Cache-Control: no-cache and
// ETag / Last-Modified, so an unchanged file is a cheap 304); the cache is only the fallback when offline.
// It never touches /relay, /control, /adminpanel, or live API routes.

type RequestCategory = 'bypass' | 'no-store' | 'navigate' | 'script' | 'asset' | 'ignore';

interface HnmoSwExports {
  CACHE_NAME: string;
  CACHE_PREFIX: string;
  classifyRequest(request: Request, pathname: string): RequestCategory;
  isOwnShellCache(key: unknown): boolean;
  answer(request: Request): Promise<Response> | null;
}

const sw = self as unknown as ServiceWorkerGlobalScope & { __hnmoSw?: HnmoSwExports };

const CACHE_PREFIX = 'hnmo-shell-';
const CACHE_NAME = CACHE_PREFIX + 'v4';
const SHELL_URLS: readonly string[] = [
  '/index.html',
  '/home.html',
  '/home.css',
  '/images/icon-192.png',
  '/images/icon-512.png',
];

const NEVER_CACHE_PREFIXES: readonly string[] = [
  '/relay',
  '/api/',
  '/website/',
  '/portal/',
  '/login',
  '/control',
  '/adminpanel',
  '/game-name.json',
  '/manifest.webmanifest',
  '/health',
];
// Answered by the network alone with no-store, by pathname (the query string is ignored): which seasons this server has.
const NO_STORE_PATHS: readonly string[] = ['/data/seasons.json'];

/** Whether a cache is one of HNMO's own shell caches (the only ones this worker may delete). */
function isOwnShellCache(key: unknown): boolean {
  return typeof key === 'string' && key.startsWith(CACHE_PREFIX);
}

/** What to do with a GET request of this origin: 'bypass', 'no-store', 'navigate', 'script', 'asset' or 'ignore'. */
function classifyRequest(request: Request, pathname: string): RequestCategory {
  if (NEVER_CACHE_PREFIXES.some((prefix) => pathname.startsWith(prefix))) return 'bypass';
  if (NO_STORE_PATHS.includes(pathname)) return 'no-store';
  if (request.mode === 'navigate') return 'navigate';
  if (request.destination === 'script' || /\.m?js$/i.test(pathname)) return 'script';
  if (/\.(css|png|jpg|jpeg|webp|svg|woff2?|json)$/i.test(pathname)) return 'asset';
  return 'ignore';
}

function offlineResponse(): Response {
  return new Response(
    '<!doctype html><html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">'
    + '<body style="background:#0a0d14;color:#e6e8ef;font-family:system-ui,sans-serif;padding:32px;text-align:center">'
    + '<h1 style="color:#c9a24a">HNMO Offline</h1>'
    + '<p>Check your connection and tap reload to reconnect to the server.</p>'
    + '<p>Kiểm tra kết nối mạng và tải lại trang để vào game.</p>'
    + '<button onclick="location.reload()" style="padding:10px 18px;border-radius:8px;border:0;background:#c9a24a;color:#181206;font-weight:700">Reload / Tải lại</button>'
    + '</body></html>',
    { status: 503, headers: { 'Content-Type': 'text/html; charset=utf-8' } },
  );
}

function shouldBypassCache(response: Response | null | undefined): boolean {
  const cc = response?.headers?.get?.('Cache-Control') || '';
  return /(?:^|,)\s*(?:no-store|private)\b/i.test(cc);
}

function remember(request: Request, response: Response | null | undefined): void {
  if (response && response.ok && !shouldBypassCache(response)) {
    const copy = response.clone();
    void caches.open(CACHE_NAME).then((cache) => cache.put(request, copy)).catch(() => undefined);
  }
}

/**
 * The page and the module scripts: the network first, always revalidated (cache: 'no-cache'); whatever the network
 * answers is what the player gets (even an error page). Only when the network does not answer at all (offline) the
 * copy of the last good answer is used; a page with none shows the offline notice.
 */
async function revalidated(request: Request, isPage: boolean): Promise<Response> {
  try {
    const response = await fetch(request, { cache: 'no-cache' });
    remember(request, response);
    return response;
  } catch {
    const cached = await caches.match(request) || (isPage ? await caches.match('/index.html') : undefined);
    if (cached) return cached;
    return isPage ? offlineResponse() : Response.error();
  }
}

async function networkFirst(request: Request): Promise<Response> {
  try {
    const response = await fetch(request);
    remember(request, response);
    return response;
  } catch {
    return (await caches.match(request)) || Response.error();
  }
}

/** Answers a request (a Promise of a Response) or returns null to let the browser handle it. */
function answer(request: Request): Promise<Response> | null {
  if (request.method !== 'GET') return null;
  let url: URL;
  try {
    url = new URL(request.url);
  } catch {
    return null;
  }
  if (url.origin !== sw.location.origin) return null;
  switch (classifyRequest(request, url.pathname)) {
    case 'no-store': return fetch(request, { cache: 'no-store' });
    case 'navigate': return revalidated(request, true);
    case 'script': return revalidated(request, false);
    case 'asset': return networkFirst(request);
    default: return null;
  }
}

sw.__hnmoSw = { CACHE_NAME, CACHE_PREFIX, classifyRequest, isOwnShellCache, answer };

sw.addEventListener('install', (event: ExtendableEvent) => {
  event.waitUntil(
    caches.open(CACHE_NAME)
      .then((cache) => cache.addAll([...SHELL_URLS]))
      .catch(() => undefined)
      .then(() => sw.skipWaiting()),
  );
});

sw.addEventListener('activate', (event: ExtendableEvent) => {
  event.waitUntil(
    caches.keys()
      .then((keys) => Promise.all(keys.filter((key) => isOwnShellCache(key) && key !== CACHE_NAME).map((key) => caches.delete(key))))
      .catch(() => undefined)
      .then(() => sw.clients.claim()),
  );
});

sw.addEventListener('fetch', (event: FetchEvent) => {
  const response = answer(event.request);
  if (response) event.respondWith(response);
});
