// Deterministic item-grid occupancy and drag-drop placement guard for
// Inventory (8x8), Vault (8x15), Trade (8x4), and ChaosBox (8x4) (zero deps, strict TS).

export type ItemGridKind = 'inventory' | 'vault' | 'trade' | 'chaosBox';

export interface ItemGridSpec {
  readonly cols: number;
  readonly rows: number;
}

export const ITEM_GRID_SPECS: Readonly<Record<ItemGridKind, ItemGridSpec>> = Object.freeze({
  inventory: { cols: 8, rows: 8 },
  vault: { cols: 8, rows: 15 },
  trade: { cols: 8, rows: 4 },
  chaosBox: { cols: 8, rows: 4 },
});

export const MIN_ITEM_SPAN = 1;
export const MAX_ITEM_SPAN = 4;

export interface GridItemFootprint {
  id: string;
  col: number;
  row: number;
  width: number;
  height: number;
  itemCode?: string;
  stackable?: boolean;
  quantity?: number;
  maxStack?: number;
}

export interface PlacementCandidate {
  id?: string;
  col: number;
  row: number;
  width: number;
  height: number;
  itemCode?: string;
  stackable?: boolean;
  quantity?: number;
  maxStack?: number;
}

export type PlacementRejectionReason =
  | 'invalid-dimensions'
  | 'invalid-coordinates'
  | 'out-of-bounds'
  | 'overlap';

export interface PlacementResult {
  ok: boolean;
  reason?: PlacementRejectionReason;
  conflictItemIds: string[];
  mergeTargetId?: string;
  mergeQuantity?: number;
  remainingQuantity?: number;
}

function isInteger(value: number): boolean {
  return Number.isInteger(value) && Number.isFinite(value);
}

export function isValidItemSpan(width: number, height: number): boolean {
  return (
    isInteger(width) &&
    isInteger(height) &&
    width >= MIN_ITEM_SPAN &&
    width <= MAX_ITEM_SPAN &&
    height >= MIN_ITEM_SPAN &&
    height <= MAX_ITEM_SPAN
  );
}

export function isWithinGridBounds(
  spec: ItemGridSpec,
  col: number,
  row: number,
  width: number,
  height: number,
): boolean {
  if (!isInteger(col) || !isInteger(row) || !isValidItemSpan(width, height)) {
    return false;
  }
  return col >= 0 && row >= 0 && col + width <= spec.cols && row + height <= spec.rows;
}

export function rectanglesOverlap(
  aCol: number,
  aRow: number,
  aWidth: number,
  aHeight: number,
  bCol: number,
  bRow: number,
  bWidth: number,
  bHeight: number,
): boolean {
  return (
    aCol < bCol + bWidth &&
    aCol + aWidth > bCol &&
    aRow < bRow + bHeight &&
    aRow + aHeight > bRow
  );
}

export function canMergeStacks(
  candidate: PlacementCandidate,
  target: GridItemFootprint,
): boolean {
  if (!candidate.stackable || !target.stackable) {
    return false;
  }
  if (!candidate.itemCode || candidate.itemCode !== target.itemCode) {
    return false;
  }
  const candQty = candidate.quantity ?? 1;
  const targetQty = target.quantity ?? 1;
  const maxStack = target.maxStack ?? candidate.maxStack ?? 1;
  if (!isInteger(candQty) || !isInteger(targetQty) || !isInteger(maxStack)) {
    return false;
  }
  if (candQty <= 0 || targetQty <= 0 || maxStack <= 1) {
    return false;
  }
  return targetQty < maxStack;
}

export function validateItemPlacement(
  kind: ItemGridKind,
  existing: readonly GridItemFootprint[],
  candidate: PlacementCandidate,
): PlacementResult {
  const spec = ITEM_GRID_SPECS[kind];

  if (!isValidItemSpan(candidate.width, candidate.height)) {
    return { ok: false, reason: 'invalid-dimensions', conflictItemIds: [] };
  }
  if (!isInteger(candidate.col) || !isInteger(candidate.row)) {
    return { ok: false, reason: 'invalid-coordinates', conflictItemIds: [] };
  }
  if (!isWithinGridBounds(spec, candidate.col, candidate.row, candidate.width, candidate.height)) {
    return { ok: false, reason: 'out-of-bounds', conflictItemIds: [] };
  }

  const conflicts: GridItemFootprint[] = [];
  for (const item of existing) {
    if (candidate.id !== undefined && item.id === candidate.id) {
      continue;
    }
    if (
      rectanglesOverlap(
        candidate.col,
        candidate.row,
        candidate.width,
        candidate.height,
        item.col,
        item.row,
        item.width,
        item.height,
      )
    ) {
      conflicts.push(item);
    }
  }

  if (conflicts.length === 0) {
    return { ok: true, conflictItemIds: [] };
  }

  if (conflicts.length === 1 && canMergeStacks(candidate, conflicts[0])) {
    const target = conflicts[0];
    const candQty = candidate.quantity ?? 1;
    const targetQty = target.quantity ?? 1;
    const maxStack = target.maxStack ?? candidate.maxStack ?? 1;
    const space = Math.max(0, maxStack - targetQty);
    const mergeQuantity = Math.min(candQty, space);
    return {
      ok: true,
      conflictItemIds: [],
      mergeTargetId: target.id,
      mergeQuantity,
      remainingQuantity: candQty - mergeQuantity,
    };
  }

  return {
    ok: false,
    reason: 'overlap',
    conflictItemIds: conflicts.map((item) => item.id),
  };
}

export function buildOccupancyMatrix(
  kind: ItemGridKind,
  items: readonly GridItemFootprint[],
): (string | null)[][] {
  const spec = ITEM_GRID_SPECS[kind];
  const grid: (string | null)[][] = Array.from({ length: spec.rows }, () =>
    Array.from({ length: spec.cols }, () => null),
  );

  for (const item of items) {
    if (!isWithinGridBounds(spec, item.col, item.row, item.width, item.height)) {
      continue;
    }
    for (let r = item.row; r < item.row + item.height; r++) {
      for (let c = item.col; c < item.col + item.width; c++) {
        grid[r][c] = item.id;
      }
    }
  }
  return grid;
}

export function findFirstOpenSlot(
  kind: ItemGridKind,
  existing: readonly GridItemFootprint[],
  width: number,
  height: number,
): { col: number; row: number } | null {
  if (!isValidItemSpan(width, height)) {
    return null;
  }
  const spec = ITEM_GRID_SPECS[kind];
  for (let row = 0; row <= spec.rows - height; row++) {
    for (let col = 0; col <= spec.cols - width; col++) {
      const res = validateItemPlacement(kind, existing, { col, row, width, height });
      if (res.ok) {
        return { col, row };
      }
    }
  }
  return null;
}
