// The class change dialogs are the desktop's (Dialog.en.resx, Dialog.vi.resx, whose lengths fit the dialog window); the
// web takes its Vietnamese from the dictionary. Both say the same.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';

const read = (file) => readFileSync(new URL(`../../${file}`, import.meta.url), 'utf8');
const plain = (text) => text.replaceAll('&lt;', '<').replaceAll('&gt;', '>').replaceAll('&quot;', '"').replaceAll('&apos;', "'").replaceAll('&amp;', '&');
const resx = (file) => new Map([...read(file).matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([^<]*)<\/value>/g)]
  .map(([, name, value]) => [name, plain(value).replaceAll('\r\n', '\n')]));

test('the web shows the class change dialogs in the same Vietnamese as the desktop', () => {
  const english = resx('src/Localization/Dialog.en.resx'), vietnamese = resx('src/Localization/Dialog.vi.resx');
  const { texts } = JSON.parse(read('web/public/data/lang/vi.json'));
  assert.ok(english.size > 200, `${english.size} texts`);
  assert.deepEqual([...english].filter(([name, text]) => texts[text] !== vietnamese.get(name))
    .map(([name, text]) => `${name}: ${texts[text]} / ${vietnamese.get(name)}`), []);
});

test('the names of the class change quests, the titles of the window, have a Vietnamese text', () => {
  const { texts } = JSON.parse(read('web/public/data/lang/vi.json'));
  // As the quest file spells them.
  for (const name of ["Find the 'Scroll of Emperor'!", 'Three Treasures of Mu', "Gain'Hero status'!", "Secret of'Dark Stone'",
    'Evidence of Strength', 'Infiltrate into Balgass Barrack', "Into the 'Darkness' zone"]) assert.ok(texts[name], name);
});
