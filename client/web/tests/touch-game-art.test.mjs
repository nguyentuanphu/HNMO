import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { lightToAlpha, windowIcon } from '../public/js/ui/touchArt.js';

const here = path.dirname(fileURLToPath(import.meta.url));
const source = (file) => fs.readFileSync(path.resolve(here, '../src/ui', file), 'utf8').replace(/\r\n/g, '\n');
const interfaceFolder = path.resolve(here, '../../src/bin/Data/Interface');

/** The file behind a picture's name: .tga is stored as .OZT and .jpg as .OZJ, without regard to upper and lower case. */
function pictureExists(folder, name) {
  let current = folder;
  for (const part of name.replace(/\.tga$/i, '.OZT').replace(/\.jpg$/i, '.OZJ').split('/')) {
    const found = fs.readdirSync(current).find((entry) => entry.toLowerCase() === part.toLowerCase());
    if (!found) return false;
    current = path.join(current, found);
  }
  return true;
}

test('the touch controls draw nothing of their own: no svg, colour runs, round corners or symbols', () => {
  for (const file of ['mobileHud.ts', 'touchControls.ts', 'touchArt.ts']) {
    const text = source(file);
    for (const own of [/<svg/i, /gradient\(/, /border-radius: *[1-9]/, /\p{Extended_Pictographic}/u, /[▲▼◀▶▾▸⛶✕⋯☰]/]) {
      assert.equal(text.match(own)?.[0], undefined, file);
    }
  }
});

test('every picture of the touch controls is in the game data', () => {
  const art = source('touchArt.ts');
  const names = [
    ...[...art.matchAll(/^  \w+: \['([^']+)'/gm)].map((match) => match[1]),
    ...[...art.matchAll(/src: "\.\.\/\.\.\/\.\.\/([^"$]+)"/g)].map((match) => match[1]),
  ];
  assert.ok(names.length > 35, `${names.length} pictures`);
  assert.deepEqual(names.filter((name) => !pictureExists(interfaceFolder, name)), []);
  const effects = [...art.matchAll(/^  '--touch[\w-]+': '([^']+)'/gm)].map((match) => match[1]);
  assert.equal(effects.length, 4);
  assert.deepEqual(effects.filter((name) => !pictureExists(path.resolve(interfaceFolder, '../Effect'), name)), []);
  for (const mark of ['cha', 'npc', 'party', 'portal']) assert.ok(pictureExists(interfaceFolder, `mini_map_ui_${mark}.tga`));
});

test('the touch areas keep their sizes', () => {
  const hud = source('mobileHud.ts');
  const sizes = {
    '.mh-top-btn, .mh-round-btn': 44, '.mh-circle-btn': 44, '.mh-power': 44, 'body.hnmo-modern-hud #touchBar button': 44,
    'body.hnmo-modern-hud #touchFight button, .mh-right-tools .mh-arc': 44,
    'body.hnmo-modern-hud #touchFight button:not(.potion):not(.fight)': 46, 'body.hnmo-modern-hud #touchFight button.fight': 76,
  };
  for (const [selector, size] of Object.entries(sizes)) {
    const rule = hud.split('\n' + selector + ' {')[1]?.split('}')[0] ?? '';
    assert.match(rule, new RegExp(`[ \\n]height: ${size}px`), selector);
  }
  const controls = source('touchControls.ts');
  assert.match(controls, /#touchBar button \{ min-width: 44px; min-height: 44px;/);
  assert.match(controls, /#touchFight button \{ min-width: 40px; min-height: 40px;/);
  assert.match(controls, /#touchFight \.fight \{[^}]*width: 85px; height: 85px;/);
});

test('a skill icon keeps the cut of its own cell', () => {
  // `background-size: cover !important` showed the whole sheet of icons in every skill button.
  const rule = source('mobileHud.ts').split('#touchFight button .mh-skill-icon {')[1].split('}')[0];
  assert.doesNotMatch(rule, /background/);
});

test('light on black becomes see-through', () => {
  const pixels = new Uint8ClampedArray([0, 0, 0, 255, 128, 64, 0, 255, 255, 255, 255, 255]);
  lightToAlpha(pixels);
  assert.deepEqual([...pixels], [0, 0, 0, 0, 255, 128, 0, 128, 255, 255, 255, 255]);
});

test('a window without a picture in the game has no icon and says its name', () => {
  assert.equal(windowIcon({ key: 'i' }), 'bag');
  assert.equal(windowIcon({ event: 'hnmo-market-open' }), 'store');
  assert.equal(windowIcon({ event: 'hnmo-arena-open' }), 'boss');
  assert.equal(windowIcon({ event: 'hnmo-bug-report-open' }), 'guide');
  assert.equal(windowIcon({ event: 'hnmo-catchup-open' }), 'reset');
  assert.equal(windowIcon({ event: 'hnmo-event-alerts-open' }), 'missions');
  assert.equal(windowIcon({ event: 'hnmo-marriage-open' }), undefined);
});
