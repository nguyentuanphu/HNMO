// Nearest-drop selection and Space-key pickup guards (modelled on CHotKey::AutoGetItem in HotKey.cpp).

export interface DropCandidate {
  id: number;
  cell: { x: number; y: number };
  zen: number;
}

export interface NearestDropOptions {
  maxCells?: number;
  filter?: string;
}

export function selectNearestDrop<T extends DropCandidate>(
  drops: Iterable<T>,
  heroCell: { x: number; y: number },
  options: NearestDropOptions = {},
): T | null {
  const maxCells = options.maxCells ?? 5;
  const filter = options.filter ?? 'all';
  const candidates: { drop: T; dist: number }[] = [];

  for (const drop of drops) {
    const dx = drop.cell.x - heroCell.x;
    const dy = drop.cell.y - heroCell.y;
    if (Math.max(Math.abs(dx), Math.abs(dy)) > maxCells) continue;
    candidates.push({ drop, dist: Math.hypot(dx, dy) });
  }

  if (candidates.length === 0) return null;
  candidates.sort((a, b) => a.dist - b.dist || a.drop.id - b.drop.id);

  if (filter === 'zen') {
    return candidates.find((c) => c.drop.zen > 0)?.drop ?? candidates[0].drop;
  }
  return candidates[0].drop;
}

export interface SpacePickupGuardState {
  code?: string;
  key?: string;
  repeat?: boolean;
  ctrlKey?: boolean;
  altKey?: boolean;
  metaKey?: boolean;
  typing: boolean;
  composing: boolean;
  confirmOpen: boolean;
  pickingUp: boolean;
}

export function shouldTriggerSpacePickup(state: SpacePickupGuardState): boolean {
  if (state.code !== 'Space' && state.key !== ' ') return false;
  if (state.repeat) return false;
  if (state.ctrlKey || state.altKey || state.metaKey) return false;
  if (state.composing || state.typing) return false;
  if (state.confirmOpen) return false;
  if (state.pickingUp) return false;
  return true;
}
