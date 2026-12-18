import test from 'node:test';
import assert from 'node:assert/strict';
import { OnlineWorld } from '../public/js/game/online.js';
import { Guild } from '../public/js/game/guild.js';
import { createCharacter } from '../public/js/net/session.js';
import { write } from '../public/js/net/packets.js';

const encoder = new TextEncoder();

function buildSeasonGreaterThanZeroServerMessage(type, message) {
  return write('ServerToClient', 'ServerMessage', { Type: type, Message: `000000000${message}` });
}

function buildSeasonZeroServerMessage(type, message) {
  return write('ServerToClient', 'ServerMessage', { Type: type, Message: message });
}

function buildSlideNotice(type, message) {
  const text = encoder.encode(`${message}\0`);
  const bytes = new Uint8Array(13 + text.length);
  bytes[0] = 0xc1;
  bytes[1] = bytes.length;
  bytes[2] = 0x0d;
  bytes[3] = type;
  bytes[4] = 1; // LoopCount
  // bytes[5..12] LoopDelay, Color, Speed
  bytes[9] = 0xff;
  bytes[10] = 0xff;
  bytes[11] = 0xff;
  bytes[12] = 0xff;
  bytes.set(text, 13);
  return bytes;
}

function newTestWorld() {
  let listener = null;
  const connection = {
    onPacket(fn) { listener = fn; return () => {}; },
    send() {},
  };
  const hero = { id: 100, name: 'Hero', kind: 'player', cell: { x: 10, y: 10 }, position: { x: 1050, y: 1050 }, update() {}, release() {} };
  const world = new OnlineWorld({
    connection,
    root: { add() {}, remove() {} },
    world: { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags: new Uint8Array(256 * 256), mapNumber: 0 },
    hero,
    playerId: 100,
  });
  const messages = [];
  world.onMessage = (text, kind) => messages.push({ text, kind });
  return { world, messages, emit: (bytes) => listener(bytes) };
}

for (const realm of [
  { id: 's6', season: 6 },
  { id: 's9', season: 9 },
  { id: 'arena', season: 9 },
  { id: 'classic', season: 0 },
]) {
  test(`OnlineWorld decodes 0x0D ServerMessage cleanly for realm ${realm.id} (Season ${realm.season})`, () => {
    const { world, messages, emit } = newTestWorld();
    try {
      const buildMsg = realm.season > 0 ? buildSeasonGreaterThanZeroServerMessage : buildSeasonZeroServerMessage;

      // Short message (bytes.length <= 13 in Season 0: [0xc1, 7, 0x0d, 0, 'H', 'i', 0])
      emit(buildMsg(0, 'Hi'));
      // Normal blue message longer than 13 bytes
      emit(buildMsg(1, `Name 'HostHN' blocked on ${realm.id}.`));
      // SlideNotice on Season > 0 vs GoldenCenter fallback on Season 0
      emit(realm.season > 0 ? buildSlideNotice(14, `Slide ${realm.id}`) : buildMsg(0, `Slide ${realm.id}`));

      assert.deepEqual(
        messages,
        [
          { text: 'Hi', kind: 'system' },
          { text: `Name 'HostHN' blocked on ${realm.id}.`, kind: 'system' },
          { text: `Slide ${realm.id}`, kind: 'system' },
        ],
      );
    } finally {
      clearInterval(world.pingTimer);
    }
  });

  test(`Guild decodes 0x0D GuildNotice (type 2) cleanly for realm ${realm.id}`, () => {
    let listener = null;
    const connection = { onPacket(fn) { listener = fn; return () => {}; }, send() {} };
    const guild = new Guild(connection, {
      confirm: async () => false,
      message() {},
      nameOf: () => '',
      heroId: () => 100,
    });
    const buildMsg = realm.season > 0 ? buildSeasonGreaterThanZeroServerMessage : buildSeasonZeroServerMessage;

    listener(buildMsg(2, `Raid ${realm.id}`));
    assert.deepEqual(guild.notices, [`Raid ${realm.id}`]);
  });

  test(`createCharacter failure surfaces clean 0x0D reason without 9-zero padding for realm ${realm.id}`, async () => {
    let listener = null;
    const connection = {
      onPacket(fn) { listener = fn; return () => {}; },
      async request() {
        const buildMsg = realm.season > 0 ? buildSeasonGreaterThanZeroServerMessage : buildSeasonZeroServerMessage;
        listener(buildMsg(1, `Reserved name on ${realm.id}`));
        return { Success: false };
      },
    };

    await assert.rejects(
      () => createCharacter(connection, 'HostHN', 1),
      (err) => {
        assert.equal(err.message, `The server didn't create HostHN: Reserved name on ${realm.id}`);
        return true;
      },
    );
  });
}
