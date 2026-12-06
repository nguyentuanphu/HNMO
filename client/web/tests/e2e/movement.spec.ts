import { test, expect } from '@playwright/test';
import { enterWorld, moveAndLand } from './helpers.js';
import type { MovementSummary } from '../../src/game/movementRecorder.js';

interface DebugWin {
  __game: {
    mapNumber: number;
    connection: { dispatch(bytes: Uint8Array): void };
    online: {
      hero: {
        cell: { x: number; y: number };
        position: { x: number; y: number };
        angle: number;
        action: number;
        isWalking: boolean;
        walk(cells: { x: number; y: number }[]): void;
        update(dt: number): void;
      };
      characters: Map<number, {
        id: number;
        name: string;
        kind: string;
        cell: { x: number; y: number };
        position: { x: number; y: number };
        angle: number;
        action: number;
        isWalking: boolean;
      }>;
      walkTo(cell: { x: number; y: number }): boolean;
      say(text: string): void;
    };
    world: { flags: Uint8Array; heights: Float32Array; light: Float32Array; mapNumber?: number };
    debug: {
      movementRecorder: {
        start(): void;
        stop(): MovementSummary;
      };
    };
  };
}

// Monsters walk 3 cells (300 units) per second; a turn is a reversal at that speed.
const MONSTER_TURN_MAX_SPEED = 450;

test('measure movement in Lorencia and Devias', async ({ page }) => {
  test.setTimeout(5 * 60_000);
  await enterWorld(page, 'test8');
  // Wait for the warp's answer: on Lorencia already it is a teleport inside the map that can land after a poll on the map
  // number, and the hero's walk would start from the wrong place.
  await moveAndLand(page, 'lorencia');
  await expect.poll(() => page.evaluate(() => (window as unknown as DebugWin).__game.mapNumber), { timeout: 60_000 }).toBe(0);
  await page.waitForTimeout(2000);

  await page.evaluate(() => (window as unknown as DebugWin).__game.debug.movementRecorder.start());

  // Walk out of Lorencia town to the monster area, with mid-walk click redirects that go on the way the hero walks. Every
  // waypoint is a walkable cell on the way out: the town's way north is through its gate at (136, 110). The waypoints
  // before (140, 128 and 155, 100) were blocked cells, so their walks were refused, and the next one (162, 85) is reached
  // back west through that gate: when the hero was still walking north-east to (148, 118), that redirect turned it round
  // at its walking speed, a real reversal of its own path (CI run 47475987671: 162.92 units in a 0.55 s frame, 296 units
  // per second). Redirects that turn the hero round are not what this measures.
  const lorenciaWaypoints = [
    { x: 137, y: 117, waitMs: 1200 },
    { x: 136, y: 110, waitMs: 800 }, // redirect mid-walk
    { x: 135, y: 99, waitMs: 2500 },
    { x: 135, y: 95, waitMs: 800 },  // redirect mid-walk
    { x: 141, y: 84, waitMs: 3500 },
    { x: 150, y: 76, waitMs: 4000 },
    { x: 157, y: 70, waitMs: 800 },  // redirect mid-walk
    { x: 168, y: 64, waitMs: 4000 },
    { x: 175, y: 58, waitMs: 4000 },
  ];
  // Every walk is taken (walkTo is false for a blocked cell or no path).
  const refused: string[] = [];
  for (const wp of lorenciaWaypoints) {
    if (!await page.evaluate((cell) => (window as unknown as DebugWin).__game.online.walkTo(cell), { x: wp.x, y: wp.y })) refused.push(`${wp.x},${wp.y}`);
    await page.waitForTimeout(wp.waitMs);
  }

  // Warp to Devias and walk out to the monster hunting area.
  await page.evaluate(() => (window as unknown as DebugWin).__game.online.say('/move devias'));
  await expect.poll(() => page.evaluate(() => (window as unknown as DebugWin).__game.mapNumber), { timeout: 60_000 }).toBe(2);
  await page.waitForTimeout(1500);

  const deviasWaypoints = [
    { x: 215, y: 45, waitMs: 1500 },
    { x: 218, y: 58, waitMs: 800 },  // redirect mid-walk
    { x: 222, y: 72, waitMs: 3500 },
    { x: 215, y: 80, waitMs: 800 },  // redirect mid-walk
    { x: 210, y: 88, waitMs: 4000 },
    { x: 200, y: 82, waitMs: 4000 },
  ];
  for (const wp of deviasWaypoints) {
    if (!await page.evaluate((cell) => (window as unknown as DebugWin).__game.online.walkTo(cell), { x: wp.x, y: wp.y })) refused.push(`${wp.x},${wp.y}`);
    await page.waitForTimeout(wp.waitMs);
  }

  const summary = await page.evaluate(() => (window as unknown as DebugWin).__game.debug.movementRecorder.stop());
  console.log('MOVEMENT_SUMMARY_AFTER:', JSON.stringify({
    frames: summary.frames,
    durationSeconds: summary.durationSeconds,
    angleSnapsOver20Deg: summary.angleSnapsOver20Deg,
    stopWalkFlips: summary.stopWalkFlips,
    positionJumps: summary.positionJumps,
    perMinute: summary.perMinute,
    sampleAngleSnaps: summary.events.angleSnaps.slice(0, 8),
    sampleStopWalkFlips: summary.events.stopWalkFlips.slice(0, 8),
    samplePositionJumps: summary.events.positionJumps.slice(0, 8),
  }, null, 2));

  expect(summary.frames).toBeGreaterThan(100);
  expect(refused, 'waypoints whose walk was refused').toEqual([]);
  // Zero backward-reversal jumps of the hero on mid-walk redirects that the client made on its own. When the server refused
  // a walk and put the hero back (ObjectMoved: the server is the anti-speed authority, and the demo server answers slowly
  // when the machine is busy), or the hero was warped to another map, that is a placement by the server, counted below and
  // not a client snap.
  const heroReversals = summary.events.positionJumps.filter((j) => j.reversal && j.kind === 'player' && !j.serverCorrection);
  const monsterJumps = summary.events.positionJumps.filter((j) => j.kind === 'monster' && !j.serverCorrection && j.speed > MONSTER_TURN_MAX_SPEED);
  console.log('HERO_SERVER_CORRECTIONS', JSON.stringify(summary.events.positionJumps.filter((j) => j.reversal && j.kind === 'player' && j.serverCorrection)));
  console.log('HERO_REVERSALS', heroReversals.length, 'MONSTER_JUMPS', monsterJumps.length);
  expect(heroReversals).toEqual([]);
  // A monster the server walks may turn round at any time (a new path), at its walking speed (300 units per second:
  // every monster turn seen in CI and in 10 local runs). Any non-placement monster jump faster than 1.5x that is a snap.
  expect(monsterJumps).toEqual([]);

  // Return to Lorencia for clean state.
  await page.evaluate(() => (window as unknown as DebugWin).__game.online.say('/move lorencia'));
  await expect.poll(() => page.evaluate(() => (window as unknown as DebugWin).__game.mapNumber), { timeout: 60_000 }).toBe(0);
});

