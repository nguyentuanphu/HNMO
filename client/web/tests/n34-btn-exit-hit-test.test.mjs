import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rmlPath = path.resolve(__dirname, '../src/ui/rml.ts');
const gameArtPath = path.resolve(__dirname, '../src/ui/gameArt.ts');

test('N34: isolated close-button touch expansion does not cover #btn_exit or neighbour buttons', () => {
  const rml = fs.readFileSync(rmlPath, 'utf8');
  const gameArt = fs.readFileSync(gameArtPath, 'utf8');

  // #btn_exit stands next to #btn_repair / #btn_expand in my_inventory; it must not have an expanded ::after overlay.
  const rmlAfterMatches = rml.match(/[^\n]*::after\s*\{/g) ?? [];
  assert.ok(rmlAfterMatches.length >= 1, 'expected isolated close ::after rule in rml.ts');
  for (const line of rmlAfterMatches) {
    assert.equal(line.includes('#btn_exit'), false, `unexpected #btn_exit in ::after selector: ${line}`);
    assert.equal(/\bbutton\b/.test(line), false, `blanket button ::after selector must not exist: ${line}`);
  }

  const artAfterMatches = gameArt.match(/[^\n]*::after\s*\{/g) ?? [];
  assert.ok(artAfterMatches.length >= 1, 'expected isolated close ::after rule in gameArt.ts');
  for (const line of artAfterMatches) {
    assert.equal(/\bbutton\b/.test(line), false, `blanket button ::after selector must not exist in gameArt.ts: ${line}`);
  }
});
