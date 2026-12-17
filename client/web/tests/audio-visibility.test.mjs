import test from 'node:test';
import assert from 'node:assert/strict';

test('AudioSystem pauses on setHidden(true) and resumes on setHidden(false) and window focus', async () => {
  const listeners = new Map();
  let playCalls = 0;
  let pauseCalls = 0;
  let failNextPlay = false;

  class FakeAudio {
    constructor() {
      this.loop = false;
      this.preload = 'none';
      this.src = '';
      this.volume = 1;
      this.muted = false;
      this.paused = true;
    }
    addEventListener() {}
    removeAttribute() { this.src = ''; }
    load() {}
    canPlayType() { return ''; }
    play() {
      playCalls++;
      if (failNextPlay) {
        failNextPlay = false;
        this.paused = true;
        return Promise.reject(new Error('NotAllowedError'));
      }
      this.paused = false;
      return Promise.resolve();
    }
    pause() {
      pauseCalls++;
      this.paused = true;
    }
  }

  globalThis.Audio = FakeAudio;
  globalThis.window = {
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    removeEventListener() {},
  };
  globalThis.document = {
    visibilityState: 'visible',
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
  };

  const { AudioSystem } = await import('../public/js/audio/audioSystem.js');
  const system = new AudioSystem();
  system.unlock();
  system.playMusic('Data/Music/main_theme.mp3');
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(system.isMusicPlaying, true);

  // Out of sight: pauses
  system.setHidden(true);
  assert.equal(system.isHiddenPaused, true);
  assert.equal(system.isMusicPlaying, false);
  assert.equal(pauseCalls, 1);

  // Visibility returns while unfocused so first play() fails; focus later resumes it
  failNextPlay = true;
  system.setHidden(false);
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(system.isHiddenPaused, false);
  assert.equal(system.isMusicPlaying, false);

  for (const fn of listeners.get('focus') ?? []) fn();
  await new Promise((r) => setTimeout(r, 10));
  assert.equal(system.isMusicPlaying, true);
  assert.ok(playCalls >= 3);
});

test('AudioSystem falls back to .m4a when Opus is unsupported and routes music volume via WebAudio GainNode', async () => {
  const prevAudio = globalThis.Audio;
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevFetch = globalThis.fetch;

  try {
    const gains = [];
    let connectedToDestination = 0;
    let musicSourceCreated = 0;

    class FakeGainNode {
      constructor() { this.gain = { value: 1 }; this.connections = []; }
      connect(dest) {
        this.connections.push(dest);
        if (dest === fakeDestination) connectedToDestination++;
      }
      disconnect() {}
    }
    const fakeDestination = { isDestination: true };

    class FakeAudioContext {
      constructor() { this.state = 'running'; this.destination = fakeDestination; }
      createGain() { const g = new FakeGainNode(); gains.push(g); return g; }
      createMediaElementSource(el) {
        musicSourceCreated++;
        return { el, connect(dest) { dest.connectTarget = this; }, disconnect() {} };
      }
      resume() { return Promise.resolve(); }
      suspend() { return Promise.resolve(); }
    }

    class FakeM4aAudio {
      constructor() {
        this.loop = false;
        this.preload = 'none';
        this.crossOrigin = null;
        this.src = '';
        this.volume = 1;
        this.paused = true;
        this.events = new Map();
      }
      addEventListener(type, fn) {
        if (!this.events.has(type)) this.events.set(type, []);
        this.events.get(type).push(fn);
      }
      emitError() {
        for (const fn of this.events.get('error') ?? []) fn();
      }
      removeAttribute() { this.src = ''; }
      load() {}
      canPlayType(mime) {
        return mime.startsWith('audio/mp4') ? 'probably' : '';
      }
      play() { this.paused = false; return Promise.resolve(); }
      pause() { this.paused = true; }
    }

    globalThis.Audio = FakeM4aAudio;
    globalThis.window = {
      AudioContext: FakeAudioContext,
      addEventListener() {},
      removeEventListener() {},
    };
    globalThis.document = { visibilityState: 'visible', addEventListener() {} };
    globalThis.fetch = async (url) => {
      if (String(url).endsWith('/Audio/Opus.json')) {
        return new Response(JSON.stringify({ opus: true }), { status: 200 });
      }
      return new Response('', { status: 404 });
    };

    const { AudioSystem, m4aName, canPlayM4a, canPlayOpus } = await import('../public/js/audio/audioSystem.js');
    assert.equal(m4aName('Data/Music/Noria.mp3'), 'Data/Music/Noria.m4a');
    assert.equal(m4aName('Data/Sound/eSwing.wav'), 'Data/Sound/eSwing.m4a');
    assert.equal(canPlayOpus(), false);
    assert.equal(canPlayM4a(), true);

    const system = new AudioSystem();
    system.setSettings({ master: 0.8, musicLevel: 6, muted: false });
    system.playMusic('Data/Music/Noria.mp3');
    await new Promise((r) => setTimeout(r, 15));

    // gains = [masterGain, effectsGain, musicGain]
    assert.equal(connectedToDestination, 1);
    assert.equal(musicSourceCreated, 1);
    assert.ok(Math.abs(gains[0].gain.value - 0.8) < 1e-6);
    assert.ok(Math.abs(gains[2].gain.value - 0.6) < 1e-6);
    const activeMusic = gains[2].connectTarget.el;
    assert.equal(activeMusic.src, '/data/Music/Noria.m4a');
    assert.equal(activeMusic.volume, 1, 'element.volume remains 1 to prevent double attenuation with musicGain');

    // Error on .m4a falls back cleanly to original .mp3 before marking failed
    activeMusic.emitError();
    assert.equal(activeMusic.src, '/data/Music/Noria.mp3');

    system.setMuted(true);
    assert.equal(gains[0].gain.value, 0);
  } finally {
    globalThis.Audio = prevAudio;
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    globalThis.fetch = prevFetch;
  }
});
