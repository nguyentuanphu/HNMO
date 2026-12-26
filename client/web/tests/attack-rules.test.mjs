import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const game = (file) => import(pathToFileURL(path.resolve(here, '../public/js/game', file)).href);
const { mayAttack, pickOrder } = await game('attackRules.js');
const { Combat } = await game('combat.js');
const { Guild } = await game('guild.js');
const skillCast = await game('skillCast.js');
const { SKILL_REPLACEMENTS, masterSkillToBaseSkill } = await game('skills.js');

const player = (over = {}) => ({ id: 20, name: 'Other', kind: 'player', dead: false, cell: { x: 101, y: 100 }, ...over });
const situation = (over = {}) => ({
  heroId: 1, map: 0, ctrl: false, alt: false, buffs: null, heroState: () => 3, gens: () => 0,
  guild: () => ({ guildId: null, relationship: 0 }), heroGuildId: null, inParty: () => false,
  guildWar: null, duel: null, siegeStarted: false, ...over,
});
const buffs = (...active) => ({ has: (id, buff) => active.some(([i, b]) => i === id && b === buff) });

test('a click on a peaceful player starts no fight, with Ctrl it does', () => {
  assert.equal(mayAttack(situation(), player()), false);
  assert.equal(mayAttack(situation({ ctrl: true }), player()), true);
  assert.equal(mayAttack(situation({ ctrl: true }), player({ dead: true })), false);
  assert.equal(mayAttack(situation({ ctrl: true }), player({ id: 1 })), false);
  assert.equal(mayAttack(situation({ ctrl: true }), player({ kind: 'npc' })), false);
});

test('murderers, rival guilds, the duel opponent and Chaos Castle need no Ctrl', () => {
  assert.equal(mayAttack(situation({ heroState: () => 5 }), player()), false);
  assert.equal(mayAttack(situation({ heroState: () => 6 }), player()), true);
  assert.equal(mayAttack(situation({ guild: () => ({ guildId: 7, relationship: 2 }) }), player()), true);
  assert.equal(mayAttack(situation({ map: 18 }), player()), true);
  const duel = { enabled: true, isEnemy: (c) => c.id === 20 };
  assert.equal(mayAttack(situation({ duel }), player()), true);
  assert.equal(mayAttack(situation({ duel, ctrl: true }), player({ id: 21 })), false);
});

test('in a guild war only the enemies are attacked, monsters only in battle soccer', () => {
  const guildWar = { isEnemy: (id) => id === 20, soccer: false };
  assert.equal(mayAttack(situation({ guildWar }), player()), true);
  assert.equal(mayAttack(situation({ guildWar, ctrl: true }), player({ id: 21 })), false);
  assert.equal(mayAttack(situation({ guildWar }), player({ kind: 'monster' })), false);
  assert.equal(mayAttack(situation({ guildWar: { ...guildWar, soccer: true } }), player({ kind: 'monster' })), true);
});

test('castle siege: the other side, but not a cloaked player and not the own side', () => {
  const siege = (...active) => situation({ siegeStarted: true, buffs: buffs([1, 14], ...active) });
  assert.equal(mayAttack(siege([20, 15]), player()), true);
  assert.equal(mayAttack(siege([20, 14]), player()), false);
  assert.equal(mayAttack(siege([20, 15], [20, 18]), player()), false);
});

test('Gens battle field: the other family except the party, nobody with Alt', () => {
  const field = (over) => situation({ map: 63, gens: (id) => (id === null ? 1 : 2), ...over });
  assert.equal(mayAttack(field(), player()), true);
  assert.equal(mayAttack(field({ alt: true, ctrl: true }), player()), false);
  assert.equal(mayAttack(field({ inParty: () => true }), player()), false);
  assert.equal(mayAttack(situation({ map: 63, gens: () => 1 }), player()), false);
});

test('Illusion Temple: everybody but the party', () => {
  assert.equal(mayAttack(situation({ map: 45 }), player()), true);
  assert.equal(mayAttack(situation({ map: 45, inParty: () => true }), player()), false);
});

test('a skill cast at friends looks for a player first', () => {
  assert.deepEqual(pickOrder(2, skillCast.SkillId?.HEALING ?? 26), ['player', 'monster']);
  assert.deepEqual(pickOrder(1, null), ['monster', 'player']);
});

test('every strengthened skill is cast like the skill it grew from', () => {
  for (const [master] of SKILL_REPLACEMENTS) {
    const base = masterSkillToBaseSkill(master);
    for (let classIndex = 0; classIndex < 7; classIndex++) {
      const plan = skillCast.skillCastPlan(base, classIndex, {});
      if (!plan) continue;
      const own = skillCast.skillCastPlan(master, classIndex, {});
      assert.ok(own, `skill ${master} (from ${base}) of class ${classIndex} has no plan`);
      assert.equal(own.packet, plan.packet, `packet of ${master}`);
      assert.equal(own.friendly, plan.friendly, `friendly of ${master}`);
      assert.equal(skillCast.isPartyMemberSkill(classIndex, master), skillCast.isPartyMemberSkill(classIndex, base));
    }
    assert.equal(skillCast.skillRange(master, 6), skillCast.skillRange(base, 6), `range of ${master}`);
  }
});

