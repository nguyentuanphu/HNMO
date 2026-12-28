import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { selectNearestDrop, shouldTriggerSpacePickup } from '../public/js/game/nearestDrop.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

test('selectNearestDrop sorts drops by Euclidean distance within reach', () => {
  const hero = { x: 100, y: 100 };
  const drops = [
    { id: 1, cell: { x: 104, y: 104 }, zen: 0 },
    { id: 2, cell: { x: 102, y: 100 }, zen: 0 },
    { id: 3, cell: { x: 100, y: 101 }, zen: 0 },
    { id: 4, cell: { x: 110, y: 110 }, zen: 0 }, // out of reach (> 5)
  ];

  const chosen = selectNearestDrop(drops, hero, { maxCells: 5, filter: 'all' });
  assert.equal(chosen?.id, 3);
});

test('selectNearestDrop prefers nearest zen drop when filter is zen and falls back to nearest drop', () => {
  const hero = { x: 50, y: 50 };
  const drops = [
    { id: 10, cell: { x: 50, y: 51 }, zen: 0 },
    { id: 11, cell: { x: 53, y: 50 }, zen: 500 },
    { id: 12, cell: { x: 51, y: 51 }, zen: 100 },
  ];

  assert.equal(selectNearestDrop(drops, hero, { maxCells: 5, filter: 'zen' })?.id, 12);
  assert.equal(selectNearestDrop([{ id: 10, cell: { x: 50, y: 51 }, zen: 0 }], hero, { maxCells: 5, filter: 'zen' })?.id, 10);
  assert.equal(selectNearestDrop([], hero, { maxCells: 5, filter: 'all' }), null);
});

test('shouldTriggerSpacePickup blocks typing, composing, confirm dialog, repeat, modifiers, and in-flight pickup', () => {
  const base = {
    code: 'Space',
    key: ' ',
    repeat: false,
    ctrlKey: false,
    altKey: false,
    metaKey: false,
    typing: false,
    composing: false,
    confirmOpen: false,
    pickingUp: false,
  };

  assert.equal(shouldTriggerSpacePickup(base), true);
  assert.equal(shouldTriggerSpacePickup({ ...base, code: 'KeyA', key: 'a' }), false);
  assert.equal(shouldTriggerSpacePickup({ ...base, repeat: true }), false);
  assert.equal(shouldTriggerSpacePickup({ ...base, typing: true }), false);
  assert.equal(shouldTriggerSpacePickup({ ...base, composing: true }), false);
  assert.equal(shouldTriggerSpacePickup({ ...base, confirmOpen: true }), false);
  assert.equal(shouldTriggerSpacePickup({ ...base, pickingUp: true }), false);
  assert.equal(shouldTriggerSpacePickup({ ...base, ctrlKey: true }), false);
  assert.equal(shouldTriggerSpacePickup({ ...base, altKey: true }), false);
  assert.equal(shouldTriggerSpacePickup({ ...base, metaKey: true }), false);
});

test('main.ts wires Space pickup and mobileHud.pickNearest through selectNearestDrop and confirmOpen', () => {
  const mainSrc = fs.readFileSync(path.join(webRoot, 'src/main.ts'), 'utf8');
  assert.match(mainSrc, /selectNearestDrop/);
  assert.match(mainSrc, /shouldTriggerSpacePickup/);
  assert.match(mainSrc, /confirmOpen\(\)/);
  assert.match(mainSrc, /pickNearest:\s*\(\)\s*=>\s*pickNearestDrop\(false\)/);
});
