import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';

const charactersPath = path.resolve('src/game/characters.ts');

test('safezone back-sheath uses bone 47 and seats swords snugly against the back instead of floating at [-20, 5, 40]', () => {
  const src = fs.readFileSync(charactersPath, 'utf8');

  assert.ok(
    src.includes('BACK: 47'),
    'Bone.BACK must remain 47 to match Desktop ZzzCharacter.cpp RenderCharacterBackItem',
  );
  assert.ok(
    src.includes('let translation: Vec3 = [-12, 2, 16];'),
    'sword/weapon safezone back-sheath translation must be tightened to [-12, 2, 16]',
  );
  assert.equal(
    src.includes('let translation: Vec3 = [-20, 5, 40];'),
    false,
    'old floating [-20, 5, 40] sword offset must not remain active',
  );
  assert.ok(
    src.includes('if (item.group === ItemGroup.SHIELD) translation = [-10, 0, 0];'),
    'shield back-sheath offset must remain [-10, 0, 0]',
  );
  assert.ok(
    src.includes('else if (item.group === ItemGroup.BOW) translation = [-10, 5, 10];'),
    'bow back-sheath offset must remain [-10, 5, 10]',
  );
  assert.ok(
    src.includes('rotation: [145, 0, 275]'),
    'left-hand crossed-back secondary rotation must remain [145, 0, 275]',
  );
  assert.ok(
    src.includes('matrix.multiplyMatrices(boneMatrices[Bone.BACK], this.backMatrix!)'),
    'Attachment.place must attach sheathed weapons to Bone.BACK',
  );
});
