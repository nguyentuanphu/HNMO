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
