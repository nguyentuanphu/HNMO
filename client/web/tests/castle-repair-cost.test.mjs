// What the castle senior asks for a gate or statue, compared with the server's rule and its data.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

import { senatus } from '../public/js/game/castleSiege.js';

const data = readFileSync(new URL('../../../server/src/Persistence/Initialization/VersionSeasonSix/Events/CastleSiegeInitializer.cs', import.meta.url), 'utf8');
const value = (name) => {
  const match = new RegExp(`configuration\\.${name} = ([\\d_]+);`).exec(data);
  assert.ok(match, name);
  return Number(match[1].replaceAll('_', ''));
};
const GATE = 277, STATUE = 283;
const npc = (number, rest) => ({ number, index: 1, defenseLevel: 0, recoverLevel: 0, maxHp: 1_500_000, hp: 1_500_000, live: true, ...rest });

test('a repair costs the missing health and each upgrade level, for a statue the recovery levels too', () => {
  const level = value('RepairCostPerUpgradeLevel');
  assert.equal(senatus.repairCost(npc(GATE, { hp: 1_499_000, defenseLevel: 2 })), 1000 * value('GateRepairCostPerHealthPoint') + 2 * level);
  assert.equal(senatus.repairCost(npc(STATUE, { hp: 1_499_000, defenseLevel: 2, recoverLevel: 3 })), 1000 * value('StatueRepairCostPerHealthPoint') + 5 * level);
});

test('a destroyed gate or statue costs the fixed price', () => {
  assert.equal(senatus.repairCost(npc(GATE, { hp: 0, defenseLevel: 3, live: false })), value('GateBuyPrice'));
  assert.equal(senatus.repairCost(npc(STATUE, { hp: 0, recoverLevel: 3, live: false })), value('StatueBuyPrice'));
});
