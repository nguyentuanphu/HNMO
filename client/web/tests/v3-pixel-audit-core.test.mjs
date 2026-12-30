import assert from 'node:assert/strict';
import test from 'node:test';
import { analyzeRgbaFrame } from '../tools/v3-pixel-audit-core.ts';

function solidFrame(width, height, r, g, b) {
  const data = new Uint8Array(width * height * 4);
  for (let i = 0; i < data.length; i += 4) {
    data[i] = r;
    data[i + 1] = g;
    data[i + 2] = b;
    data[i + 3] = 255;
  }
  return data;
}

test('analyzeRgbaFrame flags empty, black block, magenta, and white frames', () => {
  assert.deepEqual(analyzeRgbaFrame(new Uint8Array(0), 0, 0).issues, ['empty frame']);

  const ok = analyzeRgbaFrame(solidFrame(32, 32, 80, 120, 60), 32, 32);
  assert.equal(ok.ok, true);
  assert.deepEqual(ok.issues, []);

  const black = analyzeRgbaFrame(solidFrame(64, 32, 0, 0, 0), 64, 32);
  assert.equal(black.ok, false);
  assert.equal(black.largestBlackBlockCells, 8);
  assert.match(black.issues[0], /pure-black/);

  const magenta = analyzeRgbaFrame(solidFrame(16, 16, 255, 0, 255), 16, 16);
  assert.equal(magenta.ok, false);
  assert.match(magenta.issues[0], /magenta/);

  const white = analyzeRgbaFrame(solidFrame(16, 16, 255, 255, 255), 16, 16);
  assert.equal(white.ok, false);
  assert.match(white.issues[0], /flat white/);
});
