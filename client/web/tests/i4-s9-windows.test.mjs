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
  gremoryIdBytes,
  gremoryItemsFromServer,
  matchingCommand,
  isGremoryListJson,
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

test('matching Post never reports a listing as posted before the server says so', async () => {
  const { readFile } = await import('node:fs/promises');
  const src = await readFile(path.resolve(__dirname, '../src/ui/s9ExtraWindows.ts'), 'utf8');
  assert.equal(src.includes('Posted matching listing.'), false, 'no local "posted" success');
  const handle = src.slice(src.indexOf('export class MatchingWindow'), src.indexOf('private command(action: string'));
  assert.match(handle, /state\.ok && state\.action === 'post'/, 'the "on the board" message comes from the server state');
  const post = src.slice(src.indexOf("post.onclick = () => {"), src.indexOf('own.append(post);'));
  assert.equal(post.includes('this.options.message('), false, 'clicking Post says nothing by itself');
});

test('matchingCommand cuts texts to 40 characters and stays within 250 bytes', () => {
  const json = matchingCommand({ action: 'post', kind: 'guild', title: 'Ă'.repeat(60), minLevel: 1, maxLevel: 400 });
  const parsed = JSON.parse(json);
  assert.equal(parsed.kind, 'guild');
  assert.equal(Array.from(parsed.title).length, 40);
  assert.ok(new TextEncoder().encode(json).length <= 250);
  assert.deepEqual(JSON.parse(matchingCommand({ action: 'join', kind: 'party', id: 7 })), { action: 'join', kind: 'party', id: 7 });
});

test('gremoryIdBytes turns the 32 hex digits into 16 bytes in written order', () => {
  const bytes = gremoryIdBytes('00112233445566778899aabbccddeeff');
  assert.deepEqual([...bytes], [0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff]);
  assert.equal(gremoryIdBytes('xyz'), null);
  assert.equal(gremoryIdBytes('00112233-4455-6677-8899-aabbccddeeff'), null);
});

test('gremoryItemsFromServer keeps id, auth code and storage and names the source in the language', () => {
  const rows = gremoryItemsFromServer([
    { id: 'a'.repeat(32), auth: 12345, storage: 'account', name: 'Jewel of Bless', sourceEn: 'Gift', sourceVi: 'Quà tặng', level: 0, bound: true, expiresAtUtc: null },
    { id: 'b'.repeat(32), auth: 7, storage: 'character', name: 'Sword', sourceEn: 'Blood Castle', sourceVi: 'Huyết Lâu', level: 9, bound: false, expiresAtUtc: 5 },
  ], true);
  assert.equal(rows[0].auth, 12345);
  assert.equal(rows[0].storage, 'account');
  assert.equal(rows[0].source, 'Quà tặng');
  assert.equal(rows[1].name, 'Sword +9');
  assert.equal(rows[1].storage, 'character');
});

test('the Gremory claim removes a row only on the server acknowledgement', async () => {
  const { readFile } = await import('node:fs/promises');
  const src = await readFile(path.resolve(__dirname, '../src/ui/s9ExtraWindows.ts'), 'utf8');
  const claim = src.slice(src.indexOf('private claim(item: GremoryRewardItem)'), src.indexOf('private render(): void', src.indexOf('private claim(item: GremoryRewardItem)')));
  assert.ok(claim.includes("send('HnmoGremoryCaseClaim'"), 'the claim is sent to the server');
  assert.equal(claim.includes('this.items = this.items.filter'), false, 'clicking Claim does not remove the row');
  assert.equal(src.includes('Claimed from Gremory Case'), false, 'no local "claimed" success');
});

test('the skill cooldown snapshot on F5 62 is not read as the Gremory list', () => {
  assert.equal(isGremoryListJson({ c: [[1, 500, 1000]] }), false);
  assert.equal(isGremoryListJson({ c: [] }), false);
  assert.equal(isGremoryListJson([]), false);
  assert.equal(isGremoryListJson(null), false);
  assert.equal(isGremoryListJson({ ok: true, max: 50, rewards: [] }), true);
  assert.equal(isGremoryListJson({ ok: false, error: 'x' }), true);
});

test('a refused Gremory claim stays shown when the server sends the fresh list after it', async () => {
  const { readFile } = await import('node:fs/promises');
  const src = await readFile(path.resolve(__dirname, '../src/ui/s9ExtraWindows.ts'), 'utf8');
  const list = src.slice(src.indexOf('if (sub === 0x62) {'), src.indexOf('} else if (sub === 0x64) {'));
  assert.ok(list.includes("if (!this.keepClaimError) this.status = '';"), 'the list keeps a refusal');
  assert.ok(/this\.keepClaimError = message !== ''/.test(src), 'a refusal with a message is kept');
});
