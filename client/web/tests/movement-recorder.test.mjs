import fs from 'node:fs';
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const modulePath = process.env.MOVEMENT_RECORDER_JS ?? path.resolve(__dirname, '../public/js/game/movementRecorder.js');
const { MovementRecorder, selectMonsterSnapJumps } = await import(pathToFileURL(modulePath).href);

// A replay of what the recorder saw in CI and in local runs: the hero rubber-banding back on a redirect is a reversal that
// is a jump; a monster turning at its walking speed is a reversal at 300 units per second; a monster snapping is faster.
const character = (id, kind, x, y, pathLength = 3, serverCorrections = 0) => ({ id, name: `${kind}${id}`, kind, position: { x, y }, angle: 0, action: 15, time: 0, path: new Array(pathLength).fill(0), dead: false, serverCorrections });

function replay(kind, positions, dt) {
  const recorder = new MovementRecorder();
  recorder.start();
  const hero = character(1, 'player', 0, 0, 0);
  // One object moved frame by frame, as in the game (a new object under the same id is a re-added one).
  const subject = kind === 'player' ? character(1, 'player', 0, 0) : character(2, 'monster', 0, 0);
  for (const [x, y] of positions) {
    subject.position = { x, y };
    recorder.recordFrame(dt, kind === 'player' ? subject : hero, kind === 'player' ? [] : [subject]);
  }
  return recorder.stop().events.positionJumps.filter((j) => j.reversal);
}

const line = (from, step, n) => Array.from({ length: n }, (_, i) => [from + step * i, 0]);

test('a hero that snaps back on a redirect is a reversal at a speed far above walking', () => {
  const walkingNorth = line(1000, 5, 6);
  const snapped = [...walkingNorth, [walkingNorth.at(-1)[0] - 227, 0], [walkingNorth.at(-1)[0] - 232, 0]];
  const reversals = replay('player', snapped, 0.1667);
  assert.ok(reversals.length >= 1);
  assert.equal(reversals[0].kind, 'player');
  assert.ok(reversals[0].speed > 450, `speed ${reversals[0].speed}`);
});

test('a monster that turns round at its walking speed is a reversal but not faster than walking', () => {
  const dt = 1 / 60;
  const there = line(1000, 5, 8);
  const back = line(there.at(-1)[0] - 5, -5, 8);
  const reversals = replay('monster', [...there, ...back], dt);
  assert.ok(reversals.length >= 1);
  for (const r of reversals) {
    assert.equal(r.kind, 'monster');
    assert.ok(r.speed <= 450, `speed ${r.speed}`);
  }
});

test('a monster that is put back faster than it can walk is flagged as a snap', () => {
  const dt = 1 / 60;
  const there = line(1000, 5, 8);
  const back = [[there.at(-1)[0] - 40, 0], [there.at(-1)[0] - 45, 0]];
  const reversals = replay('monster', [...there, ...back], dt);
  assert.ok(reversals.some((r) => r.kind === 'monster' && r.speed > 450), JSON.stringify(reversals));
});

test('a hero put back by the server is a correction, one that snaps back on its own is not', () => {
  const walking = line(1000, 5, 6);
  const back = [walking.at(-1)[0] - 227, 0];
  const run = (correctionsAfter) => {
    const recorder = new MovementRecorder();
    recorder.start();
    const frames = [...walking, back, [back[0] - 5, 0], [back[0] - 10, 0]];
    const hero = character(1, 'player', 0, 0);
    frames.forEach(([x, y], i) => {
      hero.position = { x, y };
      hero.serverCorrections = i >= walking.length ? correctionsAfter : 0;
      recorder.recordFrame(0.1667, hero, []);
    });
    return recorder.stop().events.positionJumps.filter((j) => j.reversal && j.kind === 'player');
  };
  const corrected = run(1);
  const unprompted = run(0);
  assert.ok(corrected.length >= 1 && corrected.every((j) => j.serverCorrection), JSON.stringify(corrected));
  assert.ok(unprompted.length >= 1 && unprompted.every((j) => !j.serverCorrection), JSON.stringify(unprompted));
});

