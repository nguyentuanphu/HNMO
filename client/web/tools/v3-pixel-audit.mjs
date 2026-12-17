import fs from 'node:fs';
import path from 'node:path';
import sharp from 'sharp';

/**
 * Analyzes an RGBA image buffer for V3 visual defects:
 * - Large pure-black regions (non-shadow/water)
 * - Magenta missing-texture regions
 * - Flat pure-white missing-texture regions
 */
export function analyzeRgbaFrame(data, width, height, options = {}) {
  const maxBlackRatio = options.maxBlackRatio ?? 0.12;
  const maxMagentaRatio = options.maxMagentaRatio ?? 0.005;
  const maxWhiteRatio = options.maxWhiteRatio ?? 0.18;
  const minBlackBlockCells = options.minBlackBlockCells ?? 6;
  const cellSize = 16;

  const total = width * height;
  if (total === 0) {
    return { ok: false, blackRatio: 0, magentaRatio: 0, whiteRatio: 0, largestBlackBlockCells: 0, issues: ['empty frame'] };
  }

  let blackCount = 0;
  let magentaCount = 0;
  let whiteCount = 0;

  const cols = Math.ceil(width / cellSize);
  const rows = Math.ceil(height / cellSize);
  const blackCellCounts = new Uint16Array(cols * rows);

  for (let y = 0; y < height; y++) {
    const cy = (y / cellSize) | 0;
    for (let x = 0; x < width; x++) {
      const idx = (y * width + x) * 4;
      const r = data[idx];
      const g = data[idx + 1];
      const b = data[idx + 2];
      if (r <= 6 && g <= 6 && b <= 6) {
        blackCount++;
        blackCellCounts[cy * cols + ((x / cellSize) | 0)]++;
      } else if (r >= 220 && g <= 30 && b >= 220) {
        magentaCount++;
      } else if (r >= 250 && g >= 250 && b >= 250) {
        whiteCount++;
      }
    }
  }

  const visited = new Uint8Array(cols * rows);
  const cellFullThreshold = cellSize * cellSize * 0.9;
  let largestBlackBlockCells = 0;

  for (let i = 0; i < cols * rows; i++) {
    if (visited[i] || blackCellCounts[i] < cellFullThreshold) continue;
    const queue = [i];
    visited[i] = 1;
    let size = 0;
    while (queue.length > 0) {
      const cur = queue.pop();
      size++;
      const cx = cur % cols;
      const cy = (cur / cols) | 0;
      for (const [nx, ny] of [[cx - 1, cy], [cx + 1, cy], [cx, cy - 1], [cx, cy + 1]]) {
        if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
        const ni = ny * cols + nx;
        if (!visited[ni] && blackCellCounts[ni] >= cellFullThreshold) {
          visited[ni] = 1;
          queue.push(ni);
        }
      }
    }
    if (size > largestBlackBlockCells) largestBlackBlockCells = size;
  }

  const blackRatio = blackCount / total;
  const magentaRatio = magentaCount / total;
  const whiteRatio = whiteCount / total;
  const issues = [];

  if (blackRatio > maxBlackRatio && largestBlackBlockCells >= minBlackBlockCells) {
    issues.push(`large pure-black region (${(blackRatio * 100).toFixed(1)}%, block=${largestBlackBlockCells} cells)`);
  }
  if (magentaRatio > maxMagentaRatio) {
    issues.push(`magenta missing-texture region (${(magentaRatio * 100).toFixed(2)}%)`);
  }
  if (whiteRatio > maxWhiteRatio) {
    issues.push(`flat white missing-texture region (${(whiteRatio * 100).toFixed(1)}%)`);
  }

  return {
    ok: issues.length === 0,
    blackRatio,
    magentaRatio,
    whiteRatio,
    largestBlackBlockCells,
    issues,
  };
}

export async function analyzePngFile(filePath, options = {}) {
  const { data, info } = await sharp(filePath).ensureAlpha().raw().toBuffer({ resolveWithObject: true });
  return analyzeRgbaFrame(data, info.width, info.height, options);
}

/**
 * Builds a PNG contact sheet from a list of { path, label } tiles.
 */
export async function buildContactSheet(tiles, outPath, options = {}) {
  if (tiles.length === 0) return;
  const cols = options.cols ?? 4;
  const thumbW = options.thumbWidth ?? 320;
  const thumbH = options.thumbHeight ?? 200;
  const pad = 8;
  const rows = Math.ceil(tiles.length / cols);
  const sheetW = cols * (thumbW + pad) + pad;
  const sheetH = rows * (thumbH + pad) + pad;

  const composites = await Promise.all(
    tiles.map(async (tile, idx) => {
      const col = idx % cols;
      const row = Math.floor(idx / cols);
      const buf = await sharp(tile.path)
        .resize(thumbW, thumbH, { fit: 'contain', background: { r: 16, g: 18, b: 24, alpha: 1 } })
        .png()
        .toBuffer();
      return {
        input: buf,
        left: pad + col * (thumbW + pad),
        top: pad + row * (thumbH + pad),
      };
    }),
  );

  fs.mkdirSync(path.dirname(outPath), { recursive: true });
  await sharp({
    create: { width: sheetW, height: sheetH, channels: 4, background: { r: 10, g: 12, b: 18, alpha: 1 } },
  })
    .composite(composites)
    .png()
    .toFile(outPath);
}
