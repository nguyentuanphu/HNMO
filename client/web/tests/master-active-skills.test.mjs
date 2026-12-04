// The rank 6-9 active skills of the master tree (the server's SkillsInitializer.RankEightActives): how the web casts
// them (game/skillCast.ts).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const load = (file) => import(pathToFileURL(path.resolve(__dirname, '../public/js', file)).href);
const cast = await load('game/skillCast.js');

const DW = 0, DK = 1, ELF = 2, MG = 3, DL = 4, SUM = 5, RF = 6;
const sword = { rightHandKind: 'sword' };
const bow = { leftHandKind: 'bow' };

test('every rank 6-9 active skill and strengthener has a cast plan for the classes that learn it, and none for the others', () => {
  const learners = {
    344: [DK, MG], 346: [DK, MG], 495: [DW, MG], 497: [DW, MG], 521: [DL], 524: [DL], 425: [ELF], 426: [ELF], 429: [ELF],
    430: [ELF], 433: [ELF], 427: [ELF], 434: [ELF], 432: [ELF], 461: [SUM], 463: [SUM], 565: [RF], 567: [RF],
  };
  for (const [skill, classes] of Object.entries(learners)) {
    for (let cls = 0; cls <= 6; cls++) {
      const plan = cast.skillCastPlan(Number(skill), cls, { ...sword, ...bow });
      if (classes.includes(cls)) assert.ok(plan && plan.packet !== 'none', `${skill} castable by class ${cls}`);
      else assert.equal(plan, null, `${skill} not castable by class ${cls}`);
    }
  }
});

test('Blood Storm and Earth Prison are area skills aimed at the target cell, with the target as the extra target', () => {
  for (const [skill, cls, ctx] of [[344, DK, sword], [346, DK, sword], [495, DW, {}], [497, MG, sword]]) {
    const plan = cast.skillCastPlan(skill, cls, ctx);
    assert.equal(plan.packet, 'area', `${skill}`);
    assert.equal(plan.areaAt, 'target');
    assert.equal(plan.areaExtraTarget, true);
    assert.equal(plan.needsTarget, false);
    assert.equal(plan.friendly, false);
  }
  assert.equal(cast.skillCastPlan(344, DK, {}).equipmentOk, false, 'Blood Storm needs a melee weapon');
  assert.equal(cast.skillCastPlan(344, DK, { rightHandKind: 'staff' }).equipmentOk, false);
  assert.equal(cast.skillCastPlan(344, DK, sword).heroAction, cast.skillCastPlan(41, DK, sword).heroAction, 'the whirl of Twisting Slash');
});

test('the buffs go to the caster, the elf heals and blessings to a selected player, Poison Arrow and Blind need a target', () => {
  for (const [skill, cls] of [[521, DL], [524, DL], [565, RF], [567, RF], [432, ELF]]) {
    const plan = cast.skillCastPlan(skill, cls, {});
    assert.equal(plan.packet, 'targeted', `${skill}`);
    assert.equal(plan.targetSelf, true);
    assert.equal(plan.friendly, true);
    assert.equal(plan.keepAutoAttack, false);
  }
  for (const skill of [425, 426, 429, 430, 433]) {
    const plan = cast.skillCastPlan(skill, ELF, {});
    assert.deepEqual([plan.packet, plan.targetSelf, plan.friendly, plan.needsTarget], ['targeted', true, true, false], `${skill}`);
    assert.equal(cast.isPartyMemberSkill(ELF, skill), true, `${skill} goes to a selected party member`);
  }
  for (const skill of [427, 434]) {
    const plan = cast.skillCastPlan(skill, ELF, bow);
    assert.deepEqual([plan.packet, plan.needsTarget, plan.friendly, plan.equipmentOk, plan.keepAutoAttack], ['targeted', true, false, true, true], `${skill}`);
    assert.equal(cast.skillCastPlan(skill, ELF, {}).equipmentOk, false, 'Poison Arrow needs a bow or crossbow');
  }
  for (const skill of [461, 463]) {
    const plan = cast.skillCastPlan(skill, SUM, {});
    assert.deepEqual([plan.packet, plan.needsTarget, plan.friendly], ['targeted', true, false], `${skill}`);
  }
});

test('another player casting a rank 6-9 skill plays the cast action; the own hero keeps its own', () => {
  const action = cast.skillCastPlan(344, DK, sword).heroAction;
  assert.equal(cast.skillAnimationAction(344, DK, { ...sword, own: false, via: 'area' }), action);
  assert.equal(cast.skillAnimationAction(344, DK, { ...sword, own: true, via: 'area' }), null);
  assert.equal(cast.skillAnimationAction(565, RF, { own: false }), cast.skillCastPlan(565, RF, {}).heroAction);
});
