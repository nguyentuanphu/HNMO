// The Vietnamese texts say the same numbers and values as the English ones, and name things as the server does.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const { texts } = JSON.parse(fs.readFileSync(path.join(root, 'public/data/lang/vi.json'), 'utf8'));

// %name, %cost: replaced by their word. %d, %s, %ls: replaced in their order, also right before a unit ("%dseconds", "%dd").
const NAMED = /%(?!(?:ls|lu|llu|lld|[dsu](?:seconds|minutes|days|zen|[dhm])?)(?![a-z]))[a-z]{2,}/g;
const PRINTF = /%(?:%|[-+#0]*\d*(?:\.\d+)?(?:I64|ll|l|h)?[dsfuxXc])/g;
const INDEXED = /\{[^{}]*\}/g;
const named = (text) => (text.match(NAMED) ?? []).sort();
const printf = (text) => text.replace(NAMED, ' ').match(PRINTF) ?? [];
const indexed = (text) => (text.match(INDEXED) ?? []).sort();
const numbers = (text) => (text.replace(NAMED, ' ').replace(PRINTF, ' ').match(/\d+(?:[.,]\d{3})+(?!\d)|\d+/g) ?? []).map((number) => number.replace(/\D/g, ''));

// English says these numbers as words.
const NUMBER_WORDS = /\b(?:one|two|three|third|second|first|fourth|fifth|sixth|January|February|March|April|May|June|July|August|September|October|November|December|Oct|Nov)\b/i;
// The three servers have numbers instead of names in Vietnamese; the server numbers the first of three equal master skills.
// Pre-con/Sub-con use numbered Vietnamese labels ("Đ.kiện 1"/"Đ.kiện 2") matching Game.vi.resx; error2 drops the trailing 2 ("Lỗi").
const NUMBERED = ['Valhalla', 'Helheim', 'Midgard', 'Critical DMG Inc PowUp', 'Dark Spirit Str', 'Pre-con', 'Sub-con', 'error2'];

test('every value which the game puts into a text is there in Vietnamese too', () => {
  const wrong = Object.entries(texts).filter(([english, vietnamese]) =>
    String(named(english)) !== String(named(vietnamese))
    || String(printf(english)) !== String(printf(vietnamese))
    || String(indexed(english)) !== String(indexed(vietnamese)));
  assert.deepEqual(wrong, []);
});

test('the check sees a cut placeholder, a lost word and a changed order', () => {
  assert.notDeepEqual(printf('Bonus: %ls'), printf('Thưởng: %l'));
  assert.notDeepEqual(named('takes %wait'), named('mất %đợi'));
  assert.notDeepEqual(printf('%s of %d'), printf('%d của %s'));
  assert.deepEqual(printf('Duration: %dseconds'), ['%d']);
  assert.deepEqual(printf('%dd %dh left'), ['%d', '%d']);
  assert.deepEqual(printf('%dh %dm left'), ['%d', '%d']);
  assert.deepEqual(printf('%dm left'), ['%d']);
  assert.notDeepEqual(named('takes %dx'), []);
});

test('no number of an English text is lost or changed in Vietnamese', () => {
  const wrong = [];
  for (const [english, vietnamese] of Object.entries(texts)) {
    const left = numbers(vietnamese);
    const lost = numbers(english).filter((number) => {
      const at = left.indexOf(number);
      if (at >= 0) left.splice(at, 1);
      return at < 0;
    });
    if (english === 'error2' && vietnamese === 'Lỗi') continue;
    if (lost.length || (left.length && !NUMBER_WORDS.test(english) && !NUMBERED.includes(english))) wrong.push([english, vietnamese]);
  }
  assert.deepEqual(wrong, []);
});

test('items, monsters and maps have the names of the server', () => {
  const folder = path.resolve(root, '../../server/src/Persistence/Initialization/Properties');
  const read = (file) => new Map([...fs.readFileSync(path.join(folder, file), 'utf8').matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([^<]*)<\/value>/g)]
    .map(([, key, value]) => [key, value.replaceAll('&lt;', '<').replaceAll('&gt;', '>').replaceAll('&amp;', '&')]));
  // The event keeps its name in the windows, only its monster has a Vietnamese one; the class is not the monster.
  const others = new Set(['Doppelganger', 'Dark Knight']);
  let compared = 0;
  const wrong = [];
  for (const group of ['ItemNames', 'SeasonNineItemNames', 'ItemSetNames', 'MonsterNames', 'SeasonNineMonsterNames', 'MerchantNames', 'MapNames', 'SeasonNineMapNames', 'WarpNames', 'MiniGameNames']) {
    const vietnamese = read(`${group}.vi.resx`);
    for (const [key, english] of read(`${group}.resx`)) {
      if (texts[english] === undefined || others.has(english)) continue;
      compared++;
      if (texts[english] !== vietnamese.get(key)) wrong.push([group, english, texts[english], vietnamese.get(key)]);
    }
  }
  assert.ok(compared > 1000, `${compared} names were compared`);
  assert.deepEqual(wrong, []);
});