test('a monster taken out of view and added again under the same id starts a new unverified instance instead of a jump', () => {
  const recorder = new MovementRecorder();
  recorder.start();
  const hero = character(1, 'player', 0, 0, 0);
  let monster = character(2, 'monster', 0, 0, 3, 1);
  const walking = line(1000, 5, 6);
  for (const [x, y] of walking) { monster.position = { x, y }; recorder.recordFrame(1 / 60, hero, [monster]); }
  // Re-added: a new object placed at the server's cell, 300 units back, is a separate Character instance.
  monster = character(2, 'monster', walking.at(-1)[0] - 300, 0, 3, 1);
  recorder.recordFrame(1 / 60, hero, [monster]);
  monster.position = { x: walking.at(-1)[0] - 305, y: 0 };
  recorder.recordFrame(1 / 60, hero, [monster]);
  const summary = recorder.stop();
  assert.deepEqual(summary.events.positionJumps, []);
  assert.equal(summary.events.unverified.filter((e) => e.reason === 'new-instance' && e.id === 2).length, 1);
});

test('a rendered group.position snap is caught even when logical position is unchanged, while smooth easing is not', () => {
  const recorder = new MovementRecorder();
  recorder.start();
  const hero = character(1, 'player', 0, 0, 0);
  const monster = { ...character(2, 'monster', 1000, 0, 1, 0), group: { position: { x: 1000, y: 0 } } };
  for (let i = 0; i < 4; i++) {
    monster.group.position.x = 1000 + i * 5;
    recorder.recordFrame(1 / 60, hero, [monster]);
  }
  // Visual snap of 250 units in group.position in a single frame
  monster.group.position.x = 1265;
  recorder.recordFrame(1 / 60, hero, [monster]);
  const jumps = recorder.stop().events.positionJumps.filter((j) => j.kind === 'monster');
  assert.ok(jumps.some((j) => j.distance >= 250), JSON.stringify(jumps));
});

test('a monster reversal during a walkCatchUp frame uses the step budget so speed is not inflated above 450', () => {
  const run = (walkCatchUp) => {
    const recorder = new MovementRecorder();
    recorder.start();
    const h = character(1, 'player', 0, 0, 0);
    const m = character(7, 'monster', 3000, 6000, 1, 0);
    for (let i = 0; i < 6; i++) {
      m.position = { x: 3000 + i * 5, y: 6000 };
      recorder.recordFrame(1 / 60, h, [m], { map: 0 });
    }
    // 600 units backwards in dt=0.5 + walkCatchUp=1.5 (2.0 s total walking time = 300 u/s).
    m.position = { x: 3025 - 600, y: 6000 };
    recorder.recordFrame(0.5, h, [m], { map: 0, walkCatchUp });
    return recorder.stop().events.positionJumps;
  };
  const caught = run(1.5);
  assert.equal(caught.length, 1);
  assert.equal(caught[0].kind, 'monster');
  assert.equal(caught[0].jumpKind, 'reversal');
  assert.equal(caught[0].gap, 2);
  assert.equal(caught[0].speed, 300);
  assert.ok(caught[0].speed <= 450, `Expected catch-up reversal speed <= 450, got ${caught[0].speed}`);

  const unbuffered = run(0);
  assert.equal(unbuffered.length, 1);
  assert.equal(unbuffered[0].jumpKind, 'snap+reversal');
  assert.equal(unbuffered[0].gap, 0.5);
  assert.equal(unbuffered[0].speed, 1200);
  assert.ok(unbuffered[0].speed > 450);
});

// ----- e2e-head movement recorder suite (valid movement vs injected faults) -----

