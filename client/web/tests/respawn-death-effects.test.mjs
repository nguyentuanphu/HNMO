// A player character that dies and respawns (dead = false, e.g. after 5 s in the Arena) must be
// restored to full visibility, opacity and ground height by DeathEffects, and able to die again.
import test, { afterEach } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { DeathEffects } from '../public/js/game/combatEffects.js';
import { OnlineWorld } from '../public/js/game/online.js';
import { Character } from '../public/js/game/characters.js';
import { MonsterActions } from '../public/js/game/combatLook.js';

const worlds = [];
afterEach(() => { for (const w of worlds.splice(0)) clearInterval(w.pingTimer); });

function makeCharacter(id, kind = 'monster') {
  const releases = { count: 0 };
  const model = {
    group: new THREE.Group(),
    skeleton: { actions: [{ numKeys: 1 }] },
    matrices: [],
    parts: [],
    pose() {},
    setLight() {},
    overlay() { return new THREE.Object3D(); },
    release() { releases.count++; },
  };
  const character = new Character({ id, name: `${kind}${id}`, model, kind, actions: { stop: 0, walk: 2 }, keysPerSecond: () => 6 });
  return { character, releases };
}

function makeOnlineWorld() {
  const root = new THREE.Group();
  const world = { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags: new Uint8Array(256 * 256), mapNumber: 0 };
  const connection = { onPacket() { return () => {}; }, send() {} };
  const { character: hero } = makeCharacter(100, 'player');
  hero.placeAt(120, 130);
  const effectCalls = [];
  let changeCalls = 0;
  const online = new OnlineWorld({ connection, root, world, hero, playerId: 100, onChange: () => { changeCalls++; } });
  online.onEffects = (id, effects) => effectCalls.push({ id, effects });
  worlds.push(online);
  return { online, root, hero, effectCalls, getChangeCalls: () => changeCalls };
}

const placement = (x, y) => ({ x, y, targetX: x, targetY: y, rotation: 0 });

test('a respawned hero is restored to visible, full opacity and ground height after DeathEffects fade and vanish', () => {
  const root = new THREE.Group();
  const group = new THREE.Group();
  const material = new THREE.MeshBasicMaterial({ opacity: 1, transparent: false });
  const mesh = new THREE.Mesh(new THREE.BoxGeometry(1, 1, 1), material);
  group.add(mesh);
  group.position.set(6300, 2700, 130);
  root.add(group);

  const hero = {
    dead: true,
    group,
    oneShot: null,
    time: 0,
    model: { skeleton: { actions: [{ numKeys: 1 }] }, matrices: [] },
  };

  const deaths = new DeathEffects(root);
  deaths.died(hero, null);

  // 4.5 seconds of death (inside the Arena's 5 s respawn wait): the body has faded, sunk and vanished.
  for (let i = 0; i < 45; i++) deaths.update(0.1);
  assert.equal(hero.group.visible, false);
  assert.ok(material.opacity < 0.15);

  // Respawn packet (C1 F3 04) arrives: hero.dead becomes false and DeathEffects ticks (or revived is called).
  hero.dead = false;
  deaths.update(1 / 60);

  assert.equal(hero.group.visible, true);
  assert.equal(material.opacity, 1);
  assert.equal(material.transparent, false);
  assert.equal(hero.group.position.z, 130);
});

test('vanished dead monsters are removed from OnlineWorld, detached, and released exactly once', async () => {
  const env = makeOnlineWorld();
  const deaths = new DeathEffects(env.root, {
    onDespawn: (id, character) => { env.online.removeDead(id, character); },
  });

  const count = 50;
  const spawned = [];
  for (let i = 1; i <= count; i++) {
    const id = 200 + i;
    env.online.npcTypes.set(id, 43);
    const entry = makeCharacter(id, 'monster');
    await env.online.spawn(id, async () => entry.character, placement(130 + (i % 10), 130 + Math.floor(i / 10)));
    entry.character.dead = true;
    deaths.died(entry.character, 43);
    spawned.push({ id, ...entry });
  }
  assert.equal(env.online.characters.size, count);

  const changesBefore = env.getChangeCalls();
  for (let i = 0; i < 45; i++) deaths.update(0.1);

  assert.equal(env.online.characters.size, 0, 'OnlineWorld.characters stays bounded at 0 after vanish');
  assert.equal(env.online.npcTypes.size, 0, 'npcTypes cleared for despawned monsters');
  assert.equal(deaths.dying.size, 0, 'DeathEffects.dying stays bounded at 0 after vanish');
  assert.equal(env.getChangeCalls() - changesBefore, count, 'onChange called once per despawn');
  assert.equal(env.effectCalls.length, count, 'onEffects(id, null) called once per despawn');
  for (const { id, character, releases } of spawned) {
    assert.equal(character.group.parent, null, `monster ${id} detached from root`);
    assert.equal(releases.count, 1, `monster ${id} released exactly once`);
  }
});

