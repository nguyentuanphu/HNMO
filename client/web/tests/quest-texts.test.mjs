import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { check, collect, load, questsOf } from '../tools/lang/quest-texts.mjs';

const texts = new Map([['Defeat 1,000 Spiders;and press (C).', new Set(['18/1 npc'])], ['Yes.', new Set(['18/1 answer 1'])]]);
const good = { 'Defeat 1,000 Spiders;and press (C).': 'Hạ 1.000 Spider;rồi bấm (C).', 'Yes.': 'Vâng.' };

test('a whole translation of the quest texts has no fault', () => assert.deepEqual(check(texts, good), []));

for (const [name, change, fault] of [
  ['a missing text', { 'Yes.': undefined }, /18\/1 answer 1: missing/],
  ['an empty text', { 'Yes.': ' ' }, /missing/],
  ['a lost line mark', { 'Defeat 1,000 Spiders;and press (C).': 'Hạ 1.000 Spider rồi bấm (C).' }, /line marks/],
  ['another number', { 'Defeat 1,000 Spiders;and press (C).': 'Hạ 100 Spider;rồi bấm (C).' }, /numbers/],
  ['another key', { 'Defeat 1,000 Spiders;and press (C).': 'Hạ 1.000 Spider;rồi bấm (V).' }, /keys/],
  ['an empty line', { 'Defeat 1,000 Spiders;and press (C).': 'Hạ 1.000 Spider rồi bấm (C).;' }, /an empty line/],
  ['a text which no quest shows', { 'No.': 'Không.' }, /no quest shows: No\./],
]) {
  test(`${name} is found`, () => {
    const faults = check(texts, { ...good, ...change });
    assert.equal(faults.length, 1, faults.join('\n'));
    assert.match(faults[0], fault);
  });
}

test('the quests are read from both ways in which the server writes them', () => {
  assert.deepEqual(questsOf(`
    private const short Episode1Group = 1;
    this.CreateQuest(LocalizedString.FromResource(() => QuestNames.SpiderHunt), 18, 0, 1, 2, 1, 14, 257)
    if (EnsureQuest(context, gameConfiguration, questGiver, LocalizedString.FromResource(() => QuestNames.FirstHunt), Episode1Group, 22, 23, 21, 1, 80, x) is { } hunt)`),
  [{ name: 'SpiderHunt', group: 18, steps: [1, 2] }, { name: 'FirstHunt', group: 1, steps: [22, 23, 21] }]);
});

test('a step without a script is named', () => {
  assert.deepEqual(collect([{ name: 'X', group: 1, steps: [5] }], new Map(), new Map()), ['1/5 X']);
});

test('every quest of the server has its script and texts', () => {
  const { quests, texts: all, without } = load();
  assert.ok(quests.length > 400, `${quests.length} quests`);
  assert.deepEqual(without, []);
  assert.equal(all.size, 617);
});

const file = JSON.parse(readFileSync(new URL('../../src/bin/Data/Local/QuestWords_vi.json', import.meta.url), 'utf8'));

test('the file of the web and the desktop has every quest text, with its line marks and numbers', () => {
  assert.deepEqual(check(load().texts, file), []);
});

test('the desktop finds each text by the exact English, so the keys are the words of the game', () => {
  const { texts: all } = load();
  assert.deepEqual(Object.keys(file).filter((english) => !all.has(english)), []);
});
