// Web coverage items 36-40: pentagramWindow.clickPlace, accountVip.claimDaily, itemWindows.rightClick, accountPlay.requestTicketFromSession.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

const byIdMap = new Map();
function makeEl(id = '') {
  const listeners = new Map();
  const el = {
    id,
    tagName: 'DIV',
    disabled: false,
    hidden: false,
    value: '',
    textContent: '',
    className: '',
    style: { setProperty() {} },
    dataset: {},
    classList: { add() {}, remove() {}, toggle() {}, contains: () => false },
    setAttribute() {},
    getAttribute: () => null,
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    removeEventListener() {},
    async trigger(type, event = {}) {
      for (const fn of [...(listeners.get(type) ?? [])]) await fn(event);
    },
    append() {},
    replaceChildren() {},
    remove() {},
    querySelector: () => null,
    querySelectorAll: () => [],
    getBoundingClientRect: () => ({ left: 0, top: 0, width: 320, height: 480, right: 320, bottom: 480 }),
    getClientRects: () => [],
    children: [],
    childNodes: [],
    nodeType: 1,
    attributes: [],
  };
  if (id) byIdMap.set(id, el);
  return el;
}

const fetchCalls = [];
let ticketResponse = { ok: true, status: 200, json: async () => ({ ticket: 'T123', loginName: 'alice' }) };
let sessionResponse = { ok: true, status: 200, json: async () => ({ authenticated: true, loginName: 'alice' }) };

globalThis.window = {
  addEventListener() {},
  removeEventListener() {},
  innerWidth: 1280,
  innerHeight: 720,
  setTimeout: (...a) => setTimeout(...a),
  clearTimeout: (...a) => clearTimeout(...a),
  getComputedStyle: () => ({ fontFamily: 'sans-serif', fontSize: '12px', getPropertyValue: () => '' }),
};
globalThis.getComputedStyle = globalThis.window.getComputedStyle;
globalThis.document = {
  addEventListener() {},
  documentElement: { lang: 'en', classList: { contains: () => false } },
  head: makeEl('head'),
  body: makeEl('body'),
  fonts: { ready: Promise.resolve() },
  createElement: () => makeEl(),
  getElementById: (id) => byIdMap.get(id) ?? makeEl(id),
  querySelector: () => null,
  querySelectorAll: () => [],
};
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/account/play.html' };
globalThis.localStorage = { getItem: () => null, setItem() {} };
globalThis.sessionStorage = { getItem: () => null, setItem() {}, removeItem() {} };
globalThis.Element = class {};
globalThis.HTMLElement = class {};
globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
globalThis.fetch = async (url, init = {}) => {
  const s = String(url);
  fetchCalls.push({ url: s, method: init.method ?? 'GET', headers: init.headers ?? {}, body: init.body });
  if (s === '/portal/session') return sessionResponse;
  if (s === '/portal/account/overview') return { ok: true, status: 200, json: async () => ({ loginName: 'alice' }) };
  if (s === '/portal/login-ticket') return ticketResponse;
  if (s === '/api/launcher/info') return { ok: true, status: 200, json: async () => ({ seasons: [] }) };
  return { ok: false, status: 404, json: async () => ({}) };
};

const { PentagramWindow } = await load('ui/pentagramWindow.js');
const { AccountVip } = await load('accountVip.js');
const { ShopWindow } = await load('ui/itemWindows.js');
await load('accountPlay.js');

