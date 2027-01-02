import test from 'node:test';
import assert from 'node:assert/strict';
import { AutoPlay, hasLineOfSight, hasWalkablePath } from '../public/js/game/autoPlay.js';
import { initialAutoPlayConfig } from '../public/js/game/autoPlayConfig.js';

function fakeConnection() {
  const listeners = [];
  return {
    onPacket(fn) { listeners.push(fn); },
    send() {},
    sendBytes() {},
  };
}

function makeMonster(id, x, y, hp = 1.0) {
  return {
    id,
    kind: 'monster',
    name: `Mon${id}`,
    monsterNumber: 1,
    dead: false,
    cell: { x, y },
    path: [],
    healthStatus: hp,
    isWalking: false,
    isPlayingOnce: false,
  };
}

function makeHarness({ monsters, isBlocked, isRanged }) {
  const hero = {
    id: 999,
    kind: 'player',
    name: 'Hero',
    monsterNumber: null,
    dead: false,
    cell: { x: 10, y: 10 },
    path: [],
    healthStatus: 1,
    isWalking: false,
    isPlayingOnce: false,
  };
  const casts = [];
  const attacks = [];
  const world = {
    hero: () => hero,
    inSafeZone: () => false,
    monsters: () => monsters,
    cast: (skill, target) => { casts.push({ skill, id: target.id }); return true; },
    attack: (target) => { attacks.push(target.id); },
    busy: () => false,
    skillUsable: () => true,
    knowsSkill: () => true,
    castSupport: () => false,
    actionBusy: () => false,
    hasBuff: () => false,
    party: () => [],
    life: () => 100,
    maxLife: () => 100,
    money: () => 100000,
    drinkHealingPotion: () => false,
    drops: () => [],
    pickUp: () => {},
    pickingUp: () => false,
    walkTo: () => true,
    worn: () => [],
    repair: () => {},
    itemName: () => 'Item',
    isJewel: () => false,
    message: () => {},
    isBlocked,
    isRanged,
  };
  const ap = new AutoPlay(fakeConnection(), world);
  const cfg = initialAutoPlayConfig();
  cfg.huntingRange = 6;
  cfg.skills = [17, 0, 0];
  cfg.fallbackBasicAttack = true;
  ap.setConfig(cfg);
  ap.active = true;
  return { ap, hero, casts, attacks };
}

test('hasLineOfSight blocks walls between hero and monster', () => {
  const wall = (x, y) => x === 12 && y >= 8 && y <= 12;
  assert.equal(hasLineOfSight({ x: 10, y: 10 }, { x: 14, y: 10 }, wall), false);
  assert.equal(hasLineOfSight({ x: 10, y: 10 }, { x: 10, y: 14 }, wall), true);
});

test('hasWalkablePath skips targets enclosed behind walls', () => {
  // Full sealed box around (14, 10)
  const wall = (x, y) => (x === 13 || x === 15) && y >= 9 && y <= 11
    || (y === 9 || y === 11) && x >= 13 && x <= 15;
  assert.equal(hasWalkablePath({ x: 10, y: 10 }, { x: 14, y: 10 }, wall, 16), false);
  assert.equal(hasWalkablePath({ x: 10, y: 10 }, { x: 10, y: 13 }, wall, 16), true);
});

test('picks open monster when closer monster is behind a wall (ranged & melee)', () => {
  const wall = (x, y) => x === 12 && y >= 0 && y <= 20;
  const behindWall = makeMonster(1, 13, 10); // dist 3, blocked
  const inOpen = makeMonster(2, 10, 14);     // dist 4, open

  const ranged = makeHarness({ monsters: [behindWall, inOpen], isBlocked: wall, isRanged: () => true });
  ranged.ap.update(1000);
  assert.equal(ranged.casts.length, 1);
  assert.equal(ranged.casts[0].id, 2);

  const melee = makeHarness({ monsters: [behindWall, inOpen], isBlocked: wall, isRanged: () => false });
  melee.ap.update(1000);
  assert.equal(melee.casts.length, 1);
  assert.equal(melee.casts[0].id, 2);
});

test('stays calm when only monster is behind a wall, then attacks once it moves into the open', () => {
  const wall = (x, y) => x === 12 && y >= 0 && y <= 20;
  const mon = makeMonster(1, 13, 10);
  const { ap, casts } = makeHarness({ monsters: [mon], isBlocked: wall, isRanged: () => true });

  ap.update(1000);
  assert.equal(casts.length, 0);
  assert.equal(ap.getTargetCell(), null);

  // Monster walks out into the open
  mon.cell = { x: 11, y: 11 };
  ap.update(2000);
  assert.equal(casts.length, 1);
  assert.equal(casts[0].id, 1);
});

test('drops target after 5 s with no damage and skips it for 15 s', () => {
  const m1 = makeMonster(1, 11, 10, 1.0); // closer, takes no damage
  const m2 = makeMonster(2, 12, 10, 1.0); // farther, reachable
  const { ap, casts } = makeHarness({
    monsters: [m1, m2],
    isBlocked: () => false,
    isRanged: () => true,
  });

  // Start attacking m1 at t=1000
  ap.update(1000);
  assert.equal(casts[casts.length - 1].id, 1);

  // Still no damage at t=5999 -> still on m1
  ap.update(5999);
  assert.equal(casts[casts.length - 1].id, 1);

  // At t=6000 (5000 ms elapsed without HP drop) -> drops m1 for 15 s
  ap.update(6000);
  ap.update(6100);
  assert.equal(casts[casts.length - 1].id, 2);

  // Kill m2 so only m1 remains: at t=20500 (14.5 s later) m1 is still excluded
  m2.dead = true;
  const before = casts.length;
  ap.update(20500);
  assert.equal(casts.length, before);

  // At t=21100 (15.1 s after drop) m1 is eligible again
  ap.update(21100);
  assert.equal(casts.length, before + 1);
  assert.equal(casts[casts.length - 1].id, 1);
});
