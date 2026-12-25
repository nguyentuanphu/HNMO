import test from 'node:test';
import assert from 'node:assert/strict';
import { SocketChoice, seedOfSphere } from '../public/js/game/socketChoice.js';

const EMPTY = 0xfe, ATTACH = 12, DETACH = 13;
// Seed 3 with a level 2 sphere, and seed 21 with a level 1 sphere.
const FIRE = 53, WIND = 21;

test('nothing is chosen until the player clicks a socket', () => {
  const choice = new SocketChoice();
  choice.update(ATTACH, [FIRE, EMPTY, EMPTY]);
  assert.equal(choice.selected, null);
  assert.equal(choice.problemOfAttaching(10), 'selectSocket');
  assert.equal(choice.select(2), true);
  assert.equal(choice.problemOfAttaching(10), null);
  assert.equal(choice.selected, 2, 'the third socket, not the first');
  assert.equal(choice.select(3), false, 'the item has three sockets');
  assert.equal(choice.selected, 2);
});

test('a sphere goes only into an empty socket and each seed only once', () => {
  const choice = new SocketChoice();
  choice.update(ATTACH, [FIRE, EMPTY]);
  choice.select(0);
  assert.equal(choice.problemOfAttaching(10), 'alreadyApplied');
  choice.select(1);
  assert.equal(choice.problemOfAttaching(3), 'sameSphere', 'the same seed with another sphere level');
});

test('only a socket with a sphere can be destroyed', () => {
  const choice = new SocketChoice();
  choice.update(DETACH, [EMPTY, WIND]);
  assert.equal(choice.problemOfDestroying(), 'selectDestructible');
  choice.select(0);
  assert.equal(choice.problemOfDestroying(), 'nothingToDestroy');
  choice.select(1);
  assert.equal(choice.problemOfDestroying(), null);
});

test('another item, other sockets or the other mix clear the choice, the same ones keep it', () => {
  const choice = new SocketChoice();
  choice.update(DETACH, [WIND, FIRE]);
  choice.select(1);
  choice.update(DETACH, [WIND, FIRE]);
  assert.equal(choice.selected, 1);
  choice.update(DETACH, [WIND, EMPTY]);
  assert.equal(choice.selected, null);
  choice.select(0);
  choice.update(ATTACH, [WIND, EMPTY]);
  assert.equal(choice.selected, null);
});

test('a seed sphere has its element by the number and its option by the level', () => {
  assert.equal(seedOfSphere(12, 100, 3), 3);
  assert.equal(seedOfSphere(12, 103, 0), 21);
  assert.equal(seedOfSphere(12, 111, 2), 36, 'the second row of spheres');
  assert.equal(seedOfSphere(12, 60, 0), null, 'a seed is no sphere');
  assert.equal(seedOfSphere(14, 100, 0), null);
});
