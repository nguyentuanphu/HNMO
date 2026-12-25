// The keys which open windows in the game (src/main.ts): one key opens one window. Every handler of the page sees a key,
// so a plain letter must leave its Shift variant alone, and no two handlers may ask for the same key.
// Run: node --test client/web/tests/*.test.mjs.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const source = readFileSync(new URL('../src/main.ts', import.meta.url), 'utf8');

/** What each `if` on a key asks for: the key, and whether each modifier must be down (true), up (false) or doesn't matter. */
function shortcuts() {
  const found = [];
  source.split(/\r?\n/).forEach((line, index) => {
    const key = /event\.key(?:\.toLowerCase\(\))? === '([a-z]|F\d+)'/.exec(line);
    if (!key || !/toggle\(\)|toggleGuide|toggleTab|\{$/.test(line)) return;
    const modifier = (name) => line.includes(`!event.${name}`) ? false : line.includes(`event.${name}`) ? true : undefined;
    // An `else if` is asked only when the ones before it said no.
    found.push({ line: index + 1, chained: /else if/.test(line), key: key[1], shift: modifier('shiftKey'), alt: modifier('altKey'), ctrl: modifier('ctrlKey') });
  });
  return found;
}

const meets = (a, b) => a === undefined || b === undefined || a === b;

test('no key opens two windows', () => {
  const all = shortcuts();
  assert.ok(all.length > 25, `only ${all.length} shortcuts found`);
  const twice = [];
  all.forEach((a, i) => all.slice(i + 1).forEach((b) => {
    if (b.chained && b.line - a.line <= 3) return;
    if (a.key === b.key && meets(a.shift, b.shift) && meets(a.alt, b.alt) && meets(a.ctrl, b.ctrl)) twice.push(`${a.key}: main.ts:${a.line} and main.ts:${b.line}`);
  }));
  assert.deepEqual(twice, []);
});

test('Alt+G opens the gift box, Alt+M does not, and Alt+G leaves the guild window alone', () => {
  const all = shortcuts();
  const opens = (key) => all.filter((entry) => entry.key === key && entry.alt === true);
  const lines = source.split(/\r?\n/);
  assert.equal(opens('g').length, 1);
  assert.match(lines[opens('g')[0].line - 1], /giftBox\.toggle\(\)/);
  assert.deepEqual(opens('m'), []);
  const social = readFileSync(new URL('../src/game/social.ts', import.meta.url), 'utf8');
  const guild = social.indexOf("key === 'g'");
  assert.ok(guild > 0);
  assert.ok(social.slice(social.lastIndexOf('addEventListener(\'keydown\'', guild), guild).includes('event.altKey || event.metaKey || event.repeat) return;'));
});

test('no text of the web game still names Alt+M for the gift box', () => {
  assert.ok(!readFileSync(new URL('../src/giftBoxTexts.ts', import.meta.url), 'utf8').includes('Alt+M'));
});

test('Classic opens no window it does not have, by key or by menu event', () => {
  const lines = source.split(/\r?\n/);
  for (const name of ['market', 'escrow', 'jewelBank', 'marriage', 'seasonPlan', 'leftovers', 'mountChain']) {
    const uses = lines.flatMap((line, index) => line.includes(`${name}.toggle()`) || line.includes(`${name}.open()`) ? [index] : []);
    assert.ok(uses.length >= 2, `${name}: ${uses.length} openers found`);
    for (const index of uses) {
      assert.ok(lines.slice(index - 5, index + 1).some((line) => line.includes('realmFeatures().isClassic')), `main.ts:${index + 1} opens ${name} without asking for Classic`);
    }
  }
});