function fighter(classIndex, skill) {
  const sent = [];
  const connection = { onPacket: () => () => {}, send: (_direction, name, data) => sent.push({ name, ...data }) };
  const hero = { id: 1, name: 'Hero', kind: 'player', dead: false, cell: { x: 100, y: 100 }, faceTo() {}, playOnce() {} };
  const online = {
    hero, characters: new Map(), world: { flags: new Uint16Array(256 * 256), mapNumber: 0 },
    cellNextTo: (cell) => ({ x: cell.x + 1, y: cell.y }), heroStates: new Map(),
  };
  const combat = new Combat(connection, online, { items: new Map(), equipment: () => ({}) }, classIndex, { onTargetChanged() {} });
  combat.skills = { current: () => skill, mana: () => 9999, ability: () => 9999, requirementsMet: () => true };
  return { combat, online, sent };
}

test('a player the rules protect is not attacked, and a running attack stops when the rule changes', () => {
  const { combat, online } = fighter(1, null);
  const other = player();
  online.characters.set(other.id, other);
  combat.attack(other);
  assert.equal(combat.target, null);
  let allowed = true;
  combat.mayAttack = () => allowed;
  combat.attack(other);
  assert.equal(combat.target, other);
  allowed = false;
  combat.update(0.016);
  assert.equal(combat.target, null);
});

test('Teleport Ally only goes to a member of the party', () => {
  const { combat } = fighter(0, 15);
  const other = player();
  assert.equal(combat.cast(other, other.cell), false);
  combat.inParty = () => true;
  assert.equal(combat.cast(other, other.cell), true);
  assert.equal(combat.cast(null, { x: 101, y: 100 }), false);
});

/** The game's own skill list (range, mana) from the client's data. */
async function loadSkills() {
  const { loadSkillData } = await game('skills.js');
  const originalFetch = globalThis.fetch;
  globalThis.fetch = async (url) => {
    const file = path.resolve(here, '../../src/bin/Data', decodeURIComponent(String(url)).replace(/^\/data\//, ''));
    return fs.existsSync(file) ? new Response(fs.readFileSync(file)) : new Response(null, { status: 404 });
  };
  try { assert.ok((await loadSkillData()).length > 0, 'no skills'); } finally { globalThis.fetch = originalFetch; }
}

/** Runs the frames until the cast is over. */
const frames = (combat, count = 30) => { for (let i = 0; i < count; i++) combat.update(0.05); };

test('Teleport asks the server for the clicked cell, but not out of range, into a safe zone or a wall', async () => {
  await loadSkills();
  const at = (x, y, flag = 0) => {
    const { combat, online, sent } = fighter(0, 6);
    online.world.flags[y * 256 + x] = flag;
    combat.cast(null, { x, y });
    frames(combat);
    return sent.filter((packet) => packet.name === 'EnterGateRequest');
  };
  assert.deepEqual(at(103, 101), [{ name: 'EnterGateRequest', GateNumber: 0, TeleportTargetX: 103, TeleportTargetY: 101 }]);
  assert.deepEqual(at(130, 100), [], 'too far');
  assert.deepEqual(at(103, 101, 1), [], 'a safe zone');
  assert.deepEqual(at(103, 101, 4), [], 'a wall');
});

test('Teleport Ally brings the party member next to the hero', async () => {
  await loadSkills();
  const { combat, sent } = fighter(0, 15);
  combat.inParty = () => true;
  const other = player({ cell: { x: 103, y: 100 } });
  combat.online.characters.set(other.id, other);
  combat.cast(other, other.cell);
  frames(combat);
  assert.deepEqual(sent.filter((packet) => packet.name === 'TeleportTarget'), [{ name: 'TeleportTarget', TargetId: 20, TeleportTargetX: 101, TeleportTargetY: 100 }]);
});

test('Teleport is accepted for a cell only', () => {
  const { combat } = fighter(0, 6);
  assert.equal(combat.cast(null, { x: 103, y: 100 }), true);
  assert.equal(combat.cast(null, null), false);
});

test('the guild war is known from its start to its end', () => {
  const guild = new Guild({ onPacket() {}, send() {} }, { confirm: async () => true, message() {}, nameOf: () => '', heroId: () => 1 });
  guild.players.set(20, { guildId: 7, status: 0, type: 0, relationship: 0 });
  guild.marks.set(7, { name: 'Enemy', mark: new Uint8Array(32) });
  const start = new Uint8Array(13);
  start.set([0xc1, 13, 0x62]);
  start.set(new TextEncoder().encode('Enemy'), 3);
  guild.handle(start);
  assert.equal(guild.war?.type, 0);
  assert.equal(guild.isWarEnemy(20), true);
  assert.equal(guild.isWarEnemy(21), false);
  guild.handle(new Uint8Array([0xc1, 12, 0x63, 0, 0, 0, 0, 0, 0, 0, 0, 0])); // Result and the guild's name
  assert.equal(guild.isWarEnemy(20), false);
});
