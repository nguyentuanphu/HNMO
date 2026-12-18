import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const WEB_ROOT = path.resolve(import.meta.dirname, '..');

test('Skill quest requirement translation in Vietnamese overrides and generated dictionary preserves %ls', () => {
  const overrides = JSON.parse(fs.readFileSync(path.join(WEB_ROOT, 'tools/lang/vi-overrides.json'), 'utf8'));
  const vi = JSON.parse(fs.readFileSync(path.join(WEB_ROOT, 'public/data/lang/vi.json'), 'utf8'));

  assert.equal(overrides['Skill: %ls'], 'Kỹ năng: %ls');
  assert.equal(vi.texts['Skill: %ls'], 'Kỹ năng: %ls');
});
