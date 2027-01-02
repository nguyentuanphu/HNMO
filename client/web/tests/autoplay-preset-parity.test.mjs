import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { defaultAutoPlayConfig } from '../public/js/game/autoPlayConfig.js';
import { ULTIMATE_PRESETS } from '../public/js/game/autoPlayExtras.js';
import { applyMuHelperPresetConfig } from '../public/js/ui/autoPlayHnmoTabs.js';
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

test('applyMuHelperPresetConfig matches desktop MuHelperConfigWindow.cpp:592-675 field by field', () => {
  const knightFeatures = { skill3: true, combo: true, pet: false, party: false, autoHeal: false, drainLife: false };
  const elfFeatures = { skill3: true, combo: false, pet: false, party: true, autoHeal: true, drainLife: false };

  // Solo training (balanced)
  const solo = defaultAutoPlayConfig();
  applyMuHelperPresetConfig(solo, 'balanced', knightFeatures, false);
  assert.equal(solo.huntingRange, 6);
  assert.equal(solo.obtainingRange, 8);
  assert.equal(solo.useHealPotion, true);
  assert.equal(solo.potionThreshold, 60);
  assert.equal(solo.fallbackBasicAttack, true);
  assert.equal(solo.useCombo, false);
  assert.equal(solo.pickAllItems, true);
  assert.equal(solo.pickSelectItems, false);

  // Party buff (Elf)
  const party = defaultAutoPlayConfig();
  applyMuHelperPresetConfig(party, 'partyBuff', elfFeatures, false);
  assert.equal(party.supportParty, true);
  assert.equal(party.autoHealParty, true);
  assert.equal(party.healPartyThreshold, 60);
  assert.equal(party.buffDuration, true);
  assert.equal(party.buffDurationParty, true);
  assert.equal(party.buffCastInterval, 15);
  assert.equal(party.potionThreshold, 70);
  assert.equal(party.pickAllItems, false);
  assert.equal(party.pickSelectItems, true);
  assert.equal(party.pickJewel, true);
  assert.equal(party.pickZen, true);

  // Boss hunt (DK with 3 skills, non-Classic)
  const boss = defaultAutoPlayConfig();
  boss.skills = [41, 42, 43];
  applyMuHelperPresetConfig(boss, 'bossHunt', knightFeatures, false);
  assert.equal(boss.longRangeCounterAttack, true);
  assert.equal(boss.useSelfDefense, true);
  assert.equal(boss.potionThreshold, 70);
  assert.equal(boss.repairItem, true);
  assert.equal(boss.pickAllItems, false);
  assert.equal(boss.pickSelectItems, true);
  assert.equal(boss.pickJewel, true);
  assert.equal(boss.pickExcellent, true);
  assert.equal(boss.pickAncient, true);
  assert.equal(boss.useCombo, true);

  // Boss hunt on Classic: no ancient pickup, no combo
  const bossClassic = defaultAutoPlayConfig();
  bossClassic.skills = [41, 42, 43];
  applyMuHelperPresetConfig(bossClassic, 'bossHunt', knightFeatures, true);
  assert.equal(bossClassic.pickAncient, false);
  assert.equal(bossClassic.useCombo, false);

  // AFK farm
  const afk = defaultAutoPlayConfig();
  applyMuHelperPresetConfig(afk, 'afkFarm', knightFeatures, false);
  assert.equal(afk.returnToOriginalPosition, true);
  assert.equal(afk.maxSecondsAway, 10);
  assert.equal(afk.repairItem, true);
  assert.equal(afk.pickAllItems, true);
  assert.equal(afk.pickSelectItems, false);
});

test('cross-client preset parity: reads desktop MuHelperConfigWindow.cpp values directly', () => {
  const cfgCpp = fs.readFileSync(
    path.join(repoRoot, 'client/src/source/UI/MuHelper/MuHelperConfigWindow.cpp'),
    'utf8',
  );
  // Common MU Helper defaults from ApplyQuickPreset
  assert.match(cfgCpp, /c\.iHuntingRange\s*=\s*std::min\(6,\s*MaxHuntingRange\);/);
  assert.match(cfgCpp, /c\.iPotionThreshold\s*=\s*60;/);
  assert.match(cfgCpp, /c\.iBuffCastInterval\s*=\s*15;/);
  assert.match(cfgCpp, /c\.iMaxSecondsAway\s*=\s*10;/);

  // Web ULTIMATE_PRESETS hold the agreed pattern numbers
  assert.equal(ULTIMATE_PRESETS.balanced.manaPotionsToBuy, 10);
  assert.equal(ULTIMATE_PRESETS.afkFarm.potionsToBuy, 40);
  assert.equal(ULTIMATE_PRESETS.afkFarm.manaPotionsToBuy, 20);
  assert.equal(ULTIMATE_PRESETS.bossHunt.sdThreshold, 50);
  assert.equal(ULTIMATE_PRESETS.bossHunt.retreatHpPercent, 15);
});
