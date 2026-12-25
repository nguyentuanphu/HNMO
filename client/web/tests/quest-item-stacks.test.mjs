import test from 'node:test';
import assert from 'node:assert/strict';
import { QuestLog } from '../public/js/game/quests.js';

const JEWEL = 14 * 512 + 13;
const logOf = (...items) => new QuestLog({}, {}, { bagItems: () => items.map(([group, number, durability, level = 0]) => ({ group, number, durability, level })) }, {});

test('a quest counts the pieces of stacks', () => {
  assert.equal(logOf([14, 13, 5]).findQuestItems(JEWEL, 3), 0, 'more than needed');
  assert.equal(logOf([14, 13, 3]).findQuestItems(JEWEL, 3), 0, 'exactly enough');
  assert.equal(logOf([14, 13, 1], [14, 13, 2]).findQuestItems(JEWEL, 3), 0, 'several stacks');
  assert.equal(logOf([14, 13, 1], [14, 13, 1]).findQuestItems(JEWEL, 3), 1, 'one is missing');
  assert.equal(logOf([14, 13, 9, 1]).findQuestItems(JEWEL, 3, 0), 3, 'another level');
});

test('the durability of a weapon is no stack, and an item without durability is one piece', () => {
  assert.equal(logOf([0, 1, 40]).findQuestItems(1, 2), 1);
  assert.equal(logOf([14, 13, 0]).findQuestItems(JEWEL, 1), 0);
});
