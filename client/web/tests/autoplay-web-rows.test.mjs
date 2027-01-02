import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

const webRoot = resolve(import.meta.dirname, '..');
const windowsSrc = readFileSync(resolve(webRoot, 'src/ui/autoPlayWindows.ts'), 'utf8');
const tabsSrc = readFileSync(resolve(webRoot, 'src/ui/autoPlayHnmoTabs.ts'), 'utf8');

test('row 18: Combo is hidden/disabled on Classic', () => {
  assert.match(windowsSrc, /combo:\s*features\.combo\s*&&\s*currentSeason\(\)\s*!==\s*'classic'/);
  assert.match(windowsSrc, /combo_allowed:\s*features\.combo\s*&&\s*currentSeason\(\)\s*!==\s*'classic'/);
  assert.match(windowsSrc, /combo:\s*feat\.combo\s*&&\s*currentSeason\(\)\s*!==\s*'classic'/);
  assert.match(windowsSrc, /combo_allowed:\s*autoPlayClassFeatures\(this\.options\.classIndex\)\.combo\s*&&\s*currentSeason\(\)\s*!==\s*'classic'/);
  assert.match(tabsSrc, /feat\.combo\s*&&\s*currentSeason\(\)\s*!==\s*'classic'\s*\?\s*cfgSwitchRow\('useCombo'/);
});

test('rows 23/24/33: legacy auto play defaults use 0 instead of 50/50/50/60', () => {
  assert.match(windowsSrc, /potion_pct:\s*'0',\s*heal_pct:\s*'0',\s*party_heal_pct:\s*'0',\s*buff_interval:\s*'0'/);
  assert.doesNotMatch(windowsSrc, /potion_pct:\s*'50'/);
});

test('row 27: SD potion switch and threshold are hidden on Classic', () => {
  assert.match(tabsSrc, /currentSeason\(\)\s*===\s*'classic'\s*\?\s*''\s*:\s*uapSwitchRow\('useSdPotion'/);
  assert.match(tabsSrc, /currentSeason\(\)\s*===\s*'classic'\s*\?\s*''\s*:\s*uapNumberRow\('sdThreshold'/);
});

test('row 34: legacy pick_minus clamps down to 0', () => {
  assert.match(windowsSrc, /case 'pick_minus':\s*c\.obtainingRange\s*=\s*Math\.max\(c\.obtainingRange\s*-\s*1,\s*0\);/);
  assert.doesNotMatch(windowsSrc, /case 'pick_minus':\s*c\.obtainingRange\s*=\s*Math\.max\(c\.obtainingRange\s*-\s*1,\s*1\);/);
});

test('row 39: extra item add rejects >= 12 items and names > 14 UTF-8 bytes with an inline message', () => {
  assert.match(tabsSrc, /cfg\.extraItems\.length\s*>=\s*12/);
  assert.match(tabsSrc, /new TextEncoder\(\)\.encode\(name\)\.length\s*>\s*14/);
  assert.match(tabsSrc, /id="hnmo-extra-item-error"/);
});

test('row 44: autoResetStopAt has max 999999 and clamps 0..999999', () => {
  assert.match(tabsSrc, /data-pref-num="autoResetStopAt"[^>]*max="999999"/);
  assert.match(tabsSrc, /prefs\.setAutoResetStopAt\(Math\.max\(0,\s*Math\.min\(999999,/);
});
