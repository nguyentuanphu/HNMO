// Unit tests for web coverage items 211, 215, and 217:
// - 211: client/web/src/game/autoPlayExtras.ts :: stepTrip
// - 215: client/web/src/game/combatLook.ts :: basePlayerSpeeds
// - 217: client/web/src/game/combatLook.ts :: attackSpeedOverride
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const load = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);

const { PlayerActions, playerActionPlaySpeed } = await load('game/combatLook.js');
const { AutoPlayExtras } = await load('game/autoPlayExtras.js');

test('215 & 217: combatLook basePlayerSpeeds & attackSpeedOverride return expected action speeds', () => {
  // basePlayerSpeeds fallback (e.g. STOP_MALE = 1, non-walk/non-attack action)
  const stopSpeed = playerActionPlaySpeed(PlayerActions.STOP_MALE, { attackSpeed: 100, magicSpeed: 100 });
  assert.ok(stopSpeed > 0);

  // attackSpeedOverride cases
  const fist = playerActionPlaySpeed(PlayerActions.ATTACK_FIST, { attackSpeed: 100, magicSpeed: 0 });
  const fistFaster = playerActionPlaySpeed(PlayerActions.ATTACK_FIST, { attackSpeed: 300, magicSpeed: 0 });
  assert.ok(fistFaster > fist);

  const inferno = playerActionPlaySpeed(PlayerActions.SKILL_INFERNO, { attackSpeed: 0, magicSpeed: 200 });
  assert.ok(inferno > 0.6);

  const thrust = playerActionPlaySpeed(PlayerActions.SKILL_THRUST, { attackSpeed: 150, magicSpeed: 0 });
  assert.equal(thrust, 0.4 + 150 * 0.002);

  // Out-of-bounds action returns 0
  assert.equal(playerActionPlaySpeed(-1, { attackSpeed: 100, magicSpeed: 100 }), 0);
});

test('211: AutoPlayExtras stepTrip walks through town trip steps and times out after 90s', () => {
  // Minimal localStorage/window stubs for AutoPlayExtras in Node
  if (!globalThis.localStorage) {
    const store = new Map();
    globalThis.localStorage = {
      getItem: (k) => store.get(k) ?? null,
      setItem: (k, v) => store.set(k, String(v)),
      removeItem: (k) => store.delete(k),
    };
  }

  let map = 0;
  let cell = { x: 100, y: 100 };
  let shopOpen = false;
  let bought = 0;
  let sold = 0;
  const messages = [];
  const says = [];
  const walks = [];

  const world = {
    active: () => false,
    hero: () => ({ dead: false, isWalking: false, cell, level: 400, hp: 1000, maxHp: 1000, mp: 500, maxMp: 500, sd: 500, maxSd: 500, ag: 100, maxAg: 100 }),
    mapNumber: () => map,
    say: (t) => { says.push(t); },
    walkTo: (c) => { walks.push(c); cell = c; },
    stop: () => undefined,
    start: () => undefined,
    message: (m) => { messages.push(m); },
    npcs: () => [{ monsterNumber: 253, cell: { x: 127, y: 86 } }],
    shopOpen: () => shopOpen,
    openShop: () => undefined,
    talkTo: () => { shopOpen = true; },
    closeShop: () => { shopOpen = false; },
    selling: () => false,
    bagItems: () => [[0, { group: 0, number: 0 }]],
    bagFull: () => false,
    isKeeper: () => false,
    isHealingPotion: (i) => i.group === 14 && i.number === 3,
    isManaPotion: () => false,
    healingPotions: () => bought,
    manaPotions: () => 0,
    shopItems: () => new Map([[0, { group: 14, number: 3 }]]),
    sell: () => { sold++; },
    buy: () => { bought++; },
    useItem: () => undefined,
    attacking: () => false,
    skills: () => [],
    castSkill: () => undefined,
    partyMembers: () => [],
    groundItems: () => [],
    pickUp: () => undefined,
    zen: () => 100000,
    accountTier: () => 'free',
    onStateChange: () => undefined,
  };

  const extras = new AutoPlayExtras('TestHero', world);
  extras.setPolicy(JSON.stringify({ enabled: true, isVip: true, vipLevel: 2 }));
  extras.settings.sellJunk = true;
  extras.settings.potionsToBuy = 1;

  // Start a town trip (map 2 -> warps to Lorencia 0, walks to seller, talks, sells junk, buys potion)
  map = 2;
  extras.goToTown(1000);
  extras.update(16_000); // warpToTown says /move lorencia (due 15_000)
  assert.ok(says.some((s) => s.includes('/move lorencia')));

  map = 0;
  extras.update(17_000); // transitions warpToTown -> walkToSeller
  extras.update(20_000); // walks to seller
  assert.ok(walks.length >= 1);
  extras.update(21_000); // arrives -> talk
  extras.update(25_000); // talks to seller -> shopOpen = true
  extras.update(26_000); // transitions talk -> sell
  extras.update(27_000); // sells junk
  assert.equal(sold, 1);

  // Now simulate a timeout in stepTrip (> 90_000 since step transition at 26_000)
  extras.update(120_000);
  assert.ok(messages.some((m) => /took too long/i.test(m)));
});
