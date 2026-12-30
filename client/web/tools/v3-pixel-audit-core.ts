// Pure RGBA frame defect analyzer extracted from v3-pixel-audit.mjs (strict TypeScript).

export interface FrameAuditOptions {
  maxBlackRatio?: number;
  maxMagentaRatio?: number;
  maxWhiteRatio?: number;
  minBlackBlockCells?: number;
}

export interface FrameAuditResult {
  ok: boolean;
  blackRatio: number;
  magentaRatio: number;
  whiteRatio: number;
  largestBlackBlockCells: number;
  issues: string[];
}

export function analyzeRgbaFrame(
  data: Uint8Array | Uint8ClampedArray,
  width: number,
  height: number,
  options: FrameAuditOptions = {},
): FrameAuditResult {
  const maxBlackRatio = options.maxBlackRatio ?? 0.12;
  const maxMagentaRatio = options.maxMagentaRatio ?? 0.005;
  const maxWhiteRatio = options.maxWhiteRatio ?? 0.18;
  const minBlackBlockCells = options.minBlackBlockCells ?? 6;
  const cellSize = 16;

  const total = width * height;
  if (total === 0) {
    return {
      ok: false,
      blackRatio: 0,
      magentaRatio: 0,
      whiteRatio: 0,
      largestBlackBlockCells: 0,
      issues: ['empty frame'],
    };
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
    const queue: number[] = [i];
    visited[i] = 1;
    let size = 0;
    while (queue.length > 0) {
      const cur = queue.pop() as number;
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
  const issues: string[] = [];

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