const D = 1 / 60;
/** A sample the way the recorder takes it. */
function sample(id, kind, x, y, o = {}) {
  return {
    id, name: o.name ?? (kind === 'monster' ? 'Bull Fighter' : 'hero'), kind, x, y, angle: o.angle ?? 0, action: o.action ?? 2, animTime: 0,
    pathLength: o.pathLength ?? 1, generation: o.generation ?? 1, placements: o.placements ?? 0, pathLoads: o.pathLoads ?? 1,
    goalX: 'goalX' in o ? o.goalX : x + 1000, goalY: 'goalY' in o ? o.goalY : y,
  };
}
/** Replays frames {hero?, monsters?, dt?, walkCatchUp?, map?, teleports?} through the recorder. */
function replayFrames(frames) {
  const r = new MovementRecorder();
  let time = 0;
  frames.forEach((f, frame) => {
    const dt = f.dt ?? D;
    time += dt;
    r.logs.push({
      frame, time: Math.round(time * 1000) / 1000, dt, now: null, wallDt: null, budget: dt + (f.walkCatchUp ?? 0), map: f.map ?? 0, teleports: f.teleports ?? 0,
      hero: f.hero ?? null, monsters: f.monsters ?? [],
    });
  });
  return r.summarize();
}
/** n frames of a character walking along x at `vx` per frame from x0 (same path, no change). */
const walk = (x0, vx, n, make) => Array.from({ length: n }, (_, i) => make(x0 + vx * i));
const heroSample = (x, o = {}) => sample(1, 'player', x, 5000, o);
const monsterSample = (x, o = {}) => sample(7, 'monster', x, 6000, o);
const reversalsOf = (s) => s.events.positionJumps.filter((j) => j.reversal);

test('60 FPS walk over several waypoints (new paths in the same direction): nothing flagged', () => {
  const frames = [];
  for (let leg = 0; leg < 4; leg++) frames.push(...walk(1000 + leg * 100, 5, 20, (x) => heroSample(x, { pathLoads: leg + 1, goalX: 9000 })).map((h) => ({ hero: h })));
  // legs overlap at their ends: the position goes on from where the last one stopped
  const s = replayFrames(frames.map((f, i) => ({ hero: { ...f.hero, x: 1000 + i * 5 } })));
  assert.equal(s.events.positionJumps.length, 0);
  assert.equal(s.events.turns.length, 0);
});

test('a turn by the character\'s own new goal (the player clicks behind the hero) is a turn, not a reversal', () => {
  const east = walk(1000, 5, 10, (x) => heroSample(x, { pathLoads: 1, goalX: 3000 }));
  const west = walk(1040, -5, 10, (x) => heroSample(x, { pathLoads: 2, goalX: 200 })); // new path, goal behind
  const s = replayFrames([...east, ...west].map((h) => ({ hero: h })));
  assert.deepEqual(reversalsOf(s), []);
  assert.equal(s.events.turns.length, 1);
  assert.equal(s.events.turns[0].cause, 'new-path');
});

test('a monster whose new target is behind it turns: a turn, not a reversal', () => {
  const a = walk(3000, 5, 10, (x) => monsterSample(x, { pathLoads: 1, goalX: 4000 }));
  const b = walk(3040, -5, 10, (x) => monsterSample(x, { pathLoads: 2, goalX: 2500 }));
  const s = replayFrames([...a, ...b].map((m) => ({ hero: heroSample(0, { pathLength: 0, goalX: null, goalY: null }), monsters: [m] })));
  assert.deepEqual(reversalsOf(s), []);
  assert.equal(s.events.turns.length, 1);
});

test('a monster leaving the 5 nearest for a frame or more and coming back turned is not a step to judge', () => {
  const a = walk(3000, 5, 8, (x) => monsterSample(x, { pathLoads: 1 }));
  const b = walk(3030, -5, 8, (x) => monsterSample(x, { pathLoads: 2, goalX: 2000 })); // came back moving the other way
  for (const missing of [1, 2, 30]) {
    const frames = [...a.map((m) => [m]), ...Array.from({ length: missing }, () => []), ...b.map((m) => [m])];
    const s = replayFrames(frames.map((m) => ({ hero: heroSample(0, { pathLength: 0, goalX: null, goalY: null }), monsters: m })));
    assert.deepEqual(s.events.positionJumps, [], `${missing} frames away`);
    assert.equal(s.events.unverified.filter((e) => e.reason === 'frame-gap' && e.frames === missing).length, 1, 'the gap is kept as an event');
  }
});

