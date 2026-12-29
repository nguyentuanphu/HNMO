import assert from 'node:assert/strict';
import test from 'node:test';
import {
  clampPreviewLevel,
  evaluateMasterSkill,
} from '../src/ui/masterSkillTreeValidator.ts';

const TREE = [
  { id: 300, branch: 1, rank: 1, maxLevel: 20, allowedClasses: ['BM', 'GM'] },
  {
    id: 301,
    branch: 1,
    rank: 2,
    maxLevel: 20,
    allowedClasses: ['BM', 'GM'],
    requiredSkillId: 300,
    requiredSkillLevel: 10,
  },
  { id: 302, branch: 1, rank: 2, maxLevel: 10, allowedClasses: ['GM'] },
];

test('clamps max-level preview strictly and blocks allocation at max level', () => {
  assert.equal(clampPreviewLevel(9, 10), 10);
  assert.equal(clampPreviewLevel(10, 10), 10);
  assert.equal(clampPreviewLevel(15, 10), 10);

  const maxed = evaluateMasterSkill(
    TREE[0],
    TREE,
    { playerClass: 'BM', availablePoints: 5, levelsById: { 300: 20 } },
    'en',
  );
  assert.equal(maxed.canAllocate, false);
  assert.equal(maxed.nextLevelPreview, 20);
  assert.equal(maxed.reason, 'max-level-reached');
  assert.equal(maxed.tooltip, 'Maximum level reached.');
});

test('enforces rank-10 previous-tier unlock and explicit prerequisite checks in EN and VI', () => {
  const lockedRankEn = evaluateMasterSkill(
    TREE[1],
    TREE,
    { playerClass: 'BM', availablePoints: 10, levelsById: { 300: 9 } },
    'en',
  );
  assert.equal(lockedRankEn.canAllocate, false);
  assert.equal(lockedRankEn.reason, 'previous-rank-locked');
  assert.ok(lockedRankEn.tooltip?.includes('rank 1'));

  const lockedRankVi = evaluateMasterSkill(
    TREE[1],
    TREE,
    { playerClass: 'BM', availablePoints: 10, levelsById: { 300: 9 } },
    'vi',
  );
  assert.ok(lockedRankVi.tooltip?.includes('bậc 1'));

  // Even with >=10 points in rank 1 (from another skill), explicit prerequisite must be met.
  const otherRank1 = { id: 399, branch: 1, rank: 1, maxLevel: 20, allowedClasses: ['BM'] };
  const prereqLocked = evaluateMasterSkill(
    TREE[1],
    [...TREE, otherRank1],
    { playerClass: 'BM', availablePoints: 10, levelsById: { 399: 10, 300: 4 } },
    'en',
  );
  assert.equal(prereqLocked.canAllocate, false);
  assert.equal(prereqLocked.reason, 'prerequisite-not-met');
  assert.ok(prereqLocked.tooltip?.includes('level 10'));

  // Unlock succeeds once rank-1 points >= 10 and prerequisite >= 10.
  const unlocked = evaluateMasterSkill(
    TREE[1],
    TREE,
    { playerClass: 'BM', availablePoints: 3, levelsById: { 300: 10 } },
    'en',
  );
  assert.equal(unlocked.canAllocate, true);
  assert.equal(unlocked.nextLevelPreview, 1);
});

test('enforces class filtering and insufficient Master points feedback', () => {
  const wrongClass = evaluateMasterSkill(
    TREE[2],
    TREE,
    { playerClass: 'BM', availablePoints: 10, levelsById: { 300: 10 } },
    'vi',
  );
  assert.equal(wrongClass.canAllocate, false);
  assert.equal(wrongClass.reason, 'wrong-class');
  assert.ok(wrongClass.tooltip?.includes('hệ nhân vật'));

  const noPoints = evaluateMasterSkill(
    TREE[1],
    TREE,
    { playerClass: 'BM', availablePoints: 0, levelsById: { 300: 10 } },
    'en',
  );
  assert.equal(noPoints.canAllocate, false);
  assert.equal(noPoints.reason, 'insufficient-points');
});
