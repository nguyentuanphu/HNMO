import assert from 'node:assert/strict';
import test from 'node:test';
import { reorderBySequence } from '../../../server/src/Web/AdminPanel/wwwroot/js/cash-shop-catalog.js';

test('reorderBySequence moves an item to the target slot cleanly', () => {
  const initial = [
    { id: 'a', seq: 10 },
    { id: 'b', seq: 20 },
    { id: 'c', seq: 30 },
  ];

  const movedForward = reorderBySequence(initial, 'a', 'c', (item) => item.id);
  assert.deepEqual(movedForward.map((item) => item.id), ['b', 'c', 'a']);
  assert.deepEqual(initial.map((item) => item.id), ['a', 'b', 'c']);

  const movedBack = reorderBySequence(movedForward, 'a', 'b', (item) => item.id);
  assert.deepEqual(movedBack.map((item) => item.id), ['a', 'b', 'c']);
});

test('reorderBySequence leaves order unchanged for invalid or identical keys', () => {
  const initial = [{ id: 'a' }, { id: 'b' }];
  assert.deepEqual(reorderBySequence(initial, 'a', 'a', (item) => item.id), initial);
  assert.deepEqual(reorderBySequence(initial, 'missing', 'b', (item) => item.id), initial);
});
