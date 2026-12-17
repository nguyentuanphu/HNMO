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

export const DEFAULT_WALK_TOLERANCE = 2;

/**
 * Computes Chebyshev (grid) distance between two map cells.
 */
export function chebyshevDistance(a, b) {
  return Math.max(Math.abs(a.x - b.x), Math.abs(a.y - b.y));
}

/**
 * Validates the initial walkTo invocation snapshot, allowing exact-cell no-op when already standing there.
 */
export function evaluateWalkStart(snapshot, target) {
  if (!snapshot || !snapshot.hasOnline || !snapshot.cell) {
    return { status: 'failed', reason: 'missing __game.online or hero cell' };
  }
  const atExactTarget =
    snapshot.cell.x === target.x
    && snapshot.cell.y === target.y
    && !snapshot.isWalking
    && !snapshot.hasGoal;
  if (atExactTarget) {
    return { status: 'already-arrived' };
  }
  if (snapshot.walkStarted !== true) {
    return {
      status: 'failed',
      reason: `walkTo(${target.x}, ${target.y}) returned ${String(snapshot.walkStarted)} from (${snapshot.cell.x}, ${snapshot.cell.y})`,
    };
  }
  return { status: 'started' };
}

/**
 * Evaluates in-flight walk progress against target coordinates and arrival tolerance.
 */
export function evaluateWalkProgress(snapshot, target, tolerance = DEFAULT_WALK_TOLERANCE) {
  if (!snapshot || !snapshot.cell) {
    return { status: 'failed', distance: Infinity, reason: 'missing hero cell during walk' };
  }
  const distance = chebyshevDistance(snapshot.cell, target);
  if (snapshot.changingMap) {
    return { status: 'walking', distance };
  }
  if (distance <= tolerance && !snapshot.isWalking && !snapshot.hasGoal) {
    return { status: 'arrived', distance };
  }
  if (!snapshot.isWalking && !snapshot.hasGoal) {
    return {
      status: 'failed',
      distance,
      reason: `walk stopped without arriving at (${target.x}, ${target.y}): hero at (${snapshot.cell.x}, ${snapshot.cell.y}), distance ${distance} > tolerance ${tolerance}`,
    };
  }
  return { status: 'walking', distance };
}

/**
 * Starts a walk via driver and polls until the hero settles within tolerance, failing closed on walkTo refusal, stall, or timeout.
 */
export async function walkAndWait(driver, target, options = {}) {
  const tolerance = options.tolerance ?? DEFAULT_WALK_TOLERANCE;
  const timeoutMs = options.timeoutMs ?? 90_000;
  const pollIntervalMs = options.pollIntervalMs ?? 250;
  const prefix = options.label ? `${options.label}: ` : '';

  const startSnapshot = await driver.startWalk(target);
  const start = evaluateWalkStart(startSnapshot, target);
  if (start.status === 'failed') {
    throw new Error(`${prefix}${start.reason}`);
  }
  if (start.status === 'already-arrived') {
    return { arrivedAt: { x: startSnapshot.cell.x, y: startSnapshot.cell.y }, distance: 0, alreadyAtTarget: true };
  }

  const deadline = Date.now() + timeoutMs;
  while (true) {
    const state = await driver.readState();
    const progress = evaluateWalkProgress(state, target, tolerance);
    if (progress.status === 'arrived') {
      return { arrivedAt: { x: state.cell.x, y: state.cell.y }, distance: progress.distance, alreadyAtTarget: false };
    }
    if (progress.status === 'failed') {
      throw new Error(`${prefix}${progress.reason}`);
    }
    if (Date.now() >= deadline) {
      const cx = state.cell ? state.cell.x : '?';
      const cy = state.cell ? state.cell.y : '?';
      throw new Error(
        `${prefix}walkTo(${target.x}, ${target.y}) did not arrive within ${timeoutMs}ms (last cell=(${cx}, ${cy}), distance=${progress.distance}, tolerance=${tolerance}, isWalking=${Boolean(state.isWalking)}, hasGoal=${Boolean(state.hasGoal)})`,
      );
    }
    await driver.sleep(pollIntervalMs);
  }
}

/**
 * Executes a single UI sweep step: checks prior windows closed, opens target, waits until visible before capture, then verifies closed.
 */
export async function sweepWindowCycle(driver, step, onVisible, options = {}) {
  const openTimeoutMs = options.openTimeoutMs ?? 60_000;
  const closeTimeoutMs = options.closeTimeoutMs ?? 15_000;
  const pollIntervalMs = options.pollIntervalMs ?? 100;
  const closeKey = step.closeKey ?? (step.key === 'x' ? 'Escape' : step.key);
  const requireDetached = step.requireDetached ?? false;

  if (options.docsToEnsureClosed && options.docsToEnsureClosed.length > 0) {
    const stuck = await driver.inspectAnyOpen(options.docsToEnsureClosed);
    if (stuck && stuck.visible) {
      throw new Error(`Cannot open "${step.doc}": window "${stuck.doc}" is still open (${stuck.reason})`);
    }
  }

  const pre = await driver.inspectWindow(step.doc);
  if (pre.visible) {
    throw new Error(`Window "${step.doc}" is already open before pressing "${step.key}"`);
  }

  await driver.pressKey(step.key);

  const openDeadline = Date.now() + openTimeoutMs;
  let openState = await driver.inspectWindow(step.doc);
  while (!openState.visible) {
    if (Date.now() >= openDeadline) {
      throw new Error(`Window "${step.doc}" did not become visible after pressing "${step.key}" within ${openTimeoutMs}ms (${openState.reason})`);
    }
    await driver.sleep(pollIntervalMs);
    openState = await driver.inspectWindow(step.doc);
  }

  if (driver.afterOpen) {
    await driver.afterOpen();
  }
  const settled = await driver.inspectWindow(step.doc);
  if (!settled.visible) {
    throw new Error(`Window "${step.doc}" became invisible before capture (${settled.reason})`);
  }

  await onVisible(step);

  await driver.pressKey(closeKey);

  const closeDeadline = Date.now() + closeTimeoutMs;
  let closeState = await driver.inspectWindow(step.doc);
  while (closeState.visible || (requireDetached && closeState.exists)) {
    if (Date.now() >= closeDeadline) {
      const stuckHow = closeState.visible ? 'visible' : 'attached';
      throw new Error(`Window "${step.doc}" stayed ${stuckHow} after pressing "${closeKey}" within ${closeTimeoutMs}ms (${closeState.reason})`);
    }
    await driver.sleep(pollIntervalMs);
    closeState = await driver.inspectWindow(step.doc);
  }

  return { doc: step.doc, opened: true, closed: true, rect: settled.rect ?? openState.rect ?? null };
}