test('fake move packets verify gradual 45-deg turn, no stop frame between steps, and no jump on new path', async ({ page }) => {
  await enterWorld(page, 'test8');

  // 1. Gradual 45-degree turn: hero walking straight (north) then 45 deg diagonal takes > 1 frame
  //    and never snaps > 20 degrees in a single frame.
  const turnResult = await page.evaluate(() => {
    const g = (window as unknown as DebugWin).__game;
    const hero = g.online.hero as unknown as {
      cell: { x: number; y: number };
      position: { x: number; y: number };
      angle: number;
      placeAt(x: number, y: number): void;
      walk(cells: { x: number; y: number }[]): void;
      update(dt: number, world: unknown): void;
    };
    hero.placeAt(130, 130);
    hero.angle = 0; // facing -Y (north)
    hero.walk([{ x: 131, y: 129 }]); // 45-deg NE step
    const deltasDeg: number[] = [];
    let prevAngle = hero.angle;
    for (let i = 0; i < 12; i++) {
      hero.update(1 / 60, g.world);
      let d = (hero.angle - prevAngle) % (Math.PI * 2);
      if (d > Math.PI) d -= Math.PI * 2;
      else if (d < -Math.PI) d += Math.PI * 2;
      deltasDeg.push(Math.abs(d * 180 / Math.PI));
      prevAngle = hero.angle;
    }
    return {
      maxSingleFrameDeg: Math.max(...deltasDeg),
      framesTurning: deltasDeg.filter((d) => d > 0.5).length,
      finalAngleDeg: (hero.angle * 180 / Math.PI),
    };
  });
  expect(turnResult.framesTurning).toBeGreaterThan(1);
  expect(turnResult.maxSingleFrameDeg).toBeLessThan(20);
  expect(turnResult.finalAngleDeg).toBeGreaterThan(35);

  // 2. No position jump / backward reversal when a new path arrives mid-step.
  const noJumpResult = await page.evaluate(() => {
    const g = (window as unknown as DebugWin).__game;
    const hero = g.online.hero as unknown as {
      position: { x: number; y: number };
      placeAt(x: number, y: number): void;
      walk(cells: { x: number; y: number }[]): void;
      update(dt: number, world: unknown): void;
    };
    hero.placeAt(130, 130);
    hero.walk([{ x: 131, y: 130 }, { x: 132, y: 130 }]);
    // Advance ~40% into the first cell (130 -> 131).
    for (let i = 0; i < 8; i++) hero.update(1 / 60, g.world);
    const beforeX = hero.position.x;
    // New path starts at (130, 130) -> (131, 130) -> (132, 130) while hero is already past 130.
    hero.walk([{ x: 130, y: 130 }, { x: 131, y: 130 }, { x: 132, y: 130 }]);
    hero.update(1 / 60, g.world);
    const afterX = hero.position.x;
    return { beforeX, afterX, movedForward: afterX > beforeX, jumpDistance: Math.abs(afterX - beforeX) };
  });
  expect(noJumpResult.movedForward).toBe(true);
  expect(noJumpResult.jumpDistance).toBeLessThan(20);

  // 3. Consecutive ObjectWalkedExtended packets to a character keep walk animation with 0 stop frames.
  await page.evaluate(() => (window as unknown as DebugWin).__game.online.say('/move lorencia'));
  await expect.poll(() => page.evaluate(() => (window as unknown as DebugWin).__game.mapNumber), { timeout: 60_000 }).toBe(0);
  // Already in Lorencia, the map number is 0 at once while the warp's map change still comes and clears every
  // character: let it land (as the measurement does), then take a character that is there.
  await page.waitForTimeout(2000);
  const characterId = () => page.evaluate(() => {
    const g = (window as unknown as DebugWin).__game;
    const first = g.online.characters.values().next().value;
    return first ? first.id : null;
  });
  await expect.poll(characterId, { timeout: 60_000 }).not.toBeNull();
  // The character is taken in the same (synchronous) page call as the check: a late map change between two calls
  // cleared the characters once (null id).
  const stopWalkResult = await page.evaluate(() => {
    const g = (window as unknown as DebugWin).__game;
    const first = g.online.characters.values().next().value;
    if (!first) return null;
    const id = first.id;
    const npc = first as unknown as {
      cell: { x: number; y: number };
      action: number;
      actions: { stop: number; walk: number };
      update(dt: number, world: unknown): void;
    };
    const sendWalk = (sx: number, sy: number, tx: number, ty: number) => {
      const bytes = new Uint8Array([0xc1, 10, 0xd4, (id >> 8) & 0xff, id & 0xff, sx, sy, tx, ty, 0]);
      g.connection.dispatch(bytes);
    };
    const startX = npc.cell.x, startY = npc.cell.y;
    sendWalk(startX, startY, startX + 1, startY);
    const actions: number[] = [];
    for (let i = 0; i < 20; i++) {
      npc.update(1 / 60, g.world);
      actions.push(npc.action);
    }
    // Wait ~4 frames after finishing the 1-cell walk before next packet arrives.
    for (let i = 0; i < 4; i++) {
      npc.update(1 / 60, g.world);
      actions.push(npc.action);
    }
    sendWalk(startX + 1, startY, startX + 2, startY);
    for (let i = 0; i < 10; i++) {
      npc.update(1 / 60, g.world);
      actions.push(npc.action);
    }
    return {
      walkAction: npc.actions.walk,
      stopAction: npc.actions.stop,
      sawStopBetweenPackets: actions.slice(1).includes(npc.actions.stop),
    };
  });
  expect(stopWalkResult, 'a character in view for the walk check').not.toBeNull();
  expect(stopWalkResult!.sawStopBetweenPackets).toBe(false);
});
