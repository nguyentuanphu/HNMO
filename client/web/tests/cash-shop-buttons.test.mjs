// The cash shop's gift, coins and refresh buttons and the host's banner (owner, i354), with the real packets and the
// real script files; the browser is a stand-in, the windows themselves are looked at in e2e/cash-shop-buttons.spec.ts.
import test, { beforeEach, mock } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const data = path.resolve(root, '../src/bin/Data');
const load = (file) => import(pathToFileURL(path.join(root, 'public/js', file)).href);

const element = () => new Proxy({ style: {}, dataset: {}, classList: { add() {}, remove() {}, toggle() {}, contains: () => false } }, {
  get(target, key) {
    if (key in target) return target[key];
    if (key === 'getBoundingClientRect') return () => ({ left: 0, top: 0, width: 0, height: 0, right: 0, bottom: 0 });
    if (key === 'querySelectorAll') return () => [];
    if (key === Symbol.iterator) return undefined;
    return () => element();
  },
  set(target, key, value) { target[key] = value; return true; },
});
const opened = [];
const rootClasses = new Set();
globalThis.window = { addEventListener() {}, removeEventListener() {}, innerWidth: 1280, innerHeight: 720, setTimeout: (...a) => setTimeout(...a), clearTimeout: (...a) => clearTimeout(...a), open: (url) => { opened.push(url); } };
globalThis.document = { addEventListener() {}, documentElement: { lang: 'en', classList: { contains: (name) => rootClasses.has(name) } }, body: element(), createElement: () => element(), querySelectorAll: () => [], querySelector: () => null };
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.localStorage = { getItem() { return null; }, setItem() {} };

