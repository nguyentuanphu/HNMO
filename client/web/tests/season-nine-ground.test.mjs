// The server's ground of the maps is the ground of the client of its season, cell by cell, read with the client's own
// reader.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
const { parseTerrainAttributes, TERRAIN_SIZE } = await import(pathToFileURL(path.join(root, 'client/web/public/js/formats.js')).href);

const SERVER_HEADER_BYTES = 3;
const SAFEZONE = 1;
// Marks of the client which don't close a cell: a standing character, an action and a height. The server reads every
// mark except the safe zone as closed, so its files don't have them.
const CLIENT_ONLY_MARKS = 0x02 | 0x20 | 0x40;

const cell = (x, y) => y * TERRAIN_SIZE + x;

function readServer(fileName) {
  const bytes = readFileSync(path.join(root, 'server/src/Persistence/Initialization/Resources', fileName));
  assert.equal(bytes.length, SERVER_HEADER_BYTES + TERRAIN_SIZE * TERRAIN_SIZE);
  return bytes.subarray(SERVER_HEADER_BYTES);
}

function readClient(folder, data) {
  return parseTerrainAttributes(readFileSync(path.join(root, `client/src/bin/${data}/World${folder}/EncTerrain${folder}.att`)));
}

// The client's low byte is the ground (the high byte marks areas).
const groundOf = (flags) => flags & 0xff & ~CLIENT_ONLY_MARKS;

function compare(fileName, folder, isException = () => false, data = 'Data_S9') {
  const server = readServer(fileName);
  const client = readClient(folder, data);
  const wrong = [];
  let exceptions = 0;
  for (let y = 0; y < TERRAIN_SIZE; y++) {
    for (let x = 0; x < TERRAIN_SIZE; x++) {
      const [actual, expected] = [server[cell(x, y)], groundOf(client[cell(x, y)])];
      if (actual === expected) continue;
      if (isException(x, y, actual)) exceptions++;
      else wrong.push(`${x}/${y}: server ${actual}, client ${expected}`);
    }
  }
  assert.deepEqual(wrong.slice(0, 20), [], `${wrong.length} cells of ${fileName}`);
  return exceptions;
}

test('Blood Castle has the ground of the Season 9 client', () => {
  assert.equal(compare('S9_Terrain12.att', 12), 0);
});

test('Chaos Castle has the ground of the Season 9 client; scattered cells at the edge of the map stay closed', () => {
  const isClosedEdge = (x, y, server) => server === 8 && (x > 60 || y > 120);
  assert.equal(compare('S9_Terrain19.att', 19, isClosedEdge), 174);
});

test('Loren Market has the ground of the Season 9 client; the cells of the two bulletin boards stay open', () => {
  const boards = [[108, 134], [138, 143]];
  const isBoard = (x, y, server) => server === SAFEZONE && boards.some(([bx, by]) => bx === x && by === y);
  assert.equal(compare('S9_Terrain80.att', 80, isBoard), boards.length);
});

test('Uruk Mountain has the ground of the Season 9 client, also in its last two rows', () => {
  assert.equal(compare('Terrain101.att', 101), 0);
});

// The maps which both seasons have: file names with the number of the client's folder. Valley of Loren (30), Crywolf (34)
// and the Kanturu event (39) open and close by files of their own. Icarus (10) has the same ground in both.
const SEASON_NINE_FILES = [1, 2, 3, 4, 5, 7, 8, 9, 25, 32, 34, 38, 39, 41, 42, 43, 52, 57, 58, 59, 64];
const SHARED_FILES = [11, 92, 96, 99, 103];
const SEASON_SIX_FILES = [1, 3, 5, 8, 9, 11, 25, 32, 39, 41, 42, 43, 52, 59];

for (const folder of SEASON_NINE_FILES) {
  test(`Map ${folder - 1} has the ground of the Season 9 client`, () => assert.equal(compare(`S9_Terrain${folder}.att`, folder), 0));
}

for (const folder of SHARED_FILES) {
  test(`Map ${folder - 1}, with one file for the seasons which have it, has the ground of the Season 9 client`, () => assert.equal(compare(`Terrain${folder}.att`, folder), 0));
}

for (const folder of SEASON_SIX_FILES) {
  test(`Map ${folder - 1} has the ground of the Season 6.3 client`, () => assert.equal(compare(`Terrain${folder}.att`, folder, undefined, 'Data'), 0));
}
