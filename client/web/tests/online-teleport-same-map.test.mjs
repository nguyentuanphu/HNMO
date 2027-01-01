import assert from 'node:assert/strict';
import test from 'node:test';
import { OnlineWorld } from '../public/js/game/online.js';

function makeOnlineWorld(t) {
  const sent = [];
  const heroPlaced = [];
  const mapLoads = [];
  const removed = [];
  const monsterPlaced = [];

  const hero = {
    id: 1,
    name: 'Wiz',
    kind: 'player',
    cell: { x: 100, y: 100 },
    position: { x: 100, y: 100 },
    group: {},
    placeAt: (x, y) => { heroPlaced.push({ x, y }); hero.cell = { x, y }; },
    release: () => {},
  };
  const monster = {
    id: 42,
    name: 'Goblin',
    kind: 'monster',
    cell: { x: 104, y: 104 },
    position: { x: 104, y: 104 },
    group: { tag: 'm42' },
    placeAt: (x, y) => { monsterPlaced.push({ x, y }); monster.cell = { x, y }; },
    release: () => { removed.push('release:42'); },
  };

  const online = new OnlineWorld({
    connection: {
      send: (dir, name, fields) => { sent.push({ dir, name, fields }); },
      onPacket: () => () => {},
    },
    root: { remove: (obj) => { removed.push(obj?.tag ?? 'unknown'); }, add: () => {} },
    world: { heightAt: () => 0 },
    hero,
    playerId: 1,
    onMapChanged: async (map, x, y) => { mapLoads.push({ map, x, y }); },
  });
  // The ping timer of the world would keep the test process alive.
  t.after(() => online.dispose());
  online.characters.set(42, monster);
  return { online, sent, heroPlaced, mapLoads, removed, monsterPlaced };
}

test('Row 147 #1: same-map Teleport keeps monsters; real map change clears them', async (t) => {
  const { online, sent, heroPlaced, mapLoads, removed } = makeOnlineWorld(t);

  // Same-map Teleport (IsMapChange = false)
  await online.mapChanged({ IsMapChange: false, MapNumber: 0, PositionX: 110, PositionY: 112, Rotation: 0 });
  assert.equal(online.characters.has(42), true, 'monster must remain after same-map teleport');
  assert.deepEqual(heroPlaced, [{ x: 110, y: 112 }]);
  assert.equal(mapLoads.length, 0);
  assert.equal(removed.length, 0);
  assert.equal(sent.some((s) => s.name === 'ClientReadyAfterMapChange'), true);

  // Real map change (IsMapChange = true)
  await online.mapChanged({ IsMapChange: true, MapNumber: 2, PositionX: 200, PositionY: 50, Rotation: 0 });
  assert.equal(online.characters.has(42), false, 'monster must be cleared on real map change');
  assert.deepEqual(mapLoads, [{ map: 2, x: 200, y: 50 }]);
  assert.deepEqual(removed, ['m42', 'release:42']);
});

test('Row 147 #10: ObjectMoved snaps a teleporting monster immediately', (t) => {
  const { online, monsterPlaced } = makeOnlineWorld(t);
  online.moved({ ObjectId: 42, PositionX: 120, PositionY: 125 });
  assert.deepEqual(monsterPlaced, [{ x: 120, y: 125 }]);
});
