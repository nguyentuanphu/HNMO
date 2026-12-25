// The texts of the item files, which the desktop and the web client share: each has its Vietnamese, with the same
// placeholders as the English, and the web's dictionary doesn't call the item by another name.
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const items = fileURLToPath(new URL('../../src/bin/Data/Items/', import.meta.url));
const read = (file) => JSON.parse(readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));

function* textsOf(value, place) {
  if (!value || typeof value !== 'object') return;
  if (typeof value.en === 'string') { yield { place, text: value }; return; }
  for (const [key, part] of Object.entries(value)) {
    yield* textsOf(part, `${place}/${Array.isArray(value) ? part?.number ?? key : key}`);
  }
}

const texts = readdirSync(items, { recursive: true }).filter((file) => file.endsWith('.json'))
  .flatMap((file) => [...textsOf(read(items + file), file.replaceAll('\\', '/'))]);
// "{durability} / 10" has no words to translate.
const translated = texts.filter(({ text }) => Object.keys(text).length > 1 && /[A-Za-z]/.test(text.en.replace(/\{\w+\}/g, '')));
const marks = (text) => [...text.matchAll(/\{\w+\}/g)].map(String).sort().join();

test('every item text has its Vietnamese, with the same placeholders', () => {
  assert.ok(translated.length > 1500, `${translated.length} texts`);
  assert.deepEqual(translated.filter(({ text }) => !text.vi).map(({ place, text }) => `${place}: ${text.en}`), []);
  assert.deepEqual(translated.filter(({ text }) => marks(text.vi) !== marks(text.en)).map(({ place, text }) => `${place}: ${text.vi}`), []);
});

test("the web's dictionary calls an item by the name in the item files", () => {
  const { texts: dictionary } = read(fileURLToPath(new URL('../public/data/lang/vi.json', import.meta.url)));
  const names = new Map();
  for (const { place, text } of translated) {
    if (/\/(name|nameLines\/\d+\/text)$/.test(place)) names.set(text.en, [...names.get(text.en) ?? [], text.vi.toLowerCase()]);
  }
  assert.deepEqual([...names].filter(([english, all]) => english in dictionary && !all.includes(dictionary[english].toLowerCase()))
    .map(([english, all]) => `${english}: ${dictionary[english]} / ${all[0]}`), []);
});
