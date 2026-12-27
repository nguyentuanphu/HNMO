import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';

// Georgia has no Vietnamese letters: the browser takes each missing one from another font, and the accents stand beside the letters.
// The round help button (#guideButton) shows only the letter "i" and may keep it.
const ONLY_LATIN = /#guideButton \{[^}]*\}/;

test('the website uses no font without Vietnamese letters', () => {
  const folder = new URL('../public/', import.meta.url);
  const files = fs.readdirSync(folder).filter(name => /\.(css|html)$/.test(name));
  assert.ok(files.includes('website-themes.css'));
  for (const name of files) {
    const css = fs.readFileSync(new URL(name, folder), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '').replace(ONLY_LATIN, '');
    assert.doesNotMatch(css, /\bGeorgia\b/, name);
  }
});
