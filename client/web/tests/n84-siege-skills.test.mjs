import assert from 'node:assert/strict';
import test from 'node:test';
import {
  CASTLE_SIEGE_ONLY_SKILLS,
  isCastleSiegeSkillAllowed,
  isSiegeSkillAnywhereAllowed,
  parseSiegeSkillAnywherePacket,
  resetSiegeSkillAnywhere,
  setSiegeSkillAnywhereAllowed,
} from '../public/js/game/skills.js';

test('N84: default is OFF and F5 87 toggles all 7 Castle Siege skills cleanly', () => {
  resetSiegeSkillAnywhere();
  assert.equal(isSiegeSkillAnywhereAllowed(), false);
  assert.deepEqual([...CASTLE_SIEGE_ONLY_SKILLS].sort((a, b) => a - b), [44, 45, 46, 57, 73, 74, 269]);

  // Normal skill always allowed
  assert.equal(isCastleSiegeSkillAllowed(1, false), true);

  // All 7 siege skills blocked outside a running siege when switch is OFF
  for (const s of CASTLE_SIEGE_ONLY_SKILLS) {
    assert.equal(isCastleSiegeSkillAllowed(s, false), false, `skill ${s} should be blocked when OFF`);
    assert.equal(isCastleSiegeSkillAllowed(s, true), true, `skill ${s} should be allowed during running siege`);
  }

  // Parse F5 87 ON / OFF / unrelated packets
  assert.equal(parseSiegeSkillAnywherePacket(new Uint8Array([0xc1, 5, 0xf5, 0x87, 1])), true);
  assert.equal(parseSiegeSkillAnywherePacket(new Uint8Array([0xc1, 5, 0xf5, 0x87, 0])), false);
  assert.equal(parseSiegeSkillAnywherePacket(new Uint8Array([0xc1, 5, 0xf5, 0x86, 1])), null);
  assert.equal(parseSiegeSkillAnywherePacket(new Uint8Array([0xc1, 4, 0xf5, 0x87])), null);

  // Switch ON -> all 7 allowed outside siege
  setSiegeSkillAnywhereAllowed(true);
  assert.equal(isSiegeSkillAnywhereAllowed(), true);
  for (const s of CASTLE_SIEGE_ONLY_SKILLS) {
    assert.equal(isCastleSiegeSkillAllowed(s, false), true, `skill ${s} should be allowed when ON`);
  }

  // Reset on leaving server -> back to OFF
  resetSiegeSkillAnywhere();
  assert.equal(isSiegeSkillAnywhereAllowed(), false);
  assert.equal(isCastleSiegeSkillAllowed(44, false), false);
});
