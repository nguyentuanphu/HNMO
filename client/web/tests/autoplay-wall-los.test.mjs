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

test('drops target after 5 s with no answer and skips it for 15 s', () => {
  const m1 = makeMonster(1, 11, 10, 1.0); // closer, no server answer
  const m2 = makeMonster(2, 12, 10, 1.0); // farther, reachable
  const { ap, casts } = makeHarness({
    monsters: [m1, m2],
    isBlocked: () => false,
    isRanged: () => true,
  });

  // Tick every 500 ms so the 1 s attack-pause reset does not trigger.
  for (let t = 1000; t <= 5500; t += 500) ap.update(t);
  assert.equal(casts[casts.length - 1].id, 1);

  // At t=6000 (5000 ms with no answer) -> drops m1 for 15 s
  ap.update(6000);
  ap.update(6500);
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

test('allows 20 s for misses only (damage === 0), then drops target for 15 s', () => {
  const m1 = makeMonster(1, 11, 10, 1.0);
  const m2 = makeMonster(2, 12, 10, 1.0);
  const { ap, casts } = makeHarness({
    monsters: [m1, m2],
    isBlocked: () => false,
    isRanged: () => true,
  });

  ap.update(1000);
  for (let t = 1500; t <= 20500; t += 500) {
    if (t % 2000 === 0) ap.recordDamage(1, t, 0); // miss answers every 2 s
    ap.update(t);
    assert.equal(casts[casts.length - 1].id, 1, `should keep m1 at t=${t}`);
  }
  // At t=21000 (20 s of misses only) -> drops m1 and picks m2
  ap.update(21000);
  ap.update(21500);
  assert.equal(casts[casts.length - 1].id, 2);
});

test('resets no-hit clock when attack pauses longer than 3 s', () => {
  const m1 = makeMonster(1, 11, 10, 1.0);
  const m2 = makeMonster(2, 12, 10, 1.0);
  const { ap, casts } = makeHarness({
    monsters: [m1, m2],
    isBlocked: () => false,
    isRanged: () => true,
  });

  ap.update(1000);
  ap.update(2000);
  // Pause for 3.5 s (e.g. buff/heal/loot) -> clock rests
  ap.update(5500);
  for (let t = 6500; t <= 10000; t += 1000) ap.update(t);
  assert.equal(casts[casts.length - 1].id, 1);
});

test('combo gaps of 2 s still drop an unanswered target after 5 s', () => {
  const m1 = makeMonster(1, 11, 10, 1.0);
  const m2 = makeMonster(2, 12, 10, 1.0);
  const { ap, casts } = makeHarness({
    monsters: [m1, m2],
    isBlocked: () => false,
    isRanged: () => true,
  });
  // Enable combo rotation with 2 s gaps between casts (<= 3 s threshold)
  const cfg = initialAutoPlayConfig();
  cfg.huntingRange = 6;
  cfg.useCombo = true;
  cfg.skills = [17, 18, 19];
  cfg.fallbackBasicAttack = true;
  ap.setConfig(cfg);

  ap.update(1000);
  assert.equal(casts[casts.length - 1].id, 1);
  ap.update(3000); // 2 s gap -> clock keeps running
  assert.equal(casts[casts.length - 1].id, 1);
  ap.update(5000); // 2 s gap -> 4 s elapsed, still on m1
  assert.equal(casts[casts.length - 1].id, 1);
  ap.update(6000); // 5 s elapsed with no answer -> drops m1
  ap.update(7000);
  assert.equal(casts[casts.length - 1].id, 2);
});

test('keeps hitting high-HP boss when real damage hits arrive even if health bar stands still', () => {
  const boss = makeMonster(100, 11, 10, 1.0);
  const other = makeMonster(101, 12, 10, 1.0);
  const { ap, casts } = makeHarness({
    monsters: [boss, other],
    isBlocked: () => false,
    isRanged: () => true,
  });

  ap.update(1000);
  assert.equal(casts[casts.length - 1].id, 100);
  for (let t = 1500; t <= 25000; t += 500) {
    if (t % 2500 === 0) ap.recordDamage(100, t, 42);
    ap.update(t);
    assert.equal(casts[casts.length - 1].id, 100);
  }
});

test('ranged LOS shoots across NOGROUND holes while melee path avoids them', () => {
  const isWall = () => false; // no NOMOVE wall
  const isBlocked = (x, y) => x === 12 && y >= 0 && y <= 20; // NOGROUND hole across middle
  const acrossHole = makeMonster(5, 14, 10);

  const rangedWorld = {
    hero: () => ({ id: 999, kind: 'player', name: 'Elf', monsterNumber: null, dead: false, cell: { x: 10, y: 10 }, path: [], healthStatus: 1, isWalking: false, isPlayingOnce: false }),
    inSafeZone: () => false,
    monsters: () => [acrossHole],
    cast: () => true,
    attack: () => {},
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
    isWall,
    isRanged: () => true,
  };
  const apRanged = new AutoPlay(fakeConnection(), rangedWorld);
  const cfg = initialAutoPlayConfig();
  cfg.huntingRange = 6;
  cfg.skills = [24, 0, 0];
  apRanged.setConfig(cfg);
  apRanged.active = true;
  apRanged.update(1000);
  assert.deepEqual(apRanged.getTargetCell(), { x: 14, y: 10 });

  const apMelee = new AutoPlay(fakeConnection(), { ...rangedWorld, isRanged: () => false });
  apMelee.setConfig(cfg);
  apMelee.active = true;
  apMelee.update(1000);
  assert.equal(apMelee.getTargetCell(), null);
});

test('path search with 20 nearby monsters stays fast', () => {
  const wall = (x, y) => x === 12 && y >= 6 && y <= 14;
  const monsters = Array.from({ length: 20 }, (_, i) => makeMonster(200 + i, 13 + (i % 4), 6 + (i % 8)));
  const t0 = performance.now();
  let reachable = 0;
  for (const m of monsters) {
    if (hasWalkablePath({ x: 10, y: 10 }, m.cell, wall, 16)) reachable++;
  }
  const ms = performance.now() - t0;
  console.log(`PERF_20_MONSTERS_MS=${ms.toFixed(3)} reachable=${reachable}`);
  assert.ok(ms < 100, `Expected <100ms, got ${ms}ms`);
});
