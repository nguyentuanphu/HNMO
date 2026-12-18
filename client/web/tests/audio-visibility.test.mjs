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

test('AudioSystem detects Opus once cleanly without firing dead .m4a requests, and routes same-origin music via GainNode', async () => {
  const prevAudio = globalThis.Audio;
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevFetch = globalThis.fetch;

  try {
    const gains = [];
    let connectedToDestination = 0;
    let musicSourceCreated = 0;
    let opusProbeCount = 0;
    let opusSupported = false;
    const fetchedUrls = [];
    const createdElements = [];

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
      decodeAudioData() {
        return Promise.resolve({ duration: 1 });
      }
      createBufferSource() {
        return { buffer: null, loop: false, connect() {}, start() {}, stop() {}, onended: null };
      }
      resume() { return Promise.resolve(); }
      suspend() { return Promise.resolve(); }
    }

    class FakeAudio {
      constructor() {
        this.loop = false;
        this.preload = 'none';
        this.crossOrigin = null;
        this.src = '';
        this.volume = 1;
        this.paused = true;
        this.events = new Map();
        createdElements.push(this);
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
        if (mime.includes('opus')) {
          opusProbeCount++;
          return opusSupported ? 'probably' : '';
        }
        return mime.startsWith('audio/mp4') ? 'probably' : '';
      }
      play() { this.paused = false; return Promise.resolve(); }
      pause() { this.paused = true; }
    }

    globalThis.Audio = FakeAudio;
    globalThis.window = {
      AudioContext: FakeAudioContext,
      location: { href: 'https://game.test/index.html', origin: 'https://game.test' },
      addEventListener() {},
      removeEventListener() {},
    };
    globalThis.document = { visibilityState: 'visible', addEventListener() {} };
    globalThis.fetch = async (url) => {
      fetchedUrls.push(String(url));
      if (String(url).endsWith('/Audio/Opus.json')) {
        return new Response(JSON.stringify({ opus: true }), { status: 200 });
      }
      return new Response(new ArrayBuffer(8), { status: 200 });
    };

    const { AudioSystem, opusName } = await import('../public/js/audio/audioSystem.js');
    assert.equal(opusName('Data/Music/Noria.mp3'), 'Data/Music/Noria.opus');

    // Non-Opus browser: detects Opus at most once, never fires .m4a or .opus requests, routes via GainNode
    const nonOpus = new AudioSystem();
    nonOpus.setSettings({ master: 0.8, musicLevel: 6, muted: false });
    nonOpus.play('Data/Sound/eSwing.wav');
    nonOpus.play('Data/Sound/eHit.wav');
    nonOpus.playMusic('Data/Music/Noria.mp3');
    await new Promise((r) => setTimeout(r, 20));

    assert.equal(opusProbeCount, 1, 'canPlayOpus is probed once per AudioSystem');
    assert.equal(fetchedUrls.some((u) => u.endsWith('.m4a') || u.endsWith('.opus')), false, 'non-Opus browser never triggers dead .m4a or .opus fetches');
    assert.equal(fetchedUrls.includes('/data/Sound/eSwing.wav'), true);
    assert.equal(fetchedUrls.includes('/data/Sound/eHit.wav'), true);
    assert.equal(connectedToDestination, 1);
    assert.equal(musicSourceCreated, 1);
    assert.ok(Math.abs(gains[0].gain.value - 0.8) < 1e-6);
    assert.ok(Math.abs(gains[2].gain.value - 0.6) < 1e-6);
    const activeMusic = gains[2].connectTarget.el;
    assert.equal(activeMusic.crossOrigin, 'anonymous');
    assert.equal(activeMusic.src, '/data/Music/Noria.mp3');
    assert.equal(activeMusic.volume, 1, 'element.volume remains 1 to prevent double attenuation with musicGain');

    nonOpus.setMuted(true);
    assert.equal(gains[0].gain.value, 0);

    // Opus-supported browser: tries .opus first, falls back to original file cleanly on error
    opusSupported = true;
    opusProbeCount = 0;
    const opusSys = new AudioSystem();
    opusSys.playMusic('Data/Music/Noria.mp3');
    await new Promise((r) => setTimeout(r, 20));
    assert.equal(opusProbeCount, 1);
    const opusEl = createdElements.filter((e) => e.loop).at(-1);
    assert.equal(opusEl.src, '/data/Music/Noria.opus');
    opusEl.emitError();
    assert.equal(opusEl.src, '/data/Music/Noria.mp3');
  } finally {
    globalThis.Audio = prevAudio;
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    globalThis.fetch = prevFetch;
  }
});

test('AudioSystem guards crossOrigin anonymous and WebAudio MediaElementSource for cross-origin dataRoot without CORS', async () => {
  const prevAudio = globalThis.Audio;
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevFetch = globalThis.fetch;

  try {
    let musicSourceCreated = 0;
    const createdElements = [];

    class FakeGainNode {
      constructor() { this.gain = { value: 1 }; }
      connect() {}
      disconnect() {}
    }
    class FakeAudioContext {
      constructor() { this.state = 'running'; this.destination = {}; }
      createGain() { return new FakeGainNode(); }
      createMediaElementSource() { musicSourceCreated++; return { connect() {}, disconnect() {} }; }
      resume() { return Promise.resolve(); }
      suspend() { return Promise.resolve(); }
    }
    class FakeCrossAudio {
      constructor() {
        this.loop = false;
        this.preload = 'none';
        this.crossOrigin = null;
        this.src = '';
        this.volume = 1;
        this.paused = true;
        this.events = new Map();
        createdElements.push(this);
      }
      addEventListener(type, fn) {
        if (!this.events.has(type)) this.events.set(type, []);
        this.events.get(type).push(fn);
      }
      removeAttribute() { this.src = ''; }
      load() {}
      canPlayType() { return ''; }
      play() { this.paused = false; return Promise.resolve(); }
      pause() { this.paused = true; }
    }

    globalThis.Audio = FakeCrossAudio;
    globalThis.window = {
      AudioContext: FakeAudioContext,
      location: { href: 'https://game.test/index.html', origin: 'https://game.test' },
      addEventListener() {},
      removeEventListener() {},
    };
    globalThis.document = { visibilityState: 'visible', addEventListener() {} };
    globalThis.fetch = async () => new Response('', { status: 404 });

    const { AudioSystem } = await import('../public/js/audio/audioSystem.js');
    const system = new AudioSystem({ dataRoot: 'https://cdn.example.net/data' });
    system.setSettings({ master: 0.5, musicLevel: 8, muted: false });
    system.playMusic('Data/Music/Noria.mp3');
    await new Promise((r) => setTimeout(r, 15));

    const el = createdElements.filter((e) => e.loop).at(-1);
    assert.equal(musicSourceCreated, 0, 'skips createMediaElementSource for cross-origin URLs without CORS');
    assert.equal(el.crossOrigin, null, 'does not force crossOrigin anonymous on cross-origin audio');
    assert.equal(el.src, 'https://cdn.example.net/data/Music/Noria.mp3');
    assert.ok(Math.abs(el.volume - 0.4) < 1e-6, 'applies master * music volume directly on element.volume');

    system.setMuted(true);
    assert.equal(el.volume, 0);
  } finally {
    globalThis.Audio = prevAudio;
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    globalThis.fetch = prevFetch;
  }
});
