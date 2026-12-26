// Focused Safari compatibility unit tests (S-01 through S-13, skipping S-14 pending live Safari testing).
// Run after `npm run build --prefix client/web`: node --test client/web/tests/safari-compat.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { installWindowKeys, isImeComposing, letterOf } from '../public/js/game/windowKeys.js';
import {
  activeFullscreenElement,
  addFullscreenChangeListener,
  enterFullscreen,
  isFullscreenSupported,
  toggleFullscreen,
} from '../public/js/ui/fullscreen.js';
import { wheelZoomFactor } from '../public/js/wheelZoom.js';
import { copyTextWithFallback } from '../public/js/clipboard.js';
import { canStartWebGL, createWebGLRenderer } from '../public/js/webglGuard.js';
import { Connection } from '../public/js/net/connection.js';

const read = (rel) => readFileSync(new URL(rel, import.meta.url), 'utf8').replaceAll('\r\n', '\n');

test('S-01: main.ts ignores bfcache pagehide (event.persisted) and resets leavingPage on pageshow', () => {
  const main = read('../src/main.ts');
  assert.match(
    main,
    /window\.addEventListener\('pagehide',\s*\(event\)\s*=>\s*\{\s*if\s*\(event\.persisted\)\s*return;\s*leavingPage\s*=\s*true;/,
    'pagehide must not set leavingPage when event.persisted is true',
  );
  assert.match(
    main,
    /window\.addEventListener\('pageshow',\s*\(event\)\s*=>\s*\{\s*if\s*\(!event\.persisted\)\s*return;\s*leavingPage\s*=\s*false;/,
    'pageshow must clear leavingPage on bfcache restore',
  );
});

test('S-02: macOS Option characters map via event.code in letterOf, main.ts, and settingsWindow.ts', () => {
  const pairs = [
    ['Ω', 'KeyZ', 'Z'],
    ['π', 'KeyP', 'P'],
    ['ø', 'KeyO', 'O'],
    ['∑', 'KeyW', 'W'],
    ['®', 'KeyR', 'R'],
  ];
  for (const [key, code, expected] of pairs) {
    assert.equal(
      letterOf({ key, code, altKey: true, ctrlKey: false, metaKey: false, shiftKey: false }),
      expected,
      `${key} (${code})`,
    );
  }
  const main = read('../src/main.ts');
  const settings = read('../src/ui/settingsWindow.ts');
  assert.match(main, /const pressedLetter = letterOf\(event\);/);
  assert.match(settings, /const key = letterOf\(event\);/);
});

test('S-03: wheelZoomFactor handles horizontal swipes, deltaMode, pinch ctrlKey, non-finite deltas, and clamps', () => {
  assert.equal(wheelZoomFactor({ deltaY: 0, deltaMode: 0 }), 1);
  assert.equal(wheelZoomFactor({ deltaY: Number.NaN, deltaMode: 0 }), 1);
  assert.equal(wheelZoomFactor({ deltaY: Number.POSITIVE_INFINITY, deltaMode: 0 }), 1);

  const px = wheelZoomFactor({ deltaY: 100, deltaMode: 0 });
  const lines = wheelZoomFactor({ deltaY: 100 / 16, deltaMode: 1 });
  const pages = wheelZoomFactor({ deltaY: 100 / 720, deltaMode: 2, pageHeight: 720 });
  assert.ok(px > 1);
  assert.ok(Math.abs(px - lines) < 1e-9);
  assert.ok(Math.abs(px - pages) < 1e-9);

  const pinch = wheelZoomFactor({ deltaY: 40, deltaMode: 0, ctrlKey: true });
  const scroll = wheelZoomFactor({ deltaY: 40, deltaMode: 0, ctrlKey: false });
  assert.ok(pinch > scroll, 'trackpad pinch should scale faster than gentle scroll');

  assert.equal(wheelZoomFactor({ deltaY: 99_999, deltaMode: 0, ctrlKey: true }), 1.15);
  assert.equal(wheelZoomFactor({ deltaY: -99_999, deltaMode: 0, ctrlKey: true }), 0.85);

  const main = read('../src/main.ts');
  assert.match(main, /wheelZoomFactor\(/);
  assert.match(main, /addEventListener\('gesturestart'/);
  assert.match(main, /addEventListener\('gesturechange'/);
});

test('S-04: fullscreen helpers support standard API, webkit fallback, and safe no-op on iPhone Safari', async () => {
  let active = null;
  let stdReq = 0;
  let stdExit = 0;
  const stdDoc = {
    get fullscreenElement() { return active; },
    documentElement: { requestFullscreen: async () => { stdReq++; active = stdDoc.documentElement; } },
    exitFullscreen: async () => { stdExit++; active = null; },
    listeners: new Map(),
    addEventListener(type, fn) { this.listeners.set(type, fn); },
    removeEventListener(type, fn) { if (this.listeners.get(type) === fn) this.listeners.delete(type); },
  };
  assert.equal(isFullscreenSupported(stdDoc), true);
  assert.equal(await toggleFullscreen(stdDoc), true);
  assert.equal(stdReq, 1);
  assert.equal(activeFullscreenElement(stdDoc), stdDoc.documentElement);
  assert.equal(await toggleFullscreen(stdDoc), true);
  assert.equal(stdExit, 1);
  const unsub = addFullscreenChangeListener(() => undefined, stdDoc);
  assert.equal(stdDoc.listeners.has('fullscreenchange'), true);
  assert.equal(stdDoc.listeners.has('webkitfullscreenchange'), true);
  unsub();
  assert.equal(stdDoc.listeners.size, 0);

  let wkActive = null;
  const wkDoc = {
    get webkitFullscreenElement() { return wkActive; },
    documentElement: { webkitRequestFullscreen: () => { wkActive = wkDoc.documentElement; } },
    webkitExitFullscreen: () => { wkActive = null; },
  };
  assert.equal(isFullscreenSupported(wkDoc), true);
  assert.equal(await enterFullscreen(wkDoc), true);
  assert.equal(activeFullscreenElement(wkDoc), wkDoc.documentElement);
  assert.equal(await toggleFullscreen(wkDoc), true);
  assert.equal(activeFullscreenElement(wkDoc), null);

  const iosPhoneDoc = { documentElement: {} };
  assert.equal(isFullscreenSupported(iosPhoneDoc), false);
  assert.equal(await enterFullscreen(iosPhoneDoc), false);
  assert.equal(await toggleFullscreen(iosPhoneDoc), false);

  assert.match(
    read('../src/ui/settingsWindow.ts'),
    /isFullscreenSupported\(\)\s*\?\s*rowOf\('\[data-event-click="option_toggle_windowed_mode"\]'\)\s*:\s*null/,
  );
  assert.match(read('../src/ui/touchControls.ts'), /!isFullscreenSupported\(\)/);
});

test('S-06: AudioSystem keeps unlock listeners until running, re-attaches on interrupted, and reuses same-origin music element', async () => {
  const prevAudio = globalThis.Audio;
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevFetch = globalThis.fetch;

  try {
    const winListeners = new Map();
    const ctxListeners = new Map();
    const createdElements = [];
    let resumeShouldReject = true;
    let fakeCtx = null;

    class FakeGainNode {
      constructor() { this.gain = { value: 1 }; }
      connect() {}
      disconnect() {}
    }
    class FakeAudioContext {
      constructor() {
        this.state = 'suspended';
        this.destination = {};
        fakeCtx = this;
      }
      addEventListener(type, fn) {
        if (!ctxListeners.has(type)) ctxListeners.set(type, new Set());
        ctxListeners.get(type).add(fn);
      }
      createGain() { return new FakeGainNode(); }
      createMediaElementSource() { return { connect() {}, disconnect() {} }; }
      resume() {
        if (resumeShouldReject) return Promise.reject(new Error('NotAllowedError'));
        this.state = 'running';
        for (const fn of ctxListeners.get('statechange') ?? []) fn();
        return Promise.resolve();
      }
      suspend() { this.state = 'suspended'; return Promise.resolve(); }
    }
    class FakeAudio {
      constructor() {
        this.loop = false;
        this.preload = 'none';
        this.crossOrigin = null;
        this.src = '';
        this.volume = 1;
        this.paused = true;
        createdElements.push(this);
      }
      addEventListener() {}
      removeAttribute() { this.src = ''; }
      load() {}
      canPlayType() { return ''; }
      play() { this.paused = false; return Promise.resolve(); }
      pause() { this.paused = true; }
    }

    globalThis.Audio = FakeAudio;
    globalThis.window = {
      AudioContext: FakeAudioContext,
      location: { href: 'https://game.test/index.html', origin: 'https://game.test' },
      addEventListener(type, fn) {
        if (!winListeners.has(type)) winListeners.set(type, new Set());
        winListeners.get(type).add(fn);
      },
      removeEventListener(type, fn) {
        winListeners.get(type)?.delete(fn);
      },
    };
    globalThis.document = { visibilityState: 'visible', addEventListener() {} };
    globalThis.fetch = async () => new Response('', { status: 404 });

    const { AudioSystem } = await import('../public/js/audio/audioSystem.js');
    const sys = new AudioSystem();
    assert.ok(winListeners.get('pointerdown')?.size === 1);
    assert.ok(winListeners.get('touchend')?.size === 1);

    sys.unlock();
    await new Promise((r) => setTimeout(r, 10));
    assert.equal(winListeners.get('pointerdown')?.size, 1, 'listeners stay attached when resume() fails');

    resumeShouldReject = false;
    sys.unlock();
    await new Promise((r) => setTimeout(r, 10));
    assert.equal(winListeners.get('pointerdown')?.size, 0, 'listeners detach once context is running');

    fakeCtx.state = 'interrupted';
    for (const fn of ctxListeners.get('statechange') ?? []) fn();
    assert.equal(winListeners.get('pointerdown')?.size, 1, 'listeners re-attach when Safari interrupts audio');

    const beforeTracks = createdElements.length;
    sys.playMusic('Data/Music/Noria.mp3');
    await new Promise((r) => setTimeout(r, 10));
    sys.playMusic('Data/Music/Lorencia.mp3');
    await new Promise((r) => setTimeout(r, 10));
    assert.equal(createdElements.length - beforeTracks, 1, 'same-origin tracks reuse one HTMLAudioElement');
  } finally {
    globalThis.Audio = prevAudio;
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    globalThis.fetch = prevFetch;
  }
});

test('S-07: canStartWebGL and createWebGLRenderer reject born-lost Safari WebGL contexts', () => {
  const prevDocument = globalThis.document;
  try {
    const lostCanvas = {
      getContext() {
        return { isContextLost: () => true };
      },
    };
    globalThis.document = {
      createElement() {
        return lostCanvas;
      },
    };
    assert.equal(canStartWebGL(lostCanvas), false);
    let factoryCalled = false;
    const renderer = createWebGLRenderer(lostCanvas, () => {
      factoryCalled = true;
      return {};
    });
    assert.equal(renderer, null);
    assert.equal(factoryCalled, false);
  } finally {
    globalThis.document = prevDocument;
  }
});

test('S-07: createWebGLRenderer probes an offscreen canvas without locking target canvas attributes', () => {
  const prevDocument = globalThis.document;
  try {
    let targetCalls = 0;
    let probeCalls = 0;
    let lostContextCalled = 0;

    const targetCanvas = {
      getContext() {
        targetCalls++;
        return {};
      },
    };
    const probeCanvas = {
      getContext(kind) {
        probeCalls++;
        if (kind !== 'webgl2') return null;
        return {
          getExtension(name) {
            return name === 'WEBGL_lose_context'
              ? { loseContext() { lostContextCalled++; } }
              : null;
          },
        };
      },
    };
    globalThis.document = { createElement: (tag) => (tag === 'canvas' ? probeCanvas : null) };

    const sentinel = { renderer: true };
    const created = createWebGLRenderer(targetCanvas, () => sentinel);
    assert.equal(created, sentinel);
    assert.equal(targetCalls, 0, 'target canvas must never be probed directly');
    assert.equal(probeCalls, 1);
    assert.equal(lostContextCalled, 1, 'probe context must be released with WEBGL_lose_context');

    probeCanvas.getContext = () => null;
    let factoryCalls = 0;
    assert.equal(createWebGLRenderer(targetCanvas, () => { factoryCalls++; return sentinel; }), null);
    assert.equal(factoryCalls, 0);
  } finally {
    globalThis.document = prevDocument;
  }
});

test('S-09: IME composing guard skips Telex/VNI Enter/Escape presses in windowKeys, chat, and main', () => {
  assert.equal(isImeComposing({ isComposing: true, keyCode: 13 }), true);
  assert.equal(isImeComposing({ isComposing: false, keyCode: 229 }), true);
  assert.equal(isImeComposing({ isComposing: false, keyCode: 13 }), false);

  const prevWindow = globalThis.window;
  const prevElement = globalThis.Element;
  try {
    const listeners = [];
    const opened = [];
    globalThis.window = { addEventListener: (_type, fn) => listeners.push(fn) };
    globalThis.Element = class {};
    installWindowKeys({
      toggle: { community: () => opened.push('community') },
      offered: () => true,
      bagOpen: () => false,
      message: () => undefined,
      vietnamese: () => false,
    });
    const base = { code: 'KeyK', key: 'k', shiftKey: false, altKey: false, ctrlKey: false, metaKey: false, defaultPrevented: false, repeat: false, composedPath: () => [], target: null, preventDefault() {} };
    listeners[0]({ ...base, isComposing: true, keyCode: 75 });
    listeners[0]({ ...base, isComposing: false, keyCode: 229 });
    assert.deepEqual(opened, []);
    listeners[0]({ ...base, isComposing: false, keyCode: 75 });
    assert.deepEqual(opened, ['community']);
  } finally {
    globalThis.window = prevWindow;
    globalThis.Element = prevElement;
  }

  assert.match(read('../src/game/chat.ts'), /if \(!this\.enabled \|\| isImeComposing\(event\)\) return;/);
  assert.match(read('../src/main.ts'), /if \(isImeComposing\(event\) \|\| event\.key !== 'Enter'/);
});

test('S-10: copyTextWithFallback handles secure clipboard, iOS setSelectionRange fallback, errors, and call sites', async () => {
  let asyncCopied = '';
  assert.equal(await copyTextWithFallback('alpha', {
    isSecureContext: true,
    clipboard: { writeText: async (text) => { asyncCopied = text; } },
  }), true);
  assert.equal(asyncCopied, 'alpha');

  const events = [];
  let removed = false;
  let appendedArea = null;
  const makeDoc = (execResult) => ({
    body: { appendChild(el) { appendedArea = el; } },
    createElement(tag) {
      assert.equal(tag, 'textarea');
      return {
        value: '',
        readOnly: false,
        style: {},
        setAttribute(k, v) { events.push(['attr', k, v]); },
        focus() { events.push(['focus']); },
        select() { events.push(['select']); },
        setSelectionRange(a, b) { events.push(['range', a, b]); },
        remove() { removed = true; },
      };
    },
    execCommand(cmd) {
      events.push(['exec', cmd]);
      if (execResult instanceof Error) throw execResult;
      return execResult;
    },
  });

  const ok = await copyTextWithFallback('hello', {
    isSecureContext: false,
    clipboard: { writeText: async () => { throw new Error('blocked'); } },
    doc: makeDoc(true),
  });
  assert.equal(ok, true);
  assert.equal(removed, true);
  assert.equal(appendedArea.readOnly, false, 'textarea must stay editable for iOS Safari');
  assert.equal(appendedArea.style.fontSize, '16px');
  assert.deepEqual(events.find((e) => e[0] === 'range'), ['range', 0, 5]);
  assert.deepEqual(events.find((e) => e[0] === 'exec'), ['exec', 'copy']);

  removed = false;
  assert.equal(await copyTextWithFallback('fail', {
    isSecureContext: true,
    clipboard: { writeText: async () => { throw new Error('denied'); } },
    doc: makeDoc(new Error('exec failed')),
  }), false);
  assert.equal(removed, true);

  const hub = read('../src/accountHubTools.ts');
  assert.match(hub, /setTimeout\(\(\) => URL\.revokeObjectURL\(url\), 10_000\)/);
  assert.doesNotMatch(hub, /requestAnimationFrame\(\(\) => URL\.revokeObjectURL/);
  assert.match(hub, /copyTextWithFallback\(item\.id\)/);
  assert.match(read('../src/calculator.ts'), /copyTextWithFallback\(url\)\.then\(\(copied\) =>/);
  assert.match(read('../src/topupPage.ts'), /const copied = await copyTextWithFallback\(text\);/);
  const adminClip = read('../../../server/src/Web/AdminPanel/Scripts/clipboard.ts');
  assert.match(adminClip, /setSelectionRange\?\.\(0, text\.length\)/);
  assert.doesNotMatch(adminClip, /readOnly\s*=\s*true/);
});

test('S-11: eventAlertsWidget guards Notification existence and iOS non-standalone mode', () => {
  const src = read('../src/ui/eventAlertsWidget.ts');
  assert.match(src, /if \(isIosSafari\(\) && !isStandalonePwa\(\)\)/);
  assert.match(src, /!\('Notification' in window\)/);
});

test('S-13: Connection.send and Connection.sendBytes ignore closed/connecting/closing WebSockets', () => {
  const conn = new Connection('wss://example.test/ws', { host: '127.0.0.1', port: 55901, encrypted: false });
  const sent = [];
  for (const state of [0, 2, 3]) {
    conn.socket = { readyState: state, send: (data) => sent.push(data) };
    conn.send('ClientToServer', 'PingResponse');
    conn.sendBytes(new Uint8Array([0xc1, 0x03, 0x71]));
  }
  assert.equal(sent.length, 0);

  conn.socket = { readyState: 1, send: (data) => sent.push(data) };
  conn.sendBytes(new Uint8Array([0xc1, 0x03, 0x71]));
  assert.equal(sent.length, 1);

  conn.closed = true;
  conn.sendBytes(new Uint8Array([0xc1, 0x03, 0x71]));
  assert.equal(sent.length, 1);
});

test('S-08 & S-12: viewport-fit=cover, safe-area-inset-right, 100dvh, and 16px touch input rules (S-14 untouched)', () => {
  for (const rel of ['../public/calculator.html', '../public/information.html', '../../../server/src/Web/AdminPanel/Components/App.razor']) {
    assert.match(read(rel), /viewport-fit=cover/, rel);
  }
  for (const rel of [
    '../public/calculator.html',
    '../public/account.html',
    '../public/topup.html',
    '../src/ui/touchControls.ts',
    '../../../server/src/Web/AdminPanel/Components/Layout/MainLayout.razor.css',
  ]) {
    assert.match(read(rel), /env\(safe-area-inset-right/, rel);
  }
  assert.match(read('../public/index.html'), /height:\s*min\(88dvh,\s*100%\)/, '../public/index.html');
  for (const rel of [
    '../src/ui/mobileHud.ts',
    '../src/ui/rml.ts',
    '../src/ui/loadingScreen.ts',
    '../src/ui/reconnectDialog.ts',
    '../bridge/ClientDownloadPage.cs',
    '../../../server/src/Web/AdminPanel/Components/Layout/MainLayout.razor.css',
  ]) {
    assert.match(read(rel), /100dvh/, rel);
  }
  for (const rel of [
    '../public/calculator.html',
    '../public/account.html',
    '../public/topup.html',
    '../public/home.css',
    '../public/website-themes.css',
    '../public/index.html',
    '../src/ui/mobileHud.ts',
    '../src/ui/seasonNineLook.ts',
    '../src/ui/gameArt.ts',
  ]) {
    assert.match(read(rel), /font-size:\s*16px/, rel);
  }
  assert.match(read('../src/ui/gameArt.ts'), /input:not\(\[type="checkbox"\], \[type="radio"\]\), select\) \{ zoom: 1; font-size: 16px; \}/);
  assert.match(read('../src/ui/mobileHud.ts'), /zoom:\s*var\(--mh-scale,\s*1\)/, 'S-14 mobileHud zoom must remain untouched until verified live');
  const webCss = read('../public/website-themes.css');
  assert.match(webCss, /@media\(min-width:851px\)[\s\S]*flex-wrap:nowrap/);
  assert.match(webCss, /\.languages\s*\{flex-shrink:0\}/);
});
