import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import sharp from 'sharp';
import { analyzeRgbaFrame, buildContactSheet } from '../tools/v3-pixel-audit.mjs';

function makeFrame(width, height, fillFn) {
  const buf = Buffer.alloc(width * height * 4);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const [r, g, b, a = 255] = fillFn(x, y);
      const idx = (y * width + x) * 4;
      buf[idx] = r;
      buf[idx + 1] = g;
      buf[idx + 2] = b;
      buf[idx + 3] = a;
    }
  }
  return buf;
}

test('V3 pixel audit passes a lit scene and flags pure-black, magenta, and flat-white defects', () => {
  const lit = makeFrame(160, 160, (x, y) => [60 + (x % 40), 90 + (y % 40), 50]);
  assert.equal(analyzeRgbaFrame(lit, 160, 160).ok, true);

  const blackBlock = makeFrame(160, 160, (x, y) => (x < 96 && y < 96 ? [0, 0, 0] : [80, 100, 70]));
  const blackRes = analyzeRgbaFrame(blackBlock, 160, 160);
  assert.equal(blackRes.ok, false);
  assert.match(blackRes.issues[0], /pure-black/);

  const magentaPatch = makeFrame(160, 160, (x, y) => (x < 32 && y < 32 ? [255, 0, 255] : [80, 100, 70]));
  const magRes = analyzeRgbaFrame(magentaPatch, 160, 160);
  assert.equal(magRes.ok, false);
  assert.match(magRes.issues[0], /magenta/);

  const whitePatch = makeFrame(160, 160, (x, y) => (x < 96 && y < 96 ? [255, 255, 255] : [80, 100, 70]));
  const whiteRes = analyzeRgbaFrame(whitePatch, 160, 160);
  assert.equal(whiteRes.ok, false);
  assert.match(whiteRes.issues[0], /white/);
});

test('V3 buildContactSheet generates a composite PNG grid', async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'v3-sheet-'));
  try {
    const p1 = path.join(dir, 'a.png');
    const p2 = path.join(dir, 'b.png');
    await sharp({ create: { width: 64, height: 64, channels: 4, background: { r: 80, g: 120, b: 60, alpha: 1 } } }).png().toFile(p1);
    await sharp({ create: { width: 64, height: 64, channels: 4, background: { r: 60, g: 90, b: 140, alpha: 1 } } }).png().toFile(p2);
    const out = path.join(dir, 'sheet.png');
    await buildContactSheet([{ path: p1, label: 'a' }, { path: p2, label: 'b' }], out, { cols: 2, thumbWidth: 100, thumbHeight: 80 });
    assert.equal(fs.existsSync(out), true);
    const meta = await sharp(out).metadata();
    assert.equal(meta.width, 2 * (100 + 8) + 8);
    assert.equal(meta.height, 1 * (80 + 8) + 8);
  } finally {
    fs.rmSync(dir, { recursive: true, force: true });
  }
});
