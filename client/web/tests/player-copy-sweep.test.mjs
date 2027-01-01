import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '..', '..', '..');

test('main.ts keeps a space before inline <small> tags so text never glues together', () => {
  const mainTs = fs.readFileSync(path.join(repoRoot, 'client', 'web', 'src', 'main.ts'), 'utf8');
  assert.doesNotMatch(mainTs, /'Chơi ngay' : 'Play now'\}<small>/);
  assert.doesNotMatch(mainTs, /\+ Create a character<small>/);
  assert.doesNotMatch(mainTs, /escapeHtml\(c\.name\)\}<small>/);
  assert.doesNotMatch(mainTs, /\$\{vipBadge\}<small>/);
  assert.match(mainTs, /'Chơi ngay' : 'Play now'\} <small>/);
});

test('PlayerMessage.resx never leaks raw "not implemented" developer jargon to players', () => {
  const resx = fs.readFileSync(
    path.join(repoRoot, 'server', 'src', 'GameLogic', 'Properties', 'PlayerMessage.resx'),
    'utf8',
  );
  assert.doesNotMatch(resx, /not implemented/i);
});

test('player-facing web and launcher dictionaries never leak gói f1/f3 jargon', () => {
  const files = [
    path.join(repoRoot, 'client', 'web', 'src', 'main.ts'),
    path.join(repoRoot, 'client', 'web', 'src', 'website.ts'),
    path.join(repoRoot, 'client', 'web', 'src', 'accountPlay.ts'),
    path.join(repoRoot, 'server', 'src', 'ClientLauncher', 'LauncherLocalization.cs'),
    path.join(repoRoot, 'server', 'src', 'ClientLauncher.Core', 'LauncherLocalization.cs'),
  ];
  for (const file of files) {
    const content = fs.readFileSync(file, 'utf8');
    assert.doesNotMatch(content, /gói\s+f[13]/i, path.basename(file));
  }
});
