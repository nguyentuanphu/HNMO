// The service worker (public/sw-game.js) revalidates the page and the module scripts while the network answers, falls
// back to its copies only when offline, cleans only HNMO's own shell caches and keeps /data/seasons.json out of its cache.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const source = fs.readFileSync(path.resolve(__dirname, '../public/sw-game.js'), 'utf8');

function makeWorker({ online = true, responses = {} } = {}) {
  const listeners = {};
  const stores = new Map();
  const fetches = [];
  const state = { online };
  const key = (request) => (typeof request === 'string' ? new URL(request, 'https://game.test').href : request.url);
  class FakeResponse {
    constructor(body, init = {}) {
      this.body = body;
      this.status = init.status ?? 200;
      this.ok = this.status >= 200 && this.status < 300;
      const rawHeaders = init.headers ?? {};
      this._rawHeaders = rawHeaders;
      this.headers = typeof rawHeaders.get === 'function'
        ? rawHeaders
        : {
            get(name) {
              const target = String(name).toLowerCase();
              for (const [k, v] of Object.entries(rawHeaders)) {
                if (k.toLowerCase() === target) return String(v);
              }
              return null;
            },
          };
    }
    clone() { return new FakeResponse(this.body, { status: this.status, headers: this._rawHeaders }); }
    static error() { const r = new FakeResponse('', { status: 0 }); r.type = 'error'; return r; }
  }
  const events = [];
  const caches = {
    async open(name) {
      if (!stores.has(name)) stores.set(name, new Map());
      const store = stores.get(name);
      return {
        async put(request, response) { store.set(key(request), response); },
        async addAll(urls) {
          for (const u of urls) store.set(key(u), new FakeResponse(`shell ${u}`));
          events.push('cache.addAll');
        },
      };
    },
    async match(request) {
      for (const store of stores.values()) if (store.has(key(request))) return store.get(key(request));
      return undefined;
    },
    async keys() { return [...stores.keys()]; },
    async delete(name) {
      events.push(`cache.delete:${name}`);
      return stores.delete(name);
    },
  };
  const self = {
    location: { origin: 'https://game.test' },
    addEventListener: (type, fn) => { listeners[type] = fn; },
    async skipWaiting() { events.push('skipWaiting'); },
    clients: { async claim() { events.push('clients.claim'); } },
  };
  const context = {
    self, caches, Response: FakeResponse, URL, Promise,
    fetch: async (request, init) => {
      const url = key(request);
      fetches.push({ url, cache: init?.cache });
      if (!state.online) throw new TypeError('offline');
      const pathname = new URL(url).pathname;
      return typeof responses[pathname] === 'function'
        ? responses[pathname](FakeResponse)
        : (responses[pathname] ?? new FakeResponse(`network ${pathname}`));
    },
  };
  vm.createContext(context);
  vm.runInContext(source, context);
  const request = (pathname, extra = {}) => ({ method: 'GET', url: `https://game.test${pathname}`, mode: 'cors', destination: '', ...extra });
  const dispatch = async (req) => {
    let reply = null;
    listeners.fetch({ request: req, respondWith: (value) => { reply = value; } });
    return reply === null ? null : await reply;
  };
  return { sw: self.__hnmoSw, listeners, stores, fetches, events, state, request, dispatch, FakeResponse, caches };
}

const navigate = (w, pathname = '/') => w.request(pathname, { mode: 'navigate', destination: 'document' });
const script = (w, pathname) => w.request(pathname, { destination: 'script' });
const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

test('the page and the module scripts are revalidated with the server and the network answer wins', async () => {
  const w = makeWorker();
  // An older copy is cached: it must not be used while the network answers.
  await (await w.caches.open(w.sw.CACHE_NAME)).put('/index.html', new w.FakeResponse('old shell'));
  await (await w.caches.open(w.sw.CACHE_NAME)).put('/js/main.js', new w.FakeResponse('old js'));
  const page = await w.dispatch(navigate(w, '/index.html'));
  assert.equal(page.body, 'network /index.html');
  const js = await w.dispatch(script(w, '/js/main.js'));
  assert.equal(js.body, 'network /js/main.js');
  assert.deepEqual(w.fetches.map((f) => f.cache), ['no-cache', 'no-cache']);
});

