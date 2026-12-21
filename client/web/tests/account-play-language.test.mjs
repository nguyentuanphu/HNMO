import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

test('siteLanguage.ts includes data-play-lang in shared picker synchronization', () => {
  const source = readFileSync(new URL('../src/siteLanguage.ts', import.meta.url), 'utf8');
  assert.match(source, /\[data-play-lang\]/);
  assert.match(source, /button\.dataset\.playLang/);
});

test('accountPlay.ts subscribes to onLanguageChange and updates #play live without reload', () => {
  const source = readFileSync(new URL('../src/accountPlay.ts', import.meta.url), 'utf8');
  assert.match(source, /import\s*\{[^}]*\bonLanguageChange\b[^}]*\}\s*from\s*'\.\/i18n\.js'/);
  assert.match(source, /onLanguageChange\(\s*\(next\)\s*=>/);
  assert.match(source, /if\s*\(playLang !== normalized\)\s*\{\s*playLang = normalized;\s*applyPlayLanguage\(\);/);
});

test('account.html keeps Playwright-asserted [data-*-lang] hooks while siteLanguage.ts syncs them', () => {
  const html = readFileSync(new URL('../public/account.html', import.meta.url), 'utf8');
  for (const attr of ['data-site-language', 'data-play-lang', 'data-gift-lang', 'data-reset-lang', 'data-safety-lang']) {
    assert.ok(html.includes(attr), `expected account.html to keep ${attr}`);
  }
});
