import assert from 'node:assert/strict';
import test from 'node:test';
import {
  AUDIO_NORM_TARGET_LUFS,
  dbToLinearGain,
  parseAudioNormManifest,
  resolveAudioNorm,
} from '../src/audio/audioNorm.ts';

test('dbToLinearGain converts dB to linear amplitude and clamps to [-48, +24]', () => {
  assert.equal(AUDIO_NORM_TARGET_LUFS, -16.0);
  assert.equal(dbToLinearGain(0), 1);
  assert.ok(Math.abs(dbToLinearGain(-6) - 10 ** (-6 / 20)) < 1e-6);
  assert.ok(Math.abs(dbToLinearGain(6) - 10 ** (6 / 20)) < 1e-6);
  assert.equal(dbToLinearGain(-99), 10 ** (-48 / 20));
  assert.equal(dbToLinearGain(99), 10 ** (24 / 20));
  assert.equal(dbToLinearGain(Number.NaN), 1);
});

test('parseAudioNormManifest validates schema v1, -16.0 LUFS, and entry bounds', () => {
  const table = parseAudioNormManifest({
    version: 1,
    targetLufs: -16.0,
    entries: [
      { id: 'SOUND_SWORD_01', onsetSec: 0.04, gainDb: -3.5 },
      { id: 'bad_onset', onsetSec: 6.0, gainDb: 0 },
      { id: 'bad_gain', onsetSec: 0.1, gainDb: 30 },
      { id: '', onsetSec: 0.1, gainDb: 0 },
    ],
  });
  assert.equal(table.size, 1);
  assert.deepEqual(table.get('sound_sword_01'), {
    id: 'SOUND_SWORD_01',
    onsetSec: 0.04,
    gainDb: -3.5,
  });

  // Wrong version or targetLufs returns empty map
  assert.equal(parseAudioNormManifest({ version: 2, targetLufs: -16.0, entries: [] }).size, 0);
  assert.equal(parseAudioNormManifest({ version: 1, targetLufs: -14.0, entries: [] }).size, 0);
});

test('resolveAudioNorm is case-insensitive and defaults cleanly for unknown ids', () => {
  const table = parseAudioNormManifest({
    version: 1,
    targetLufs: -16.0,
    entries: [{ id: 'SOUND_JEWEL_DROP', onsetSec: 0.02, gainDb: -6 }],
  });
  const hit = resolveAudioNorm(table, 'sound_jewel_drop');
  assert.equal(hit.onsetSec, 0.02);
  assert.ok(Math.abs(hit.linearGain - 10 ** (-6 / 20)) < 1e-6);

  assert.deepEqual(resolveAudioNorm(table, 'missing_sound'), { onsetSec: 0, linearGain: 1 });
  assert.deepEqual(resolveAudioNorm(null, 'sound_jewel_drop'), { onsetSec: 0, linearGain: 1 });
});
