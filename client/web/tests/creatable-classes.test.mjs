// The classes a new character can have: exactly the ones the server unlocked (its flags in the character list).
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

const read = (path) => readFileSync(new URL(path, import.meta.url), 'utf8');

test('a class with a condition can only be chosen with its flag', () => {
  const source = read('../src/net/session.ts');
  const body = /export function creatableClasses\(unlockFlags: number, season\?: string\): boolean\[\] \{([\s\S]*?)\n\}/.exec(source)?.[1];
  assert.ok(body);
  const creatable = new Function('unlockFlags', 'season', body);
  assert.deepEqual(creatable(0), [true, true, true, false, false, false, false]);
  assert.deepEqual(creatable(1), [true, true, true, false, false, true, false]);
  assert.deepEqual(creatable(8), [true, true, true, false, false, false, true]);
  assert.deepEqual(creatable(15), Array(7).fill(true));
  assert.deepEqual(creatable(15, 'classic'), [true, true, true, true, false, false, false]);
});

test('the items which are too simple for a refining stone are the ones of the server', () => {
  const server = [...read('../../../server/src/GameLogic/PlayerActions/Craftings/RefineStoneCrafting.cs').matchAll(/^\s+\((\d+), (\d+)\),/gm)]
    .map((m) => Number(m[1]) * 512 + Number(m[2])).sort((a, b) => a - b);
  const source = read('../src/game/mixRecipes.ts');
  const list = /const LOW_ITEMS = new Set<number>\(\[([\s\S]*?)\]\);/.exec(source)[1].replace(/\/\/.*$/gm, '');
  const items = new Function('MAX_ITEM_INDEX', 'STAFF', 'SHIELD', `return [${list}]`)(512, 5 * 512, 6 * 512);
  const sets = new Function(`return [${/const LOW_ARMOUR_SETS = \[([^\]]*)\]/.exec(source)[1]}]`)();
  const web = [...items, ...[7, 8, 9, 10, 11].flatMap((group) => sets.map((number) => group * 512 + number))].sort((a, b) => a - b);
  assert.ok(server.length > 80);
  assert.deepEqual(web, server);
});
