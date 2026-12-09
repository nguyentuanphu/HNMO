import test from 'node:test';
import assert from 'node:assert/strict';
import { isHiddenTexture } from '../public/js/bmd.js';

test('textureKind does not treat English words like Hair or Head after _ as hidden H scripts', () => {
  assert.equal(isHiddenTexture('RFighter_Hair.tga'), false);
  assert.equal(isHiddenTexture('TKnight_Hair.tga'), false);
  assert.equal(isHiddenTexture('monster259_Head.jpg'), false);
  assert.equal(isHiddenTexture('skin_barbarian_01.jpg'), false);
  assert.equal(isHiddenTexture('Skinclass106_hair.tga'), false);
});

test('textureKind still hides valid _H and _HR texture scripts and hid-prefixed textures', () => {
  assert.equal(isHiddenTexture('armor_H.tga'), true);
  assert.equal(isHiddenTexture('armor_HR.jpg'), true);
  assert.equal(isHiddenTexture('armor_RH.tga'), true);
  assert.equal(isHiddenTexture('hid01.jpg'), true);
});