test('a server error is still the network answer, not a cached shell', async () => {
  const w = makeWorker({ responses: { '/js/game.js': new (makeWorker().FakeResponse)('boom', { status: 500 }) } });
  await (await w.caches.open(w.sw.CACHE_NAME)).put('/js/game.js', new w.FakeResponse('old'));
  const reply = await w.dispatch(script(w, '/js/game.js'));
  assert.equal(reply.status, 500);
  assert.equal(reply.body, 'boom');
});

test('only a good network answer is kept for the offline fallback', async () => {
  const w = makeWorker();
  await w.dispatch(script(w, '/js/main.js'));
  await settle();
  assert.equal((await w.caches.match(script(w, '/js/main.js'))).body, 'network /js/main.js');
});

test('offline, the page and scripts come from the cache, the page falls back to the shell, then to the notice', async () => {
  const w = makeWorker({ online: false });
  const cache = await w.caches.open(w.sw.CACHE_NAME);
  await cache.put('/index.html', new w.FakeResponse('cached shell'));
  await cache.put('/js/main.js', new w.FakeResponse('cached js'));
  assert.equal((await w.dispatch(navigate(w, '/index.html'))).body, 'cached shell');
  assert.equal((await w.dispatch(navigate(w, '/some/page'))).body, 'cached shell');
  assert.equal((await w.dispatch(script(w, '/js/main.js'))).body, 'cached js');
  assert.equal((await w.dispatch(script(w, '/js/other.js'))).type, 'error');
  const empty = makeWorker({ online: false });
  const notice = await empty.dispatch(navigate(empty, '/'));
  assert.equal(notice.status, 503);
  assert.match(notice.body, /HNMO Offline/);
});

test('/data/seasons.json goes to the network alone with no-store, whatever its query, never from the cache', async () => {
  const w = makeWorker();
  await (await w.caches.open(w.sw.CACHE_NAME)).put('/data/seasons.json', new w.FakeResponse('stale'));
  const reply = await w.dispatch(w.request('/data/seasons.json?x=1'));
  assert.equal(reply.body, 'network /data/seasons.json');
  assert.equal(w.fetches[0].cache, 'no-store');
  await settle();
  assert.equal((await w.caches.match('/data/seasons.json')).body, 'stale', 'the answer was not stored');
  w.state.online = false;
  await assert.rejects(() => w.dispatch(w.request('/data/seasons.json')));
});

test('relay, API and live routes, other origins and other methods are left to the browser', async () => {
  const w = makeWorker();
  for (const pathname of ['/relay', '/api/x', '/website/a', '/portal/topup', '/login', '/control', '/control/backup', '/adminpanel', '/adminpanel/Servers', '/game-name.json', '/manifest.webmanifest', '/health']) {
    assert.equal(await w.dispatch(w.request(pathname)), null, pathname);
  }

  assert.equal(await w.dispatch({ ...w.request('/js/main.js'), method: 'POST' }), null);
  assert.equal(await w.dispatch({ ...w.request('/js/main.js'), url: 'https://other.test/js/main.js' }), null);
  assert.equal(await w.dispatch(w.request('/data/unknown.bin')), null);
  assert.equal(w.fetches.length, 0);
});

test('activating deletes only HNMO shell caches of other versions (including stale v3 /control & /adminpanel entries)', async () => {
  const w = makeWorker();
  assert.equal(w.sw.CACHE_NAME, 'hnmo-shell-v4');
  for (const name of ['hnmo-shell-v1', 'hnmo-shell-v3', w.sw.CACHE_NAME, 'workbox-precache', 'other-app-cache', 'hnmo-data']) await w.caches.open(name);
  const v3Cache = await w.caches.open('hnmo-shell-v3');
  await v3Cache.put('/control', new w.FakeResponse('stale control'));
  await v3Cache.put('/adminpanel', new w.FakeResponse('stale admin'));
  let done;
  w.listeners.activate({ waitUntil: (promise) => { done = promise; } });
  await done;
  assert.deepEqual((await w.caches.keys()).sort(), ['hnmo-data', 'other-app-cache', 'hnmo-shell-v4', 'workbox-precache'].sort());
  assert.equal(w.sw.isOwnShellCache('hnmo-shell-v9'), true);
  assert.equal(w.sw.isOwnShellCache('x-hnmo-shell-'), false);
});

