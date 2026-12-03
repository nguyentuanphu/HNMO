import test from 'node:test';
import assert from 'node:assert/strict';
import { OnlineWorld } from '../public/js/game/online.js';

// The server can take a monster out of view and add it again moments later under the same id (its view handover as
// the monster and the hero cross area edges). Added again near where it was shown, it walks on from there instead
// of jumping to its cell; far away, later, another type or dead, it is placed at the server's cell as before.

const outOfScope = (...ids) => new Uint8Array([0xc1, 4 + ids.length * 2, 0x14, ids.length, ...ids.flatMap((id) => [id >> 8, id & 0xff])]);

function newWorld() {
  let listener = null;
  const connection = { onPacket(fn) { listener = fn; return () => {}; }, send() {} };
  const hero = { id: 100, name: 'Hero', kind: 'player', cell: { x: 10, y: 10 }, position: { x: 1050, y: 1050 }, update() {}, release() {} };
  const world = new OnlineWorld({
    connection, root: { add() {}, remove() {} },
    world: { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags: new Uint8Array(256 * 256), mapNumber: 0 },
    hero, playerId: 100,
  });
  return { world, send: (bytes) => listener(bytes) };
}

function monster(id, x, y) {
  const m = {
    id, name: 'Bull Fighter', kind: 'monster', dead: false, group: {}, path: [], cell: { x: 0, y: 0 }, position: { x: 0, y: 0 },
    update() {}, release() {},
    placeAt(cx, cy) { this.cell = { x: cx, y: cy }; this.position = { x: cx * 100 + 50, y: cy * 100 + 50 }; this.path = []; },
    walkStraightTo(cx, cy) { this.path = [{ x: cx, y: cy }]; },
  };
  m.placeAt(x, y);
  return m;
}

async function readd(world, send, { type = 7, again = type, shownAt = [130, 130], serverAt = [133, 130], dead = false, waitMs = 0 } = {}) {
  world.npcTypes.set(541, type);
  const before = monster(541, ...shownAt);
  before.dead = dead;
  world.characters.set(541, before);
  send(outOfScope(0x8000 | 541));
  if (waitMs) await new Promise((r) => setTimeout(r, waitMs));
  world.npcTypes.set(541, again);
  let created = null;
  await world.spawn(541, async () => (created = monster(541, 0, 0)), { x: serverAt[0], y: serverAt[1], targetX: serverAt[0], targetY: serverAt[1], rotation: 0 });
  return created;
}

test('a monster added again near where it was shown walks on from there to its cell', async () => {
  const { world, send } = newWorld();
  try {
    const m = await readd(world, send);
    assert.deepEqual(m.position, { x: 13050, y: 13050 }, 'starts where it was shown');
    assert.deepEqual(m.path, [{ x: 133, y: 130 }], 'walks to the server cell');
    assert.deepEqual(m.cell, { x: 133, y: 130 }, 'the server cell is where it is');
  } finally { clearInterval(world.pingTimer); }
});

test('far away, another type or a dead monster is placed at the server cell', async () => {
  for (const options of [{ serverAt: [140, 130] }, { again: 8 }, { dead: true }]) {
    const { world, send } = newWorld();
    try {
      const m = await readd(world, send, options);
      assert.deepEqual(m.position, { x: (options.serverAt?.[0] ?? 133) * 100 + 50, y: 13050 }, JSON.stringify(options));
      assert.deepEqual(m.path, [], JSON.stringify(options));
    } finally { clearInterval(world.pingTimer); }
  }
});

test('a monster added again after the window, or after the map changed, is placed at the server cell', async () => {
  const { world, send } = newWorld();
  try {
    const late = await readd(world, send, { waitMs: 2100 });
    assert.deepEqual(late.position, { x: 13350, y: 13050 });
    world.npcTypes.set(541, 7);
    world.characters.set(541, monster(541, 130, 130));
    send(outOfScope(0x8000 | 541));
    world.clearCharacters();
    world.npcTypes.set(541, 7);
    let m = null;
    await world.spawn(541, async () => (m = monster(541, 0, 0)), { x: 133, y: 130, targetX: 133, targetY: 130, rotation: 0 });
    assert.deepEqual(m.position, { x: 13350, y: 13050 });
  } finally { clearInterval(world.pingTimer); }
});