test('a monster back in the 5 nearest after a gap with the same path and a step back is not compared across the gap', () => {
  const a = walk(3000, 5, 8, (x) => monsterSample(x, { pathLoads: 1, goalX: 9000 }));
  const frames = [...a.map((m) => [m]), [], [], [monsterSample(3005, { pathLoads: 1, goalX: 9000 })]]; // old code compared 3035 -> 3005 as a reversal
  const s = replayFrames(frames.map((m) => ({ hero: heroSample(0, { pathLength: 0, goalX: null, goalY: null }), monsters: m })));
  assert.deepEqual(s.events.positionJumps, []);
});

test('a respawn under the same id (a new Character object) far away is not a step', () => {
  const old = walk(3000, 5, 8, (x) => monsterSample(x, { generation: 4 }));
  const fresh = walk(9000, 5, 8, (x) => monsterSample(x, { generation: 5 }));
  const s = replayFrames([...old, ...fresh].map((m) => ({ hero: heroSample(0, { pathLength: 0, goalX: null, goalY: null }), monsters: [m] })));
  assert.deepEqual(s.events.positionJumps, []);
  assert.equal(s.events.unverified.filter((e) => e.reason === 'new-instance').length, 1);
});

test('a respawn under the same id right behind the old position (a reversal for the old code) is not a reversal', () => {
  const old = walk(3000, 5, 8, (x) => monsterSample(x, { generation: 4 }));
  const fresh = walk(3030, -5, 8, (x) => monsterSample(x, { generation: 5, goalX: 2000 }));
  const s = replayFrames([...old, ...fresh].map((m) => ({ hero: heroSample(0, { pathLength: 0, goalX: null, goalY: null }), monsters: [m] })));
  assert.deepEqual(s.events.positionJumps, []);
});

test('a map change (the hero stands on another map the next frame) is not a step', () => {
  const a = walk(13000, 5, 6, (x) => heroSample(x));
  const b = walk(21000, 5, 6, (x) => ({ ...heroSample(x), y: 900 }));
  const s = replayFrames([...a.map((h) => ({ hero: h, map: 0 })), ...b.map((h) => ({ hero: h, map: 2 }))]);
  assert.deepEqual(s.events.positionJumps, []);
  assert.equal(s.events.unverified.filter((e) => e.reason === 'map-change').length, 1);
});

test('a warp on the same map (MapChanged without a map change) is a relocation, not a step or a correction', () => {
  const a = walk(13000, 5, 6, (x) => heroSample(x));
  const b = walk(14000, -5, 6, (x) => heroSample(x, { placements: 1, goalX: 1 }));
  const s = replayFrames([...a.map((h) => ({ hero: h, teleports: 0 })), ...b.map((h) => ({ hero: h, teleports: 1 }))]);
  assert.deepEqual(s.events.positionJumps, []);
  assert.equal(s.events.relocations.length, 1);
});

test('a frame the cap cut short (dt 0.5 and 1.5 s of walking made up by walkCatchUp) is not a jump; without the catch-up in its budget it is', () => {
  const a = walk(1000, 5, 6, (x) => heroSample(x));
  const caught = { hero: heroSample(1025 + 600), dt: 0.5, walkCatchUp: 1.5 }; // 600 units in 2 s: a 300 units/s walk
  const next = { hero: heroSample(1025 + 605) };
  assert.deepEqual(replayFrames([...a.map((h) => ({ hero: h })), caught, next]).events.positionJumps, []);
  const s = replayFrames([...a.map((h) => ({ hero: h })), { ...caught, walkCatchUp: 0 }, next]);
  assert.equal(s.events.positionJumps.length, 1, 'the same step against a budget of dt only');
  assert.equal(s.events.positionJumps[0].jumpKind, 'snap');
});

test('a slow frame (dt 0.1) which walks 30 units is not a jump', () => {
  const a = walk(1000, 5, 6, (x) => heroSample(x));
  const s = replayFrames([...a.map((h) => ({ hero: h })), { hero: heroSample(1025 + 30), dt: 0.1 }, { hero: heroSample(1025 + 35) }]);
  assert.deepEqual(s.events.positionJumps, []);
});

// ----- faults which must still be caught -----

