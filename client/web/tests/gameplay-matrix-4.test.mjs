// Regression tests for GAME-110-ITEMS-DROPS-MATRIX-4:
// IOL-007 (0xF3 0x03 CharacterInformationExtended refreshes stats & levelUpPoints without relog)
// IOL-008 (0x2C FruitConsumptionResponse updates stats & fruit counters in CharacterStats)
import test from 'node:test';
import assert from 'node:assert/strict';

const { CharacterStats } = await import('../public/js/game/stats.js');
const { write } = await import('../public/js/net/packets.js');

test('IOL-007: 0xF3 0x03 refreshes base stats and levelUpPoints without relog', () => {
  let receive;
  const stats = new CharacterStats({ onPacket: (listener) => { receive = listener; return () => {}; } }, 400, {
    Strength: 500,
    Agility: 400,
    Vitality: 300,
    Energy: 200,
    Leadership: 100,
    LevelUpPoints: 10,
    UsedFruitPoints: 12,
  });
  let changes = 0;
  stats.onChange((change) => { if (change === 'stats') changes++; });

  const pkt = write('ServerToClient', 'CharacterInformationExtended', {
    X: 125,
    Y: 125,
    MapId: 0,
    CurrentExperience: 1000n,
    ExperienceForNextLevel: 2000n,
    LevelUpPoints: 1390,
    Strength: 28,
    Agility: 20,
    Vitality: 25,
    Energy: 10,
    Leadership: 0,
    CurrentHealth: 110,
    MaximumHealth: 110,
    CurrentMana: 20,
    MaximumMana: 20,
    CurrentShield: 50,
    MaximumShield: 50,
    CurrentAbility: 30,
    MaximumAbility: 30,
    Money: 50000,
    HeroState: 3,
    Status: 0,
    UsedFruitPoints: 0,
    MaxFruitPoints: 100,
    UsedNegativeFruitPoints: 0,
    MaxNegativeFruitPoints: 100,
    AttackSpeed: 10,
    MagicSpeed: 10,
    MaximumAttackSpeed: 200,
    InventoryExtensions: 0,
    Resets: 1,
    MapDiscriminator: 0,
  });

  receive(pkt);

  assert.equal(stats.strength, 28);
  assert.equal(stats.agility, 20);
  assert.equal(stats.vitality, 25);
  assert.equal(stats.energy, 10);
  assert.equal(stats.leadership, 0);
  assert.equal(stats.levelUpPoints, 1390);
  assert.equal(stats.usedFruitPoints, 0);
  assert.equal(changes, 1);
});

test('IOL-008: 0x2C FruitConsumptionResponse updates stat and fruit point counters', () => {
  let receive;
  const stats = new CharacterStats({ onPacket: (listener) => { receive = listener; return () => {}; } }, 100, {
    Strength: 100,
    Agility: 50,
    Vitality: 40,
    Energy: 30,
    Leadership: 20,
    LevelUpPoints: 5,
    UsedFruitPoints: 1,
    UsedNegativeFruitPoints: 0,
  });
  let changes = 0;
  stats.onChange((change) => { if (change === 'stats') changes++; });

  // Add +3 Strength (StatType 3, Result 0x00)
  receive(write('ServerToClient', 'FruitConsumptionResponse', { Result: 0x00, StatPoints: 3, StatType: 3 }));
  assert.equal(stats.strength, 103);
  assert.equal(stats.usedFruitPoints, 4);
  assert.equal(stats.levelUpPoints, 5);

  // Minus -2 Energy (StatType 0, Result 0x03)
  receive(write('ServerToClient', 'FruitConsumptionResponse', { Result: 0x03, StatPoints: 2, StatType: 0 }));
  assert.equal(stats.energy, 28);
  assert.equal(stats.usedNegativeFruitPoints, 2);
  assert.equal(stats.levelUpPoints, 7);

  // Cash shop reset fruit -5 Agility (StatType 2, Result 0x06): does not increment usedNegativeFruitPoints
  receive(write('ServerToClient', 'FruitConsumptionResponse', { Result: 0x06, StatPoints: 5, StatType: 2 }));
  assert.equal(stats.agility, 45);
  assert.equal(stats.usedNegativeFruitPoints, 2);
  assert.equal(stats.levelUpPoints, 12);

  // Failed fruit (Result 0x01): no changes
  receive(write('ServerToClient', 'FruitConsumptionResponse', { Result: 0x01, StatPoints: 0, StatType: 3 }));
  assert.equal(changes, 3);
});
