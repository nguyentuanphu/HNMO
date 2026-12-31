import test from 'node:test';
import assert from 'node:assert/strict';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const { groupBySeason, normalizeBaseServerSeason, seasonColumnTexts } = await import(
  pathToFileURL(path.resolve(__dirname, '../public/js/ui/seasonColumns.js')).href
);

test('a Season 6.3 base server labelled s9 stays in Season 6.3 and never enters the s9 column', () => {
  const mislabelled = [0, 1, 2].map((id) => {
    const meta = normalizeBaseServerSeason({ season: 's9', worldSeason: 's9', worldLabel: 'WrongLabel' });
    return { id, season: meta.season, meta };
  });
  const grouped = groupBySeason(mislabelled, (s) => s.season);
  assert.equal(grouped.s6.length, 3);
  assert.equal(grouped.s9.length, 0);
  assert.equal(mislabelled[0].meta.season, 's6');
  assert.equal(mislabelled[0].meta.worldSeason, 's6');
});

test('servers go to their world\'s season, in the order they came', () => {
  const grouped = groupBySeason(
    [
      { id: 1, season: 's9' },
      { id: 2, season: 's6' },
      { id: 3, season: 'classic' },
      { id: 4, season: 's9' },
    ],
    (s) => s.season,
  );
  assert.deepEqual(grouped.s6.map((s) => s.id), [2]);
  assert.deepEqual(grouped.s9.map((s) => s.id), [1, 4]);
  assert.deepEqual(grouped.classic.map((s) => s.id), [3]);
  assert.deepEqual(grouped.arena, []);
});

test('a server without a known season is Season 6.3\'s', () => {
  const grouped = groupBySeason([{ id: 7, season: undefined }], (s) => s.season);
  assert.deepEqual(grouped.s6.map((s) => s.id), [7]);
});

test('the Arena\'s servers have a column of their own', () => {
  const grouped = groupBySeason([{ id: 9, season: 'arena' }], (s) => s.season);
  assert.deepEqual(grouped.arena.map((s) => s.id), [9]);
});

test('the texts exist in English and Vietnamese', () => {
  const en = seasonColumnTexts(false);
  const vi = seasonColumnTexts(true);
  assert.equal(en.heading.s6, 'Season 6.3');
  assert.equal(en.heading.s9, 'Season 9');
  assert.equal(en.heading.classic, 'Classic 0.97d');
  assert.equal(vi.heading.arena, 'Đấu trường');
});
