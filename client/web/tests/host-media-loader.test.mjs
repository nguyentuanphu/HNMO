import assert from 'node:assert/strict';
import test from 'node:test';
import {
  applyBrandPackToDocument,
  applyMapOverrideToWorldData,
  loadVerifiedBrandPack,
  loadVerifiedMapOverride,
} from '../src/ui/hostMediaLoader.ts';
import { MAP_OVERRIDE_DOMAIN } from '../src/ui/mapOverrideRenderer.ts';

const TERRAIN_SAFEZONE = 0x01;
const TERRAIN_NOMOVE = 0x04;

test('loadVerifiedMapOverride stays vanilla/null when disabled or unreachable', async () => {
  const disabled = await loadVerifiedMapOverride(0, 's6', async () => new Response(
    JSON.stringify({ enabled: false, isVanilla: true, payload: null }),
    { status: 200 },
  ));
  assert.equal(disabled, null);

  const failed = await loadVerifiedMapOverride(0, 's6', async () => {
    throw new Error('network down');
  });
  assert.equal(failed, null);
});

test('loadVerifiedMapOverride validates and applyMapOverrideToWorldData mutates flags and objects', async () => {
  const payload = {
    schemaVersion: 1,
    domain: MAP_OVERRIDE_DOMAIN,
    mapId: 0,
    revision: 3,
    seasonCode: 's6',
    tileOverrides: [
      { x1: 2, y1: 3, x2: 3, y2: 3, flag: 'safezone' },
      { x1: 5, y1: 5, x2: 5, y2: 5, flag: 'wall' },
    ],
    objectOverrides: [
      { op: 'hide', instanceRef: 'obj-0', objectId: 10 },
      { op: 'place', instanceRef: 'placed-1', objectId: 77, position: { x: 100, y: 200, z: 300 }, scale: 1.5 },
    ],
  };

  const loaded = await loadVerifiedMapOverride(0, 's6', async () => new Response(
    JSON.stringify({ enabled: true, isVanilla: false, payload }),
    { status: 200 },
  ));
  assert.ok(loaded);
  assert.equal(loaded.revision, 3);

  const mismatched = await loadVerifiedMapOverride(2, 's6', async () => new Response(
    JSON.stringify({ enabled: true, isVanilla: false, payload }),
    { status: 200 },
  ));
  assert.equal(mismatched, null);

  const worldData = {
    flags: new Uint16Array(256 * 256),
    objects: [{ type: 10, position: [1, 2, 3], angle: [0, 0, 0], scale: 1 }],
  };
  applyMapOverrideToWorldData(worldData, loaded);
  assert.equal(worldData.flags[3 * 256 + 2] & TERRAIN_SAFEZONE, TERRAIN_SAFEZONE);
  assert.equal(worldData.flags[5 * 256 + 5] & TERRAIN_NOMOVE, TERRAIN_NOMOVE);
  assert.equal(worldData.objects.length, 1);
  assert.equal(worldData.objects[0].type, 77);
  assert.equal(worldData.objects[0].scale, 1.5);
});

test('loadVerifiedBrandPack returns null when disabled and filters untrusted URLs', async () => {
  const off = await loadVerifiedBrandPack(async () => new Response(
    JSON.stringify({ enabled: false, serverName: 'Test', assets: [] }),
    { status: 200 },
  ));
  assert.equal(off, null);

  const on = await loadVerifiedBrandPack(async () => new Response(
    JSON.stringify({
      enabled: true,
      serverName: 'HNMO Host',
      tagline: { en: 'Welcome', vi: 'Chào mừng' },
      assets: [
        { slot: 'logo', url: 'https://download.hnmo.au/brand/logo.png', sha256: 'abc' },
        { slot: 'web_bg', url: 'https://evil.example/bg.png', sha256: 'def' },
      ],
    }),
    { status: 200 },
  ));
  assert.ok(on);
  assert.equal(on.serverName, 'HNMO Host');
  assert.equal(on.assets.length, 1);
  assert.equal(on.assets[0].slot, 'logo');

  const props = new Map();
  const fakeDoc = { documentElement: { style: { setProperty: (k, v) => props.set(k, v) } }, head: null };
  applyBrandPackToDocument(on, fakeDoc);
  assert.equal(props.get('--hnmo-brand-logo'), 'url("https://download.hnmo.au/brand/logo.png")');
});
