import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(here, '..');

test('V6 #6: mapName resolves map 0 to Lorencia and accountPage uses mapName', async () => {
  const { mapName } = await import('../public/js/mapNames.js');
  assert.equal(mapName(0), 'Lorencia');
  assert.equal(mapName(2), 'Devias');
  const src = fs.readFileSync(path.join(webRoot, 'src', 'accountPage.ts'), 'utf8');
  assert.match(src, /mapName\(c\.map\)/);
});

test('V6 #7: mobile account dashboard hides duplicate floating .website-back-home button', () => {
  const css = fs.readFileSync(path.join(webRoot, 'public', 'account-dashboard.css'), 'utf8');
  assert.match(css, /@media\s*\(max-width:\s*600px\)\s*\{[\s\S]*?\.website-back-home\s*\{\s*display:\s*none;/);
});

test('V6 #8: tracker, jewel-history, and pvp-history load game name to replace {game} title', () => {
  for (const file of ['websiteItemHistory.ts', 'websiteJewelHistory.ts', 'websitePvpHistory.ts']) {
    const src = fs.readFileSync(path.join(webRoot, 'src', file), 'utf8');
    assert.match(src, /loadGameName\(\)/, `${file} should call loadGameName()`);
  }
});

test('V6 #9: server guide omits +0 to +0, filters placeholder Option, groups duplicates, and collapses long tables', () => {
  const src = fs.readFileSync(path.join(webRoot, 'src', 'websiteServerGuide.ts'), 'utf8');
  assert.match(src, /COLLAPSE_ROW_THRESHOLD/);
  assert.match(src, /node\('details'\)/);
  assert.match(src, /ingredientRowNoLevel/);
  assert.match(src, /\^option\$/i);
});

test('V6 #11: #labels has z-index below HUD and chat overlays in index.html', () => {
  const html = fs.readFileSync(path.join(webRoot, 'public', 'index.html'), 'utf8');
  assert.match(html, /#labels\s*\{[^}]*z-index:\s*5;/);
});
