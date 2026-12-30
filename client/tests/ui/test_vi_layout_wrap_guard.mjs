import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rmlRoot = path.resolve(__dirname, '../../src/bin/Data/Interface/RmlUi');

test('hnmo_window.rcss spaces scroll pane and wraps flex row text for VI /contract', () => {
  const css = fs.readFileSync(path.join(rmlRoot, 'themes/legacy/hnmo_window.rcss'), 'utf8');
  assert.match(css, /\.hnmo-scroll\s*\{[^}]*margin-bottom:\s*6dp;/);
  assert.match(css, /\.hnmo-row-text\s*\{[^}]*min-width:\s*0;\s*white-space:\s*normal;/);
});

test('npc_dialogue.rcss wraps .nd-line across all themes for narrow NPC panels (Zyro)', () => {
  for (const theme of ['legacy', 'classic', 'modern']) {
    const css = fs.readFileSync(path.join(rmlRoot, 'themes', theme, 'npc_dialogue.rcss'), 'utf8');
    assert.match(css, /\.nd-line\s*\{[^}]*white-space:\s*normal;/, `${theme}/npc_dialogue.rcss must wrap .nd-line`);
  }
});
