import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ITEM_GRID_SPECS,
  buildOccupancyMatrix,
  canMergeStacks,
  findFirstOpenSlot,
  validateItemPlacement,
} from '../src/ui/itemGridBoundsGuard.ts';

test('validates grid dimensions and item spans across inventory, vault, trade, and chaosBox', () => {
  assert.deepEqual(ITEM_GRID_SPECS.inventory, { cols: 8, rows: 8 });
  assert.deepEqual(ITEM_GRID_SPECS.vault, { cols: 8, rows: 15 });
  assert.deepEqual(ITEM_GRID_SPECS.trade, { cols: 8, rows: 4 });
  assert.deepEqual(ITEM_GRID_SPECS.chaosBox, { cols: 8, rows: 4 });

  // Valid corner placements for max 4x4 item.
  assert.equal(validateItemPlacement('inventory', [], { col: 4, row: 4, width: 4, height: 4 }).ok, true);
  assert.equal(validateItemPlacement('vault', [], { col: 4, row: 11, width: 4, height: 4 }).ok, true);
  assert.equal(validateItemPlacement('trade', [], { col: 4, row: 0, width: 4, height: 4 }).ok, true);
  assert.equal(validateItemPlacement('chaosBox', [], { col: 0, row: 0, width: 4, height: 4 }).ok, true);

  // Out-of-bounds and invalid dimensions/coordinates.
  const oobInv = validateItemPlacement('inventory', [], { col: 5, row: 4, width: 4, height: 4 });
  assert.equal(oobInv.ok, false);
  assert.equal(oobInv.reason, 'out-of-bounds');

  const oobTrade = validateItemPlacement('trade', [], { col: 0, row: 3, width: 1, height: 2 });
  assert.equal(oobTrade.ok, false);
  assert.equal(oobTrade.reason, 'out-of-bounds');

  const neg = validateItemPlacement('chaosBox', [], { col: -1, row: 0, width: 1, height: 1 });
  assert.equal(neg.ok, false);
  assert.equal(neg.reason, 'out-of-bounds');

  const tooBig = validateItemPlacement('vault', [], { col: 0, row: 0, width: 5, height: 1 });
  assert.equal(tooBig.ok, false);
  assert.equal(tooBig.reason, 'invalid-dimensions');

  const zeroSpan = validateItemPlacement('vault', [], { col: 0, row: 0, width: 0, height: 1 });
  assert.equal(zeroSpan.ok, false);
  assert.equal(zeroSpan.reason, 'invalid-dimensions');

  const floatCoord = validateItemPlacement('inventory', [], { col: 1.5, row: 0, width: 1, height: 1 });
  assert.equal(floatCoord.ok, false);
  assert.equal(floatCoord.reason, 'invalid-coordinates');
});

test('detects overlaps, ignores self during move, and reports multiple conflicts', () => {
  const items = [
    { id: 'sword-1', col: 1, row: 1, width: 2, height: 3 },
    { id: 'helm-1', col: 3, row: 2, width: 2, height: 2 },
  ];

  // Overlap with one non-stackable item.
  const hitOne = validateItemPlacement('inventory', items, { col: 2, row: 2, width: 1, height: 1 });
  assert.equal(hitOne.ok, false);
  assert.equal(hitOne.reason, 'overlap');
  assert.deepEqual(hitOne.conflictItemIds, ['sword-1']);

  // Overlap spanning both items.
  const hitTwo = validateItemPlacement('inventory', items, { col: 2, row: 2, width: 2, height: 2 });
  assert.equal(hitTwo.ok, false);
  assert.equal(hitTwo.reason, 'overlap');
  assert.deepEqual(hitTwo.conflictItemIds, ['sword-1', 'helm-1']);

  // Moving sword-1 onto a region overlapping only its own previous cells is allowed.
  const selfMove = validateItemPlacement('inventory', items, {
    id: 'sword-1',
    col: 1,
    row: 2,
    width: 2,
    height: 3,
  });
  assert.equal(selfMove.ok, true);
});

test('evaluates stack-merge eligibility with partial remainder and full-stack rejection', () => {
  const potionTarget = {
    id: 'pot-1',
    col: 0,
    row: 0,
    width: 1,
    height: 1,
    itemCode: 'HP_POTION_LARGE',
    stackable: true,
    quantity: 7,
    maxStack: 10,
  };

  const candMerge = {
    id: 'pot-2',
    col: 0,
    row: 0,
    width: 1,
    height: 1,
    itemCode: 'HP_POTION_LARGE',
    stackable: true,
    quantity: 5,
    maxStack: 10,
  };

  assert.equal(canMergeStacks(candMerge, potionTarget), true);
  const merged = validateItemPlacement('inventory', [potionTarget], candMerge);
  assert.equal(merged.ok, true);
  assert.equal(merged.mergeTargetId, 'pot-1');
  assert.equal(merged.mergeQuantity, 3);
  assert.equal(merged.remainingQuantity, 2);

  // Full stack cannot merge further.
  const fullTarget = { ...potionTarget, quantity: 10 };
  const blockedFull = validateItemPlacement('inventory', [fullTarget], candMerge);
  assert.equal(blockedFull.ok, false);
  assert.equal(blockedFull.reason, 'overlap');

  // Different item code cannot merge.
  const diffCode = validateItemPlacement('inventory', [potionTarget], {
    ...candMerge,
    itemCode: 'MP_POTION_LARGE',
  });
  assert.equal(diffCode.ok, false);
  assert.equal(diffCode.reason, 'overlap');
});

test('buildOccupancyMatrix and findFirstOpenSlot return deterministic results', () => {
  const items = [
    { id: 'a', col: 0, row: 0, width: 4, height: 2 },
    { id: 'b', col: 4, row: 0, width: 4, height: 2 },
  ];

  const matrix = buildOccupancyMatrix('chaosBox', items);
  assert.equal(matrix.length, 4);
  assert.equal(matrix[0].length, 8);
  assert.equal(matrix[0][0], 'a');
  assert.equal(matrix[1][3], 'a');
  assert.equal(matrix[0][4], 'b');
  assert.equal(matrix[2][0], null);

  assert.deepEqual(findFirstOpenSlot('chaosBox', items, 2, 2), { col: 0, row: 2 });
  assert.equal(findFirstOpenSlot('chaosBox', items, 2, 3), null);
  assert.equal(findFirstOpenSlot('chaosBox', items, 5, 1), null);
});
