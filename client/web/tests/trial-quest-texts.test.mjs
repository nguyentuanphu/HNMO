// The trial quests aren't in the game's files: the web and the desktop client each bring their words, which must be the same.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

const read = (path) => readFileSync(new URL(path, import.meta.url), 'utf8');

test('the desktop client has the words of the trial quests of the web client, in the same order', () => {
  const web = [...read('../src/game/questData.ts').matchAll(/^ {4}'([^']+)', \/\/ \d/gm)].map((m) => m[1]).slice(0, 8);
  const desktop = [...read('../../src/source/GameLogic/Quests/TrialQuestTexts.h').matchAll(/^ {4}L"([^"]+)",\r?$/gm)].map((m) => m[1]);
  assert.equal(web.length, 8);
  assert.deepEqual(desktop, web);
});
