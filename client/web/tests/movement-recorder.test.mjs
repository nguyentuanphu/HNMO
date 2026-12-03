import test from 'node:test';
import assert from 'node:assert/strict';
import { MovementRecorder } from '../public/js/game/movementRecorder.js';

// A replay of what the recorder saw in CI and in local runs: the hero rubber-banding back on a redirect is a reversal that
// is a jump; a monster turning at its walking speed is a reversal at 300 units per second; a monster snapping is faster.
const character = (id, kind, x, y, pathLength = 3) => ({ id, name: `${kind}${id}`, kind, position: { x, y }, angle: 0, action: 15, time: 0, path: new Array(pathLength).fill(0), dead: false });

function replay(kind, positions, dt) {
  const recorder = new MovementRecorder();
  recorder.start();
  const hero = character(1, 'player', 0, 0, 0);
  for (const [x, y] of positions) {
    const subject = kind === 'player' ? character(1, 'player', x, y) : character(2, 'monster', x, y);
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
