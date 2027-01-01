import assert from 'node:assert/strict';
import test from 'node:test';
import { HelperBuff, HelperSkill, helperBuffOf } from '../public/js/game/autoPlay.js';

test('BUFF_RULES includes AT_SKILL_ATTACK_MASTERY (422) mapped to ATTACK buff', () => {
  assert.equal(HelperSkill.ATTACK_MASTERY, 422);
  assert.equal(helperBuffOf(HelperSkill.ATTACK), HelperBuff.ATTACK);
  assert.equal(helperBuffOf(HelperSkill.ATTACK_STR), HelperBuff.ATTACK);
  assert.equal(helperBuffOf(HelperSkill.ATTACK_MASTERY), HelperBuff.ATTACK);
});
