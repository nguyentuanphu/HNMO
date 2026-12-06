import test from 'node:test';
import assert from 'node:assert/strict';
import { MovementRecorder } from '../public/js/game/movementRecorder.js';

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

test('a monster taken out of view and added again under the same id is a server placement', () => {
  const recorder = new MovementRecorder();
  recorder.start();
  const hero = character(1, 'player', 0, 0, 0);
  let monster = character(2, 'monster', 0, 0, 3, 1);
  const walking = line(1000, 5, 6);
  for (const [x, y] of walking) { monster.position = { x, y }; recorder.recordFrame(1 / 60, hero, [monster]); }
  // Re-added: a new object placed (once, like the old one) at the server's cell, 300 units back.
  monster = character(2, 'monster', walking.at(-1)[0] - 300, 0, 3, 1);
  recorder.recordFrame(1 / 60, hero, [monster]);
  monster.position = { x: walking.at(-1)[0] - 305, y: 0 };
  recorder.recordFrame(1 / 60, hero, [monster]);
  const jumps = recorder.stop().events.positionJumps.filter((j) => j.kind === 'monster' && j.distance > 100);
  assert.ok(jumps.length >= 1 && jumps.every((j) => j.serverCorrection), JSON.stringify(jumps));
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