test('36. pentagramWindow.clickPlace handles occupied, invalid item, element mismatch, and valid attach', async () => {
  const sent = [];
  const messages = [];
  const picked = { source: null, drop() { this.source = null; } };
  const pw = new PentagramWindow({
    inventory: { send() {}, onChange: () => () => {} },
    itemWindows: {
      parent: makeEl('parent'),
      picked,
      onPlaced: () => {},
      onBagToggle: () => {},
      toggleBag: () => {},
      closeBag: () => {},
      refresh: () => {},
      dock: () => () => {},
      bag: { interceptRightClick: () => () => {}, isOpen: false },
      extension: { isOpen: false },
      vault: { isOpen: false },
      shop: { isOpen: false },
      trade: { isOpen: false },
      docked: [],
      tooltip: { showLines() {}, hide() {} },
    },
    tooltip: { showLines() {}, hide() {} },
    message: (text) => messages.push(text),
    sendBytes: (bytes) => sent.push(bytes),
  });

  pw.state = {
    v: 1,
    enabled: true,
    worn: { slot: 0, number: 210, element: 2, usable: 2, errtels: [{ number: 221, element: 2, options: [] }, null] },
    items: [
      { slot: 5, number: 221, element: 2, errtel: { number: 221, element: 2, options: [] } },
      { slot: 6, number: 222, element: 1, errtel: { number: 222, element: 1, options: [] } },
      { slot: 7, number: 13, element: 0, errtel: null },
    ],
  };

  // Occupied place while holding -> message, no Attach.
  picked.source = { storage: 0, slot: 5 };
  await pw.clickPlace(0);
  assert.equal(messages.length, 1);
  assert.equal(sent.length, 0);

  // Non-errtel on empty place -> InvalidItem message.
  picked.source = { storage: 0, slot: 7 };
  await pw.clickPlace(1);
  assert.equal(messages.length, 2);
  assert.equal(sent.length, 0);

  // Wrong element errtel -> ElementMismatch message.
  picked.source = { storage: 0, slot: 6 };
  await pw.clickPlace(1);
  assert.equal(messages.length, 3);
  assert.equal(sent.length, 0);

  // Matching element errtel -> sends Attach(slot=5, place=1).
  picked.source = { storage: 0, slot: 5 };
  await pw.clickPlace(1);
  assert.equal(sent.length, 1);
  assert.ok(sent[0].length > 0);
});

test('37 & 38. accountVip.claimDaily posts daily endpoint, updates state, and notifies changed()', async () => {
  const requests = [];
  let changedCount = 0;
  const panel = new AccountVip({
    language: () => 'en',
    accountKey: () => 'ALICE',
    realm: () => 's6',
    request: async (url, body) => {
      requests.push({ url, body });
      return {
        realm: 's6',
        daily: { available: false },
        status: 'DailyApplied',
        levels: [],
      };
    },
    changed: () => { changedCount++; },
    error: (e) => { throw e; },
  });

  panel.authenticated = true;
  panel.state = { realm: 's6', daily: { available: true }, status: '', levels: [] };
  await panel.claimDaily();

  assert.equal(requests.length, 1);
  assert.match(requests[0].url, /daily$/);
  assert.deepEqual(requests[0].body, { realm: 's6' });
  assert.equal(panel.state.status, 'DailyApplied');
  assert.equal(changedCount, 1);

  // When daily is not available, claimDaily does nothing.
  await panel.claimDaily();
  assert.equal(requests.length, 1);
});

test('39. itemWindows.rightClick dispatches onAltRightClick or onRightClick unless picked/intercepted', () => {
  const altCalls = [];
  const rightCalls = [];
  const item = { group: 14, number: 0, width: 1, height: 1 };
  const shop = new ShopWindow({
    inventory: { storage: () => new Map([[0, item]]), repair() {} },
    picked: { source: null, drop() {} },
    onClose: () => {},
    onRepairMode: () => {},
    onSell: () => {},
  });
  shop.panel = makeEl('shop');
  shop.gridOrigin = { x: 0, y: 0 };
  shop.onAltRightClick = (slot, it) => { altCalls.push([slot, it]); return true; };
  shop.onRightClick = (slot, it) => { rightCalls.push([slot, it]); };

  // Alt + right click -> onAltRightClick only.
  shop.rightClick({ clientX: 5, clientY: 5, altKey: true });
  assert.equal(altCalls.length, 1);
  assert.equal(rightCalls.length, 0);

  // Plain right click -> onRightClick.
  shop.rightClick({ clientX: 5, clientY: 5, altKey: false });
  assert.equal(rightCalls.length, 1);
  assert.equal(rightCalls[0][0], 0);

  // Intercepted -> onRightClick not called.
  shop.interceptRightClick = () => true;
  shop.rightClick({ clientX: 5, clientY: 5, altKey: false });
  assert.equal(rightCalls.length, 1);
});

test('40. accountPlay.requestTicketFromSession requests /portal/login-ticket and redirects on success', async () => {
  for (let i = 0; i < 10; i++) await new Promise((r) => setImmediate(r));
  fetchCalls.length = 0;
  ticketResponse = { ok: true, status: 200, json: async () => ({ ticket: 'T123', loginName: 'alice' }) };

  const playBtn = byIdMap.get('playNowButton');
  assert.ok(playBtn, 'playNowButton registered');
  await playBtn.trigger('click');

  const ticketReq = fetchCalls.find((c) => c.url === '/portal/login-ticket');
  assert.ok(ticketReq, 'POST /portal/login-ticket sent');
  assert.equal(ticketReq.method, 'POST');
  assert.match(globalThis.location.href, /\/index\.html#ticket=T123&account=alice/);
});