test('removeDead guards ID reuse and live entities, and DeathEffects never despawns dead players', async () => {
  const env = makeOnlineWorld();
  const despawnCalls = [];
  const deaths = new DeathEffects(env.root, {
    onDespawn: (id, character) => {
      despawnCalls.push({ id, character });
      env.online.removeDead(id, character);
    },
  });

  // Dead monster replaced by a new live monster sharing the same id before vanish completes.
  const id = 541;
  env.online.npcTypes.set(id, 43);
  const oldEntry = makeCharacter(id, 'monster');
  await env.online.spawn(id, async () => oldEntry.character, placement(140, 140));
  oldEntry.character.dead = true;
  deaths.died(oldEntry.character, 43);

  const liveEntry = makeCharacter(id, 'monster');
  env.online.npcTypes.set(id, 78);
  await env.online.spawn(id, async () => liveEntry.character, placement(141, 140));

  // Direct identity and dead guards.
  assert.equal(env.online.removeDead(id, oldEntry.character), false, 'stale dead reference must not evict replacement');
  assert.equal(env.online.removeDead(id, liveEntry.character), false, 'live entity must not be removed by removeDead');
  assert.equal(env.online.characters.get(id), liveEntry.character);
  assert.equal(liveEntry.character.group.parent, env.root);
  assert.equal(env.online.npcTypes.get(id), 78);
  assert.equal(liveEntry.releases.count, 0);

  // Even if an old dead monster's group remained attached when vanish ran, removeDead leaves the live replacement intact.
  const staleEntry = makeCharacter(id, 'monster');
  staleEntry.character.dead = true;
  env.root.add(staleEntry.character.group);
  deaths.died(staleEntry.character, 43);
  for (let i = 0; i < 45; i++) deaths.update(0.1);
  assert.equal(env.online.characters.get(id), liveEntry.character);
  assert.equal(liveEntry.character.group.parent, env.root);
  assert.equal(env.online.npcTypes.get(id), 78);
  assert.equal(liveEntry.releases.count, 0);
  assert.equal(staleEntry.releases.count, 0, 'removeDead must not release a non-owned stale instance');

  // Dead players stay visible in OnlineWorld until OutOfScope or respawn.
  despawnCalls.length = 0;
  const playerId = 600;
  const playerEntry = makeCharacter(playerId, 'player');
  await env.online.spawn(playerId, async () => playerEntry.character, placement(150, 150));
  playerEntry.character.dead = true;
  deaths.died(playerEntry.character, null);
  for (let i = 0; i < 45; i++) deaths.update(0.1);
  assert.equal(despawnCalls.length, 0, 'dead player must not trigger onDespawn');
  assert.equal(env.online.characters.get(playerId), playerEntry.character);
  assert.equal(playerEntry.character.group.parent, env.root);
  assert.equal(playerEntry.releases.count, 0);
});

test('the ice monster bursts where it died, although vanishing hands it back for the next monster', () => {
  const root = new THREE.Group();
  const { character } = makeCharacter(700, 'monster');
  root.add(character.group);
  character.placeAt(150, 160);
  character.dead = true;
  character.oneShot = { action: MonsterActions.DIE, hold: true };
  character.time = 1;
  const diedAt = character.position.clone();

  const piecesAt = [];
  let despawned = 0;
  const deaths = new DeathEffects(root, {
    heightAt: (x, y) => { piecesAt.push({ x, y }); return 0; },
    onDespawn: (_id, gone) => { despawned++; gone.placeAt(10, 10); },
  });
  deaths.died(character, 22);
  deaths.dying.get(character).look = {
    slot: 'MONSTER_MODEL_ICE_MONSTER', playerModel: false, headBone: 0, bloodDone: false, deathEffectArmed: false, parts: [],
  };

  deaths.update(1 / 60); // bursts
  deaths.update(1 / 60); // the pieces fly
  assert.equal(despawned, 1);
  assert.ok(piecesAt.length > 0, 'the ice pieces are there');
  for (const { x, y } of piecesAt) {
    assert.ok(Math.hypot(x - diedAt.x, y - diedAt.y) < 200, `a piece at ${x}, ${y} is far from the monster's place`);
  }
});
