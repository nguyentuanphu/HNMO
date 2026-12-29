import assert from 'node:assert/strict';
import test from 'node:test';
import {
  SEASON_FEATURE_LABELS,
  filterTooltipFeaturesForSeason,
  getSeasonCapabilities,
  getVisibleEquipmentSlots,
  isClassVisibleOnSeason,
  isEquipmentSlotVisibleOnSeason,
  isWingTierAllowedOnSeason,
} from '../src/ui/seasonUiCapabilities.ts';

test('Classic 0.97d hides DL, Summoner, RF, Wing 3+, Socket, Harmony, Pentagram, Muun, and Endgame', () => {
  const classic = getSeasonCapabilities('classic');
  assert.deepEqual(classic.playableClasses, ['DW', 'DK', 'Elf', 'MG']);
  assert.equal(isClassVisibleOnSeason('classic', 'DW'), true);
  assert.equal(isClassVisibleOnSeason('classic', 'DL'), false);
  assert.equal(isClassVisibleOnSeason('classic', 'Summoner'), false);
  assert.equal(isClassVisibleOnSeason('classic', 'RF'), false);

  assert.equal(classic.maxLevel, 350);
  assert.equal(classic.maxMasterLevel, 0);
  assert.equal(isWingTierAllowedOnSeason('classic', 2), true);
  assert.equal(isWingTierAllowedOnSeason('classic', 3), false);
  assert.equal(classic.muHelper, false);
  assert.equal(classic.endgameAllowed, false);
  assert.equal(isEquipmentSlotVisibleOnSeason('classic', 'pentagram'), false);
  assert.equal(isEquipmentSlotVisibleOnSeason('classic', 'muun'), false);
  assert.equal(getVisibleEquipmentSlots('classic').length, 12);
});

test('S6.3 and Arena expose 7 classes and Wing 3 without leaking S9-only Pentagram, Muun, or Gremory', () => {
  for (const season of ['s6', 'arena']) {
    const caps = getSeasonCapabilities(season);
    assert.equal(caps.playableClasses.length, 7);
    assert.equal(isClassVisibleOnSeason(season, 'Summoner'), true);
    assert.equal(isClassVisibleOnSeason(season, 'RF'), true);
    assert.equal(isWingTierAllowedOnSeason(season, 3), true);
    assert.equal(isWingTierAllowedOnSeason(season, 4), false);
    assert.equal(caps.socket, true);
    assert.equal(caps.harmony, true);
    assert.equal(caps.pentagram, false);
    assert.equal(caps.muun, false);
    assert.equal(caps.gremoryCase, false);
    assert.equal(getVisibleEquipmentSlots(season).length, 12);
  }
});

test('S9 exposes Pentagram, Muun, Gremory Case, and Master level 330 with EN/VI labels', () => {
  const s9 = getSeasonCapabilities('s9');
  assert.equal(s9.maxMasterLevel, 330);
  assert.equal(s9.pentagram, true);
  assert.equal(s9.muun, true);
  assert.equal(s9.gremoryCase, true);
  assert.equal(isWingTierAllowedOnSeason('s9', 3), true);
  assert.equal(isWingTierAllowedOnSeason('s9', 4), false);
  assert.deepEqual(getVisibleEquipmentSlots('s9').slice(-2), ['pentagram', 'muun']);
  assert.equal(getVisibleEquipmentSlots('s9').length, 14);

  assert.equal(SEASON_FEATURE_LABELS.en.pentagram, 'Pentagram');
  assert.equal(SEASON_FEATURE_LABELS.vi.pentagram, 'Ngũ hành');
  assert.equal(SEASON_FEATURE_LABELS.vi.muun, 'Thú cưng Muun');
  assert.equal(SEASON_FEATURE_LABELS.vi.gremoryCase, 'Hộp Gremory');
});

test('Tooltip feature rows filter cleanly per season without blank or leaked rows', () => {
  const all = ['excellent', 'ancient', 'harmony', 'socket', 'lucky', 'pentagram', 'muun', 'end-time'];
  assert.deepEqual(filterTooltipFeaturesForSeason('classic', all), ['excellent', 'ancient', 'end-time']);
  assert.deepEqual(
    filterTooltipFeaturesForSeason('s6', all),
    ['excellent', 'ancient', 'harmony', 'socket', 'lucky', 'end-time'],
  );
  assert.deepEqual(filterTooltipFeaturesForSeason('s9', all), all);
});
