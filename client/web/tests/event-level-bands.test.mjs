import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const load = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);
const { bloodCastleEntry, devilSquareEntry } = await load('game/events.js');
const { templeEnterLevel } = await load('game/instanceEvents.js');
const { setSeason } = await load('dataRoot.js');

// The desktop client's table; the server's own test compares it with the server's data.
const header = fs.readFileSync(path.resolve(here, '../../src/source/GameLogic/Events/EventLevelBands.h'), 'utf8');
const bandsOf = (name) => {
  const line = header.match(new RegExp(`LevelBand ${name}\\[\\] = \\{(.*)\\};`))[1];
  return [...line.matchAll(/\{(\d+), (\d+)\}/g)].map((m) => [Number(m[1]), Number(m[2])]);
};
const DARK_WIZARD = 0, MAGIC_GLADIATOR = 3;

for (const classic of [false, true]) {
  for (const [entry, name] of [[bloodCastleEntry, 'castle'], [devilSquareEntry, 'square']]) {
    for (const classIndex of [DARK_WIZARD, MAGIC_GLADIATOR]) {
      const table = `${name}${classIndex === MAGIC_GLADIATOR ? 'Higher' : ''}${classic ? 'Classic' : ''}`;
      test(`the web offers the same bands as the desktop client: ${table}`, () => {
        setSeason(classic ? 'classic' : 's6');
        const bands = bandsOf(table);
        bands.forEach(([low, high], i) => {
          for (const level of [low, high]) assert.equal(entry({ level, classIndex, master: false }).active, i, `level ${level}`);
          const label = entry({ level: low, classIndex, master: false }).buttons[i].label;
          assert.ok(label.includes(String(low)) && label.includes(String(high)), label);
        });
        // Classic has no castle or square for master levels.
        assert.equal(entry({ level: 15, classIndex, master: false }).buttons.length, bands.length + (classic ? 0 : 1));
        setSeason('s6');
      });
    }
  }
}

test('a third class goes by its present level after a reset', () => {
  setSeason('s6');
  const castle = (level, classIndex = DARK_WIZARD) => bloodCastleEntry({ level, classIndex, master: true });
  assert.equal(castle(400).active, 7);
  assert.equal(castle(331).active, 7);
  assert.equal(castle(330).active, 5);
  assert.equal(castle(20).active, 0);
  assert.deepEqual(castle(20).buttons.map((button) => button.enabled), [true, false, false, false, false, false, false, false]);
  assert.equal(devilSquareEntry({ level: 311, classIndex: MAGIC_GLADIATOR, master: true }).active, 6);
  assert.equal(devilSquareEntry({ level: 310, classIndex: MAGIC_GLADIATOR, master: true }).active, 4);
  assert.equal(templeEnterLevel({ level: 400, classIndex: DARK_WIZARD, master: true }), 6);
  assert.equal(templeEnterLevel({ level: 300, classIndex: DARK_WIZARD, master: true }), 2);
  assert.equal(templeEnterLevel({ level: 300, classIndex: DARK_WIZARD, master: false }), 2);
  assert.equal(templeEnterLevel({ level: 100, classIndex: DARK_WIZARD, master: true }), 6);
});
