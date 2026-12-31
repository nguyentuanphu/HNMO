import test from 'node:test';
import assert from 'node:assert/strict';
import { AutoPlay, isBossMonster } from '../public/js/game/autoPlay.js';
import { defaultAutoPlayConfig } from '../public/js/game/autoPlayConfig.js';
import { AutoPlayExtras, defaultPolicy } from '../public/js/game/autoPlayExtras.js';

function makeMonster(id, monsterNumber, x, y, name = 'Quái vật') {
  return {
    id,
    kind: 'monster',
    name,
    monsterNumber,
    dead: false,
    cell: { x, y },
    path: [],
    healthStatus: 1,
  };
}

function makeTestHarness(monsters) {
  const attacked = [];
  const hero = { id: 1, kind: 'player', name: 'Hero', monsterNumber: null, dead: false, cell: { x: 100, y: 100 }, path: [], healthStatus: 1 };
  const world = {
    hero: () => hero,
    inSafeZone: () => false,
    monsters: () => monsters,
    cast: (_skill, target) => { attacked.push(target.id); return true; },
    attack: (target) => { attacked.push(target.id); },
    busy: () => false,
    skillUsable: () => true,
    knowsSkill: () => true,
    castSupport: () => false,
    actionBusy: () => false,
    hasBuff: () => false,
    party: () => [],
    life: () => 100,
    maxLife: () => 100,
    money: () => 1000,
    drinkHealingPotion: () => false,
    drops: () => [],
    pickUp: () => {},
    pickingUp: () => false,
    walkTo: () => true,
    worn: () => [],
    repair: () => {},
    itemName: () => '',
    isJewel: () => false,
    message: () => {},
  };
  const autoPlay = new AutoPlay({ onPacket: () => {} }, world);
  const cfg = defaultAutoPlayConfig();
  cfg.huntingRange = 6;
  cfg.skills = [1, 0, 0];
  autoPlay.setConfig(cfg);
  autoPlay.start(0);
  return { autoPlay, attacked };
}

function makeExtras(autoPlay, hubAllowed) {
  const policy = defaultPolicy();
  policy.enabled = true;
  policy.features.bossFocus = { mode: 3, allowed: hubAllowed, vipRequired: false, requiredVipLevel: 0 };
  const extras = new AutoPlayExtras('Hero', {
    heroCell: () => ({ x: 100, y: 100 }),
    inSafeZone: () => false,
    mapNumber: () => 0,
    vipLevel: () => 3,
    isClassicSeason: () => false,
    bagFreeSlots: () => 10,
    bagSummary: () => ({}),
    moveBagItem: () => true,
    npcStoreOpen: () => false,
    npcs: () => [],
    talkToNpc: () => {},
    sellNpcItem: () => {},
    buyNpcItem: () => {},
    closeNpcStore: () => {},
    walkTo: () => true,
    stop: () => {},
    warpTo: () => {},
    sendChat: () => {},
    message: () => {},
    applyUltimateHooks: (hooks) => autoPlay.setUltimateHooks(hooks),
  });
  extras.setPolicy(JSON.stringify(policy));
  extras.save({ ...extras.settings, bossFocus: true });
  return extras;
}

test('bossFocus ON prioritizes boss monsterNumber in hunting range over closer normal monster (even with Vietnamese name)', () => {
  const normalNear = makeMonster(10, 2, 101, 100, 'Rồng Đỏ'); // normal monster number, misleading name
  const bossInRange = makeMonster(20, 561, 105, 100, 'Nữ Vương Medusa'); // Medusa (561) within range 6
  const { autoPlay, attacked } = makeTestHarness([normalNear, bossInRange]);
  makeExtras(autoPlay, true);

  assert.equal(isBossMonster(normalNear), false);
  assert.equal(isBossMonster(bossInRange), true);

  autoPlay.update(1000);
  assert.equal(attacked[0], bossInRange.id);
});

test('bossFocus OFF picks closer normal monster over farther boss', () => {
  const normalNear = makeMonster(10, 2, 101, 100, 'Budgemon');
  const bossInRange = makeMonster(20, 561, 105, 100, 'Medusa');
  const { autoPlay, attacked } = makeTestHarness([normalNear, bossInRange]);
  const extras = makeExtras(autoPlay, true);
  extras.save({ ...extras.settings, bossFocus: false });

  autoPlay.update(1000);
  assert.equal(attacked[0], normalNear.id);
});

test('bossFocus not allowed by Hub ignores bossFocus=true and picks closer normal monster', () => {
  const normalNear = makeMonster(10, 2, 101, 100, 'Budgemon');
  const bossInRange = makeMonster(20, 561, 105, 100, 'Medusa');
  const { autoPlay, attacked } = makeTestHarness([normalNear, bossInRange]);
  makeExtras(autoPlay, false); // Hub disallowed

  autoPlay.update(1000);
  assert.equal(attacked[0], normalNear.id);
});
