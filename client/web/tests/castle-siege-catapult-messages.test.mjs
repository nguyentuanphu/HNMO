import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const castleSiegePath = path.resolve(__dirname, '..', 'src', 'game', 'castleSiege.ts');

test('castleSiege.ts uses SiegeText.RequestHasFailed instead of raw ReceiveCatapult* names', () => {
  const src = fs.readFileSync(castleSiegePath, 'utf8');
  assert.equal(src.includes("'ReceiveCatapultState'"), false);
  assert.equal(src.includes("'ReceiveCatapultFire'"), false);
  assert.match(src, /else if \(p\.Result === 0\) this\.actions\.message\(SiegeText\.RequestHasFailed\);/);
  assert.match(src, /else this\.actions\.message\(SiegeText\.RequestHasFailed\);/);
});
