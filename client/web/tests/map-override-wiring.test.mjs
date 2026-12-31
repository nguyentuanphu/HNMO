import assert from 'node:assert/strict';
import test from 'node:test';
import {
  MAP_GRID_SIZE,
  MAP_OVERRIDE_DOMAIN,
  applyMapOverrideToWorldData,
  fetchAndApplyMapOverride,
} from '../public/js/ui/mapOverrideRenderer.js';

test('applyMapOverrideToWorldData applies object hide/swap/place onto WorldData and leaves tiles vanilla', () => {
  const flags = new Uint16Array(MAP_GRID_SIZE * MAP_GRID_SIZE);
  const data = {
    flags,
    objects: [
      { type: 24, position: { x: 100, y: 100, z: 0 }, angle: { x: 0, y: 0, z: 0 }, scale: 1 },
      { type: 30, position: { x: 200, y: 200, z: 0 }, angle: { x: 0, y: 0, z: 0 }, scale: 1 },
    ],
  };

  const applied = applyMapOverrideToWorldData(data, {
    schemaVersion: 1,
    domain: MAP_OVERRIDE_DOMAIN,
    mapId: 0,
    revision: 7,
    seasonCode: 's6',
    tileOverrides: [
      { x1: 10, y1: 10, x2: 11, y2: 11, flag: 'safezone' },
      { x1: 20, y1: 20, x2: 20, y2: 20, flag: 'wall' },
    ],
    objectOverrides: [
      { op: 'hide', instanceRef: 'obj_000000', objectId: 24 },
      { op: 'swap', instanceRef: 'obj_000001', objectId: 55, scale: 1.5 },
      { op: 'place', instanceRef: 'custom_01', objectId: 108, position: { x: 300, y: 300, z: 50 }, rotation: { x: 0, y: 0, z: 45 }, scale: 1.2 },
    ],
  });

  assert.equal(applied, true);
  assert.equal(data.flags[10 * MAP_GRID_SIZE + 10], 0);
  assert.equal(data.flags[20 * MAP_GRID_SIZE + 20], 0);
  assert.equal(data.objects.length, 2);
  assert.equal(data.objects[0].type, 55);
  assert.equal(data.objects[0].scale, 1.5);
  assert.equal(data.objects[1].type, 108);
});

test('fetchAndApplyMapOverride falls back cleanly to vanilla on disabled/404, Classic mapId > 16, or slow timeout', async () => {
  const origFetch = globalThis.fetch;
  try {
    const data = { flags: new Uint16Array(MAP_GRID_SIZE * MAP_GRID_SIZE), objects: [] };
    globalThis.fetch = async () => new Response(JSON.stringify({ enabled: false, isVanilla: true, mapId: 0 }), { status: 200 });
    assert.equal(await fetchAndApplyMapOverride(0, 's6', data), false);

    globalThis.fetch = async () => new Response(JSON.stringify({
      schemaVersion: 1,
      domain: MAP_OVERRIDE_DOMAIN,
      mapId: 30,
      revision: 1,
      enabled: true,
      isVanilla: false,
      tileOverrides: [{ x1: 1, y1: 1, x2: 1, y2: 1, flag: 'safezone' }],
      objectOverrides: [],
    }), { status: 200 });
    assert.equal(await fetchAndApplyMapOverride(30, 'classic', data), false);
    assert.equal(data.flags[1 * MAP_GRID_SIZE + 1], 0);

    // Slow/stalled response aborts at timeoutMs and falls back to vanilla.
    globalThis.fetch = (_url, init) => new Promise((_resolve, reject) => {
      init?.signal?.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')));
    });
    assert.equal(await fetchAndApplyMapOverride(0, 's6', data, { timeoutMs: 25 }), false);
  } finally {
    globalThis.fetch = origFetch;
  }
});
