import test from 'node:test';
import assert from 'node:assert/strict';
import { SpeechBalloons, balloonLifetimeMs } from '../public/js/game/speechBalloons.js';

test('a balloon lasts 160 + 2 * length ticks of 40 ms (the desktop AddChat)', () => {
  assert.equal(balloonLifetimeMs(''), 6400);
  assert.equal(balloonLifetimeMs('Hello'), 6400 + 10 * 40);
  const balloons = new SpeechBalloons();
  const npc = { name: 'Marlon' };
  balloons.show(npc, '  Welcome!  ', 1000);
  const [info] = balloons.list(1000);
  assert.equal(info.text, 'Welcome!');
  assert.equal(info.remainingMs, balloonLifetimeMs('Welcome!'));
  balloons.prune(1000 + balloonLifetimeMs('Welcome!'));
  assert.equal(balloons.has(npc), false);
  assert.deepEqual(balloons.list(1000 + 99999), []);
});

test('a second line goes under the first (two at most); an empty one or no speaker is ignored', () => {
  const balloons = new SpeechBalloons();
  const npc = {};
  balloons.show(npc, 'one', 0);
  balloons.show(npc, 'two', 100);
  balloons.show(npc, 'three', 200);
  assert.deepEqual(balloons.get(npc).lines, ['two', 'three']);
  balloons.show(npc, '   ', 300);
  balloons.show(null, 'x', 300);
  assert.equal(balloons.list(300).length, 1);
  // after expiry a new line starts fresh
  balloons.show(npc, 'late', 100000);
  assert.deepEqual(balloons.get(npc).lines, ['late']);
});

test('clear() drops every balloon (the map changed)', () => {
  const balloons = new SpeechBalloons();
  const npc = {};
  balloons.show(npc, 'hi', 0);
  balloons.clear();
  assert.equal(balloons.has(npc), false);
  assert.deepEqual(balloons.list(0), []);
});
