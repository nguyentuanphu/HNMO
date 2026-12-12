// Unit tests for I4 leftovers: Season 9 NaviMap (.OZP / PNG decoding + URL) and S9 system windows.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { decodeOzpOrPngBytes } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/rml.js')).href);
const { naviMapPictureUrl } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/miniMapData.js')).href);
const {
  buildRummyMatchCommand,
  filterPersonalStores,
  formatGremoryExpiry,
} = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/s9ExtraWindows.js')).href);

test('decodeOzpOrPngBytes strips 4-byte duplicate PNG header from .OZP and preserves standard PNG', () => {
  const png = new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0x00, 0x00, 0x00, 0x0d]);
  const ozp = new Uint8Array(4 + png.length);
  ozp.set([0x89, 0x50, 0x4e, 0x47], 0);
  ozp.set(png, 4);

  const fromOzp = decodeOzpOrPngBytes(ozp);
  assert.ok(fromOzp);
  assert.deepEqual([...fromOzp], [...png]);

  const fromPng = decodeOzpOrPngBytes(png);
  assert.ok(fromPng);
  assert.deepEqual([...fromPng], [...png]);

  const tga = new Uint8Array([0x00, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00]);
  assert.equal(decodeOzpOrPngBytes(tga), null);
});

test('naviMapPictureUrl returns zero-padded /data/s9 NaviMap path only on Season 9', () => {
  assert.equal(naviMapPictureUrl(92, false), undefined);
  assert.equal(naviMapPictureUrl(0, true), undefined);
  assert.equal(naviMapPictureUrl(1, true), '/data/s9/Interface/GFx/NaviMap/Navimap01.png');
  assert.equal(naviMapPictureUrl(92, true), '/data/s9/Interface/GFx/NaviMap/Navimap92.png');
  assert.equal(naviMapPictureUrl(103, true), '/data/s9/Interface/GFx/NaviMap/Navimap103.png');
});

test('buildRummyMatchCommand requires 3 unique slots in 1..5', () => {
  assert.equal(buildRummyMatchCommand([]), null);
  assert.equal(buildRummyMatchCommand([1, 2]), null);
  assert.equal(buildRummyMatchCommand([1, 1, 2]), null);
  assert.equal(buildRummyMatchCommand([1, 6, 2]), null);
  assert.equal(buildRummyMatchCommand([1, 3, 5]), '/rummy match 1 3 5');
});

test('filterPersonalStores filters by seller name or store title', () => {
  const stores = [
    { id: 1, seller: 'Alice', title: 'Bless & Soul 10m' },
    { id: 2, seller: 'Bob', title: 'Exc Wings +13' },
  ];
  assert.equal(filterPersonalStores(stores, '').length, 2);
  assert.deepEqual(filterPersonalStores(stores, 'bless').map((s) => s.id), [1]);
  assert.deepEqual(filterPersonalStores(stores, 'BOB').map((s) => s.id), [2]);
  assert.deepEqual(filterPersonalStores(stores, 'missing'), []);
});

test('formatGremoryExpiry formats null, expired, and future timestamps', () => {
  const now = 1_700_000_000_000;
  assert.equal(formatGremoryExpiry(null, now), 'No expiry');
  assert.equal(formatGremoryExpiry(now - 1000, now), 'Expired');
  assert.equal(formatGremoryExpiry(now + 2 * 3600_000 + 15 * 60_000, now), '2h 15m left');
});

test('matching Post never reports a local-only listing as posted while the server has no matching', async () => {
  const { readFile } = await import('node:fs/promises');
  const src = await readFile(path.resolve(__dirname, '../src/ui/s9ExtraWindows.ts'), 'utf8');
  assert.equal(src.includes('Posted matching listing.'), false, 'no false "posted" success');
  assert.match(src, /id="hnmo-match-post" disabled/, 'Post is disabled until the server part lands');
});
