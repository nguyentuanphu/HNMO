import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { isPartShown, showPart } from '../public/js/websiteParts.js';

function page(hash) {
  const section = { hidden: false }, links = [{ hidden: false }, { hidden: false }], calls = [];
  globalThis.document = {
    getElementById: (id) => (id === 'rankings' ? section : null),
    querySelectorAll: (selector) => (selector === 'a[href="#rankings"]' ? links : []),
  };
  globalThis.location = { hash, pathname: '/home.html', search: '?season=s9' };
  globalThis.history = { state: null, replaceState: (_, __, url) => calls.push(url) };
  globalThis.window = { scrollTo: (x, y) => calls.push([x, y]) };
  return { section, links, calls };
}

test('a part which the server does not show goes with its links, and comes back', () => {
  const { section, links, calls } = page('');
  showPart('rankings', false);
  assert.deepEqual([section.hidden, ...links.map((l) => l.hidden)], [true, true, true]);
  assert.deepEqual(calls, []);
  showPart('rankings', true);
  assert.deepEqual([section.hidden, ...links.map((l) => l.hidden)], [false, false, false]);
});

test('an old link to a hidden part leads to the start of the page and keeps the season', () => {
  const { calls } = page('#rankings');
  showPart('rankings', false);
  assert.deepEqual(calls, ['/home.html?season=s9', [0, 0]]);
  calls.length = 0;
  showPart('rankings', true);
  assert.deepEqual(calls, []);
});

test('only a clear no hides a part: not a missing answer or one of an older server', () => {
  assert.equal(isPartShown({ shown: false }), false);
  for (const answer of [null, undefined, {}, { shown: true }]) assert.equal(isPartShown(answer), true);
});

test('the home page has these parts and uses the answer of each', async () => {
  const [html, script] = await Promise.all(['../public/home.html', '../src/website.ts'].map((f) => readFile(new URL(f, import.meta.url), 'utf8')));
  assert.match(script, /arenaLaddersShown = isPartShown\(arenaData\);\s+if \(!arenaLaddersShown\) showPart\("arena", false\);/);
  for (const id of ['rankings', 'guilds', 'races']) {
    assert.match(html, new RegExp(`<section id="${id}"`));
    assert.match(html, new RegExp(`href="#${id}"`));
    assert.match(script, new RegExp(`showPart\\("${id}", isPartShown\\(`));
  }
});
