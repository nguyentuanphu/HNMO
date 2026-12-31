import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import {
  AUDIO_PREFS_STORAGE_KEY,
  AudioPolicyController,
  clampAudioVolume,
  safePlayMedia,
  safeResumeAudioContext,
} from '../src/audio/audioPolicyGuard.ts';

const HERE = path.dirname(fileURLToPath(import.meta.url));

function memoryStorage() {
  const store = new Map();
  return {
    getItem: (k) => (store.has(k) ? store.get(k) : null),
    setItem: (k, v) => { store.set(k, v); },
  };
}

test('clampAudioVolume bounds values to 0..1 and handles invalid numbers', () => {
  assert.equal(clampAudioVolume(-0.2), 0);
  assert.equal(clampAudioVolume(1.5), 1);
  assert.equal(clampAudioVolume(0.42), 0.42);
  assert.equal(clampAudioVolume(Number.NaN, 0.7), 0.7);
  assert.equal(clampAudioVolume(Number.POSITIVE_INFINITY, 0.3), 0.3);
});

test('safeResumeAudioContext and safePlayMedia absorb NotAllowedError without uncaught rejections', async () => {
  const suspendedThrowing = {
    state: 'suspended',
    async resume() { throw Object.assign(new Error('blocked'), { name: 'NotAllowedError' }); },
  };
  assert.equal(await safeResumeAudioContext(suspendedThrowing), false);
  assert.equal(await safeResumeAudioContext({ state: 'closed', async resume() {} }), false);
  assert.equal(await safeResumeAudioContext({ state: 'running', async resume() {} }), true);

  const blockedMedia = {
    paused: true,
    src: '/audio/lorencia.opus',
    volume: 0.5,
    async play() { throw Object.assign(new Error('autoplay blocked'), { name: 'NotAllowedError' }); },
  };
  assert.equal(await safePlayMedia(blockedMedia), false);
  assert.equal(await safePlayMedia({ paused: true, src: '', volume: 0.5, async play() {} }), false);
});

test('AudioPolicyController unlocks on gesture, clamps volumes, and persists mute toggle', async () => {
  const storage = memoryStorage();
  const ctrl = new AudioPolicyController(storage);
  ctrl.setSfxVolume(1.8);
  ctrl.setMusicVolume(-0.5);
  assert.equal(ctrl.getEffectiveSfxVolume(), 1);
  assert.equal(ctrl.getEffectiveMusicVolume(), 0);

  ctrl.setMusicVolume(0.4);
  assert.equal(ctrl.toggleMute(), true);
  assert.equal(ctrl.getEffectiveSfxVolume(), 0);
  assert.equal(ctrl.getEffectiveMusicVolume(), 0);
  assert.ok(storage.getItem(AUDIO_PREFS_STORAGE_KEY) !== null);

  // Reload preserves mute state and saved volume levels.
  const reloaded = new AudioPolicyController(storage);
  assert.equal(reloaded.getPreferences().muted, true);
  assert.equal(reloaded.getPreferences().musicVolume, 0.4);
  assert.equal(reloaded.toggleMute(), false);
  assert.equal(reloaded.getEffectiveMusicVolume(), 0.4);

  const ctx = {
    state: 'suspended',
    async resume() { this.state = 'running'; },
  };
  const music = {
    paused: true,
    src: '/audio/lorencia.opus',
    volume: 0,
    async play() { this.paused = false; },
  };
  const result = await reloaded.unlockOnGesture(ctx, music);
  assert.deepEqual(result, { contextReady: true, musicStarted: true });
  assert.equal(reloaded.isUnlocked, true);
  assert.equal(music.volume, 0.4);
});

test('audioSystem.ts attaches .catch() to every .resume() and .play() call', () => {
  const lines = fs.readFileSync(path.join(HERE, '..', 'src', 'audio', 'audioSystem.ts'), 'utf8').split(/\r?\n/);
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    if (/(context\.resume\(\)|\.play\(\))/.test(line) && !line.trim().startsWith('//')) {
      const windowText = lines.slice(i, i + 4).join('\n');
      assert.match(windowText, /\.catch\(/, `Missing .catch() on audio call: ${line.trim()}`);
    }
  }
});
