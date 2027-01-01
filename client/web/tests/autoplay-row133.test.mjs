import assert from 'node:assert/strict';
import test from 'node:test';
import { AutoPlayExtras, defaultExtrasSettings } from '../public/js/game/autoPlayExtras.js';
import { AutoPlay } from '../public/js/game/autoPlay.js';
import { initialAutoPlayConfig } from '../public/js/game/autoPlayConfig.js';

function installFakeLocalStorage() {
  const store = new Map();
  globalThis.localStorage = {
    getItem: (k) => store.get(k) ?? null,
    setItem: (k, v) => { store.set(k, String(v)); },
    removeItem: (k) => { store.delete(k); },
    clear: () => { store.clear(); },
  };
  return store;
}

function makeExtrasWorld() {
  return {
    active: () => false,
    start: () => {},
    stop: () => {},
    hero: () => ({ id: 1, name: 'H', kind: 'player', cell: { x: 100, y: 100 }, isWalking: false }),
    mapNumber: () => 0,
    mapWarpName: () => 'lorencia',
    say: () => {},
    walkTo: () => true,
    npcs: () => [],
    talkTo: () => {},
    shopOpen: () => false,
    shopItems: () => new Map(),
    buy: () => false,
    sell: () => false,
    selling: () => false,
    closeShop: () => {},
    bagItems: () => [],
    bagFull: () => false,
    healingPotions: () => 10,
    isHealingPotion: () => false,
    isKeeper: () => true,
    message: () => {},
  };
}

test('row 133: AutoPlayExtras keeps saved templates separate per character and per realm', () => {
  installFakeLocalStorage();
  const world = makeExtrasWorld();

  const aliceS6 = new AutoPlayExtras('Alice', world, 's6');
  aliceS6.save({ ...defaultExtrasSettings(), potionsToBuy: 25, preset: 'afkFarm' });

  const bobS6 = new AutoPlayExtras('Bob', world, 's6');
  assert.equal(bobS6.settings.potionsToBuy, defaultExtrasSettings().potionsToBuy);
  bobS6.save({ ...defaultExtrasSettings(), potionsToBuy: 5, preset: 'bossHunt' });

  const aliceClassic = new AutoPlayExtras('Alice', world, 'classic');
  aliceClassic.save({ ...defaultExtrasSettings(), potionsToBuy: 12, preset: 'balanced' });

  // Switch back to Alice on s6 and verify her template is intact.
  const aliceS6Again = new AutoPlayExtras('Alice', world, 's6');
  assert.equal(aliceS6Again.settings.potionsToBuy, 25);
  assert.equal(aliceS6Again.settings.preset, 'afkFarm');

  const bobS6Again = new AutoPlayExtras('Bob', world, 's6');
  assert.equal(bobS6Again.settings.potionsToBuy, 5);
  assert.equal(bobS6Again.settings.preset, 'bossHunt');

  const aliceClassicAgain = new AutoPlayExtras('Alice', world, 'classic');
  assert.equal(aliceClassicAgain.settings.potionsToBuy, 12);
  assert.equal(aliceClassicAgain.settings.preset, 'balanced');
});

test('row 133: AutoPlay wanted() ignores ancient drops on Classic even when pickAncient is true', () => {
  const makeDrop = (ancientSet) => ({
    id: 7,
    zen: 0,
    cell: { x: 100, y: 100 },
    item: { group: 7, number: 1, level: 0, durability: 10, excellent: 0, ancientSet, option: 0, luck: false, skill: false },
  });

  const makeAutoPlay = (allowAncient, filter) => {
    const conn = { send: () => {}, onPacket: () => () => {} };
    const ap = new AutoPlay(conn, {
      hero: () => ({ id: 1, name: 'H', kind: 'player', cell: { x: 100, y: 100 }, isWalking: false }),
      characters: () => [],
      drops: () => [],
      skills: () => new Set(),
      skillInfo: () => undefined,
      useSkill: () => false,
      attack: () => false,
      walkTo: () => false,
      pickUp: () => false,
      lifeShare: () => 1,
      manaShare: () => 1,
      drinkPotion: () => false,
      equipped: () => [],
      repair: () => false,
      itemName: () => 'Ancient Helm',
      isJewel: () => false,
      message: () => {},
      lootFilter: () => filter,
      allowAncient: () => allowAncient,
    });
    ap.setConfig({
      ...initialAutoPlayConfig(),
      pickAllItems: false,
      pickSelectItems: true,
      pickAncient: true,
      pickExcellent: false,
      pickJewel: false,
      pickZen: false,
    });
    return ap;
  };

  const ancientDrop = makeDrop(1);
  // Selected mode
  assert.equal(makeAutoPlay(false, 'all').wanted(ancientDrop), false);
  assert.equal(makeAutoPlay(true, 'all').wanted(ancientDrop), true);
  // Quick 'jewels' filter
  assert.equal(makeAutoPlay(false, 'jewels').wanted(ancientDrop), false);
  assert.equal(makeAutoPlay(true, 'jewels').wanted(ancientDrop), true);
});
