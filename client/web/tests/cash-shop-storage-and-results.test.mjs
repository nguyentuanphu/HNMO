// Covers CashShop.addStorageItem, buyResult (and its failed helper), giftResult, and useResult.
import test, { beforeEach } from 'node:test';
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

const confirmFetches = [];
globalThis.window = { addEventListener() {}, removeEventListener() {}, innerWidth: 1280, innerHeight: 720, setTimeout: (...a) => setTimeout(...a), clearTimeout: (...a) => clearTimeout(...a), open() {} };
globalThis.document = { addEventListener() {}, documentElement: { lang: 'en', classList: { contains: () => false } }, body: element(), createElement: () => element(), querySelectorAll: () => [], querySelector: () => null };
globalThis.location = { origin: 'https://play.example.com', search: '', href: 'https://play.example.com/' };
globalThis.localStorage = { getItem() { return null; }, setItem() {} };
globalThis.Image = class { set src(_url) { setImmediate(() => this.onload?.()); } };
globalThis.fetch = async (url) => {
  const s = String(url);
  if (s.includes('generic_confirm_dialog')) { confirmFetches.push(s); return { ok: false, status: 404 }; }
  if (s.startsWith('/topup/info')) return { ok: true, json: async () => ({ enabled: true }) };
  if (s === '/api/website/cash-shop-banner') return { ok: true, json: async () => ({ hasCustomBanner: false, version: '', linkPath: '' }) };
  const file = path.join(data, s.replace(/^\/data\//, ''));
  if (!fs.existsSync(file)) return { ok: false, status: 404 };
  const bytes = fs.readFileSync(file);
  return { ok: true, status: 200, arrayBuffer: async () => bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.length), text: async () => bytes.toString('latin1') };
};

const { CashShop } = await load('ui/cashShop.js');
const { write } = await load('net/packets.js');
const { resetRealmFeatures } = await load('game/seasonNineClient.js');

const settle = async (done = () => false) => { for (let i = 0; i < 200 && !done(); i++) await new Promise((resolve) => setImmediate(resolve)); };

function makeShop() {
  const sent = [];
  const handlers = [];
  const shop = new CashShop({
    connection: { send: (_group, name, fields) => { sent.push({ name, fields: { ...fields } }); }, onPacket: (handler) => { handlers.push(handler); } },
    heroName: 'Hero', safeZone: () => true, realm: () => 's6', onToggle: () => {},
  });
  shop.openWindow = async function openWindow() { this.doc = { close() {}, update() {}, $: () => null, root: null }; this.sync(); };
  shop.sync = ((sync) => function draw() { this.doc && (this.doc.update = () => {}); try { sync.call(this); } catch {} })(shop.sync);
  shop.openDialog = async () => null;
  const feed = (name, values) => handlers.forEach((handler) => handler(write('ServerToClient', name, values)));
  const feedBytes = (bytes) => handlers.forEach((handler) => handler(bytes));
  feed('CashShopScriptVersion', { SaleZone: 512, Year: 2012, YearId: 84 });
  feed('CashShopBannerVersion', { SaleZone: 583, Year: 2011, YearId: 1 });
  const open = async () => {
    void shop.toggle();
    await settle(() => sent.some((s) => s.name === 'CashShopOpenState'));
    feed('CashShopOpenStateResponse', { IsAllowed: true });
    await settle(() => shop.isOpen);
  };
  return { shop, sent, feed, feedBytes, open };
}

function storageInitPacket(storageCount, pageCount, totalPages, box = 0) {
  const b = new Uint8Array(12);
  const v = new DataView(b.buffer);
  b[0] = 0xc1; b[1] = 12; b[2] = 0xd2; b[3] = 0x06;
  v.setUint16(4, storageCount, true);
  v.setUint16(6, pageCount, true);
  v.setUint16(8, box, true);
  v.setUint16(10, totalPages, true);
  return b;
}

function storageItemPacket({ storageSeq = 1, storageItemSeq = 2, groupCode = 3, productSeq = 0, priceSeq = 0, cashPoint = 0, type = 'C' }) {
  const b = new Uint8Array(33);
  const v = new DataView(b.buffer);
  b[0] = 0xc1; b[1] = 33; b[2] = 0xd2; b[3] = 0x0d;
  v.setUint32(4, storageSeq, true);
  v.setUint32(8, storageItemSeq, true);
  v.setUint32(12, groupCode, true);
  v.setUint32(16, productSeq, true);
  v.setUint32(20, priceSeq, true);
  v.setFloat64(24, cashPoint, true);
  b[32] = type.charCodeAt(0);
  return b;
}

beforeEach(() => {
  confirmFetches.length = 0;
  resetRealmFeatures('s6');
});

test('addStorageItem handles cash entries, product entries, missing script names, unknown types, gift items, and selection clamping', async () => {
  const { shop, feed, feedBytes, open } = makeShop();
  await open();

  // Pick a real product from the loaded script (one with priceSeq > 0).
  const realProduct = [...shop.script.products.values()].flat().find((p) => p.priceSeq > 0 && shop.script.infoByPrice(p.seq, p.priceSeq, 'name'));
  assert.ok(realProduct, 'loaded script has products');

  // Initialize storage page with 3 items and selectedStorageIndex = 5 (> pageCount) to exercise clamping.
  shop.selectedStorageIndex = 5;
  feedBytes(storageInitPacket(3, 3, 1, 0));

  // 1) Cash entry ('C')
  feedBytes(storageItemPacket({ storageSeq: 10, storageItemSeq: 11, cashPoint: 2500, type: 'C' }));
  assert.equal(shop.storageItems.length, 1);
  assert.equal(shop.storageItems[0].count, 2500);
  assert.match(shop.storageItems[0].name, /2,500/);

  // 2) Unknown type ('X') is ignored
  feedBytes(storageItemPacket({ storageSeq: 12, storageItemSeq: 13, type: 'X' }));
  assert.equal(shop.storageItems.length, 1);

  // 3) Product entry with priceSeq = 0 and unknown productSeq is ignored
  feedBytes(storageItemPacket({ storageSeq: 14, storageItemSeq: 15, productSeq: 9999999, priceSeq: 0, type: 'P' }));
  assert.equal(shop.storageItems.length, 1);

  // 4) Product entry with priceSeq > 0 and unknown productSeq falls back to 'aaa'
  feedBytes(storageItemPacket({ storageSeq: 16, storageItemSeq: 17, productSeq: 9999999, priceSeq: 9999999, type: 'p' }));
  assert.equal(shop.storageItems.length, 2);
  assert.equal(shop.storageItems[1].name, 'aaa');

  // 5) Gift storage item (0x0e) with real product & priceSeq, reaching storagePageCount (3)
  feed('CashShopGiftStorageItem', {
    StorageIndex: 18, ItemSequence: 19, StorageGroupCode: 1,
    ProductSequence: realProduct.seq, PriceSequence: realProduct.priceSeq,
    CashPoints: 0, ItemType: 'P'.charCodeAt(0),
    SenderName: 'Alice', Message: 'Enjoy!',
  });
  assert.equal(shop.storageItems.length, 3);
  assert.equal(shop.storageItems[2].sender, 'Alice');
  assert.equal(shop.storageItems[2].message, 'Enjoy!');
  assert.equal(shop.selectedRow, 2, 'clamped to storagePageCount - 1 when storageReceived >= storagePageCount');
});

test('buyResult, giftResult, and useResult handle success packets and all failure/default codes', async () => {
  const { shop, sent, feedBytes, open } = makeShop();
  await open();

  // buyResult: 0 triggers CashShopPointInfoRequest + CashShopStorageListRequest; all error/default codes trigger messageInGame.
  const sentBeforeBuy = sent.length;
  feedBytes(new Uint8Array([0xc1, 0x05, 0xd2, 0x03, 0x00]));
  assert.ok(sent.slice(sentBeforeBuy).some((s) => s.name === 'CashShopPointInfoRequest'));
  assert.ok(sent.slice(sentBeforeBuy).some((s) => s.name === 'CashShopStorageListRequest'));
  for (const code of [0xfe, 0xff, 1, 2, 3, 4, 5, 6, 7, 8, 9, 99]) {
    feedBytes(new Uint8Array([0xc1, 0x05, 0xd2, 0x03, code]));
  }
  await settle();
  assert.ok(confirmFetches.length >= 1, 'buyResult opened confirm dialogs');

  // giftResult: 0 triggers CashShopPointInfoRequest; error/default codes trigger messageInGame.
  const sentBeforeGift = sent.length;
  feedBytes(new Uint8Array([0xc1, 0x05, 0xd2, 0x04, 0x00]));
  assert.ok(sent.slice(sentBeforeGift).some((s) => s.name === 'CashShopPointInfoRequest'));
  for (const code of [0xfe, 0xff, 1, 2, 3, 4, 5, 6, 7, 10, 99]) {
    feedBytes(new Uint8Array([0xc1, 0x05, 0xd2, 0x04, code]));
  }
  await settle();

  // useResult: 0 triggers refreshStorage (CashShopStorageListRequest); error/default codes trigger messageInGame.
  feedBytes(storageInitPacket(1, 1, 1, 0));
  const sentBeforeUse = sent.length;
  feedBytes(new Uint8Array([0xc1, 0x05, 0xd2, 0x0b, 0x00]));
  assert.ok(sent.slice(sentBeforeUse).some((s) => s.name === 'CashShopStorageListRequest'));
  for (const code of [0xfe, 0xff, 1, 2, 3, 4, 21, 22, 24, 99]) {
    feedBytes(new Uint8Array([0xc1, 0x05, 0xd2, 0x0b, code]));
  }
  await settle();
});

test('the shop shows only the packages and options the server sells, and follows a new list', async () => {
  const { shop, sent, feed, feedBytes, open } = makeShop();
  await open();
  const everything = shop.categoryPackages;
  assert.ok(everything.length > 9, 'the first category has more than one page');
  const several = [...shop.script.packages.values()].find((pack) => pack.priceCount > 1);
  const list = (number, prices) => {
    const bytes = new Uint8Array(15 + prices.length * 16);
    const view = new DataView(bytes.buffer);
    bytes.set([0xc2, bytes.length >> 8, bytes.length & 0xff, 0xd2, 0x16]);
    view.setUint32(5, number, true);
    view.setUint16(9, prices.length, true);
    view.setUint16(13, prices.length, true);
    prices.flatMap(([packageSeq, priceSeq]) => [packageSeq, priceSeq, 5, 508]).forEach((value, i) => view.setUint32(15 + i * 4, value, true));
    feedBytes(bytes);
  };

  shop.page = shop.totalPages;
  list(1, [[everything[1].seq, 0], [several.seq, several.priceSeqs[1]]]);
  const sold = new Set([everything[1].seq, several.seq]);
  assert.deepEqual(shop.categoryPackages, everything.filter((pack) => sold.has(pack.seq)));
  assert.equal(shop.page, 1, 'the page which is gone is left');
  assert.deepEqual(shop.buyOptions(several).map((option) => option.priceSeq), [several.priceSeqs[1]]);
  assert.match(shop.priceOf(several).price, /^5 /, 'the price of an option which is sold');
  assert.equal(sent.at(-1).name, 'CashShopPricesShownExtended');

  list(2, []);
  assert.deepEqual(shop.categoryPackages, [], 'nothing is for sale');

  feed('CashShopScriptVersion', { SaleZone: 512, Year: 2012, YearId: 84 });
  assert.deepEqual(shop.categoryPackages, everything, 'a server which tells no prices: the whole script');
});

test('refreshStorage never asks for page 0, and buyResult(0) does not refresh Gift Inventory', async () => {
  const { shop, sent, feedBytes, open } = makeShop();
  await open();

  // On page 1 with 1 item left and totalPages > 1, refreshStorage must request page 1 (never 0).
  feedBytes(storageInitPacket(2, 1, 2, 1));
  const sentBeforeRefresh = sent.length;
  feedBytes(new Uint8Array([0xc1, 0x05, 0xd2, 0x0b, 0x00]));
  const refreshReq = sent.slice(sentBeforeRefresh).find((s) => s.name === 'CashShopStorageListRequest');
  assert.ok(refreshReq, 'useResult(0) refreshes storage');
  assert.equal(refreshReq.fields.PageIndex, 1);

  // While viewing Gift Inventory (storageBox === 1), buyResult(0) updates points without overwriting gifts.
  shop.storageBox = 1;
  const sentBeforeBuyInGift = sent.length;
  feedBytes(new Uint8Array([0xc1, 0x05, 0xd2, 0x03, 0x00]));
  const afterBuy = sent.slice(sentBeforeBuyInGift);
  assert.ok(afterBuy.some((s) => s.name === 'CashShopPointInfoRequest'));
  assert.equal(afterBuy.some((s) => s.name === 'CashShopStorageListRequest'), false);
});
