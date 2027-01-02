import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { ULTIMATE_PRESETS } from '../public/js/game/autoPlayExtras.js';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');

test('ULTIMATE_PRESETS includes balanced, partyBuff, bossHunt, afkFarm', () => {
  assert.ok(ULTIMATE_PRESETS.balanced);
  assert.ok(ULTIMATE_PRESETS.partyBuff);
  assert.ok(ULTIMATE_PRESETS.bossHunt);
  assert.ok(ULTIMATE_PRESETS.afkFarm);
  assert.equal(ULTIMATE_PRESETS.partyBuff.preset, 'partyBuff');
});

test('autoPlayHnmoTabs renders the 5 unified presets in exact desktop order and a real /offlevel button', () => {
  const src = fs.readFileSync(path.join(root, 'src/ui/autoPlayHnmoTabs.ts'), 'utf8');
  const solo = src.indexOf("presetBtn('balanced', tx('Solo training'");
  const party = src.indexOf("presetBtn('partyBuff', tx('Party buff'");
  const boss = src.indexOf("presetBtn('bossHunt', tx('Boss hunt'");
  const afk = src.indexOf("presetBtn('afkFarm', tx('AFK farm'");
  const off = src.indexOf('id="uap-reset-all"');
  assert.ok(solo > 0 && solo < party && party < boss && boss < afk && afk < off, 'preset order mismatch');
  assert.match(src, /id="uap-offlevel-btn"/);
  assert.match(src, /onSendOffLevel\?\.\(\)/);
});

test('main.ts confirms and sends /offlevel when triggered from AutoPlaySettingsWindow', () => {
  const src = fs.readFileSync(path.join(root, 'src/main.ts'), 'utf8');
  assert.match(src, /onSendOffLevel:/);
  assert.match(src, /confirmInGame\(question\)/);
  assert.match(src, /Message:\s*'\/offlevel'/);
});
