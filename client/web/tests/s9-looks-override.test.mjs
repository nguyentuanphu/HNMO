import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { parseThemeIni, documentLook } = await import(
  pathToFileURL(path.resolve(__dirname, '../public/js/ui/seasonNineLayout.js')).href
);

const S9_THEME_INI = path.resolve(
  __dirname,
  '../../src/bin/Data/Interface/RmlUi/themes/s9/theme.ini',
);
const RML_TS = path.resolve(__dirname, '../src/ui/rml.ts');
const MAIN_TS = path.resolve(__dirname, '../src/main.ts');

test('themes/s9/theme.ini [Looks] overrides all 28 windows to legacy', () => {
  const text = fs.readFileSync(S9_THEME_INI, 'utf8');
  const sections = parseThemeIni(text);
  const looks = sections.get('Looks');
  assert.ok(looks, '[Looks] section must exist in themes/s9/theme.ini');

  const entries = [...looks.entries()];
  assert.equal(entries.length, 28, `expected 28 [Looks] entries, got ${entries.length}`);

  for (const [fileName, target] of entries) {
    assert.ok(fileName.endsWith('.rml'), `expected .rml key, got ${fileName}`);
    const docName = fileName.slice(0, -4);
    assert.equal(target, 'legacy', `${fileName} must map to legacy in [Looks]`);
    assert.equal(
      documentLook(sections, docName),
      'legacy',
      `documentLook(${docName}) must return 'legacy'`,
    );
  }
});

test('no Season 9 window can inherit or fall back to modern in rml.ts', () => {
  const rml = fs.readFileSync(RML_TS, 'utf8');
  const themesMatch = /const THEMES:[^=]+=\s*\{([^}]+)\}/.exec(rml);
  assert.ok(themesMatch, 'THEMES map must exist in rml.ts');
  assert.match(themesMatch[1], /\bs9:\s*'legacy'/, 'THEMES.s9 must inherit from legacy, never modern');
  assert.doesNotMatch(themesMatch[1], /\bs9:\s*'modern'/, 'THEMES.s9 must never inherit from modern');
});

test('main.ts never calls setTheme(s9) and themeForSeason keeps s9 on legacy', () => {
  const main = fs.readFileSync(MAIN_TS, 'utf8');
  assert.doesNotMatch(main, /setTheme\(\s*['"]s9['"]\s*\)/, 'main.ts must never call setTheme(\'s9\')');
  const fnMatch = /function themeForSeason\([\s\S]*?\n\}/.exec(main);
  assert.ok(fnMatch, 'themeForSeason must exist in main.ts');
  assert.doesNotMatch(fnMatch[0], /['"]s9['"]|['"]modern['"]/, 'themeForSeason must only return classic or legacy');
});

test('documentLook returns null for windows not listed in [Looks]', () => {
  const text = fs.readFileSync(S9_THEME_INI, 'utf8');
  const sections = parseThemeIni(text);
  assert.equal(documentLook(sections, 'my_inventory'), null);
  assert.equal(documentLook(sections, 'does_not_exist'), null);
});
