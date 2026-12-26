// The buffs which the server's skills cause must have the skill's Vietnamese name (SkillNames.vi.resx) in the buff strip.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';

const RESOURCES = new URL('../../../server/src/Persistence/Initialization/Properties/', import.meta.url);
const { buffs } = JSON.parse(fs.readFileSync(new URL('../../src/bin/Data/Buffs/Buffs.json', import.meta.url), 'utf8').replace(/^\uFEFF/, ''));

// These buffs say in which state one is, not which skill was used.
const STATES = new Set(['Sleep', 'Blind', 'Poison', 'Ice', 'Defense', 'Stun', 'Invisibility', 'Increase Defense Success Rate']);
// These keep a text of their own: a potion has its item's name, and two spells of the Illusion Temple say what they do.
const OTHERS = new Set(['Potion of Soul', 'Spell of Protection', 'Spell of Restriction']);
// Names which are the same in Vietnamese.
const SAME = new Set(['GM']);

function readResource(file) {
  const xml = fs.readFileSync(new URL(file, RESOURCES), 'utf8');
  return new Map([...xml.matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g)].map((m) => [m[1], m[2].replace(/&apos;/g, "'").replace(/&amp;/g, '&')]));
}

test('a buff has the Vietnamese name of its skill', () => {
  const vietnamese = readResource('SkillNames.vi.resx');
  const skills = new Map([...readResource('SkillNames.resx')].map(([key, name]) => [name, vietnamese.get(key)]));
  const own = buffs.filter((b) => skills.get(b.displayName.en) && !STATES.has(b.displayName.en) && !OTHERS.has(b.displayName.en));
  assert.ok(own.length > 25, `only ${own.length} buffs have the name of a skill`);
  const wrong = own.filter((b) => b.displayName.vi.toLowerCase() !== skills.get(b.displayName.en).toLowerCase());
  assert.deepEqual(wrong.map((b) => `${b.number} ${b.displayName.en}: "${b.displayName.vi}" instead of "${skills.get(b.displayName.en)}"`), []);
});

test('no buff has an English name in Vietnamese', () => {
  assert.deepEqual(buffs.filter((b) => b.displayName.vi === b.displayName.en && !SAME.has(b.displayName.en)).map((b) => `${b.number} ${b.displayName.en}`), []);
});

test("the phone's buff row names the effect, not the skill with the same number", async (t) => {
  const { buffName, loadBuffData } = await import('../public/js/game/buffs.js');
  t.mock.method(globalThis, 'fetch', async () => ({ ok: true, json: async () => ({ buffs }) }));
  await loadBuffData();
  assert.equal(buffName(2, 'vi'), 'Tăng phòng thủ');
  assert.equal(buffName(5, 'vi'), 'Tăng sát thương chí mạng');
  assert.equal(buffName(5, 'fr'), buffName(5, 'en'));
  assert.equal(buffName(65000, 'vi'), null);
  const main = fs.readFileSync(new URL('../src/main.ts', import.meta.url), 'utf8');
  assert.match(main, /label: buffName\(b, currentLanguage\(\)\)/);
});
