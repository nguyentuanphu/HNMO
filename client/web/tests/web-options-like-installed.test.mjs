import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = (rel) => fs.readFileSync(path.join(root, rel), 'utf8');

test('settingsWindow defines and persists whisperSound, translateItemNames, and Report a bug button', () => {
  const src = read('src/ui/settingsWindow.ts');
  assert.match(src, /whisperSound:\s*boolean/);
  assert.match(src, /translateItemNames:\s*boolean/);
  assert.match(src, /export function whisperSoundOn\(\)/);
  assert.match(src, /export function translateItemNamesOn\(\)/);
  assert.match(src, /id\s*=\s*'hnmo_whisper_sound'/);
  assert.match(src, /id\s*=\s*'hnmo_translate_item_names'/);
  assert.match(src, /'hnmo_report_bug'/);
  assert.match(src, /new CustomEvent\('hnmo-bug-report-open'\)/);
});

test('whisperSoundOn gates SOUND_WHISPER in social.ts', () => {
  const src = read('src/game/social.ts');
  assert.match(src, /import\s*\{\s*whisperSoundOn\s*\}\s*from\s*'\.\.\/ui\/settingsWindow\.js'/);
  assert.match(src, /if\s*\(whisperSoundOn\(\)\)\s*sound\('SOUND_WHISPER'\)/);
});

test('translateItemNamesOn gates localizedItemName in items.ts', () => {
  const src = read('src/game/items.ts');
  assert.match(src, /import\s*\{\s*translateItemNamesOn\s*\}\s*from\s*'\.\.\/ui\/settingsWindow\.js'/);
  assert.match(src, /if\s*\(!translateItemNamesOn\(\)\)\s*return\s*name\.en/);
});
