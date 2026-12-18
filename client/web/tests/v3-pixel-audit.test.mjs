import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import sharp from 'sharp';
import {
  analyzeRgbaFrame,
  buildContactSheet,
  chebyshevDistance,
  evaluateWalkProgress,
  evaluateWalkStart,
  sweepWindowCycle,
  walkAndWait,
} from '../tools/v3-pixel-audit.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));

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

test('V3 map-tour walk guard accepts arrival within tolerance and already-at-target cells', async () => {
  assert.equal(chebyshevDistance({ x: 138, y: 128 }, { x: 185, y: 128 }), 47);
  assert.equal(chebyshevDistance({ x: 184, y: 129 }, { x: 185, y: 128 }), 1);

  assert.equal(
    evaluateWalkStart(
      { hasOnline: true, cell: { x: 108, y: 245 }, isWalking: false, hasGoal: false, walkStarted: false },
      { x: 108, y: 245 },
    ).status,
    'already-arrived',
  );
  assert.equal(
    evaluateWalkProgress(
      { cell: { x: 184, y: 129 }, isWalking: false, hasGoal: false, changingMap: false },
      { x: 185, y: 128 },
      2,
    ).status,
    'arrived',
  );

  // Walks smoothly from (138, 128) to (185, 128) across multiple polls.
  const states = [
    { cell: { x: 152, y: 128 }, isWalking: true, hasGoal: true, changingMap: false },
    { cell: { x: 170, y: 128 }, isWalking: false, hasGoal: true, changingMap: false },
    { cell: { x: 184, y: 129 }, isWalking: false, hasGoal: false, changingMap: false },
  ];
  let idx = 0;
  const walked = await walkAndWait(
    {
      startWalk: async (target) => ({
        hasOnline: true,
        cell: { x: 138, y: 128 },
        isWalking: false,
        hasGoal: false,
        walkStarted: target.x === 185 && target.y === 128,
      }),
      readState: async () => states[Math.min(idx++, states.length - 1)],
      sleep: async () => undefined,
    },
    { x: 185, y: 128 },
    { tolerance: 2, timeoutMs: 1_000, pollIntervalMs: 1, label: 'lorencia/east-bridge' },
  );
  assert.equal(walked.alreadyAtTarget, false);
  assert.equal(walked.distance, 1);
  assert.deepEqual(walked.arrivedAt, { x: 184, y: 129 });

  // Already standing on the exact viewpoint cell when OnlineWorld.walkTo returns false.
  const already = await walkAndWait(
    {
      startWalk: async () => ({
        hasOnline: true,
        cell: { x: 108, y: 245 },
        isWalking: false,
        hasGoal: false,
        walkStarted: false,
      }),
      readState: async () => {
        throw new Error('readState should not be polled when already at exact target');
      },
      sleep: async () => undefined,
    },
    { x: 108, y: 245 },
    { label: 'dungeon/gate' },
  );
  assert.equal(already.alreadyAtTarget, true);
  assert.equal(already.distance, 0);
});

