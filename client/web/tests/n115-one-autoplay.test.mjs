import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

function readText(rel) {
  return fs.readFileSync(path.join(webRoot, rel), 'utf8');
}

// Files whose user-facing text must use ONE name: "Auto Play" / "Tự động chơi".
const N115_USER_FACING_FILES = [
  'src/accountAfkCompanion.ts',
  'src/accountPageTexts.ts',
  'src/ui/autoPlayHnmoTabs.ts',
  'src/ui/autoPlayWindows.ts',
  'src/ui/mobileHud.ts',
  'src/ui/ultimateAutoPlayWindow.ts',
];

// Forbidden user-facing names (matched inside single/double/backtick string literals).
const FORBIDDEN_PATTERNS = [
  { name: 'Ultimate', re: /['"`][^'"`]*\bUltimate\b[^'"`]*['"`]/g },
  { name: 'MU Helper', re: /['"`][^'"`]*\bMU Helper\b[^'"`]*['"`]/g },
  { name: 'Off-Level', re: /['"`][^'"`]*\bOff-Level\b[^'"`]*['"`]/g },
  { name: 'Autoplay Toàn Diện', re: /['"`][^'"`]*Autoplay Toàn Diện[^'"`]*['"`]/gi },
];

// Allow-listed non-user-facing code identifiers / type names / comments.
const ALLOWED_LITERALS = new Set([
  "'Ultimate'",
  "'ultimate_autoplay_window'",
]);

test('N115: target web UI files do not expose Ultimate, MU Helper, Off-Level, or Autoplay Toàn Diện', () => {
  const hits = [];
  for (const rel of N115_USER_FACING_FILES) {
    const src = readText(rel);
    const lines = src.split(/\r?\n/);
    for (let i = 0; i < lines.length; i++) {
      const line = lines[i];
      const trimmed = line.trim();
      if (trimmed.startsWith('//') || trimmed.startsWith('*') || trimmed.startsWith('/*')) continue;
      for (const pat of FORBIDDEN_PATTERNS) {
        pat.re.lastIndex = 0;
        let match;
        while ((match = pat.re.exec(line)) !== null) {
          if (ALLOWED_LITERALS.has(match[0])) continue;
          hits.push(`${rel}:${i + 1} [${pat.name}] ${match[0]}`);
        }
      }
    }
  }
  assert.deepEqual(hits, [], `Unexpected legacy Auto Play labels:\n${hits.join('\n')}`);
});

test('N115: unused muHelperPanel.ts is removed and ultimateAutoPlayWindow skips RML mount', () => {
  assert.equal(fs.existsSync(path.join(webRoot, 'src/ui/muHelperPanel.ts')), false);
  assert.equal(fs.existsSync(path.join(webRoot, 'tests/mu-helper-ui-redesign.test.mjs')), false);
  const compatSrc = readText('src/ui/ultimateAutoPlayWindow.ts');
  assert.doesNotMatch(compatSrc, /void this\.mountHud\(\)/);
  assert.match(compatSrc, /Auto Play: OFF/);
  assert.match(compatSrc, /Auto Play: ON/);
});

test('N115: Advanced tab explains /offlevel only when host explicitly allows it (fail-closed, EN/VI)', () => {
  const tabsSrc = readText('src/ui/autoPlayHnmoTabs.ts');
  assert.match(tabsSrc, /offLevelAllowed\?\:\s*\(\)\s*=>\s*boolean/);
  assert.match(tabsSrc, /const offLevelAllowed = Boolean\(this\.host\.extras\?\.policy\?\.enabled\) && this\.host\.offLevelAllowed\?\.\(\) === true/);
  assert.doesNotMatch(tabsSrc, /offLevelAllowed\?\.\(\) \?\? true/);
  const winSrc = readText('src/ui/autoPlayWindows.ts');
  assert.doesNotMatch(winSrc, /offlevel_allowed:\s*true/);
  assert.doesNotMatch(winSrc, /policy\?\.enabled \?\? true/);
  assert.match(winSrc, /offLevelAllowed: this\.options\.offLevelAllowed/);
  assert.match(tabsSrc, /\$\{offLevelAllowed \? `<div class="hnmo-divider"><\/div>/);
  assert.match(tabsSrc, /Auto Play after you leave the game/);
  assert.match(tabsSrc, /Tự động chơi khi đã thoát game/);
  assert.match(tabsSrc, /\/offlevel/);
});

test('N115: town-trip switch uses OR across the three flags, toggles repairItem too, and retreat text shows real %', () => {
  const tabsSrc = readText('src/ui/autoPlayHnmoTabs.ts');
  assert.match(tabsSrc, /const townTrip = d\.returnWhenOutOfPotions \|\| d\.returnWhenBagFull \|\| d\.sellJunk;/);
  assert.match(tabsSrc, /const next = !\(d\.returnWhenOutOfPotions \|\| d\.returnWhenBagFull \|\| d\.sellJunk\);/);
  assert.match(tabsSrc, /if \(cfg && !this\.muhBadge\('autoRepair'\)\.disabled\) cfg\.repairItem = next;/);
  assert.match(tabsSrc, /const retreatPct = d\.retreatHpPercent > 0 \? d\.retreatHpPercent : 25;/);
  assert.match(tabsSrc, /Retreat when HP falls below \$\{retreatPct\}%/);
  assert.match(tabsSrc, /Rút về khi máu còn dưới \$\{retreatPct\}%/);
});

test('N115: autoPlayWindows uses Advanced tab and Auto Play after leaving section title', () => {
  const winSrc = readText('src/ui/autoPlayWindows.ts');
  assert.match(winSrc, /tab_ultimate:\s*'Advanced'/);
  assert.match(winSrc, /sec_patrol:\s*'Patrol & Auto Play after leaving'/);
});
