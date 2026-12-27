// i498: a Rage Fighter's following hits (Beast Uppercut, Chain Drive, Dragon Kick) keep the same
// number and time on foot and while mounted, although the mounted cast shows a seated pose.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import * as THREE from 'three';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const dataDirectory = path.resolve(__dirname, '../../src/bin/Data');
const game = path.resolve(__dirname, '../public/js/game');

globalThis.fetch = async (url) => {
  const match = /^\/data\/(.+)$/.exec(String(url));
  if (!match) return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
  try {
    const buf = await readFile(path.join(dataDirectory, match[1]));
    return { ok: true, status: 200, arrayBuffer: async () => buf.buffer.slice(buf.byteOffset, buf.byteOffset + buf.byteLength) };
  } catch {
    return { ok: false, status: 404, arrayBuffer: async () => new ArrayBuffer(0) };
  }
};

const { loadSkillData } = await import(pathToFileURL(path.join(game, 'skills.js')).href);
const { Character } = await import(pathToFileURL(path.join(game, 'characters.js')).href);
const { Combat } = await import(pathToFileURL(path.join(game, 'combat.js')).href);
const { SkillId } = await import(pathToFileURL(path.join(game, 'skillCast.js')).href);
const { CharacterClass, PlayerActions: A } = await import(pathToFileURL(path.join(game, 'combatLook.js')).href);

function model() {
  const actions = Array.from({ length: 320 }, () => ({ numKeys: 10 }));
  return { group: new THREE.Group(), skeleton: { actions }, matrices: [], parts: [], pose() {}, setLight() {}, overlay() { return new THREE.Object3D(); }, release() {} };
}

const world = { heights: new Float32Array(256 * 256), light: new Float32Array(256 * 256 * 3), flags: new Uint8Array(256 * 256), mapNumber: 0 };

function run(skill, pet) {
  const hero = new Character({ id: 1, name: 'rf', model: model(), kind: 'player', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 6 });
  hero.classIndex = CharacterClass.RAGE_FIGHTER;
  hero.placeAt(120, 120);
  const target = new Character({ id: 900, name: 'm', model: model(), kind: 'monster', actions: { stop: 0, walk: 2 }, keysPerSecond: () => 6 });
  target.placeAt(121, 120);
  const items = new Map();
  if (pet) items.set(8, pet);
  items.set(0, { group: 0, number: 32 });
  const sent = [];
  const connection = { onPacket: () => () => {}, send(dir, type, payload) { sent.push({ type, payload, t: time }); } };
  const online = {
    playerId: 1, hero, characters: new Map([[900, target]]), world,
    cellNextTo: (cell) => ({ x: cell.x - 1, y: cell.y }), walkTo: () => true,
  };
  const combat = new Combat(connection, online, { items }, CharacterClass.RAGE_FIGHTER, {});
  let time = 0;
  const dt = 1 / 60;
  const accepted = combat.cast(target, target.cell, skill);
  const shown = [];
  for (let i = 0; i < 240; i++) {
    hero.update(dt, world);
    target.update(dt, world);
    combat.update();
    combat.repeatSkill = null; // one cast only: a repeat would wait for the shown pose to end
    time += dt;
    shown.push(hero.oneShot?.action ?? null);
  }
  const hits = sent.filter((s) => s.type === 'TargetedSkill').map((s) => Math.round(s.t * 1000));
  return { accepted, hits, shownAtCast: shown.find((a) => a !== null) ?? null, sent: sent.map((s) => s.type) };
}

await loadSkillData();

for (const name of ['BEAST_UPPERCUT', 'CHAIN_DRIVE', 'DRAGON_KICK']) {
  test(name + ': same number and time of hits on foot and on the Dark Horse', () => {
    const skill = SkillId[name];
    const foot = run(skill, null);
    const horse = run(skill, { group: 13, number: 4 });
    assert.equal(foot.accepted, true, name + ' cast on foot');
    assert.equal(horse.accepted, true, name + ' cast on Dark Horse');
    assert.ok(foot.hits.length >= 1, name + ' sends hits on foot: ' + foot.sent.join(','));
    assert.notEqual(horse.shownAtCast, foot.shownAtCast, name + ' shows a seated pose on the Dark Horse');
    assert.equal(horse.shownAtCast, A.ATTACK_RIDE_ATTACK_MAGIC, name + ' seated pose');
    assert.deepEqual(horse.hits, foot.hits, name + ' hit times (ms) mounted vs on foot');
  });
}
