import assert from 'node:assert/strict';
import test from 'node:test';
import { OnlineWorld } from '../public/js/game/online.js';

function deferred() {
  let resolve;
  const promise = new Promise((r) => { resolve = r; });
  return { promise, resolve };
}

test('two map changes in a row only clear changingMap and send ready for the latest warp', async () => {
  const sent = [];
  const d1 = deferred();
  const d2 = deferred();
  const loads = [d1, d2];

  const hero = {
    id: 1,
    name: 'Hero',
    kind: 'player',
    cell: { x: 100, y: 100 },
    position: { x: 100, y: 100 },
    group: {},
    placeAt: (x, y) => { hero.cell = { x, y }; },
    release: () => {},
  };

  const online = new OnlineWorld({
    connection: {
      send: (_dir, name) => { sent.push(name); },
      onPacket: () => () => {},
    },
    root: { remove: () => {}, add: () => {} },
    world: { heightAt: () => 0 },
    hero,
    playerId: 1,
    onMapChanged: async () => { await loads.shift()?.promise; },
  });

  try {
    const p1 = online.mapChanged({ IsMapChange: true, MapNumber: 2, PositionX: 10, PositionY: 10, Rotation: 0 });
    const p2 = online.mapChanged({ IsMapChange: true, MapNumber: 3, PositionX: 20, PositionY: 20, Rotation: 0 });

    // First warp finishes while second is still loading -> must NOT clear changingMap or send ready.
    d1.resolve();
    await p1;
    assert.equal(online.changingMap, true, 'changingMap must stay true until latest warp finishes');
    assert.equal(sent.filter((n) => n === 'ClientReadyAfterMapChange').length, 0);

    // Second warp finishes -> clears changingMap and sends ready once.
    d2.resolve();
    await p2;
    assert.equal(online.changingMap, false);
    assert.equal(sent.filter((n) => n === 'ClientReadyAfterMapChange').length, 1);
  } finally {
    online.dispose();
  }
});
