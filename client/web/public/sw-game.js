"use strict";
const sw = self;
const CACHE_PREFIX = 'hnmo-shell-';
const CACHE_NAME = CACHE_PREFIX + 'v4';
const SHELL_URLS = [
    '/index.html',
    '/home.html',
    '/home.css',
    '/images/icon-192.png',
    '/images/icon-512.png',
];
const NEVER_CACHE_PREFIXES = [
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
const NO_STORE_PATHS = ['/data/seasons.json'];
function isOwnShellCache(key) {
    return typeof key === 'string' && key.startsWith(CACHE_PREFIX);
}
function classifyRequest(request, pathname) {
    if (NEVER_CACHE_PREFIXES.some((prefix) => pathname.startsWith(prefix)))
        return 'bypass';
    if (NO_STORE_PATHS.includes(pathname))
        return 'no-store';
    if (request.mode === 'navigate')
        return 'navigate';
    if (request.destination === 'script' || /\.m?js$/i.test(pathname))
        return 'script';
    if (/\.(css|png|jpg|jpeg|webp|svg|woff2?|json)$/i.test(pathname))
        return 'asset';
    return 'ignore';
}
function offlineResponse() {
    return new Response('<!doctype html><html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">'
        + '<body style="background:#0a0d14;color:#e6e8ef;font-family:system-ui,sans-serif;padding:32px;text-align:center">'
        + '<h1 style="color:#c9a24a">HNMO Offline</h1>'
        + '<p>Check your connection and tap reload to reconnect to the server.</p>'
        + '<p>Kiểm tra kết nối mạng và tải lại trang để vào game.</p>'
        + '<button onclick="location.reload()" style="padding:10px 18px;border-radius:8px;border:0;background:#c9a24a;color:#181206;font-weight:700">Reload / Tải lại</button>'
        + '</body></html>', { status: 503, headers: { 'Content-Type': 'text/html; charset=utf-8' } });
}
function shouldBypassCache(response) {
    const cc = response?.headers?.get?.('Cache-Control') || '';
    return /(?:^|,)\s*(?:no-store|private)\b/i.test(cc);
}
function remember(request, response) {
    if (response && response.ok && !shouldBypassCache(response)) {
        const copy = response.clone();
        void caches.open(CACHE_NAME).then((cache) => cache.put(request, copy)).catch(() => undefined);
    }
}
async function revalidated(request, isPage) {
    try {
        const response = await fetch(request, { cache: 'no-cache' });
        remember(request, response);
        return response;
    }
    catch {
        const cached = await caches.match(request) || (isPage ? await caches.match('/index.html') : undefined);
        if (cached)
            return cached;
        return isPage ? offlineResponse() : Response.error();
    }
}
async function networkFirst(request) {
    try {
        const response = await fetch(request);
        remember(request, response);
        return response;
    }
    catch {
        return (await caches.match(request)) || Response.error();
    }
}
function answer(request) {
    if (request.method !== 'GET')
        return null;
    let url;
    try {
        url = new URL(request.url);
    }
    catch {
        return null;
    }
    if (url.origin !== sw.location.origin)
        return null;
    switch (classifyRequest(request, url.pathname)) {
        case 'no-store': return fetch(request, { cache: 'no-store' });
        case 'navigate': return revalidated(request, true);
        case 'script': return revalidated(request, false);
        case 'asset': return networkFirst(request);
        default: return null;
    }
}
sw.__hnmoSw = { CACHE_NAME, CACHE_PREFIX, classifyRequest, isOwnShellCache, answer };
sw.addEventListener('install', (event) => {
    event.waitUntil(caches.open(CACHE_NAME)
        .then((cache) => cache.addAll([...SHELL_URLS]))
        .catch(() => undefined)
        .then(() => sw.skipWaiting()));
});
sw.addEventListener('activate', (event) => {
    event.waitUntil(caches.keys()
        .then((keys) => Promise.all(keys.filter((key) => isOwnShellCache(key) && key !== CACHE_NAME).map((key) => caches.delete(key))))
        .catch(() => undefined)
        .then(() => sw.clients.claim()));
});
sw.addEventListener('fetch', (event) => {
    const response = answer(event.request);
    if (response)
        event.respondWith(response);
});
