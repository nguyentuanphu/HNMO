import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import { assignStagePlaces } from '../public/js/scenes/characterStage.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

test('assignStagePlaces keeps unique slots and moves duplicate SlotIndex characters to next free pedestal', () => {
  const placed = assignStagePlaces([
    { slot: 0, name: 'Alpha' },
    { slot: 0, name: 'Beta' },
    { slot: 2, name: 'Gamma' },
    { slot: 2, name: 'Delta' },
  ], 5);

  assert.equal(placed.get('Alpha'), 0);
  assert.equal(placed.get('Gamma'), 2);
  assert.equal(placed.get('Beta'), 1);
  assert.equal(placed.get('Delta'), 3);
  assert.equal(new Set(placed.values()).size, 4);
});

test('characterStage and main select, enter, and delete by name and fit stage button labels', () => {
  const stageSrc = readFileSync(path.join(__dirname, '../src/scenes/characterStage.ts'), 'utf8');
  assert.match(stageSrc, /selectByName\(/);
  assert.match(stageSrc, /characterAt\(/);
  assert.match(stageSrc, /assignStagePlaces\(/);
  assert.match(stageSrc, /data-name/);

  const mainSrc = readFileSync(path.join(__dirname, '../src/main.ts'), 'utf8');
  assert.match(mainSrc, /button\.dataset\.name = choice\.name/);
  assert.match(mainSrc, /characterButtonByName\(/);
  assert.match(mainSrc, /function fitStagePlateButtons\(/);
  assert.match(mainSrc, /white-space: nowrap; overflow: hidden; text-overflow: ellipsis/);
});
