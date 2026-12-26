import test, { before, after, afterEach } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as THREE from 'three';

// A player in view who puts something on or takes it off (C1 25) and one whose transformation ring makes a monster of
// him (C2 45): real packets and the game's own model files; only the textures are not loaded.

const here = path.dirname(fileURLToPath(import.meta.url));
const data = path.resolve(here, '../../src/bin/Data');
const js = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);

function find(relative) {
  let current = data;
  for (const part of relative.split('/').filter(Boolean)) {
    const name = fs.existsSync(current) && fs.readdirSync(current).find((entry) => entry.toLowerCase() === part.toLowerCase());
    if (!name) return null;
    current = path.join(current, name);
  }
  return current;
}

const originalFetch = globalThis.fetch;
const originalWarn = console.warn;
let OnlineWorld, Combat, createPlayerCharacter, PACKETS;
before(async () => {
  globalThis.fetch = async (url) => {
    const file = find(decodeURIComponent(String(url)).replace(/^\/data\//, ''));
    return file && /\.(json|bmd)$/i.test(file) ? new Response(fs.readFileSync(file)) : new Response(null, { status: 404 });
  };
  console.warn = () => {};
  ({ OnlineWorld } = await js('game/online.js'));
  ({ Combat } = await js('game/combat.js'));
  ({ createPlayerCharacter } = await js('game/characters.js'));
  ({ PACKETS } = await js('net/packets.generated.js'));
  const { loadItemCatalog } = await js('game/items.js');
  const { loadMonsterCatalog } = await js('game/monsterData.js');
  await Promise.all([loadItemCatalog(), loadMonsterCatalog()]);
});
after(() => { globalThis.fetch = originalFetch; console.warn = originalWarn; });

const worlds = [];
afterEach(() => { for (const w of worlds.splice(0)) w.dispose(); });

const world = { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags: new Uint8Array(256 * 256), mapNumber: 0 };
const ID = 541;

async function newWorld() {
  let listener = null;
  const connection = { onPacket(fn) { listener ??= fn; return () => {}; }, send() {} };
  const hero = await createPlayerCharacter({ id: 100, name: 'Hero', bodySet: 1, equipment: {}, mapNumber: 0 });
  hero.placeAt(120, 130);
  const online = new OnlineWorld({ connection, root: new THREE.Group(), world, hero, playerId: 100 });
  worlds.push(online);
  return { online, send: (bytes) => listener(bytes) };
}

/** Writes a packet by its own description, so the test reads nothing but the layout the server uses. */
function packet(name, values, extra = 0) {
  const info = PACKETS.ServerToClient.packets[name];
  const long = info.header === 'C2' || info.header === 'C4';
  const end = Math.max(...info.fields.map((f) => f.index + (f.length ?? 1)));
  const bytes = new Uint8Array(info.length ?? end + extra);
  bytes[0] = parseInt(info.header, 16);
  if (long) { bytes[1] = bytes.length >> 8; bytes[2] = bytes.length & 0xff; bytes[3] = info.code; }
  else { bytes[1] = bytes.length; bytes[2] = info.code; }
  for (const field of info.fields) {
    const value = values[field.name];
    if (value === undefined) continue;
    if (typeof value === 'string') bytes.set(new TextEncoder().encode(value), field.index);
    else if (Array.isArray(value)) bytes.set(value, field.index);
    else if (field.type === 'ShortBigEndian') { bytes[field.index] = value >> 8; bytes[field.index + 1] = value & 0xff; }
    else if (field.type === 'ShortLittleEndian') { bytes[field.index] = value & 0xff; bytes[field.index + 1] = value >> 8; }
    else bytes[field.index] = value;
  }
  return bytes;
}

const NAKED = [1, 0, ...Array.from({ length: 7 }, () => [0xff, 0xff, 0]).flat(), 0xff, 0xff, 0xff, 0xff];
const appearance = [...NAKED, 0]; // no effects
const place = { Id: ID, CurrentPositionX: 130, CurrentPositionY: 130, TargetPositionX: 130, TargetPositionY: 130, Name: 'Friend', AppearanceAndEffects: appearance };
const asPlayer = () => packet('AddCharacterToScopeExtended', place, appearance.length);
const asMonster = (skin) => packet('AddTransformedCharacterToScopeExtended', { ...place, Skin: skin }, appearance.length);
const wears = (slot, group, number, level = 0, flags = 0) => packet('AppearanceChangedExtended',
  { ChangedPlayerId: ID, ItemSlot: slot, ItemGroup: group, ItemNumber: number, ItemLevel: level, ExcellentFlags: flags });

async function until(condition, what) {
  for (let i = 0; i < 500; i++) { if (condition()) return; await new Promise((resolve) => setTimeout(resolve, 10)); }
  assert.fail(`not in 5 s: ${what}`);
}

test('the layouts are the ones the server writes', () => {
  assert.equal(appearance.length, 28);
  const { fields, length } = PACKETS.ServerToClient.packets.AppearanceChangedExtended;
  assert.equal(length, 14);
  assert.equal(fields.find((f) => f.name === 'ItemNumber').index, 8);
  assert.equal(PACKETS.ServerToClient.packets.AddTransformedCharacterToScopeExtended.fields.find((f) => f.name === 'Skin').index, 9);
});

test('a player in view is drawn with what he puts on and without what he takes off, where he stands', async () => {
  const { online, send } = await newWorld();
  send(asPlayer());
  await until(() => online.characters.has(ID), 'the player shows');
  const plain = online.characters.get(ID);
  assert.equal(plain.equipment.rightHand ?? null, null);

  send(wears(0, 0, 3, 9, 1));
  await until(() => online.characters.get(ID) !== plain, 'the sword shows');
  const armed = online.characters.get(ID);
  assert.deepEqual({ ...armed.equipment.rightHand }, { group: 0, number: 3, glowLevel: 9, excellent: true, ancient: false, variant: 0 });
  assert.ok(armed.attachments.some((a) => a.slot === 'rightHand'), 'the sword is in his hand');
  assert.deepEqual(armed.cell, { x: 130, y: 130 });
  assert.equal(armed.name, 'Friend');
  assert.equal(online.root.children.length, 1, 'the old drawing is gone');

  send(wears(0, 0xff, 3));
  await until(() => online.characters.get(ID) !== armed, 'the sword goes');
  assert.equal(online.characters.get(ID).equipment.rightHand, null);
});

test('several changes at once end with the last look, also while the player still loads', async () => {
  const { online, send } = await newWorld();
  send(asPlayer());
  send(wears(2, 7, 1));
  send(wears(3, 8, 1));
  send(wears(3, 8, 5));
  await until(() => online.characters.get(ID)?.equipment.armor?.number === 5 && online.characters.get(ID).equipment.helm?.number === 1, 'the last look');
  await new Promise((resolve) => setTimeout(resolve, 100));
  assert.equal(online.characters.get(ID).equipment.armor.number, 5);
  assert.equal(online.root.children.length, 1);
});

test('a transformation ring makes a monster of a player, who stays a player, and back', async () => {
  const { online, send } = await newWorld();
  send(asPlayer());
  await until(() => online.characters.has(ID), 'the player shows');
  const plain = online.characters.get(ID);

  send(asMonster(2)); // the server sends him again without taking him out of view
  await until(() => online.characters.get(ID) !== plain, 'the monster shows');
  const monster = online.characters.get(ID);
  assert.equal(monster.kind, 'player');
  assert.equal(monster.transformed, true);
  assert.equal(monster.name, 'Friend');
  assert.equal(monster.monsterNumber, 2);

  send(wears(0, 0, 3)); // seen again when he is himself
  await new Promise((resolve) => setTimeout(resolve, 100));
  assert.equal(online.characters.get(ID), monster);

  send(asPlayer());
  await until(() => online.characters.get(ID) !== monster, 'he is himself again');
  assert.equal(online.characters.get(ID).transformed, false);
});

test('a player who comes into view as a monster is shown', async () => {
  const { online, send } = await newWorld();
  send(asMonster(7));
  await until(() => online.characters.get(ID)?.transformed, 'the monster shows');
  assert.equal(online.characters.get(ID).monsterNumber, 7);
});

test('one who leaves while his new look loads stays away, and a dead one is not drawn again', async () => {
  const { online, send } = await newWorld();
  send(asPlayer());
  await until(() => online.characters.has(ID), 'the player shows');
  send(wears(0, 0, 3));
  send(new Uint8Array([0xc1, 6, 0x14, 1, ID >> 8, ID & 0xff]));
  await new Promise((resolve) => setTimeout(resolve, 200));
  assert.equal(online.characters.has(ID), false);
  assert.equal(online.root.children.length, 0);

  send(asPlayer());
  await until(() => online.characters.has(ID), 'the player shows again');
  const dead = online.characters.get(ID);
  dead.dead = true;
  send(wears(0, 0, 3));
  await new Promise((resolve) => setTimeout(resolve, 200));
  assert.equal(online.characters.get(ID), dead);
});
