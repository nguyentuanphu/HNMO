import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { ULTIMATE_PRESETS } from '../public/js/game/autoPlayExtras.js';
import { ALL_CLASS_CODES, AUTO_PLAY_CLASS_PRESETS } from '../public/js/ui/autoPlayPresetsAndLoot.js';

const webRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const repoRoot = path.resolve(webRoot, '../..');

test('every class preset hunting range stays within the server cap (1..6)', () => {
  for (const code of ALL_CLASS_CODES) {
    const preset = AUTO_PLAY_CLASS_PRESETS[code];
    assert.ok(preset, `missing class preset ${code}`);
    assert.ok(
      preset.huntRange >= 1 && preset.huntRange <= 6,
      `${code} huntRange ${preset.huntRange} exceeds server cap 6`,
    );
  }
});

test('web ULTIMATE_PRESETS hold the agreed reference values and desktop source contains matching presets', () => {
  // Agreed reference values (Main #8306969686): web is the pattern.
  assert.equal(ULTIMATE_PRESETS.balanced.potionsToBuy, 20);
  assert.equal(ULTIMATE_PRESETS.balanced.manaPotionsToBuy, 10);
  assert.equal(ULTIMATE_PRESETS.balanced.manaThreshold, 30);

  assert.equal(ULTIMATE_PRESETS.afkFarm.potionsToBuy, 40);
  assert.equal(ULTIMATE_PRESETS.afkFarm.manaPotionsToBuy, 20);
  assert.equal(ULTIMATE_PRESETS.afkFarm.manaThreshold, 35);
  assert.equal(ULTIMATE_PRESETS.afkFarm.sdThreshold, 40);

  assert.equal(ULTIMATE_PRESETS.bossHunt.manaThreshold, 40);
  assert.equal(ULTIMATE_PRESETS.bossHunt.sdThreshold, 50);
  assert.equal(ULTIMATE_PRESETS.bossHunt.retreatHpPercent, 15);

  const cpp = fs.readFileSync(
    path.join(repoRoot, 'client/src/source/MUHelper/MuHelperHnmoState.cpp'),
    'utf8',
  );
  assert.match(cpp, /case UltimatePreset::Balanced:/);
  assert.match(cpp, /case UltimatePreset::AfkFarm:/);
  assert.match(cpp, /case UltimatePreset::BossHunt:/);
});
