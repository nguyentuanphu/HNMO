// The Kanturu gateway dialog's texts and checks (KanturuEvent.cpp): the server's D1 00 answer, SeparateTextIntoLines, and the
// equipment checks before the entry. Run after npm run build.
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { kanturuDialog, kanturuEquipmentRefusal, separateTextIntoLines, parseKanturuInfo, parseKanturuEntryResult, entryResultText, K } =
  await import(pathToFileURL(path.resolve(__dirname, '../public/js/game/kanturuGateway.js')).href);

const info = (state, detail, canEnter, userCount, remainSeconds = 0) => ({ state, detail, canEnter, userCount, remainSeconds });
const texts = (dialog) => dialog.lines.map((line) => line.text).join(' ');

test('D1 00 and D1 01 are read as the client reads them', () => {
  const bytes = new Uint8Array([0xc1, 0x0c, 0xd1, 0x00, 4, 1, 1, 7, 0x10, 0x0e, 0, 0]);
  assert.deepEqual(parseKanturuInfo(bytes), { state: 4, detail: 1, canEnter: true, userCount: 7, remainSeconds: 3600 });
  assert.equal(parseKanturuInfo(new Uint8Array([0xc1, 0x05, 0xd1, 0x01, 0])), null);
  assert.equal(parseKanturuEntryResult(new Uint8Array([0xc1, 0x05, 0xd1, 0x01, 2])), 2);
  assert.equal(parseKanturuEntryResult(bytes), null);
});

test('SeparateTextIntoLines wraps at spaces within 51 columns, three lines at most', () => {
  assert.deepEqual(separateTextIntoLines('Battle with Maya is ongoing.', 3, 52), ['Battle with Maya is ongoing.']);
  const lines = separateTextIntoLines(K.DPlayersAreTryingToOpen.replace('%d', '5'), 3, 52);
  assert.equal(lines.length, 3);
  for (const line of lines) assert.ok(line.length <= 51, line);
  assert.equal(lines[0], '5 players are trying to open the path to the');
});

test('standby: the countdown, locked entry', () => {
  const dialog = kanturuDialog(info(1, 1, false, 0, 600));
  assert.equal(dialog.enterLocked, true);
  assert.equal(dialog.lines[0].kind, 'subject');
  assert.match(texts(dialog), /Boss Battle will start soon/);
  assert.match(texts(dialog), /restricted for 10 minutes/);
});

test('maya battle standby 1: "You may now enter" while fewer than 15 are in; open entry unlocks Enter', () => {
  const open = kanturuDialog(info(2, 1, true, 3));
  assert.equal(open.enterLocked, false);
  const state = open.lines.filter((line) => line.kind === 'state');
  assert.deepEqual(state.map((line) => line.text), ['You may now enter.']);
  assert.equal(open.lines.find((line) => line.kind === 'subject').groupStart, true);
  const full = kanturuDialog(info(2, 1, false, 15));
  assert.equal(full.enterLocked, true);
  assert.match(full.lines.filter((line) => line.kind === 'state')[0].text, /Moonstone Pendant' authentication has failed/);
});

test('maya battle running: the users in battle with the hands', () => {
  assert.match(texts(kanturuDialog(info(2, 4, false, 6))), /Battle with Maya is ongoing/);
  assert.match(texts(kanturuDialog(info(2, 4, false, 6))), /6 players are in battle with Maya's lefe hand/);
  assert.match(texts(kanturuDialog(info(2, 9, false, 6))), /right hand/);
  assert.match(texts(kanturuDialog(info(2, 14, false, 6))), /both hands/);
});

test('tower open: the hours left; nightmare battle; unknown state', () => {
  const tower = kanturuDialog(info(4, 1, true, 0, 7200 + 5));
  assert.equal(tower.enterLocked, false);
  assert.match(texts(tower), /may now proceed to the Refinery Tower/);
  assert.match(texts(tower), /closed in 2 hours/);
  assert.match(texts(kanturuDialog(info(4, 3, false, 0))), /can't warp to the Refinery Tower/);
  assert.match(texts(kanturuDialog(info(3, 3, false, 4))), /4 players are in battle with Nightmare/);
  assert.equal(texts(kanturuDialog(info(0, 0, false, 0))), 'Failed to enter.');
});

const item = (group, number, durability = 255) => ({ group, number, level: 0, durability });
const tags = (it) => (it.group === 13 && [10, 39].includes(it.number) ? ['transformationRing'] : it.group === 13 && [3, 37].includes(it.number) ? ['flying'] : []);
const kit = (...entries) => new Map(entries);
const WING = [7, item(12, 3)], DINORANT = [8, item(13, 3)], FENRIR = [8, item(13, 37)], UNIRIA = [8, item(13, 2)], PENDANT = [10, item(13, 38)];

test('entry checks, in the desktop order: Uniria, transformation ring, no flight, no Moonstone Pendant', () => {
  assert.equal(kanturuEquipmentRefusal(kit(UNIRIA, PENDANT, WING), tags), 5);
  assert.equal(kanturuEquipmentRefusal(kit(WING, PENDANT, [11, item(13, 10)]), tags), 6);
  assert.equal(kanturuEquipmentRefusal(kit(PENDANT), tags), 7);
  assert.equal(kanturuEquipmentRefusal(kit(WING), tags), 2);
  assert.equal(kanturuEquipmentRefusal(kit(WING, PENDANT), tags), null);
  assert.equal(kanturuEquipmentRefusal(kit(FENRIR, [11, item(13, 38)]), tags), null, 'a pendant in the other ring slot, a Fenrir flies');
  assert.equal(kanturuEquipmentRefusal(kit(DINORANT, PENDANT), tags), null);
  assert.equal(kanturuEquipmentRefusal(kit([7, item(12, 3, 0)], PENDANT), tags), 7, 'broken wings give nothing');
  assert.equal(kanturuEquipmentRefusal(kit(WING, [9, item(13, 38)]), tags), 2, 'a pendant in the amulet slot is not a ring');
});

test('the entry answers have their texts', () => {
  assert.equal(entryResultText(1), '15 players have already entered. You can no longer enter.');
  assert.equal(entryResultText(2), "'Moonstone Pendant' authentication has failed.");
  assert.equal(entryResultText(3), 'Failed to enter.');
  assert.equal(entryResultText(5), 'You cannot warp while riding on a unicorn');
});
