// Who may be talked to from where: normal NPCs within 3 cells, the Kanturu gateway machine (367) within 5.5 cells,
// and talking anyway when no cell next to it can be reached (the desktop's click on it). Run after npm run build.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { decideTalk, KANTURU_GATEWAY_NPC } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/talkReach.js')).href);

test('normal NPCs: talk within 3 cells, otherwise walk (also when no cell is free)', () => {
  assert.equal(decideTalk(240, 3, true), 'talk');
  assert.equal(decideTalk(240, 4, true), 'walk');
  assert.equal(decideTalk(240, 5, false), 'walk');
});

test('gateway machine: talk within 5.5 cells', () => {
  assert.equal(KANTURU_GATEWAY_NPC, 367);
  assert.equal(decideTalk(367, 5.5, false), 'talk');
  assert.equal(decideTalk(367, 5, false), 'talk');
  assert.equal(decideTalk(367, 3.2, true), 'talk');
});

test('gateway machine: farther walks when a cell next to it exists, talks anyway when none does', () => {
  assert.equal(decideTalk(367, 8, true), 'walk');
  assert.equal(decideTalk(367, 8, false), 'talk-anyway');
});
