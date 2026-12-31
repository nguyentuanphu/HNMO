// Who may be talked to from where: normal NPCs within 3 cells (unchanged), the Kanturu gateway machine (367) within 5.5 cells
// in a straight line (dx^2 + dy^2 <= 30.25, the server's rule), a walk to a reachable cell in that range when farther, and
// no talk at all (the player is told) when none can be reached. Run after npm run build.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { readFileSync } from 'node:fs';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const js = (file) => import(pathToFileURL(path.resolve(__dirname, '../public/js', file)).href);
const { decideTalk, talkStandCell, gatewayInRange, gatewayStandCell, KANTURU_GATEWAY_NPC, GATEWAY_TALK_RANGE_SQUARED } = await js('game/talkReach.js');
const { parseTerrainAttributes } = await js('formats.js');
const { findPath } = await js('game/pathfinding.js');

test('normal NPCs: talk within 3 cells (the larger axis), otherwise walk, whatever is around them', () => {
  assert.equal(decideTalk(240, 3, 0, true), 'talk');
  assert.equal(decideTalk(240, 3, 3, true), 'talk');
  assert.equal(decideTalk(240, -4, 0, true), 'walk');
  assert.equal(decideTalk(240, 5, 2, false), 'walk');
  assert.equal(decideTalk(undefined, 0, 4, false), 'walk');
});

test('gateway machine: the range is dx^2 + dy^2 <= 30.25', () => {
  assert.equal(KANTURU_GATEWAY_NPC, 367);
  assert.equal(GATEWAY_TALK_RANGE_SQUARED, 30.25);
  assert.equal(gatewayInRange(5, 2), true);   // 29
  assert.equal(gatewayInRange(-2, -5), true);
  assert.equal(gatewayInRange(4, 4), false);  // 32
  assert.equal(gatewayInRange(5, 3), false);  // 34
  assert.equal(gatewayInRange(5, 0), true);
  assert.equal(gatewayInRange(6, 0), false);
  assert.equal(gatewayInRange(5.5, 0), true); // exactly 5.5 units is in
  assert.equal(gatewayInRange(5.5, 0.01), false);
  assert.equal(gatewayInRange(0, 0), true);
});

test('gateway machine: talk in range, walk when a cell in range is reachable, unreachable otherwise (never talk anyway)', () => {
  assert.equal(decideTalk(367, 5, 2, false), 'talk');
  assert.equal(decideTalk(367, 4, 4, true), 'walk');
  assert.equal(decideTalk(367, 4, 4, false), 'unreachable');
  assert.equal(decideTalk(367, 8, 0, false), 'unreachable');
  assert.equal(decideTalk(367, 100, 100, true), 'walk');
});

// Kanturu Relics (map 38, the terrain of World39): the gateway machine at (141, 191) stands in a fully blocked area; the nearest
// walkable cells are the row y = 186 (x 139..143), five cells away.
const flags = parseTerrainAttributes(new Uint8Array(readFileSync(path.resolve(__dirname, '../../src/bin/Data/World39/EncTerrain39.att'))));
const GATEWAY = { x: 141, y: 191 };

test('map 38: the gateway machine has no walkable cell next to it, but cells in range do', () => {
  for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
    if (dx || dy) assert.deepEqual(findPath(flags, { x: GATEWAY.x + dx, y: GATEWAY.y + dy }, { x: 141, y: 186 }), [], 'no way out of the blocked area');
  }
  const stand = gatewayStandCell(flags, { x: 141, y: 180 }, GATEWAY);
  assert.ok(stand, 'a stand cell exists');
  assert.equal(stand.y, 186);
  assert.ok(gatewayInRange(stand.x - GATEWAY.x, stand.y - GATEWAY.y));
  assert.ok(findPath(flags, { x: 141, y: 180 }, stand).length > 0, 'and it is reached by a real path');
});

test('map 38: standing in range already needs no walk; a hero cut off from every cell in range gets null', () => {
  assert.deepEqual(gatewayStandCell(flags, { x: 141, y: 186 }, GATEWAY), { x: 141, y: 186 });
  // A walled-in cell: block the row's surroundings in a copy of the terrain.
  const walled = flags.slice();
  const block = (x, y) => { walled[y * 256 + x] |= 0x04; };
  for (let y = 177; y <= 186; y++) for (let x = 138; x <= 144; x++) if (!(x === 141 && y === 177)) block(x, y);
  assert.equal(gatewayStandCell(walled, { x: 141, y: 177 }, GATEWAY), null, 'no path to any cell in range');
  assert.equal(decideTalk(367, 0, 14, gatewayStandCell(walled, { x: 141, y: 177 }, GATEWAY) !== null), 'unreachable');
});

test('map 0: the barmaid Lumen behind her counter is talked to from the near side of it', () => {
  const lorencia = parseTerrainAttributes(new Uint8Array(readFileSync(path.resolve(__dirname, '../../src/bin/Data/World1/EncTerrain1.att'))));
  const lumen = { x: 123, y: 135 }, hero = { x: 135, y: 125 };
  for (let dy = -1; dy <= 1; dy++) for (let dx = -1; dx <= 1; dx++) {
    if (dx || dy) assert.deepEqual(findPath(lorencia, hero, { x: lumen.x + dx, y: lumen.y + dy }), [], 'no way next to her');
  }
  const stand = talkStandCell(lorencia, hero, lumen);
  assert.ok(stand, 'a place to talk from');
  assert.equal(decideTalk(255, lumen.x - stand.x, lumen.y - stand.y, true), 'talk');
  assert.ok(findPath(lorencia, hero, stand).length > 0);
});
