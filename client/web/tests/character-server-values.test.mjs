// The character window shows what the server fights with (HnmoCharacterValues, F5 79).
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { withServerValues } from '../public/js/game/characterCalc.js';
import { PACKETS } from '../public/js/net/packets.generated.js';

const values = {
  minimumPhysicalDamage: 70000, maximumPhysicalDamage: 80000, minimumWizardryDamage: 500, maximumWizardryDamage: 600,
  minimumCurseDamage: 300, maximumCurseDamage: 400, attackRate: 2000, attackRatePvp: 1500, defense: 900, defenseRate: 1100, defenseRatePvp: 700,
};
const sheet = {
  damage: { min: 1, max: 2, rating: 3, source: 'boosted' }, damageRange: { minimum: 1, maximum: 2 },
  attackRatingPK: 4, attackRatingPKBonus: 100, defense: { value: 5, rate: 6, fullSet: true, fullSetRate: 0, fullSetBase: 0 },
  defenseRatePK: 7, defenseRatePKBonus: 50, magic: { min: 1, max: 2, staffBonus: null }, curse: { min: 1, max: 2, bookBonus: null },
  criticalDamage: { harmony: 10 }, criticalHit: 0, excellentHit: 0, skillDamage: 230,
};
const helper = (group, number) => {
  const worn = Array(12).fill(null);
  if (group !== undefined) worn[8] = { level: 0, durability: 255, excellent: 0, ancient: 0, values: { type: group * 512 + number } };
  return worn;
};

test('the server\'s values replace the own calculation, the other lines stay', () => {
  const shown = withServerValues(sheet, values, helper(), { number: 1, damage: 20 });
  assert.deepEqual(shown.damage, { min: 70000, max: 80000, rating: 2000, source: 'boosted' });
  assert.deepEqual(shown.damageRange, { minimum: 70000, maximum: 80000 });
  assert.equal(shown.criticalHit, 80010);
  assert.equal(shown.attackRatingPK + shown.attackRatingPKBonus, 1500, 'the options\' part is shown apart');
  assert.equal(shown.defenseRatePK + shown.defenseRatePKBonus, 700);
  assert.equal(shown.defense.value, 900);
  assert.equal(shown.defense.rate, 1000);
  assert.equal(shown.defense.fullSetRate, 100, 'the set\'s tenth is in the server\'s rate');
  assert.deepEqual(shown.magic, { min: 520, max: 630, staffBonus: null }, 'with the skill');
  assert.deepEqual(shown.curse, { min: 300, max: 400, bookBonus: null }, 'only a book\'s summon counts for the curse');
  assert.equal(shown.skillDamage, 230);
});

test('the message has the length and the order both games read', () => {
  const packet = PACKETS.ServerToClient.packets.HnmoCharacterValues;
  const fields = packet.fields.map((field) => [field.name, field.index]);
  assert.deepEqual(fields.map(([name]) => name[0].toLowerCase() + name.slice(1)), [...Object.keys(values), 'monsterKills']);
  assert.deepEqual(fields.map(([, index]) => index), fields.map((_, i) => 4 + 4 * i));
});
