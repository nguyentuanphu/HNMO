import test from 'node:test';
import assert from 'node:assert/strict';
import { OnlineWorld } from '../public/js/game/online.js';

function createWorld(playerId = 42) {
  let listener = null;
  const connection = {
    onPacket(fn) { listener = fn; return () => { listener = null; }; },
    send() {},
  };
  const hero = { id: playerId, name: 'Hero' };
  const world = new OnlineWorld({
    connection,
    root: { add() {}, remove() {} },
    world: { flags: new Uint16Array(256 * 256), height: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3) },
    hero,
    playerId,
    isHero: () => false,
    onChange: () => {},
  });
  return { world, hero, emit: (bytes) => listener?.(new Uint8Array(bytes)) };
}

test('OnlineWorld handles 0x0F WeatherStatusUpdate, 0x48 ShowEffect, 0xA7 PetMode, and 0x0B MapEventState', () => {
  const { world, hero, emit } = createWorld(42);
  const events = [];
  world.onWeather = (weather, variation, rainTarget) => events.push({ kind: 'weather', weather, variation, rainTarget });
  world.onEffect = (target, playerId, effect) => events.push({ kind: 'effect', isHero: target === hero, playerId, effect });
  world.onPetMode = (pet, mode, targetId) => events.push({ kind: 'petMode', pet, mode, targetId });
  world.onMapEventState = (event, enable, enableEvent) => events.push({ kind: 'mapEvent', event, enable, enableEvent });

  // 0x0F WeatherStatusUpdate: Weather=1 (Rain), Variation=5 -> rainTarget=30
  emit([0xc1, 0x04, 0x0f, (1 << 4) | 5]);
  assert.deepEqual(world.weather, { weather: 1, variation: 5, rainTarget: 30 });

  // 0x48 ShowEffect: PlayerId=42 (0x002A big-endian), Effect=0x10 (LevelUp)
  emit([0xc1, 0x06, 0x48, 0x00, 42, 0x10]);
  assert.deepEqual(events.at(-1), { kind: 'effect', isHero: true, playerId: 42, effect: 0x10 });

  // 0xA7 PetMode: Pet=0 (DarkRaven), PetCommandMode=2 (AttackWithOwner), TargetId=0x0102 (ShortBigEndian: 0x01, 0x02)
  emit([0xc1, 0x07, 0xa7, 0x00, 0x02, 0x01, 0x02]);
  assert.deepEqual(world.petMode, { pet: 0, mode: 2, targetId: 0x0102 });

  // 0x0B MapEventState: Enable=1, Event=3 (GoldenDragon)
  emit([0xc1, 0x05, 0x0b, 0x01, 0x03]);
  assert.deepEqual(world.mapEventState, { event: 3, enable: true, enableEvent: 3 });

  // 0x0B MapEventState: Enable=0, Event=3 -> enableEvent=0
  emit([0xc1, 0x05, 0x0b, 0x00, 0x03]);
  assert.deepEqual(world.mapEventState, { event: 3, enable: false, enableEvent: 0 });
  assert.equal(events.length, 5);
  world.dispose();
});