// `silent`: the part of an address nobody answers; the request then only ends when the game gives it up.
const site = { payments: true, banner: null, picture: true, gate: Promise.resolve(), silent: null, asked: [] };
globalThis.Image = class { set src(_url) { if (site.picture !== null) setImmediate(() => (site.picture ? this.onload() : this.onerror())); } };
const json = (value) => ({ ok: true, json: async () => value });
globalThis.fetch = async (url, { signal } = {}) => {
  site.asked.push(String(url));
  if (site.silent && String(url).includes(site.silent)) return new Promise((_, reject) => signal?.addEventListener('abort', () => reject(signal.reason)));
  // The answer is what the host had set when asked, however late it comes.
  const { payments, banner, gate } = site;
  if (String(url).startsWith('/topup/info')) { await gate; return json({ enabled: payments }); }
  if (url === '/api/website/cash-shop-banner') { await gate; return json(banner ?? { hasCustomBanner: false, version: '', linkPath: '' }); }
  const file = path.join(data, String(url).replace(/^\/data\//, ''));
  if (!fs.existsSync(file)) return { ok: false, status: 404 };
  const bytes = fs.readFileSync(file);
  return { ok: true, status: 200, arrayBuffer: async () => bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length), text: async () => bytes.toString('latin1') };
};

const { isTopUpLink, OWN_BANNER, sanitizeHostBannerLink } = await load('game/cashShopScript.js');
const { CashShop } = await load('ui/cashShop.js');
const { write } = await load('net/packets.js');
const { resetRealmFeatures } = await load('game/seasonNineClient.js');

test('sanitizeHostBannerLink allows only host-website paths and rejects external URLs', () => {
  const origin = 'https://play.example.com';
  assert.equal(sanitizeHostBannerLink('', origin), '');
  assert.equal(sanitizeHostBannerLink('#', origin), '');
  assert.equal(sanitizeHostBannerLink('/topup.html', origin), '/topup.html');
  assert.equal(sanitizeHostBannerLink('https://play.example.com/topup.html?season=s9', origin), '/topup.html?season=s9');
  assert.equal(sanitizeHostBannerLink('https://external.example.org/News/Notice', origin), '');
  assert.equal(sanitizeHostBannerLink('//evil.com/topup.html', origin), '');
  assert.equal(sanitizeHostBannerLink('javascript:alert(1)', origin), '');
  for (const outside of ['/\\evil.com', '/.//evil.com', '/..//evil.com', '/\t/evil.com', 'https://play.example.com@evil.com/', 'evil.com']) {
    assert.equal(sanitizeHostBannerLink(outside, origin), '', outside);
  }
});

const settle = async (done = () => false) => { for (let i = 0; i < 200 && !done(); i++) await new Promise((resolve) => setImmediate(resolve)); };

/**
 * A shop whose window and boxes are written down instead of drawn: `dialogs` has the models of the shop's own dialogs,
 * `notices` the texts of its message boxes.
 */
function makeShop({ available = true, realm = 's6' } = {}) {
  const sent = [];
  const toggles = [];
  const notices = [];
  const dialogs = [];
  const handlers = [];
  const shop = new CashShop({
    connection: { send: (_group, name, fields) => { sent.push({ name, fields: { ...fields } }); }, onPacket: (handler) => { handlers.push(handler); } },
    heroName: 'Hero', safeZone: () => true, realm: () => realm, onToggle: (open) => toggles.push(open),
  });
  shop.openWindow = async function openWindow() { this.windows = (this.windows ?? 0) + 1; this.doc = { close() {}, update() {}, $: () => null, root: null }; this.sync(); };
  shop.sync = ((sync) => function draw() { this.doc && (this.doc.update = () => {}); try { sync.call(this); } catch { /* the drawing part needs a browser */ } })(shop.sync);
  shop.notice = (title, text) => { notices.push(text); };
  shop.openDialog = async (name, model) => { shop.closeDialog(); dialogs.push({ name, model }); return null; };
  const feed = (name, values) => handlers.forEach((handler) => handler(write('ServerToClient', name, values)));
  const feedBytes = (bytes) => handlers.forEach((handler) => handler(bytes));
  if (available) feed('CashShopScriptVersion', { SaleZone: 512, Year: 2012, YearId: 84 });
  feed('CashShopBannerVersion', { SaleZone: 583, Year: 2011, YearId: 1 });
  const count = (name) => sent.filter((s) => s.name === name).length;
  const open = async () => {
    const before = count('CashShopOpenState');
    void shop.toggle();
    await settle(() => count('CashShopOpenState') > before);
    feed('CashShopOpenStateResponse', { IsAllowed: true });
    await settle(() => shop.isOpen);
    await settle(() => shop.model.banner_src !== '' && !site.held);
  };
  return { shop, sent, toggles, notices, dialogs, feed, feedBytes, count, open, press: (name, arg) => shop.model[name](arg) };
}
const points = { WCoinC: 100, WCoinP: 20, GoblinPoints: 3 };

beforeEach(() => {
  Object.assign(site, { payments: true, banner: null, picture: true, gate: Promise.resolve(), silent: null, held: false, asked: [] });
  opened.length = 0;
  rootClasses.clear();
  resetRealmFeatures('s6');
});

test('the coins button opens the top-up page of the realm being played, only while the host takes payments', async () => {
  for (const realm of ['s6', 's9', 'arena', 'classic']) {
    const { shop, open, press } = makeShop({ realm });
    await open();
    await settle(() => shop.model.charge_shown);
    assert.equal(shop.model.charge_shown, true, realm);
    assert.ok(site.asked.includes(`/topup/info?season=${realm}`), realm);
    press('igs_charge');
    assert.equal(opened.pop(), `/topup.html?season=${realm}`);
    // Switched off by the host: gone at the next opening.
    shop.close();
    site.payments = false;
    await open();
    await settle(() => !shop.model.charge_shown);
    assert.equal(shop.model.charge_shown, false, realm);
    press('igs_charge');
    assert.equal(opened.length, 0);
    site.payments = true;
  }
});

test('the app stores\' version never shows the coins button', async () => {
  rootClasses.add('hnmo-store-mode');
  const { shop, open } = makeShop();
  await open();
  await settle();
  assert.equal(shop.model.charge_shown, false);
});

test('the app stores\' version doesn\'t link the banner to the top-up page either', async () => {
  for (const link of ['/topup.html', '/topup.html?season=s9', '/topup.html#coins', '/x/../topup.html', '/%74opup.html', '/TopUp.html', '/login.html?next=%2Ftopup.html', '/topup']) {
    assert.equal(isTopUpLink(sanitizeHostBannerLink(link, 'https://play.example.com')), true, link);
  }
  for (const link of ['/home.html', '/home.html?season=s6#news', '/guide.html#topup']) assert.equal(isTopUpLink(link), false, link);

  site.banner = { hasCustomBanner: true, version: 'a', linkPath: '/x/../%74opup.html?season=s6#coins' };
  const everywhere = makeShop();
  await everywhere.open();
  assert.equal(everywhere.shop.model.banner_linked, true, 'elsewhere it may');
  rootClasses.add('hnmo-store-mode');
  const { shop, open, press } = makeShop();
  await open();
  assert.match(shop.model.banner_src, /v=a$/, 'the picture shows');
  assert.equal(shop.model.banner_linked, false);
  press('igs_banner');
  assert.equal(opened.length, 0);
  shop.close();
  site.banner = { hasCustomBanner: true, version: 'b', linkPath: '/home.html' };
  await open();
  await settle(() => shop.model.banner_linked);
  assert.equal(shop.model.banner_linked, true, 'other pages stay linked');
});

test('a host banner whose picture can\'t be shown gives way to the built-in one, without a link', async () => {
  site.banner = { hasCustomBanner: true, version: 'gone', linkPath: '/home.html' };
  site.picture = false;
  const { shop, open, press } = makeShop();
  await open();
  assert.equal(shop.model.banner_src, OWN_BANNER);
  assert.equal(shop.model.banner_linked, false);
  press('igs_banner');
  assert.equal(opened.length, 0);
});

test('a website that doesn\'t answer leaves the built-in banner', async () => {
  for (const silent of ['/api/website/cash-shop-banner', 'picture']) {
    mock.timers.enable({ apis: ['setTimeout'] });
    try {
      if (silent === 'picture') { site.silent = null; site.picture = null; } else site.silent = silent;
      site.banner = { hasCustomBanner: true, version: 'x', linkPath: '/home.html' };
      site.held = true;
      const { shop, open } = makeShop();
      await open();
      await settle();
      assert.equal(shop.isOpen, true);
      assert.equal(shop.model.banner_src, '', silent);
      mock.timers.tick(5_000);
      await settle(() => shop.model.banner_src !== '');
      assert.equal(shop.model.banner_src, OWN_BANNER, silent);
      assert.equal(shop.model.banner_linked, false);
    } finally { mock.timers.reset(); }
  }
});

test('a shop script that never comes is given up, and asked for again the next time', async () => {
  // Another version than the other tests': theirs is loaded already.
  const { shop, feed, count } = makeShop({ available: false });
  const script = '/data/InGameShopScript/512.2012.084/';
  const real = globalThis.fetch;
  globalThis.fetch = (url, init) => real(String(url).replace('/512.2099.001/', '/512.2012.084/'), init);
  shop.downloadFailed = (error) => { shop.failure = String(error); };
  mock.timers.enable({ apis: ['setTimeout'] });
  try {
    feed('CashShopScriptVersion', { SaleZone: 512, Year: 2099, YearId: 1 });
    site.silent = 'IBSProduct.txt';
    void shop.toggle();
    await settle();
    void shop.toggle();
    await settle();
    assert.equal(site.asked.filter((url) => url === `${script}IBSProduct.txt`).length, 1);
    mock.timers.tick(20_000);
    await settle(() => shop.failure);
    assert.match(shop.failure, /IBSProduct\.txt: no answer/);
    assert.equal(count('CashShopOpenState'), 0);
    site.silent = null;
    void shop.toggle();
    await settle(() => count('CashShopOpenState') > 0);
    assert.equal(count('CashShopOpenState'), 1);
  } finally { mock.timers.reset(); globalThis.fetch = real; }
});

test('the website\'s late answer to an earlier opening changes nothing', async () => {
  let release;
  site.gate = new Promise((resolve) => { release = resolve; });
  site.held = true;
  site.banner = { hasCustomBanner: true, version: 'old', linkPath: '/old.html' };
  const { shop, open, press } = makeShop();
  await open();
  shop.close();
  Object.assign(site, { gate: Promise.resolve(), held: false, payments: false, banner: { hasCustomBanner: true, version: 'new', linkPath: '/new.html' } });
  await open();
  await settle(() => /v=new$/.test(shop.model.banner_src));
  release();
  await settle();
  assert.match(shop.model.banner_src, /v=new$/);
  assert.equal(shop.model.charge_shown, false, 'the host takes no payments any more');
  press('igs_banner');
  assert.equal(opened.pop(), '/new.html?season=s6');
});

test('a slow website doesn\'t delay the shop, and a second key press opens nothing more', async () => {
  let release;
  site.gate = new Promise((resolve) => { release = resolve; });
  site.held = true;
  const { shop, feed, count } = makeShop();
  void shop.toggle();
  void shop.toggle();
  await settle(() => count('CashShopOpenState') > 0);
  void shop.toggle();
  await settle();
  assert.equal(count('CashShopOpenState'), 1);
  feed('CashShopOpenStateResponse', { IsAllowed: true });
  feed('CashShopOpenStateResponse', { IsAllowed: true });
  await settle(() => shop.isOpen);
  assert.equal(shop.isOpen, true);
  assert.equal(shop.windows, 1);
  assert.equal(shop.model.charge_shown, false);
  release();
  await settle(() => shop.model.charge_shown);
  assert.equal(shop.model.charge_shown, true);
});

test('a server that never answers doesn\'t block the shop', async () => {
  const { shop, toggles, count } = makeShop();
  mock.timers.enable({ apis: ['setTimeout'] });
  try {
    void shop.toggle();
    await settle(() => count('CashShopOpenState') === 1);
    mock.timers.tick(5_000);
    assert.equal(toggles.at(-1), false);
    void shop.toggle();
    await settle(() => count('CashShopOpenState') === 2);
    assert.equal(count('CashShopOpenState'), 2);
  } finally { mock.timers.reset(); }
});

test('the host\'s banner, its link, and the built-in one again after the host removes it', async () => {
  const { shop, open, press } = makeShop({ realm: 'arena' });
  site.banner = { hasCustomBanner: true, version: 'a 1', linkPath: '/home.html#news' };
  await open();
  assert.equal(shop.model.banner_src, '/api/website/cash-shop-banner/image?v=a%201');
  assert.equal(shop.model.banner_linked, true);
  press('igs_banner');
  assert.equal(opened.pop(), '/home.html?season=arena#news');
  shop.close();

  site.banner = { hasCustomBanner: true, version: 'b2', linkPath: 'https://elsewhere.example.org/' };
  await open();
  await settle(() => !shop.model.banner_linked);
  assert.match(shop.model.banner_src, /v=b2$/);
  press('igs_banner');
  assert.equal(opened.length, 0, 'never to another website');
  shop.close();

  site.banner = null;
  await open();
  await settle(() => shop.model.banner_src.startsWith('/data/'));
  assert.equal(shop.model.banner_src, OWN_BANNER, 'the game\'s own picture, not the advertisement in the shop\'s files');
  assert.ok(fs.existsSync(path.join(data, OWN_BANNER.slice('/data/'.length))));
  assert.equal(shop.model.banner_linked, false);
});

test('refresh asks once, is locked for 2 seconds, and says "updated" only after an answer', async () => {
  const { shop, open, press, feed, count, notices } = makeShop();
  await open();
  feed('CashShopPointInfo', points);
  assert.deepEqual(notices, [], 'the coins of the opening are no refresh');
  mock.timers.enable({ apis: ['setTimeout'] });
  try {
    const before = count('CashShopPointInfoRequest');
    press('igs_refresh');
    press('igs_refresh');
    assert.equal(count('CashShopPointInfoRequest'), before + 1);
    assert.equal(shop.model.refresh_locked, true);
    assert.deepEqual(notices, []);
    feed('CashShopPointInfo', points);
    feed('CashShopPointInfo', points);
    assert.deepEqual(notices, ['Balance updated.'], 'once');
    mock.timers.tick(1_999);
    assert.equal(shop.model.refresh_locked, true);
    mock.timers.tick(1);
    assert.equal(shop.model.refresh_locked, false);
    press('igs_refresh');
    assert.equal(count('CashShopPointInfoRequest'), before + 2);
  } finally { mock.timers.reset(); }
});

test('a late, foreign or unwanted answer says nothing', async (t) => {
  const { shop, open, press, feed, notices } = makeShop();
  await open();
  let now = 1_000;
  t.mock.method(performance, 'now', () => now);
  const refresh = () => { clearTimeout(shop.refreshTimer); shop.refreshTimer = null; press('igs_refresh'); };
  refresh();
  now += 5_001;
  feed('CashShopPointInfo', points);
  assert.deepEqual(notices, [], 'too late');
  refresh();
  feed('CashShopItemBuyResult', { Result: 0 }); // asks for the coins itself
  feed('CashShopPointInfo', points);
  assert.deepEqual(notices, [], 'the answer to a purchase');
  refresh();
  shop.dialog = { close() {} };
  feed('CashShopPointInfo', points);
  assert.deepEqual(notices, [], 'a dialog is open');
  shop.dialog = null;
  refresh();
  shop.close();
  feed('CashShopPointInfo', points);
  assert.deepEqual(notices, [], 'the shop is closed');
  clearTimeout(shop.refreshTimer);
});

const CHOOSE = 'Choose the package you want to give.';
const NOT_GIFTABLE = 'This item cannot be sent as a gift.';
const find = (shop, test) => {
  for (const zone of shop.model.zones.keys()) {
    shop.model.igs_zone(zone);
    for (const category of shop.model.categories.keys()) {
      shop.model.igs_category(category);
      const index = shop.displayPackages.findIndex(test);
      if (index >= 0) return index;
    }
  }
  return assert.fail('no such package');
};

test('gift mode: the player chooses the package, never the shop', async () => {
  const { shop, open, press, notices, dialogs, sent } = makeShop();
  await open();
  press('igs_gift');
  assert.deepEqual(notices, [CHOOSE]);
  assert.equal(shop.model.gift_mode, true);
  assert.equal(shop.model.buy_label, 'Gift');
  assert.equal(dialogs.length, 0, 'no package is taken for the player');

  press('igs_buy', find(shop, (p) => p.giftFlag !== 184));
  await settle();
  assert.deepEqual(notices, [CHOOSE, NOT_GIFTABLE]);
  assert.equal(shop.model.gift_mode, true, 'a refused package keeps the mode');
  assert.equal(dialogs.length, 0);

  const index = find(shop, (p) => p.giftFlag === 184 && p.priceCount === 1); // other zones and categories: still on
  assert.equal(shop.model.gift_mode, true);
  press('igs_buy', index);
  await settle();
  assert.deepEqual(dialogs.map((d) => d.name), ['igs_send_gift']);
  assert.equal(shop.model.gift_mode, false, 'the choice is made');
  assert.equal(sent.some((s) => /Buy|Gift/.test(s.name)), false);

  press('igs_buy', index);
  await settle();
  assert.equal(dialogs.at(-1).name, 'igs_buy_package', 'the next one is bought as always');
});

test('gift mode: a package with several prices asks which, and can only be given', async () => {
  const { shop, open, press, dialogs } = makeShop();
  await open();
  press('igs_gift');
  const index = find(shop, (p) => p.giftFlag === 184 && p.priceCount > 1);
  press('igs_buy', index);
  await settle();
  const select = dialogs.at(-1);
  assert.equal(select.name, 'igs_buy_select');
  assert.deepEqual(select.model.buttons.map((b) => b.enabled), [false, true, true]);
  const texts = select.model.options.map((option) => `${option.name}|${option.detail}`);
  assert.ok(texts.every((text) => /\|(Quantity: \d+ \/ Duration: (\d+ \w+|-)|Duration: \d+ \w+)$/.test(text)), texts.join('\n'));
  assert.equal(new Set(texts).size, texts.length, 'the player can tell the options apart');
  let bought = 0;
  shop.confirmBuy = async () => { bought++; };
  select.model.igs_dialog_button(0);
  assert.equal(bought, 0);
  assert.equal(shop.model.gift_mode, true, 'nothing chosen yet');
  select.model.igs_select_option(0);
  const price = select.model.price;
  select.model.igs_dialog_button(1);
  await settle();
  assert.equal(dialogs.at(-1).name, 'igs_send_gift');
  assert.ok(dialogs.at(-1).model.item_lines[1].includes(price), 'the chosen price option');
  assert.equal(shop.model.gift_mode, false);
});

test('gift mode ends on a second press and with the shop', async () => {
  const { shop, open, press, notices } = makeShop();
  await open();
  press('igs_gift');
  press('igs_gift');
  assert.equal(shop.model.gift_mode, false);
  assert.equal(shop.model.buy_label, 'Buy');
  assert.deepEqual(notices, [CHOOSE]);
  press('igs_gift');
  shop.close();
  await open();
  assert.equal(shop.giftMode, false);
});

test('cash shop off: nothing opens it, and turning it off closes it', async () => {
  const { shop, feed, count, notices, toggles } = makeShop({ available: false });
  await shop.toggle();
  assert.equal(count('CashShopOpenState'), 0);
  feed('CashShopOpenStateResponse', { IsAllowed: true }); // the server's own packet opens nothing either
  await settle();
  assert.equal(shop.isOpen, false);
  assert.deepEqual(notices, []);
  assert.equal(toggles.includes(true), false);

  // A script was named, but the realm's features say off (classic play).
  const other = makeShop();
  await other.open();
  assert.equal(other.shop.isOpen, true);
  resetRealmFeatures('classic');
  assert.equal(other.shop.isOpen, false);
  await other.shop.toggle();
  other.feed('CashShopOpenStateResponse', { IsAllowed: true });
  await settle();
  assert.equal(other.shop.isOpen, false);
});

test('the new texts exist in Vietnamese', () => {
  const { texts } = JSON.parse(fs.readFileSync(path.join(root, 'public/data/lang/vi.json'), 'utf8'));
  for (const text of ['Top Up Coins', 'Balance updated.', CHOOSE, NOT_GIFTABLE, 'Send Gift Items', 'Gift']) assert.ok(texts[text] && texts[text] !== text, text);
});

test('every theme draws the locked refresh, the gift mode and the row without the coins button', () => {
  for (const theme of ['legacy', 'classic', 'modern']) {
    const rcss = fs.readFileSync(path.join(data, 'Interface/RmlUi/themes', theme, 'in_game_shop.rcss'), 'utf8');
    assert.match(rcss, /#igs_refresh\.locked[^}]*filter: brightness/, theme);
    assert.match(rcss, /#igs_gift\.active[^}]*igs-gift-down/, theme);
    assert.match(rcss, /#igs_gift\.no-charge \{ left: 546px; \}/, theme);
  }
});

// The server's own message with a price and a coin the host changed (written by CashShopShownPricesTests).
const serverPrices = JSON.parse(fs.readFileSync(path.resolve(root, '../tests/ui/server-answers/cash-shop-prices.json'), 'utf8')).messages
  .map((hex) => new Uint8Array(Buffer.from(hex, 'hex')));

/** Opens the shop on the page which shows the package. */
async function showPackage(shop, seq) {
  for (let zone = 0; zone < shop.zones.length; zone++) {
    shop.zoneIndex = zone;
    for (let category = 0; category < shop.categories.length; category++) {
      shop.categoryIndex = category;
      const pack = shop.categoryPackages.find((one) => one.seq === seq);
      if (pack) return pack;
    }
  }
  return assert.fail(`package ${seq} is in no category`);
}

test('the shop shows and sends the price and coin which the server charges', async () => {
  const { shop, sent, open, feedBytes } = makeShop();
  await open();
  const pack = await showPackage(shop, 98);
  assert.deepEqual(shop.priceOf(pack), { price: '100 W Coin(C)', cashType: 508 });

  feedBytes(serverPrices[0]);
  assert.deepEqual(sent.filter((s) => s.name === 'CashShopPricesShownExtended').map((s) => s.fields), [{ ListNumber: 7 }]);
  assert.deepEqual(shop.priceOf(pack), { price: '250 W Coin(P)', cashType: 509 });
  assert.deepEqual([37, 38].map((option) => shop.priceOf(pack, option).price), ['250 W Coin(P)', '400 W Coin(P)']);
  assert.deepEqual(shop.buyOptions(pack).map(({ priceSeq, price, cashType }) => ({ priceSeq, price, cashType })),
    [{ priceSeq: 37, price: '250 W Coin(P)', cashType: 509 }, { priceSeq: 38, price: '400 W Coin(P)', cashType: 509 }]);
});

test('a new list closes what still shows an old price', async () => {
  const { shop, open, feedBytes } = makeShop();
  await open();
  let closed = 0;
  shop.cancelChoice = ((cancel) => function counted() { closed++; cancel.call(this); })(shop.cancelChoice);
  feedBytes(serverPrices[0]);
  assert.equal(closed, 1);
});

test('a list with a missing part is not shown and not confirmed', async () => {
  const { shop, count, open, feedBytes } = makeShop();
  await open();
  const cut = serverPrices[0].slice();
  cut[9] = 4; // four prices in all, three are here
  feedBytes(cut);
  assert.equal(count('CashShopPricesShownExtended'), 0);
  assert.equal(shop.priceOf(await showPackage(shop, 98)).price, '100 W Coin(C)');

  const rest = serverPrices[0].slice();
  rest[9] = 4; rest[11] = 3; rest[13] = 1;
  feedBytes(rest);
  assert.equal(count('CashShopPricesShownExtended'), 1);
});

test('the script prices are back when the server names the script again', async () => {
  const { shop, open, feed, feedBytes } = makeShop();
  await open();
  feedBytes(serverPrices[0]);
  feed('CashShopScriptVersion', { SaleZone: 512, Year: 2012, YearId: 84 });
  assert.equal(shop.priceOf(await showPackage(shop, 98)).price, '100 W Coin(C)');
});
