import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = (rel) => fs.readFileSync(path.join(root, rel), 'utf8');

test('slideHelpLine opens slide_notice (without .rml) and logs errors instead of swallowing them', () => {
  const src = read('src/ui/slideHelpLine.ts');
  assert.match(src, /openDocument\('slide_notice',/);
  assert.doesNotMatch(src, /openDocument\('slide_notice\.rml'/);
  assert.match(src, /console\.warn\('\[slideHelpLine\]/);
  assert.match(src, /SLIDE_HELP_SPEED_PX_PER_SEC\s*=\s*2\.5\s*\*\s*25/);
  assert.match(src, /SLIDE_HELP_CREATE_DELAY_MS\s*=\s*60_000/);
  assert.match(src, /hnmo-slide-notice/);
  assert.match(src, /hnmo-slide-help-changed/);
});

test('slideHelpLine template slide_notice.rml exists in desktop RmlUi folder', () => {
  const rmlPath = path.resolve(root, '..', 'src', 'bin', 'Data', 'Interface', 'RmlUi', 'slide_notice.rml');
  assert.equal(fs.existsSync(rmlPath), true, `Missing ${rmlPath}`);
  const rml = fs.readFileSync(rmlPath, 'utf8');
  assert.match(rml, /data-model="slide_notice"/);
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
