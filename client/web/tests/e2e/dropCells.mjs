/**
 * The tiles on which a test may drop an item, in the order to try them: the eight around the hero, then its own, which
 * is always walkable. The server refuses a drop on a blocked tile, so one fixed neighbour isn't enough beside a wall.
 */
export function dropCells(hero) {
  const offsets = [[1, 0], [0, 1], [-1, 0], [0, -1], [1, 1], [-1, 1], [-1, -1], [1, -1], [0, 0]];
  return offsets
    .map(([dx, dy]) => ({ x: hero.x + dx, y: hero.y + dy }))
    .filter(({ x, y }) => x >= 0 && y >= 0 && x <= 255 && y <= 255);
}
