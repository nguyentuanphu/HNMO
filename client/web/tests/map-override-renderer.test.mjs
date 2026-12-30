import assert from 'node:assert/strict';
import test from 'node:test';
import {
  MAP_GRID_SIZE,
  MAP_OVERRIDE_DOMAIN,
  MAP_OVERRIDE_MAX_BYTES,
  applyObjectOverrides,
  applyTileOverrides,
  parseMapOverridePayload,
} from '../src/ui/mapOverrideRenderer.ts';

const BITS = { SAFEZONE: 0x01, PK_FREE: 0x02, WALL: 0x04 };

test('MS-T01: fails closed to vanilla when disabled, empty, or malformed', () => {
  const valid = JSON.stringify({
    schemaVersion: 1,
    domain: MAP_OVERRIDE_DOMAIN,
    mapId: 0,
    revision: 7,
    tileOverrides: [],
    objectOverrides: [],
  });
  assert.deepEqual(
    parseMapOverridePayload(valid, { enabled: false, expectedMapId: 0, seasonCode: 's6.3' }),
    { ok: false, reason: 'feature-disabled', fallback: 'vanilla' },
  );
  assert.deepEqual(
    parseMapOverridePayload('{bad json', { enabled: true, expectedMapId: 0, seasonCode: 's6.3' }),
    { ok: false, reason: 'invalid-json', fallback: 'vanilla' },
  );
});

test('MS-T02 & MS-T03: rejects oversize (>32KB), out-of-bounds tiles, bad scale, and Classic mapId > 16', () => {
  const oversize = JSON.stringify({ pad: 'x'.repeat(MAP_OVERRIDE_MAX_BYTES + 10) });
  assert.equal(
    parseMapOverridePayload(oversize, { enabled: true, expectedMapId: 0, seasonCode: 's6.3' }).reason,
    'payload-too-large',
  );

  const badTile = JSON.stringify({
    schemaVersion: 1,
    domain: MAP_OVERRIDE_DOMAIN,
    mapId: 0,
    revision: 1,
    tileOverrides: [{ x1: 0, y1: 0, x2: 256, y2: 10, flag: 'wall' }],
    objectOverrides: [],
  });
  assert.equal(
    parseMapOverridePayload(badTile, { enabled: true, expectedMapId: 0, seasonCode: 's6.3' }).reason,
    'invalid-tile-bounds-or-flag',
  );

  const badScale = JSON.stringify({
    schemaVersion: 1,
    domain: MAP_OVERRIDE_DOMAIN,
    mapId: 0,
    revision: 1,
    tileOverrides: [],
    objectOverrides: [{ op: 'place', instanceRef: 'c1', objectId: 108, scale: 9.5 }],
  });
  assert.equal(
    parseMapOverridePayload(badScale, { enabled: true, expectedMapId: 0, seasonCode: 's6.3' }).reason,
    'invalid-object-scale',
  );

  const classicBadMap = JSON.stringify({
    schemaVersion: 1,
    domain: MAP_OVERRIDE_DOMAIN,
    mapId: 33,
    revision: 1,
    tileOverrides: [],
    objectOverrides: [],
  });
  assert.equal(
    parseMapOverridePayload(classicBadMap, { enabled: true, expectedMapId: 33, seasonCode: 'classic' }).reason,
    'classic-map-out-of-range',
  );
});

test('applies borderOnly safezone, pk_free, hide/swap/place, and drops tintRgb in Low-Spec mode', () => {
  const raw = JSON.stringify({
    schemaVersion: 1,
    domain: MAP_OVERRIDE_DOMAIN,
    mapId: 0,
    revision: 7,
    presetId: 'lorencia-fire-pit',
    tileOverrides: [
      { x1: 124, y1: 124, x2: 126, y2: 126, flag: 'pk_free' },
      { x1: 123, y1: 123, x2: 127, y2: 127, flag: 'safezone', borderOnly: true },
    ],
    objectOverrides: [
      { op: 'hide', instanceRef: 'obj_000142', objectId: 24 },
      { op: 'swap', instanceRef: 'obj_000200', objectId: 99, scale: 1.5, tintRgb: '#ff6a1a' },
      {
        op: 'place',
        instanceRef: 'custom_000001',
        objectId: 108,
        position: { x: 12900, y: 12900, z: 120 },
        rotation: { x: 0, y: 0, z: 45 },
        scale: 1.25,
        tintRgb: '#ff6a1a',
      },
    ],
  });

  const parsed = parseMapOverridePayload(raw, {
    enabled: true,
    expectedMapId: 0,
    seasonCode: 's6.3',
    allowedObjectIds: new Set([24, 99, 108]),
  });
  assert.equal(parsed.ok, true);

  const baseFlags = new Uint8Array(MAP_GRID_SIZE * MAP_GRID_SIZE);
  const nextFlags = applyTileOverrides(baseFlags, parsed.payload.tileOverrides, BITS);
  // Base array stays untouched (vanilla revert safety).
  assert.equal(baseFlags[125 * MAP_GRID_SIZE + 125], 0);
  // Interior tile gets PK_FREE, not border-only SAFEZONE.
  assert.equal(nextFlags[125 * MAP_GRID_SIZE + 125], BITS.PK_FREE);
  // Border tile gets SAFEZONE.
  assert.equal(nextFlags[123 * MAP_GRID_SIZE + 125], BITS.SAFEZONE);

  const baseObjs = [
    { instanceRef: 'obj_000142', objectId: 24, position: { x: 1, y: 2, z: 3 }, rotation: { x: 0, y: 0, z: 0 }, scale: 1 },
    { instanceRef: 'obj_000200', objectId: 50, position: { x: 4, y: 5, z: 6 }, rotation: { x: 0, y: 0, z: 0 }, scale: 1 },
  ];

  const hdObjs = applyObjectOverrides(baseObjs, parsed.payload.objectOverrides, { lowSpec: false });
  assert.equal(hdObjs.length, 2);
  assert.equal(hdObjs[0].objectId, 99);
  assert.equal(hdObjs[0].tintRgb, '#FF6A1A');
  assert.equal(hdObjs[1].instanceRef, 'custom_000001');
  assert.equal(hdObjs[1].tintRgb, '#FF6A1A');

  const lowObjs = applyObjectOverrides(baseObjs, parsed.payload.objectOverrides, { lowSpec: true });
  assert.equal(lowObjs.length, 2);
  assert.equal(lowObjs[0].tintRgb, undefined);
  assert.equal(lowObjs[1].tintRgb, undefined);
});
