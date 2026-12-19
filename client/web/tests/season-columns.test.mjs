// Unit tests of the start screen's season columns (src/ui/seasonColumns.ts): Season 6.3 and Season 9 servers side
// by side, and the Arena's when it runs. Run: node --test client/web/tests/*.test.mjs (after npm run build).
import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { groupBySeason, mountSeasonChooser, seasonColumnTexts } = await import(pathToFileURL(path.resolve(__dirname, '../public/js/ui/seasonColumns.js')).href);

test('servers go to their world\'s season, in the order they came', () => {
  const seasons = new Map([[0, 's6'], [1, 's9'], [2, 's6'], [3, 's9'], [4, 'classic']]);
  const columns = groupBySeason([3, 0, 1, 4, 2], (id) => seasons.get(id));
  assert.deepEqual(columns, { s6: [0, 2], s9: [3, 1], classic: [4], arena: [] });
});

test('a server without a known season is Season 6.3\'s', () => {
  assert.deepEqual(groupBySeason([7, 8], () => undefined), { s6: [7, 8], s9: [], classic: [], arena: [] });
});

test('the Arena\'s servers have a column of their own', () => {
  const columns = groupBySeason([0, 1, 2], (id) => (id === 1 ? 'arena' : 's6'));
  assert.deepEqual(columns, { s6: [0, 2], s9: [], classic: [], arena: [1] });
});

test('the texts exist in English and Vietnamese', () => {
  for (const vi of [false, true]) {
    const texts = seasonColumnTexts(vi);
    for (const value of [texts.title, texts.empty, texts.heading.s6, texts.heading.s9, texts.heading.classic, texts.heading.arena, texts.hint.s6, texts.hint.s9, texts.hint.classic, texts.hint.arena]) {
      assert.ok(typeof value === 'string' && value.length > 0);
    }
  }
  assert.equal(seasonColumnTexts(false).hint.s6, 'The Season 6.3 worlds');
  assert.equal(seasonColumnTexts(true).hint.s6, 'Thế giới Season 6.3');
  assert.notEqual(seasonColumnTexts(true).empty, seasonColumnTexts(false).empty);
});

test('mountSeasonChooser hides Season 6.3 column when S6 is disabled and has no servers', () => {
  const created = [];
  const prevDoc = globalThis.document;
  globalThis.document = {
    activeElement: null,
    createElement: (tag) => {
      const attrs = {};
      const children = [];
      const el = {
        tagName: tag.toUpperCase(),
        className: '',
        hidden: false,
        textContent: '',
        innerHTML: '',
        dataset: {},
        children,
        classList: { add: () => {} },
        setAttribute: (k, v) => { attrs[k] = v; },
        getAttribute: (k) => attrs[k],
        append: (...nodes) => { children.push(...nodes); },
        replaceChildren: () => { children.length = 0; },
        after: (node) => { created.push(node); },
        remove: () => {},
        addEventListener: () => {},
        get nextElementSibling() { return null; },
        get previousElementSibling() { return null; },
      };
      return el;
    },
  };
  try {
    const container = globalThis.document.createElement('div');
    const source = {
      servers: () => [{ id: 0, season: 's9', label: 'S9' }],
      realm: (key) => (key === 's9' ? { state: 'active', stale: false } : { state: 'disabled', stale: false }),
      seasonSix: () => ({ state: 'disabled', stale: false }),
      subscribe: () => () => {},
      retry: () => {},
      pick: () => {},
    };
    const stop = mountSeasonChooser(container, source, (s) => s.season, (s) => String(s.id), (s) => s.label, false);
    const seasons = created.filter((n) => n?.dataset?.season).map((n) => n.dataset.season);
    assert.deepEqual(seasons, ['s9']);
    stop();
  } finally {
    globalThis.document = prevDoc;
  }
});

test('mountSeasonChooser hides S6 & S9 columns in Classic-only mode and renders Classic servers cleanly', () => {
  const created = [];
  const prevDoc = globalThis.document;
  globalThis.document = {
    activeElement: null,
    createElement: (tag) => {
      const attrs = {};
      const children = [];
      return {
        tagName: tag.toUpperCase(),
        className: '',
        hidden: false,
        textContent: '',
        innerHTML: '',
        dataset: {},
        children,
        classList: { add: () => {} },
        setAttribute: (k, v) => { attrs[k] = v; },
        getAttribute: (k) => attrs[k],
        append: (...nodes) => { children.push(...nodes); },
        replaceChildren: () => { children.length = 0; },
        after: (node) => { created.push(node); },
        remove: () => {},
        addEventListener: () => {},
        get nextElementSibling() { return null; },
        get previousElementSibling() { return null; },
      };
    },
  };
  try {
    const container = globalThis.document.createElement('div');
    const source = {
      servers: () => [{ id: 10, season: 'classic', label: 'Classic 1' }],
      realm: (key) => (key === 'classic' ? { state: 'active', stale: false } : { state: 'disabled', stale: false }),
      seasonSix: () => ({ state: 'disabled', stale: false }),
      subscribe: () => () => {},
      retry: () => {},
      pick: () => {},
    };
    const stop = mountSeasonChooser(container, source, (s) => s.season, (s) => String(s.id), (s) => s.label, false);
    const seasons = created.filter((n) => n?.dataset?.season).map((n) => n.dataset.season);
    assert.deepEqual(seasons, ['classic']);
    stop();
  } finally {
    globalThis.document = prevDoc;
  }
});
