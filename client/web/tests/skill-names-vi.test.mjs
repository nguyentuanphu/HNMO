// The web game has its own Vietnamese texts; the skill names in them must be the server's (SkillNames.vi.resx).
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const WEB_ROOT = path.resolve(import.meta.dirname, '..');
const RESOURCES = path.resolve(WEB_ROOT, '../../server/src/Persistence/Initialization/Properties');

// Items with the same English name as a skill: players see the item's name here.
const ITEM_NAMES = new Set(['Potion of Bless', 'Potion of Soul']);

// Berserker is a monster and an item set, too, which keep their name (vietnamese-texts.test.mjs compares those).
const OTHER_NAMES = new Set([...ITEM_NAMES, 'Berserker']);

function readResource(file) {
  const xml = fs.readFileSync(path.join(RESOURCES, file), 'utf8');
  const decode = (text) => text.replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&amp;/g, '&');
  return new Map([...xml.matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g)].map((m) => [m[1], decode(m[2])]));
}

/** The English name of each skill with its Vietnamese one(s). */
function serverNames() {
  const vietnamese = readResource('SkillNames.vi.resx');
  const names = new Map();
  for (const [key, english] of readResource('SkillNames.resx')) {
    if (!vietnamese.has(key) || OTHER_NAMES.has(english)) continue;
    if (!names.has(english)) names.set(english, new Set());
    names.get(english).add(vietnamese.get(key));
  }

  return names;
}

const files = {
  'public/data/lang/vi.json': (json) => json.texts,
  'tools/lang/vi-overrides.json': (json) => json,
};

for (const [file, texts] of Object.entries(files)) {
  test(`${file} has the server's Vietnamese skill names`, () => {
    const own = texts(JSON.parse(fs.readFileSync(path.join(WEB_ROOT, file), 'utf8')));
    let compared = 0;
    const wrong = [];
    for (const [english, vietnamese] of serverNames()) {
      if (!(english in own)) continue;
      compared++;
      if (!vietnamese.has(own[english])) wrong.push(`${english}: "${own[english]}" instead of "${[...vietnamese].join('" or "')}"`);
    }

    assert.ok(compared > 250, `only ${compared} skill names were found`);
    assert.deepEqual(wrong, []);
  });
}

test('the items with the name of a skill have the server\'s item names', () => {
  const english = readResource('ItemNames.resx');
  const vietnamese = readResource('ItemNames.vi.resx');
  const own = JSON.parse(fs.readFileSync(path.join(WEB_ROOT, 'public/data/lang/vi.json'), 'utf8')).texts;
  // An item with another name for each level has them in one text, separated by semicolons.
  const itemNames = new Map([...english].flatMap(([key, value]) => {
    const translated = (vietnamese.get(key) ?? '').split(';');
    return value.split(';').map((name, level) => [name, translated[level]]);
  }));
  for (const name of ITEM_NAMES) assert.equal(own[name], itemNames.get(name));
});
