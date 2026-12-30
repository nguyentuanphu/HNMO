import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ASSET_FALLBACK_TOAST,
  safeFetchBytesAsset,
  safeFetchJsonAsset,
} from '../src/assets/assetFallbackGuard.ts';

function fakeResponse({ ok = true, status = 200, text = '{}', bytes = new Uint8Array([1, 2, 3]) }) {
  return {
    ok,
    status,
    async text() { return text; },
    async arrayBuffer() { return bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength); },
  };
}

test('safeFetchJsonAsset handles 200, 404, corrupt JSON, network error, and timeout gracefully', async () => {
  const recorded = [];
  const onFailure = (info) => recorded.push(info);
  const fallback = { items: [] };

  const ok = await safeFetchJsonAsset('/data/a.json', async () => fakeResponse({ text: '{"items":[1]}' }), fallback, { onFailure });
  assert.equal(ok.ok, true);
  assert.deepEqual(ok.value, { items: [1] });
  assert.equal(ok.fallbackUsed, false);

  const notFound = await safeFetchJsonAsset('/data/missing.json', async () => fakeResponse({ ok: false, status: 404 }), fallback, { onFailure });
  assert.equal(notFound.ok, false);
  assert.equal(notFound.reason, 'http-error');
  assert.equal(notFound.statusCode, 404);
  assert.deepEqual(notFound.value, fallback);
  assert.equal(notFound.toastEn, ASSET_FALLBACK_TOAST.json.en);
  assert.equal(notFound.toastVi, ASSET_FALLBACK_TOAST.json.vi);

  const corrupt = await safeFetchJsonAsset('/data/bad.json', async () => fakeResponse({ text: '{broken' }), fallback, { onFailure });
  assert.equal(corrupt.ok, false);
  assert.equal(corrupt.reason, 'corrupt-payload');

  const netErr = await safeFetchJsonAsset('/data/net.json', async () => { throw new Error('offline'); }, fallback, { onFailure });
  assert.equal(netErr.ok, false);
  assert.equal(netErr.reason, 'network-error');

  const timedOut = await safeFetchJsonAsset(
    '/data/slow.json',
    () => new Promise(() => {}),
    fallback,
    { timeoutMs: 25, onFailure },
  );
  assert.equal(timedOut.ok, false);
  assert.equal(timedOut.reason, 'timeout');
  assert.equal(recorded.length, 4);
});

test('safeFetchBytesAsset validates magic bytes and falls back cleanly on empty/corrupt/404 payloads', async () => {
  const placeholder = new Uint8Array([0xff, 0x00, 0xff, 0xff]);

  const ok = await safeFetchBytesAsset(
    'texture',
    '/data/tile.ozj',
    async () => fakeResponse({ bytes: new Uint8Array([0x4f, 0x5a, 0x4a, 0x01]) }),
    placeholder,
    { validate: (b) => b[0] === 0x4f && b[1] === 0x5a },
  );
  assert.equal(ok.ok, true);
  assert.equal(ok.fallbackUsed, false);

  const badMagic = await safeFetchBytesAsset(
    'model',
    '/data/broken.bmd',
    async () => fakeResponse({ bytes: new Uint8Array([0x00, 0x00]) }),
    placeholder,
    { validate: (b) => b[0] === 0x42 && b[1] === 0x4d },
  );
  assert.equal(badMagic.ok, false);
  assert.equal(badMagic.reason, 'corrupt-payload');
  assert.deepEqual(badMagic.value, placeholder);
  assert.equal(badMagic.toastVi, ASSET_FALLBACK_TOAST.model.vi);

  const empty = await safeFetchBytesAsset(
    'audio',
    '/audio/empty.opus',
    async () => fakeResponse({ bytes: new Uint8Array(0) }),
    placeholder,
  );
  assert.equal(empty.ok, false);
  assert.equal(empty.reason, 'corrupt-payload');
});
