import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const webRoot = path.resolve(import.meta.dirname, '..');

test('website-shell.css defines a visible gold focus ring for links, buttons, inputs, selects, textareas, summaries, and tabindex elements', () => {
  const css = fs.readFileSync(path.join(webRoot, 'public', 'website-shell.css'), 'utf8');
  assert.match(
    css,
    /:is\([^)]*a[^)]*button[^)]*input[^)]*select[^)]*textarea[^)]*summary[^)]*\[tabindex\][^)]*\):focus-visible\s*\{[^}]*outline:\s*2px solid var\(--gold,\s*#dfb669\)/,
  );
});

test('websiteShellEntry.ts closes only header details menus on Escape, respects defaultPrevented, and returns focus to summary', () => {
  const src = fs.readFileSync(path.join(webRoot, 'src', 'websiteShellEntry.ts'), 'utf8');
  assert.match(src, /if\s*\(\s*event\.defaultPrevented\s*\|\|\s*event\.key\s*!==\s*'Escape'\s*\)\s*return;/);
  assert.match(src, /document\.querySelector<HTMLDetailsElement>\('header details\[open\]'\)/);
  assert.doesNotMatch(src, /closest<HTMLDetailsElement>\('details\[open\]'\)/);
  assert.match(src, /openDetails\.open\s*=\s*false/);
  assert.match(src, /querySelector<HTMLElement>\('summary'\)\?\.focus\(\)/);
});