test('injectBacktrack: a 5.5 unit step back to an old waypoint when a new path loads with its goal ahead is a reversal', () => {
  const a = walk(1000, 5, 8, (x) => heroSample(x, { pathLoads: 1, goalX: 3000 })); // ... 1035
  const back = heroSample(1035 - 5.5, { pathLoads: 2, goalX: 3000 }); // the new path starts at the cell behind
  const on = walk(1029.5 + 5, 5, 6, (x) => heroSample(x, { pathLoads: 2, goalX: 3000 }));
  const s = replayFrames([...a, back, ...on].map((h) => ({ hero: h })));
  const found = reversalsOf(s); // the step back, and the step forward again after it (no new path: unexplained)
  assert.equal(found.length, 2);
  assert.equal(found[0].reversalKind, 'backtrack');
  assert.equal(found[1].reversalKind, 'unexplained');
  assert.equal(found[0].cause, 'new-path');
  assert.ok(found[0].distance > 5 && found[0].distance < 6);
});

test('injectCorrection: an ObjectMoved correction in the frame a new path loads (65 units back) stays in the result as a correction', () => {
  const a = walk(1000, 5, 8, (x) => heroSample(x, { pathLoads: 1, goalX: 3000 })); // ... 1035
  const corrected = heroSample(1035 - 65, { pathLoads: 2, placements: 1, goalX: 3000 }); // placeAt and walk in one frame
  const on = walk(970 + 5, 5, 6, (x) => heroSample(x, { pathLoads: 2, placements: 1, goalX: 3000 }));
  const s = replayFrames([...a, corrected, ...on].map((h) => ({ hero: h })));
  const jump = s.events.positionJumps.find((j) => j.distance > 60);
  assert.ok(jump, 'the 65 unit step is in the result');
  assert.equal(jump.cause, 'correction');
  assert.equal(jump.reversal, true);
  assert.equal(jump.reversalKind, 'correction');
  assert.equal(reversalsOf(s).length, 1, 'the walk going on from the corrected position is not a second reversal');
});

test('injectUnexplained: a step back with no new path is a reversal', () => {
  const a = walk(1000, 5, 8, (x) => heroSample(x, { goalX: 3000 }));
  const s = replayFrames([...a, heroSample(1030, { goalX: 3000 }), ...walk(1025, 5, 4, (x) => heroSample(x, { goalX: 3000 }))].map((h) => ({ hero: h })));
  assert.equal(reversalsOf(s)[0].reversalKind, 'unexplained');
});

test('injectMonsterBacktrack: a monster (not only the hero) stepping 5 units back to an old waypoint with its goal ahead is a reversal', () => {
  const a = walk(3000, 5, 8, (x) => monsterSample(x, { pathLoads: 1, goalX: 9000 })); // ... 3035
  const b = [monsterSample(3030, { pathLoads: 2, goalX: 9000 }), ...walk(3035, 5, 5, (x) => monsterSample(x, { pathLoads: 2, goalX: 9000 }))];
  const s = replayFrames([...a, ...b].map((m) => ({ hero: heroSample(0, { pathLength: 0, goalX: null, goalY: null }), monsters: [m] })));
  assert.equal(reversalsOf(s)[0]?.reversalKind, 'backtrack');
  assert.equal(reversalsOf(s)[0]?.name, 'Bull Fighter');
});

test('injectSnap: a 35 unit forward snap in one 60 FPS frame is a jump', () => {
  const a = walk(1000, 5, 8, (x) => heroSample(x));
  const s = replayFrames([...a, heroSample(1035 + 35), heroSample(1075 + 5)].map((h) => ({ hero: h })));
  assert.equal(s.events.positionJumps.length, 1);
  assert.equal(s.events.positionJumps[0].jumpKind, 'snap');
  assert.ok(Math.abs(s.events.positionJumps[0].distance - 35) < 0.5);
});

test('injectSlowFrameSnap: a forward snap over the budget of a slow frame (dt 0.1: 45 allowed, 80 moved) is a jump', () => {
  const a = walk(1000, 5, 8, (x) => heroSample(x));
  const s = replayFrames([...a.map((h) => ({ hero: h })), { hero: heroSample(1035 + 80), dt: 0.1 }, { hero: heroSample(1120) }]);
  assert.equal(s.events.positionJumps.length, 1);
  assert.equal(s.events.positionJumps[0].jumpKind, 'snap');
});

