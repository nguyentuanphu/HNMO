import test from 'node:test';
import assert from 'node:assert/strict';
import { OnlineWorld } from '../public/js/game/online.js';
import { write } from '../public/js/net/packets.js';

test('OnlineWorld decodes ObjectMessage (C1 01) for NPCs and hero', () => {
  let listener = null;
  const connection = {
    onPacket(fn) { listener = fn; return () => {}; },
    send() {},
  };
  const fakeHero = { id: 100, name: 'Hero', kind: 'player', cell: { x: 10, y: 10 }, position: { x: 1050, y: 1050 }, update() {}, release() {} };
  const fakeNpc = { id: 371, name: 'Leo the Helper', kind: 'npc', cell: { x: 12, y: 10 }, position: { x: 1250, y: 1050 }, update() {}, release() {} };
  const world = new OnlineWorld({
    connection,
    root: { add() {}, remove() {} },
    world: { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags: new Uint8Array(256 * 256), mapNumber: 0 },
    hero: fakeHero,
    playerId: 100,
  });
  world.characters.set(371, fakeNpc);

  const seen = [];
  world.onObjectMessage = (speaker, id, message) => seen.push({ speaker, id, message });

  const npcPacket = write('ServerToClient', 'ObjectMessage', { ObjectId: 0x8000 | 371, Message: 'Good luck on your adventure!' });
  listener(npcPacket);
  const heroPacket = write('ServerToClient', 'ObjectMessage', { ObjectId: 100, Message: 'Hello!' });
  listener(heroPacket);

  assert.equal(seen.length, 2);
  assert.equal(seen[0].speaker, fakeNpc);
  assert.equal(seen[0].id, 371);
  assert.equal(seen[0].message, 'Good luck on your adventure!');
  assert.equal(seen[1].speaker, fakeHero);
  assert.equal(seen[1].id, 100);
  assert.equal(seen[1].message, 'Hello!');
  clearInterval(world.pingTimer);
});

// MapObjectOutOfScope (C1 14): the count, then each id as a big-endian short.
const outOfScope = (...ids) => new Uint8Array([0xc1, 4 + ids.length * 2, 0x14, ids.length, ...ids.flatMap((id) => [id >> 8, id & 0xff])]);

function newWorld() {
  let listener = null;
  const connection = { onPacket(fn) { listener = fn; return () => {}; }, send() {} };
  const hero = { id: 100, name: 'Hero', kind: 'player', cell: { x: 10, y: 10 }, position: { x: 1050, y: 1050 }, update() {}, release() {} };
  const world = new OnlineWorld({
    connection, root: { add() {}, remove() {} },
    world: { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags: new Uint8Array(256 * 256), mapNumber: 38 },
    hero, playerId: 100,
  });
  return { world, send: (bytes) => listener(bytes) };
}

test('the NPC type of an object id is forgotten when the object leaves, the map changes or the world is disposed', () => {
  const { world, send } = newWorld();
  try {
  const npc = (id) => ({ id, name: 'n', kind: 'npc', cell: { x: 1, y: 1 }, position: { x: 0, y: 0 }, group: {}, update() {}, release() {} });
  // Left the view (out of scope): the id may come back as another object.
  world.npcTypes.set(371, 367);
  world.characters.set(371, npc(371));
  send(outOfScope(0x8000 | 371));
  assert.equal(world.npcTypes.has(371), false, 'out of scope');
  assert.equal(world.characters.has(371), false);
  // Out of scope even when the character was never built (still pending).
  world.npcTypes.set(372, 367);
  send(outOfScope(372));
  assert.equal(world.npcTypes.has(372), false, 'out of scope, not built');
  // Another map.
  world.npcTypes.set(373, 367);
  world.characters.set(373, npc(373));
  world.clearCharacters();
  assert.equal(world.npcTypes.size, 0, 'map change');
  // Dispose.
  world.npcTypes.set(374, 367);
  world.dispose();
  assert.equal(world.npcTypes.size, 0, 'dispose');
  } finally { clearInterval(world.pingTimer); }
});
