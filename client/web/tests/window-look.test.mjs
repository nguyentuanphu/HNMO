import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  SHARED_WINDOW_ART,
  WINDOW_LOOK_PALETTES,
  resolveWindowLookSeason,
} from '../public/js/ui/windowLook.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const dataRoot = path.resolve(__dirname, '../../src/bin/Data');

test('windowLook resolves seasons and points to existing shared theme art PNGs for s6, classic, s9, and arena', () => {
  assert.equal(resolveWindowLookSeason('s6'), 's6');
  assert.equal(resolveWindowLookSeason('arena'), 's6');
  assert.equal(resolveWindowLookSeason('classic'), 'classic');
  assert.equal(resolveWindowLookSeason('s9'), 's9');

  const s6 = WINDOW_LOOK_PALETTES.s6;
  assert.equal(s6.title, '#ffffff');
  assert.equal(s6.lab, '#ffffff');
  assert.equal(s6.p1, '#2f6390');

  for (const season of ['s6', 'classic', 's9']) {
    const art = SHARED_WINDOW_ART[season];
    for (const url of Object.values(art)) {
      assert.ok(url.startsWith('/data/Interface/RmlUi/themes/'), `Expected shared theme path: ${url}`);
      const diskPath = path.join(dataRoot, url.slice('/data/'.length));
      assert.equal(fs.existsSync(diskPath), true, `Missing shared art asset: ${diskPath}`);
    }
  }
});
