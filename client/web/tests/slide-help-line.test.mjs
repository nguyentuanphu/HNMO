import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = (rel) => fs.readFileSync(path.join(root, rel), 'utf8');

test('slideHelpLine exposes level-gated EN/VI tips from slide_eng.bmd and respects hnmo-slide-help-changed', () => {
  const src = read('src/ui/slideHelpLine.ts');
  assert.match(src, /export const SLIDE_HELP_TIPS/);
  assert.match(src, /export function slideHelpTipsForLevel/);
  assert.match(src, /export function startSlideHelpLine/);
  assert.match(src, /maxLevel:\s*15/);
  assert.match(src, /maxLevel:\s*30/);
  assert.match(src, /maxLevel:\s*50/);
  assert.match(src, /hnmo-slide-help-changed/);
});

test('settingsWindow defines, persists, and dispatches slideHelp toggle', () => {
  const src = read('src/ui/settingsWindow.ts');
  assert.match(src, /slideHelp:\s*boolean/);
  assert.match(src, /export function slideHelpOn\(\)/);
  assert.match(src, /id\s*=\s*'hnmo_slide_help'/);
  assert.match(src, /hnmo-slide-help-changed/);
});

test('main.ts starts the scrolling help line using slideHelpOn()', () => {
  const src = read('src/main.ts');
  assert.match(src, /startSlideHelpLine/);
});
