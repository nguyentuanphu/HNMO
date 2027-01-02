import test from 'node:test';
import assert from 'node:assert/strict';

import {
  QUICK_COMMAND_MAX_TILES,
  buildQuickCommandRows,
  quickCommandTileDistance,
} from '../public/js/ui/quickCommandWindow.js';

test('quick_command matches desktop 5 base rows and optional Inspect Gear row', () => {
  const base = buildQuickCommandRows(false).map((r) => r.label);
  assert.deepEqual(base, ['Trade', 'Buy', 'Party', 'Follow', 'Duel']);

  const withInspect = buildQuickCommandRows(true).map((r) => r.label);
  assert.equal(withInspect.length, 6);
  assert.deepEqual(withInspect.slice(0, 5), ['Trade', 'Buy', 'Party', 'Follow', 'Duel']);
  assert.equal(withInspect[5], 'Inspect Gear');
});

test('quick_command distance limit matches desktop 300.f world units (3 tiles)', () => {
  assert.equal(QUICK_COMMAND_MAX_TILES, 3);
  assert.equal(quickCommandTileDistance({ x: 100, y: 100 }, { x: 102, y: 100 }), 2);
  assert.ok(quickCommandTileDistance({ x: 100, y: 100 }, { x: 103, y: 100 }) >= QUICK_COMMAND_MAX_TILES);
});