test('install caches shell before skipWaiting and activate deletes old caches before clients.claim inside waitUntil', async () => {
  const w = makeWorker();
  await w.caches.open('hnmo-shell-v1');

  let installDone;
  w.listeners.install({ waitUntil: (promise) => { installDone = promise; } });
  await installDone;

  let activateDone;
  w.listeners.activate({ waitUntil: (promise) => { activateDone = promise; } });
  await activateDone;

  assert.deepEqual(w.events, ['cache.addAll', 'skipWaiting', 'cache.delete:hnmo-shell-v1', 'clients.claim']);
});

test('remember skips responses with Cache-Control private or no-store, but caches public/normal ok responses', async () => {
  const w = makeWorker({
    responses: {
      '/private.html': (FR) => new FR('secret', { headers: { 'Cache-Control': 'private, max-age=0' } }),
      '/nostore.js': (FR) => new FR('ephemeral', { headers: { 'cache-control': 'no-cache, no-store' } }),
      '/public.js': (FR) => new FR('cacheable', { headers: { 'Cache-Control': 'public, max-age=60' } }),
    },
  });
  await w.dispatch(navigate(w, '/private.html'));
  await w.dispatch(script(w, '/nostore.js'));
  await w.dispatch(script(w, '/public.js'));
  await settle();
  assert.equal(await w.caches.match('/private.html'), undefined);
  assert.equal(await w.caches.match('/nostore.js'), undefined);
  assert.equal((await w.caches.match('/public.js'))?.body, 'cacheable');
});

test('eventAlertsWidget registers sw-alerts.js with its own /sw-alerts/ scope and does not block on root ready', () => {
  const widgetSrc = fs.readFileSync(path.resolve(__dirname, '../src/ui/eventAlertsWidget.ts'), 'utf8');
  assert.match(widgetSrc, /serviceWorker\.register\(\s*'\/sw-alerts\.js'\s*,\s*\{\s*scope:\s*'\/sw-alerts\/'\s*\}\s*\)/);
  assert.match(widgetSrc, /serviceWorker\.getRegistration\(\s*'\/sw-alerts\/'\s*\)/);
  assert.doesNotMatch(widgetSrc, /navigator\.serviceWorker\.ready/);
});

test('install still calls skipWaiting when addAll fails and activate still calls clients.claim when delete fails', async () => {
  const w = makeWorker();
  await w.caches.open('hnmo-shell-v1');
  const origOpen = w.caches.open.bind(w.caches);
  w.caches.open = async (name) => {
    const store = await origOpen(name);
    store.addAll = async () => { throw new Error('quota exceeded'); };
    return store;
  };
  w.caches.delete = async () => { throw new Error('delete failed'); };

  let installDone;
  w.listeners.install({ waitUntil: (promise) => { installDone = promise; } });
  await installDone;

  let activateDone;
  w.listeners.activate({ waitUntil: (promise) => { activateDone = promise; } });
  await activateDone;

  assert.deepEqual(w.events, ['skipWaiting', 'clients.claim']);
});

test('service workers compile from TypeScript without ESM export tokens', () => {
  for (const name of ['sw-game', 'sw-alerts']) {
    assert.equal(fs.existsSync(path.resolve(__dirname, `../src/workers/${name}.ts`)), true);
    const out = fs.readFileSync(path.resolve(__dirname, `../public/${name}.js`), 'utf8');
    assert.doesNotMatch(out, /^\s*export\s/m);
    assert.doesNotMatch(out, /^\s*import\s/m);
  }
});
