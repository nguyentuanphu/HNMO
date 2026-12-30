import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';

const masterLevelPath = path.resolve('src/game/masterLevel.ts');
const masterLevelWindowPath = path.resolve('src/ui/masterLevelWindow.ts');

test('MASTER_SKILL_END covers Fist Master nodes 609..616 (no 608 bypass cap)', () => {
  const src = fs.readFileSync(masterLevelPath, 'utf8');
  const match = src.match(/export const MASTER_SKILL_END = (\d+);/);
  assert.ok(match, 'MASTER_SKILL_END constant must exist');
  const end = Number(match[1]);
  assert.ok(end >= 616, `expected MASTER_SKILL_END >= 616, got ${end}`);
  assert.ok(
    src.includes('required > MASTER_SKILL_END'),
    'checkParentSkill must compare against MASTER_SKILL_END',
  );

  const winSrc = fs.readFileSync(masterLevelWindowPath, 'utf8');
  assert.ok(
    winSrc.includes('required > MASTER_SKILL_END'),
    'masterLevelWindow must also use MASTER_SKILL_END',
  );
});

test('enforces parent prerequisite rule for Fist Master pairs 610->613, 612->616, 614->615', () => {
  const src = fs.readFileSync(masterLevelPath, 'utf8');
  const end = Number(src.match(/export const MASTER_SKILL_END = (\d+);/)[1]);
  const begin = Number(src.match(/export const MASTER_SKILL_BEGIN = (\d+);/)[1]);
  const reqLevel = Number(
    src.match(/export const MASTER_SKILL_LEVEL_REQ_FOR_NEXT_RANK = (\d+);/)[1],
  );

  // Mirror of MasterLevel.checkParentSkill predicate with actual exported constants.
  const checkParentSkill = (requires, levelOf) => {
    for (const required of requires) {
      if (required === 0) return true;
      if (required < begin || required > end) return true;
      if (levelOf(required) < reqLevel) return false;
    }
    return true;
  };

  for (const [parent, child] of [
    [610, 613],
    [612, 616],
    [614, 615],
  ]) {
    assert.equal(
      checkParentSkill([parent, 0], () => 9),
      false,
      `node ${child} must reject parent ${parent} at level 9`,
    );
    assert.equal(
      checkParentSkill([parent, 0], () => 10),
      true,
      `node ${child} must allow parent ${parent} at level 10`,
    );
  }
});
