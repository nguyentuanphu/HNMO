// What the skills ask, as the server sends it (C2 F5 7A).
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { forgetServerSkillRequirements, readServerSkillRequirements, skillRequirement, skillRequirementsMet } from '../public/js/game/skills.js';

function packet(...skills) {
  const bytes = new Uint8Array(5 + skills.length * 20);
  const view = new DataView(bytes.buffer);
  bytes.set([0xc2, 0, bytes.length, 0xf5, 0x7a]);
  skills.forEach(([number, level, ...values], i) => {
    view.setUint16(5 + i * 20, number, true);
    view.setUint16(7 + i * 20, level, true);
    values.forEach((value, k) => view.setInt32(9 + i * 20 + k * 4, value, true));
  });
  return bytes;
}
const hero = (level, energy) => ({ level, strength: 20, agility: 20, energy, leadership: 0 });

test('a reset character casts what the server allows', () => {
  assert.equal(readServerSkillRequirements(packet([9, 0, 0, 0, 220, 0], [385, 0, 0, 0, 70000, 0])), true);
  assert.equal(skillRequirementsMet(9, hero(1, 220), 0), true, 'no level is asked');
  assert.equal(skillRequirementsMet(9, hero(400, 219), 0), false);
  assert.deepEqual(skillRequirement(9, 0), { level: 0, strength: 0, agility: 0, energy: 220, leadership: 0 });
  assert.equal(skillRequirementsMet(385, hero(400, 69999), 0), false, 'a strengthened skill has its own values');
  assert.equal(readServerSkillRequirements(new Uint8Array([0xc2, 0, 6, 0xf5, 0x62, 0])), false, 'another message');
  assert.equal(skillRequirement(9, 0).energy, 220);

  // Sending C2 F5 7A a second time returns true (so main.ts calls state.hud?.refreshSkills()) and updates requirements.
  let iconRefreshes = 0;
  const onPacket = (bytes) => { if (readServerSkillRequirements(bytes)) iconRefreshes += 1; };
  onPacket(packet([9, 80, 0, 0, 220, 0]));
  assert.equal(iconRefreshes, 1);
  assert.equal(skillRequirementsMet(9, hero(1, 220), 0), false, 'level requirement restored by second packet');
  assert.equal(skillRequirementsMet(9, hero(80, 220), 0), true);
  onPacket(packet([9, 0, 0, 0, 220, 0]));
  assert.equal(iconRefreshes, 2);
  assert.equal(skillRequirementsMet(9, hero(1, 220), 0), true, 'level 1 with requirement 0 allowed again');

  forgetServerSkillRequirements();
  assert.equal(skillRequirement(9, 0), null, 'without the server the own file counts, which is not loaded here');
});
