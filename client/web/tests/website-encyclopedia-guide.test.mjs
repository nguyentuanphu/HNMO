import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const js = (file) => import(pathToFileURL(path.resolve(__dirname, '../public/js', file)).href);

test('filterEncyclopediaChoices matches EN and VI names diacritic-insensitively', async () => {
  const { filterEncyclopediaChoices } = await js('websiteItemGuide.js');
  const items = [
    { number: 1, name: { en: 'Short Sword', vi: 'Kiếm Ngắn' } },
    { number: 2, name: { en: 'Dragon Helm', vi: 'Mũ Rồng' } },
  ];
  assert.deepEqual(filterEncyclopediaChoices(items, 'kiem ngan').map((i) => i.number), [1]);
  assert.deepEqual(filterEncyclopediaChoices(items, 'Dragon').map((i) => i.number), [2]);
  assert.deepEqual(filterEncyclopediaChoices(items, 'nonexistent'), []);
  assert.equal(filterEncyclopediaChoices(items, '').length, 2);
});

test('renderMonsterList and renderMapList render AD monster-guide and map-guide payloads cleanly', async () => {
  const { renderMonsterList, renderMapList } = await js('websiteItemGuide.js');
  const prevDoc = globalThis.document;
  class FakeEl {
    constructor(tag) { this.tagName = tag; this.children = []; this._text = ''; }
    get textContent() { return this.children.length ? this.children.map((c) => c.textContent).join(' ') : this._text; }
    set textContent(v) { this._text = String(v ?? ''); }
    append(...nodes) { this.children.push(...nodes); }
    replaceChildren(...nodes) { this.children = [...nodes]; }
  }
  globalThis.document = { createElement: (tag) => new FakeEl(tag) };
  try {
    const mContainer = new FakeEl('div');
    renderMonsterList(mContainer, {
      page: 1, pages: 1, pageSize: 24, total: 1,
      monsters: [{
        number: 3, name: { en: 'Spider', vi: 'Nhện' }, level: 2, hp: 30,
        maps: [{ number: 0, name: { en: 'Lorencia', vi: 'Lorencia' } }],
        drops: [{ name: { en: 'Short Sword', vi: 'Kiếm Ngắn' }, chance: 0.05 }],
      }],
    });
    assert.match(mContainer.textContent, /Spider/);
    assert.match(mContainer.textContent, /Lorencia/);
    assert.match(mContainer.textContent, /5%/);

    const mapContainer = new FakeEl('div');
    renderMapList(mapContainer, {
      page: 1, pages: 1, pageSize: 24, total: 1,
      maps: [{
        number: 0, name: { en: 'Lorencia', vi: 'Lorencia' },
        expRate: 1.5, dropRate: 1.2, zenDropRate: 1.0, minimumLevel: 1,
        monsters: [{ number: 3, name: { en: 'Spider', vi: 'Nhện' }, level: 2 }],
      }],
    });
    assert.match(mapContainer.textContent, /Lorencia/);
    assert.match(mapContainer.textContent, /1\.5x/);
    assert.match(mapContainer.textContent, /Spider/);
  } finally {
    globalThis.document = prevDoc;
  }
});
