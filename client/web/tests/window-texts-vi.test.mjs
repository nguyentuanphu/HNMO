// The windows' English texts which had no Vietnamese one. Window texts are translated where they appear, by the whole
// text, so a text missing in vi.json stays English.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import { LEGACY_DIALOGS } from '../public/js/game/legacyQuestDialog.generated.js';

const { texts } = JSON.parse(fs.readFileSync(new URL('../public/data/lang/vi.json', import.meta.url), 'utf8'));
const source = (file) => fs.readFileSync(new URL(`../src/${file}`, import.meta.url), 'utf8');
const missing = (list) => [...new Set(list)].filter((text) => /[A-Za-z]{2}/.test(text) && !(text.trim() in texts));

test('every dialog and answer of the class change quests is there in Vietnamese', () => {
  assert.deepEqual(missing(Object.values(LEGACY_DIALOGS).flatMap((dialog) => [dialog.text, ...dialog.answers.slice(0, dialog.numAnswer).map((answer) => answer.text)])), []);
});

test('every label of the pet window is there in Vietnamese', () => {
  const labels = [...source('ui/petInfoWindow.ts').matchAll(/^\s+(?:window_title|exit_tooltip|\w+_label|\w+_no_pet_text): '([^']+)'/gm)].map((match) => match[1]);
  assert.ok(labels.length >= 9, `${labels.length} labels`);
  assert.deepEqual(missing(labels), []);
});

test('every title of the touch buttons is there in Vietnamese', () => {
  const titles = [...source('ui/touchControls.ts').matchAll(/title: '([^']+)'/g)].map((match) => match[1]);
  assert.ok(titles.length > 20, `${titles.length} titles`);
  assert.deepEqual(missing(titles).filter((title) => title !== 'VIP'), []);
});

test('the questions and menus of the extra NPCs are there in Vietnamese, line by line', () => {
  const lines = [...source('ui/npcWindows.ts').matchAll(/(?:confirm|message|choose)\('([^']+)'|label: '([^']+)'|lines: \['([^']+)'\]/g)]
    .flatMap((match) => (match[1] ?? match[2] ?? match[3]).split('\\n'));
  // Lahap's window has both languages in its own file (game/jewelMixer.ts), so it isn't counted here.
  assert.ok(lines.length > 10, `${lines.length} lines`);
  assert.deepEqual(missing(lines), []);
});