test('V3 map-tour walk guard negative controls fail closed when walkTo fails, stalls, or stops short', async () => {
  // 1. walkTo returns false when hero is away from target (blocked / no path).
  await assert.rejects(
    () =>
      walkAndWait(
        {
          startWalk: async () => ({
            hasOnline: true,
            cell: { x: 138, y: 128 },
            isWalking: false,
            hasGoal: false,
            walkStarted: false,
          }),
          readState: async () => ({ cell: { x: 138, y: 128 }, isWalking: false, hasGoal: false, changingMap: false }),
          sleep: async () => undefined,
        },
        { x: 185, y: 128 },
        { label: 'lorencia/east-bridge' },
      ),
    /lorencia\/east-bridge: walkTo\(185, 128\) returned false/,
  );

  // 2. walkTo returns false even within tolerance when not at the exact target cell.
  await assert.rejects(
    () =>
      walkAndWait(
        {
          startWalk: async () => ({
            hasOnline: true,
            cell: { x: 137, y: 128 },
            isWalking: false,
            hasGoal: false,
            walkStarted: false,
          }),
          readState: async () => ({ cell: { x: 137, y: 128 }, isWalking: false, hasGoal: false, changingMap: false }),
          sleep: async () => undefined,
        },
        { x: 138, y: 128 },
        { tolerance: 2, label: 'lorencia/town' },
      ),
    /walkTo\(138, 128\) returned false/,
  );

  // 3. walkTo returns true, but walk ends short outside tolerance.
  await assert.rejects(
    () =>
      walkAndWait(
        {
          startWalk: async () => ({
            hasOnline: true,
            cell: { x: 138, y: 128 },
            isWalking: false,
            hasGoal: false,
            walkStarted: true,
          }),
          readState: async () => ({ cell: { x: 150, y: 128 }, isWalking: false, hasGoal: false, changingMap: false }),
          sleep: async () => undefined,
        },
        { x: 185, y: 128 },
        { tolerance: 2, timeoutMs: 500, pollIntervalMs: 1, label: 'lorencia/east-bridge' },
      ),
    /distance 35 > tolerance 2/,
  );

  // 4. walkTo returns true, but hero keeps isWalking=true without ever arriving (timeout).
  await assert.rejects(
    () =>
      walkAndWait(
        {
          startWalk: async () => ({
            hasOnline: true,
            cell: { x: 138, y: 128 },
            isWalking: false,
            hasGoal: false,
            walkStarted: true,
          }),
          readState: async () => ({ cell: { x: 142, y: 128 }, isWalking: true, hasGoal: true, changingMap: false }),
          sleep: async (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
        },
        { x: 185, y: 128 },
        { tolerance: 2, timeoutMs: 40, pollIntervalMs: 10, label: 'lorencia/east-bridge' },
      ),
    /did not arrive within 40ms/,
  );

  // 5. Missing __game.online fails closed.
  await assert.rejects(
    () =>
      walkAndWait(
        {
          startWalk: async () => ({
            hasOnline: false,
            cell: null,
            isWalking: false,
            hasGoal: false,
            walkStarted: null,
          }),
          readState: async () => ({ cell: null, isWalking: false, hasGoal: false, changingMap: false }),
          sleep: async () => undefined,
        },
        { x: 138, y: 128 },
      ),
    /missing __game\.online/,
  );
});

test('V3 UI sweep guard verifies open before capture and closed before next window, with negative controls', async () => {
  // Positive control: my_inventory unmounts on close, friend_shell hides (exists=true, visible=false) and re-opens.
  const domState = {
    my_inventory: { exists: false, visible: false, reason: 'not in DOM' },
    friend_shell: { exists: false, visible: false, reason: 'not in DOM' },
  };
  const captured = [];
  const createDriver = () => ({
    inspectWindow: async (doc) => domState[doc],
    inspectAnyOpen: async (docs) => docs.map((d) => domState[d]).find((s) => s.visible) ?? null,
    pressKey: async (key) => {
      if (key === 'i') {
        domState.my_inventory = domState.my_inventory.visible
          ? { exists: false, visible: false, reason: 'not in DOM' }
          : { exists: true, visible: true, reason: 'visible', rect: { width: 190, height: 429 } };
      } else if (key === 'f') {
        domState.friend_shell = domState.friend_shell.visible
          ? { exists: true, visible: false, reason: 'host hidden' }
          : { exists: true, visible: true, reason: 'visible', rect: { width: 340, height: 240 } };
      }
    },
    afterOpen: async () => undefined,
    sleep: async (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
  });

  const driver = createDriver();
  await sweepWindowCycle(
    driver,
    { key: 'i', doc: 'my_inventory', requireDetached: true },
    async () => {
      assert.equal(domState.my_inventory.visible, true);
      captured.push('my_inventory');
    },
    { openTimeoutMs: 100, closeTimeoutMs: 100, pollIntervalMs: 5, docsToEnsureClosed: ['my_inventory', 'friend_shell'] },
  );
  await sweepWindowCycle(
    driver,
    { key: 'f', doc: 'friend_shell', requireDetached: false },
    async () => {
      assert.equal(domState.friend_shell.visible, true);
      captured.push('friend_shell-1');
    },
    { openTimeoutMs: 100, closeTimeoutMs: 100, pollIntervalMs: 5, docsToEnsureClosed: ['my_inventory', 'friend_shell'] },
  );
  await sweepWindowCycle(
    driver,
    { key: 'f', doc: 'friend_shell', requireDetached: false },
    async () => {
      assert.equal(domState.friend_shell.visible, true);
      captured.push('friend_shell-2');
    },
    { openTimeoutMs: 100, closeTimeoutMs: 100, pollIntervalMs: 5, docsToEnsureClosed: ['my_inventory', 'friend_shell'] },
  );
  assert.deepEqual(captured, ['my_inventory', 'friend_shell-1', 'friend_shell-2']);

  // Negative 1: window never opens -> fails loudly and never invokes capture callback.
  let neverOpenedCaptures = 0;
  await assert.rejects(
    () =>
      sweepWindowCycle(
        {
          inspectWindow: async () => ({ doc: 'in_game_shop', exists: false, visible: false, reason: 'not in DOM' }),
          inspectAnyOpen: async () => null,
          pressKey: async () => undefined,
          sleep: async (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
        },
        { key: 'x', doc: 'in_game_shop', closeKey: 'Escape', requireDetached: true },
        async () => {
          neverOpenedCaptures++;
        },
        { openTimeoutMs: 40, closeTimeoutMs: 40, pollIntervalMs: 10 },
      ),
    /Window "in_game_shop" did not become visible after pressing "x"/,
  );
  assert.equal(neverOpenedCaptures, 0);

  // Negative 2: window mounts in DOM but stays hidden (0x0 / display:none) -> fails before capture.
  let hiddenCaptures = 0;
  await assert.rejects(
    () =>
      sweepWindowCycle(
        {
          inspectWindow: async () => ({ doc: 'character_info', exists: true, visible: false, reason: 'host hidden' }),
          inspectAnyOpen: async () => null,
          pressKey: async () => undefined,
          sleep: async (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
        },
        { key: 'c', doc: 'character_info', requireDetached: true },
        async () => {
          hiddenCaptures++;
        },
        { openTimeoutMs: 40, closeTimeoutMs: 40, pollIntervalMs: 10 },
      ),
    /Window "character_info" did not become visible/,
  );
  assert.equal(hiddenCaptures, 0);

  // Negative 3: window opens & captures, then stays stuck visible after close key -> fails loudly.
  let stuckCaptures = 0;
  await assert.rejects(
    () =>
      sweepWindowCycle(
        {
          inspectWindow: async () => ({ doc: 'party_info', exists: true, visible: true, reason: 'visible' }),
          inspectAnyOpen: async () => null,
          pressKey: async () => undefined,
          sleep: async (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
        },
        { key: 'p', doc: 'party_info', requireDetached: true },
        async () => {
          stuckCaptures++;
        },
        { openTimeoutMs: 40, closeTimeoutMs: 40, pollIntervalMs: 10 },
      ),
    /Window "party_info" is already open|stayed visible/,
  );
  assert.equal(stuckCaptures, 0);

  // Negative 3b: opens cleanly on keypress, captures, then refuses to close on close key.
  let stuckOpenAfterOpen = false;
  let stuckAfterOpenCaptures = 0;
  await assert.rejects(
    () =>
      sweepWindowCycle(
        {
          inspectWindow: async () =>
            stuckOpenAfterOpen
              ? { doc: 'party_info', exists: true, visible: true, reason: 'visible' }
              : { doc: 'party_info', exists: false, visible: false, reason: 'not in DOM' },
          inspectAnyOpen: async () => null,
          pressKey: async (key) => {
            if (key === 'p') stuckOpenAfterOpen = true; // never clears on second 'p'
          },
          sleep: async (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
        },
        { key: 'p', doc: 'party_info', requireDetached: true },
        async () => {
          stuckAfterOpenCaptures++;
        },
        { openTimeoutMs: 40, closeTimeoutMs: 40, pollIntervalMs: 10 },
      ),
    /Window "party_info" stayed visible after pressing "p"/,
  );
  assert.equal(stuckAfterOpenCaptures, 1);

  // Negative 4: previous window stuck open blocks opening the next window before keypress.
  let nextPressed = false;
  await assert.rejects(
    () =>
      sweepWindowCycle(
        {
          inspectWindow: async () => ({ doc: 'character_info', exists: false, visible: false, reason: 'not in DOM' }),
          inspectAnyOpen: async () => ({ doc: 'party_info', exists: true, visible: true, reason: 'visible' }),
          pressKey: async () => {
            nextPressed = true;
          },
          sleep: async (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
        },
        { key: 'c', doc: 'character_info', requireDetached: true },
        async () => undefined,
        { openTimeoutMs: 40, closeTimeoutMs: 40, pollIntervalMs: 10, docsToEnsureClosed: ['party_info', 'character_info'] },
      ),
    /Cannot open "character_info": window "party_info" is still open/,
  );
  assert.equal(nextPressed, false);

  // Negative 5: window hides (visible=false) but stays attached when requireDetached=true -> fails loudly.
  let detachedWindowOpen = false;
  await assert.rejects(
    () =>
      sweepWindowCycle(
        {
          inspectWindow: async () =>
            detachedWindowOpen
              ? { doc: 'guild_info', exists: true, visible: true, reason: 'visible' }
              : { doc: 'guild_info', exists: true, visible: false, reason: 'host hidden' },
          inspectAnyOpen: async () => null,
          pressKey: async () => {
            detachedWindowOpen = !detachedWindowOpen;
          },
          sleep: async (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
        },
        { key: 'g', doc: 'guild_info', requireDetached: true },
        async () => undefined,
        { openTimeoutMs: 40, closeTimeoutMs: 40, pollIntervalMs: 10 },
      ),
    /Window "guild_info" stayed attached after pressing "g"/,
  );
});

test('V3 Playwright specs wire arrival and window open/close guards without blind capture waits', () => {
  const mapTourSrc = fs.readFileSync(path.join(__dirname, 'e2e', 'v3-map-tour.spec.ts'), 'utf8');
  assert.match(mapTourSrc, /walkAndVerifyArrival\(/);
  assert.doesNotMatch(mapTourSrc, /waitForTimeout\(\s*2_?500\s*\)/);

  const uiSweepSrc = fs.readFileSync(path.join(__dirname, 'e2e', 'v3-ui-sweep.spec.ts'), 'utf8');
  assert.match(uiSweepSrc, /sweepWindowStep\(/);
  assert.doesNotMatch(uiSweepSrc, /waitForTimeout\(\s*1_?000\s*\)/);
  assert.doesNotMatch(uiSweepSrc, /waitForTimeout\(\s*400\s*\)/);
});

test('V3 long 25-30 min sweeps are tagged @visual-sweep-long and excluded from the 12-shard PR E2E workflow', () => {
  const repoRoot = path.resolve(__dirname, '..', '..', '..');
  const mapTourSrc = fs.readFileSync(path.join(__dirname, 'e2e', 'v3-map-tour.spec.ts'), 'utf8');
  const uiSweepSrc = fs.readFileSync(path.join(__dirname, 'e2e', 'v3-ui-sweep.spec.ts'), 'utf8');

  // Both 25-30 min live sweep tests carry @visual-sweep-long; fast control suites remain untagged for PR shards.
  assert.match(
    mapTourSrc,
    /test\('V3 map tour checks[^']*',\s*\{\s*tag:\s*'@visual-sweep-long'\s*\}/,
  );
  assert.match(mapTourSrc, /test\.describe\('V3 map tour walk & arrival controls'/);
  assert.match(
    uiSweepSrc,
    /test\('V3 UI\/UX sweep[^']*',\s*\{\s*tag:\s*'@visual-sweep-long'\s*\}/,
  );
  assert.match(uiSweepSrc, /test\.describe\('V3 UI sweep window open\/close controls'/);

  const webE2eYml = fs.readFileSync(path.join(repoRoot, '.github', 'workflows', 'web-e2e.yml'), 'utf8');
  const lines = webE2eYml.split(/\r?\n/);
  const shardPlayLine = lines.find((line) => line.includes('npx playwright test') && line.includes('--shard='));
  assert.ok(shardPlayLine, 'expected sharded playwright test line in .github/workflows/web-e2e.yml');

  const excludesLongVisualSweep = (cmd) => /--grep-invert\s+["']?@visual-sweep-long["']?/.test(cmd);
  assert.equal(excludesLongVisualSweep(shardPlayLine), true, `12-shard command must exclude @visual-sweep-long: ${shardPlayLine}`);
  assert.equal(
    excludesLongVisualSweep('cd client/web && CI=1 npx playwright test --workers=1 --shard=1/12 --reporter=github,line'),
    false,
  );

  // A dedicated non-PR job still runs @visual-sweep-long on push/workflow_dispatch without changing on: triggers.
  const sweepJobIdx = lines.findIndex((line) => /^\s{2}v3-visual-sweep:\s*$/.test(line));
  assert.ok(sweepJobIdx >= 0, 'expected v3-visual-sweep job in .github/workflows/web-e2e.yml');
  const sweepJobBlock = lines.slice(sweepJobIdx).join('\n');
  assert.match(sweepJobBlock, /^\s{4}if:\s*github\.event_name\s*!=\s*'pull_request'\s*$/m);
  const sweepPlayLine = lines
    .slice(sweepJobIdx)
    .find((line) => line.includes('npx playwright test'));
  assert.ok(sweepPlayLine, 'expected playwright test command inside v3-visual-sweep job');
  assert.match(sweepPlayLine, /--grep\s+["']?@visual-sweep-long["']?/);
  assert.equal(excludesLongVisualSweep(sweepPlayLine), false);

  const pkg = JSON.parse(fs.readFileSync(path.join(repoRoot, 'client', 'web', 'package.json'), 'utf8'));
  assert.match(pkg.scripts['test:e2e:v3-sweep'] ?? '', /playwright test --grep @visual-sweep-long/);
});
