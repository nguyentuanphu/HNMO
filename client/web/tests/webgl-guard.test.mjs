import assert from 'node:assert/strict';
import test from 'node:test';
import {
  canAutoReload,
  canStartWebGL,
  createWebGLRenderer,
  RELOAD_COOLDOWN_MS,
  RELOAD_STORAGE_KEY,
  webglUnavailableText,
} from '../public/js/webglGuard.js';
import { reportAutoError, setPreAuthAutoErrorSender } from '../public/js/autoErrors.js';

function fakeStorage() {
  const map = new Map();
  return {
    getItem: (k) => map.get(k) ?? null,
    setItem: (k, v) => { map.set(k, v); },
    removeItem: (k) => { map.delete(k); },
  };
}

test('canStartWebGL returns false when getContext returns null or throws', () => {
  const nullCanvas = { getContext: () => null };
  assert.equal(canStartWebGL(nullCanvas), false);

  const throwingCanvas = { getContext: () => { throw new Error('blocked'); } };
  assert.equal(canStartWebGL(throwingCanvas), false);

  const okCanvas = { getContext: (kind) => (kind === 'webgl2' ? {} : null) };
  assert.equal(canStartWebGL(okCanvas), true);
});

test('createWebGLRenderer skips factory when WebGL unavailable and catches factory errors', () => {
  let called = 0;
  const nullCanvas = { getContext: () => null };
  assert.equal(createWebGLRenderer(nullCanvas, () => { called++; return {}; }), null);
  assert.equal(called, 0);

  const okCanvas = { getContext: () => ({}) };
  assert.equal(createWebGLRenderer(okCanvas, () => { throw new Error('context failed'); }), null);

  const sentinel = {};
  assert.equal(createWebGLRenderer(okCanvas, () => sentinel), sentinel);
});

test('webglUnavailableText covers EN and VI, Chrome/Edge/Safari, update & device, and has no GitHub links', () => {
  for (const lang of ['en', 'vi']) {
    const copy = webglUnavailableText(lang);
    const joined = [copy.heading, copy.lead, copy.stepsTitle, ...copy.steps, ...copy.moreTips].join('\n');
    assert.ok(joined.includes('Chrome'));
    assert.ok(joined.includes('Edge'));
    assert.ok(joined.includes('Safari'));
    assert.ok(!/github\.com|github\.io|githubusercontent\.com/i.test(joined));
  }
  assert.ok(webglUnavailableText('en').heading.includes("Your browser or device can't run the 3D game"));
  assert.ok(webglUnavailableText('vi').heading.includes('không thể chạy game 3D'));
});

test('canAutoReload enforces at most one automatic reload per minute', () => {
  const storage = fakeStorage();
  assert.equal(canAutoReload(storage, 1_000_000), true);
  storage.setItem(RELOAD_STORAGE_KEY, String(1_000_000));
  assert.equal(canAutoReload(storage, 1_000_000 + 5_000), false);
  assert.equal(canAutoReload(storage, 1_000_000 + RELOAD_COOLDOWN_MS - 1), false);
  assert.equal(canAutoReload(storage, 1_000_000 + RELOAD_COOLDOWN_MS), true);
});

test('setPreAuthAutoErrorSender emits WebGL startup report once without game server connection', () => {
  const originalNav = globalThis.navigator;
  Object.defineProperty(globalThis, 'navigator', {
    value: { userAgent: 'Chrome/130.0 Windows' },
    configurable: true,
  });
  try {
    const sent = [];
    setPreAuthAutoErrorSender((json) => sent.push(JSON.parse(json)));
    assert.equal(reportAutoError('webgl', 'WebGL unavailable', '', 'main.js', 396), true);
    assert.equal(reportAutoError('webgl', 'WebGL unavailable', '', 'main.js', 396), false);
    assert.equal(sent.length, 1);
    assert.equal(sent[0].kind, 'webgl');
    assert.equal(sent[0].fingerprint, 'webgl|main.js|396');
  } finally {
    setPreAuthAutoErrorSender(null);
    Object.defineProperty(globalThis, 'navigator', { value: originalNav, configurable: true });
  }
});
