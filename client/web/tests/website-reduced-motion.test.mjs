import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const webRoot = path.resolve(import.meta.dirname, '..');

test('website-shell.css disables animations, transitions, and smooth scrolling under prefers-reduced-motion: reduce', () => {
  const css = fs.readFileSync(path.join(webRoot, 'public', 'website-shell.css'), 'utf8');
  assert.match(css, /@media\s*\(prefers-reduced-motion:\s*reduce\)/);
  assert.match(css, /animation-duration:\s*0\.01ms\s*!important/);
  assert.match(css, /transition-duration:\s*0\.01ms\s*!important/);
  assert.match(css, /scroll-behavior:\s*auto\s*!important/);
  assert.match(css, /hn-reduced-pulse\s+2\.5s\s+ease-in-out\s+infinite/);
});

test('smooth scrollIntoView calls respect prefers-reduced-motion: reduce', () => {
  for (const file of ['accountProfilePreview.ts', 'mobileBridge.ts']) {
    const src = fs.readFileSync(path.join(webRoot, 'src', file), 'utf8');
    assert.match(src, /prefers-reduced-motion:\s*reduce/, `${file} must check prefers-reduced-motion`);
  }
});
