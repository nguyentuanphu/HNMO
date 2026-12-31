import assert from 'node:assert/strict';
import test from 'node:test';
import {
  applyBrandPackToDocument,
  loadVerifiedBrandPack,
} from '../src/ui/hostMediaLoader.ts';

test('loadVerifiedBrandPack returns null when disabled or unreachable', async () => {
  const off = await loadVerifiedBrandPack(async () => new Response(
    JSON.stringify({ enabled: false, serverName: 'Test', assets: [] }),
    { status: 200 },
  ));
  assert.equal(off, null);

  const failed = await loadVerifiedBrandPack(async () => {
    throw new Error('network down');
  });
  assert.equal(failed, null);
});

test('loadVerifiedBrandPack filters untrusted URLs and applyBrandPackToDocument updates page', async () => {
  const on = await loadVerifiedBrandPack(async () => new Response(
    JSON.stringify({
      enabled: true,
      serverName: 'HNMO Host',
      tagline: { en: 'Welcome', vi: 'Chào mừng' },
      assets: [
        { slot: 'logo', url: 'https://download.hnmo.au/brand/logo.png', sha256: 'abc' },
        { slot: 'web_bg', url: 'https://download.hnmo.au.evil.com/brand/bg.png', sha256: 'def' },
        { slot: 'icon', url: 'https://download.hnmo.au/brand/../secret.png', sha256: 'ghi' },
        { slot: 'launcher_bg', url: 'https://download.hnmo.au/brand/bg.png?q=1', sha256: 'jkl' },
      ],
    }),
    { status: 200 },
  ));
  assert.ok(on);
  assert.equal(on.serverName, 'HNMO Host');
  assert.equal(on.assets.length, 1);
  assert.equal(on.assets[0].slot, 'logo');

  const props = new Map();
  const fakeDoc = {
    title: 'Old Title',
    documentElement: { style: { setProperty: (k, v) => props.set(k, v) } },
    head: null,
  };
  applyBrandPackToDocument(on, fakeDoc);
  assert.equal(fakeDoc.title, 'HNMO Host');
  assert.equal(props.get('--hnmo-brand-logo'), 'url("https://download.hnmo.au/brand/logo.png")');

  const nonObjectAsset = await loadVerifiedBrandPack(async () => new Response(
    JSON.stringify({ enabled: true, serverName: 'HNMO Host', assets: ['bad-entry'] }),
    { status: 200 },
  ));
  assert.equal(nonObjectAsset, null);

  const parensAndBadHex = await loadVerifiedBrandPack(async () => new Response(
    JSON.stringify({
      enabled: true,
      serverName: 'HNMO Host',
      assets: [
        { slot: 'logo', url: 'https://download.hnmo.au/brand/a(1).png', sha256: 'abcd' },
        { slot: 'web_bg', url: 'https://download.hnmo.au/brand/bg.png', sha256: 'zzzz' },
      ],
    }),
    { status: 200 },
  ));
  assert.ok(parensAndBadHex);
  assert.equal(parensAndBadHex.assets.length, 0);
});
