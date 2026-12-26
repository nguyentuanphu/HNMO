import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';

const folder = new URL('../public/', import.meta.url);

test('every page with the cross-fade listens for a skipped one before anything else loads', () => {
  const pages = readdirSync(folder).filter((name) => name.endsWith('.html'))
    .map((name) => ({ name, text: readFileSync(new URL(name, folder), 'utf8') }))
    .filter(({ text }) => text.includes('/website-shell.css'));
  assert.ok(pages.some(({ name }) => name === 'index.html') && pages.some(({ name }) => name === 'home.html'));
  for (const { name, text } of pages) {
    const guard = text.indexOf('<script src="/page-transition.js"></script>');
    assert.ok(guard > 0, `${name} doesn't load page-transition.js`);
    const others = ['<link rel="stylesheet"', '<style', '<script'].map((tag) => text.replace('<script src="/page-transition.js"></script>', (s) => ' '.repeat(s.length)).indexOf(tag)).filter((at) => at >= 0);
    assert.ok(guard < Math.min(...others), `${name} loads something before page-transition.js`);
  }
});