test('a snap which is also a path change keeps its snap (the path change does not explain it away)', () => {
  const a = walk(1000, 5, 8, (x) => heroSample(x, { pathLoads: 1, goalX: 3000 }));
  const s = replayFrames([...a, heroSample(1035 + 70, { pathLoads: 2, goalX: 3000 }), heroSample(1110, { pathLoads: 2, goalX: 3000 })].map((h) => ({ hero: h })));
  assert.equal(s.events.positionJumps.length, 1);
  assert.equal(s.events.positionJumps[0].cause, 'new-path');
});

test('selectMonsterSnapJumps ignores a short non-snap reversal in < 1/60 s whose speed exceeds 450 while catching real snaps', () => {
  const noHero = () => heroSample(0, { pathLength: 0, goalX: null, goalY: null });

  // 1. Short non-snap reversal (6 units <= MIN_STEP_LIMIT 18) in a fast frame (dt = 0.008 < 1/60):
  //    speed = 750 > 450, but jumpKind is 'reversal' (not 'snap' or 'snap+reversal').
  const walkEast = walk(3000, 5, 8, (x) => monsterSample(x, { pathLoads: 1, goalX: 9000 }));
  const shortReversal = replayFrames([
    ...walkEast.map((m) => ({ hero: noHero(), monsters: [m] })),
    { hero: noHero(), monsters: [monsterSample(3035 - 6, { pathLoads: 2, goalX: 9000 })], dt: 0.008 },
  ]);
  assert.equal(shortReversal.events.positionJumps.length, 1);
  assert.equal(shortReversal.events.positionJumps[0].jumpKind, 'reversal');
  assert.ok(shortReversal.events.positionJumps[0].speed > 450);
  assert.deepEqual(selectMonsterSnapJumps(shortReversal.events.positionJumps), []);

  // 2. Real forward snap (> allowed 18) in the same < 1/60 s frame: jumpKind is 'snap' and MUST fail.
  const forwardSnap = replayFrames([
    ...walkEast.map((m) => ({ hero: noHero(), monsters: [m] })),
    { hero: noHero(), monsters: [monsterSample(3035 + 40, { pathLoads: 1, goalX: 9000 })], dt: 0.008 },
  ]);
  assert.equal(forwardSnap.events.positionJumps.length, 1);
  assert.equal(forwardSnap.events.positionJumps[0].jumpKind, 'snap');
  assert.equal(selectMonsterSnapJumps(forwardSnap.events.positionJumps).length, 1);

  // 3. Real backward snap (> allowed 18): jumpKind is 'snap+reversal' and MUST fail.
  const backwardSnap = replayFrames([
    ...walkEast.map((m) => ({ hero: noHero(), monsters: [m] })),
    { hero: noHero(), monsters: [monsterSample(3035 - 40, { pathLoads: 1, goalX: 9000 })], dt: 0.008 },
  ]);
  assert.equal(backwardSnap.events.positionJumps.length, 1);
  assert.equal(backwardSnap.events.positionJumps[0].jumpKind, 'snap+reversal');
  assert.equal(selectMonsterSnapJumps(backwardSnap.events.positionJumps).length, 1);

  // 4. Server correction (ObjectMoved) and same-map teleport do not trigger monster jump failures.
  const serverCorrection = replayFrames([
    ...walkEast.map((m) => ({ hero: noHero(), monsters: [m] })),
    { hero: noHero(), monsters: [monsterSample(3035 - 80, { placements: 1, pathLoads: 1, goalX: 9000 })], dt: 0.008 },
  ]);
  assert.equal(serverCorrection.events.positionJumps[0]?.serverCorrection, true);
  assert.deepEqual(selectMonsterSnapJumps(serverCorrection.events.positionJumps), []);

  const teleport = replayFrames([
    ...walkEast.map((m) => ({ hero: noHero(), monsters: [m], teleports: 0 })),
    { hero: noHero(), monsters: [monsterSample(3035 + 200, { placements: 1, pathLoads: 1, goalX: 9000 })], dt: 0.008, teleports: 1 },
  ]);
  assert.deepEqual(teleport.events.positionJumps, []);
  assert.deepEqual(selectMonsterSnapJumps(teleport.events.positionJumps), []);

  // 5. movement.spec.ts uses selectMonsterSnapJumps / jumpKind instead of speed > 450.
  const movementSpecSrc = fs.readFileSync(path.join(__dirname, 'e2e', 'movement.spec.ts'), 'utf8');
  assert.match(movementSpecSrc, /selectMonsterSnapJumps\(/);
  assert.doesNotMatch(movementSpecSrc, /MONSTER_TURN_MAX_SPEED|j\.speed\s*>/);
});

test('re-add drawOffset visual easing on slow frames (dt >= 0.04s) is not flagged as a snap, while genuine snaps still are', () => {
  const hero = character(1, 'player', 0, 0, 0);

  for (const dt of [0.05, 0.1, 0.1667]) {
    const recorder = new MovementRecorder();
    recorder.start();
    const blendTotal = 0.35;
    let blendLeft = blendTotal;
    const offsetStart = 300; // READD_MAX_OFFSET
    const monster = {
      ...character(7, 'monster', 3000, 6000, 1, 0),
      currentDrawOffset: { x: offsetStart, y: 0 },
      group: { position: { x: 3000 + offsetStart, y: 6000 } },
    };
    // Initial frame when re-added
    recorder.recordFrame(1 / 60, hero, [monster]);
    // Subsequent slow frames: monster walks -300 u/s while drawOffset eases from +300 to 0 over 0.35 s
    for (let i = 0; i < 8; i++) {
      blendLeft = Math.max(0, blendLeft - dt);
      const ox = offsetStart * (blendLeft / blendTotal);
      monster.position = { x: monster.position.x - 300 * dt, y: 6000 };
      monster.currentDrawOffset = { x: ox, y: 0 };
      monster.group.position = { x: monster.position.x + ox, y: 6000 };
      recorder.recordFrame(dt, hero, [monster]);
    }
    const summary = recorder.stop();
    assert.deepEqual(selectMonsterSnapJumps(summary.events.positionJumps), [], `dt=${dt} should not flag re-add easing as snap`);
  }

  // Genuine teleport/snap during active drawOffset on a slow frame (dt = 0.05s) MUST still be caught
  {
    const recorder = new MovementRecorder();
    recorder.start();
    const dt = 0.05;
    const monster = {
      ...character(7, 'monster', 3000, 6000, 1, 0),
      currentDrawOffset: { x: 200, y: 0 },
      group: { position: { x: 3200, y: 6000 } },
    };
    recorder.recordFrame(1 / 60, hero, [monster]);
    // Eases drawOffset normally (200 -> 200 * 0.30/0.35 = 171.43), but position teleports +200 units!
    const nextOx = 200 * (0.3 / 0.35);
    monster.position = { x: 3200, y: 6000 };
    monster.currentDrawOffset = { x: nextOx, y: 0 };
    monster.group.position = { x: monster.position.x + nextOx, y: 6000 };
    recorder.recordFrame(dt, hero, [monster]);
    const snaps = selectMonsterSnapJumps(recorder.stop().events.positionJumps);
    assert.equal(snaps.length, 1);
    assert.equal(snaps[0].jumpKind, 'snap');
  }

  // Sudden drop of drawOffset (e.g. unexpected clearDrawOffset) on a slow frame MUST still be caught
  {
    const recorder = new MovementRecorder();
    recorder.start();
    const dt = 0.05;
    const monster = {
      ...character(7, 'monster', 3000, 6000, 1, 0),
      currentDrawOffset: { x: 250, y: 0 },
      group: { position: { x: 3250, y: 6000 } },
    };
    recorder.recordFrame(1 / 60, hero, [monster]);
    monster.currentDrawOffset = { x: 0, y: 0 };
    monster.group.position = { x: 3000, y: 6000 };
    recorder.recordFrame(dt, hero, [monster]);
    const snaps = selectMonsterSnapJumps(recorder.stop().events.positionJumps);
    assert.equal(snaps.length, 1);
    assert.equal(snaps[0].jumpKind, 'snap');
  }
});
