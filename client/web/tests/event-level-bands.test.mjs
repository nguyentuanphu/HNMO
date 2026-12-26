import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const load = (file) => import(pathToFileURL(path.resolve(here, '../public/js', file)).href);
const { bloodCastleEntry, devilSquareEntry } = await load('game/events.js');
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
