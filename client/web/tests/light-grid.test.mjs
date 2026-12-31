import assert from 'node:assert/strict';
import test from 'node:test';
import {
  buildLightGrid,
  getCellLightSlots,
  LIGHT_GRID_CELL_COUNT,
  LIGHT_GRID_CELL_WORLD_UNITS,
  LIGHT_GRID_DIM,
  LIGHT_TABLE_HEIGHT,
  LIGHT_TABLE_WIDTH,
  MAX_DYNAMIC_LIGHTS_PER_FRAME,
  MAX_LIGHTS_PER_CELL,
} from '../src/render/lightGrid.ts';

test('lightGrid preserves contract dimensions and RGBA32F 512x2 shadow flag layout', () => {
  const result = buildLightGrid([
    { x: 100, y: 50, z: 100, radius: 150, r: 1, g: 0.5, b: 0.25, intensity: 2, castsCharacterShadows: true },
    { x: 120, y: 50, z: 120, radius: 150, r: 0.2, g: 0.4, b: 0.8, intensity: 1, castsCharacterShadows: false },
  ]);

  assert.equal(LIGHT_GRID_DIM, 128);
  assert.equal(MAX_LIGHTS_PER_CELL, 8);
  assert.equal(result.cellGrid.length, LIGHT_GRID_CELL_COUNT * 8);
  assert.equal(result.mobileCellGrid.length, 256 * 128 * 4);
  assert.equal(result.lightTable.length, LIGHT_TABLE_WIDTH * LIGHT_TABLE_HEIGHT * 4);
  assert.equal(result.header.activeLightCount, 2);

  // Slot 0 reserved / zeroed
  assert.equal(result.lightTable[0], 0);
  assert.equal(result.lightTable[3], 0);

  // Slot 1 position + radius + premultiplied color + shadow flag
  const row1 = LIGHT_TABLE_WIDTH * 4;
  assert.equal(result.lightTable[4], 100);
  assert.equal(result.lightTable[7], 150);
  assert.equal(result.lightTable[row1 + 4], 2);
  assert.equal(result.lightTable[row1 + 5], 1);
  assert.equal(result.lightTable[row1 + 6], 0.5);
  assert.equal(result.lightTable[row1 + 7], 1);

  // Slot 2 shadow flag = 0
  assert.equal(result.lightTable[row1 + 8 + 3], 0);
});

test('lightGrid caps active lights at 511 and keeps 0 reserved for empty', () => {
  const many = Array.from({ length: 600 }, (_, i) => ({
    x: 1000,
    y: 0,
    z: 1000,
    radius: 250,
    r: 1,
    g: 1,
    b: 1,
    intensity: 1 + (i % 3),
  }));
  const result = buildLightGrid(many);
  assert.equal(result.header.activeLightCount, MAX_DYNAMIC_LIGHTS_PER_FRAME);
});

test('lightGrid keeps strictly the 8 closest lights per cell in ascending distance order', () => {
  const cx = 10;
  const cz = 10;
  const centerX = cx * LIGHT_GRID_CELL_WORLD_UNITS + LIGHT_GRID_CELL_WORLD_UNITS * 0.5;
  const centerZ = cz * LIGHT_GRID_CELL_WORLD_UNITS + LIGHT_GRID_CELL_WORLD_UNITS * 0.5;

  // Insert 12 lights at distances 120..10 (slot 12 is closest at 10 units, slot 5 is 8th closest at 80).
  const lights = Array.from({ length: 12 }, (_, idx) => ({
    x: centerX + (12 - idx) * 10,
    y: 0,
    z: centerZ,
    radius: 200,
    r: 1,
    g: 0.8,
    b: 0.6,
  }));

  const result = buildLightGrid(lights);
  const slots = getCellLightSlots(result.cellGrid, cx, cz);
  assert.deepEqual(slots, [12, 11, 10, 9, 8, 7, 6, 5]);
});

test('lightGrid excludes lights whose radius misses the cell', () => {
  const result = buildLightGrid([
    { x: 100, y: 0, z: 100, radius: 50, r: 1, g: 1, b: 1 },
  ]);
  assert.deepEqual(getCellLightSlots(result.cellGrid, 0, 0), [1, 0, 0, 0, 0, 0, 0, 0]);
  assert.deepEqual(getCellLightSlots(result.cellGrid, 20, 20), [0, 0, 0, 0, 0, 0, 0, 0]);
});
