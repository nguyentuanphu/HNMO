import assert from 'node:assert/strict';
import test from 'node:test';
import {
  canAutoReload,
  canStartWebGL,
  createWebGLRenderer,
  handleWebGLContextLost,
  isWebGLContextLostSuppressed,
  RELOAD_COOLDOWN_MS,
  RELOAD_STORAGE_KEY,
  resetWebGLGuardState,
  showWebGLUnavailable,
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

function installMiniDom() {
  const prevDocument = globalThis.document;
  const prevWindow = globalThis.window;

  class MiniEl {
    constructor(tag) {
      this.tagName = tag.toUpperCase();
      this.id = '';
      this.className = '';
      this.type = '';
      this.hidden = false;
      this.textContent = '';
      this.style = { cssText: '' };
      this.attrs = new Map();
      this.children = [];
      this.parentElement = null;
      this.listeners = new Map();
    }
    setAttribute(k, v) { this.attrs.set(k, String(v)); if (k === 'id') this.id = String(v); }
    addEventListener(type, fn) {
      if (!this.listeners.has(type)) this.listeners.set(type, []);
      this.listeners.get(type).push(fn);
    }
    append(...nodes) {
      for (const n of nodes) {
        if (!n) continue;
        n.parentElement = this;
        this.children.push(n);
      }
    }
    replaceChildren(...nodes) {
      this.children = [];
      this.append(...nodes);
    }
    remove() {
      if (!this.parentElement) return;
      this.parentElement.children = this.parentElement.children.filter((c) => c !== this);
      this.parentElement = null;
    }
    findById(id) {
      if (this.id === id) return this;
      for (const child of this.children) {
        const hit = child.findById?.(id);
        if (hit) return hit;
      }
      return null;
    }
  }

  const body = new MiniEl('body');
  const loading = new MiniEl('div');
  loading.id = 'loading';
  const login = new MiniEl('div');
  login.id = 'login';
  body.append(loading, login);

  globalThis.document = {
    body,
    createElement: (tag) => {
      const el = new MiniEl(tag);
      if (tag === 'canvas') el.getContext = () => ({ isContextLost: () => false });
      return el;
    },
    getElementById: (id) => body.findById(id),
  };
  globalThis.window = {
    location: { reload() {} },
    sessionStorage: fakeStorage(),
  };

  return () => {
    resetWebGLGuardState();
    globalThis.document = prevDocument;
    globalThis.window = prevWindow;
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

test('showWebGLUnavailable before handleWebGLContextLost keeps only #webgl-unavailable and schedules zero reloads', async () => {
  const restore = installMiniDom();
  try {
    showWebGLUnavailable('en');
    assert.ok(document.getElementById('webgl-unavailable'));

    let reloads = 0;
    const result = handleWebGLContextLost({
      language: () => 'en',
      storage: fakeStorage(),
      delayMs: 15,
      reload: () => { reloads++; },
    });

    assert.equal(result.willAutoReload, false);
    assert.equal(document.getElementById('webgl-context-lost'), null);
    assert.ok(document.getElementById('webgl-unavailable'));
    await new Promise((r) => setTimeout(r, 40));
    assert.equal(reloads, 0);
  } finally {
    restore();
  }
});

test('handleWebGLContextLost before showWebGLUnavailable clears #webgl-context-lost and cancels its reload timer', async () => {
  const restore = installMiniDom();
  try {
    let reloads = 0;
    const lost = handleWebGLContextLost({
      language: () => 'en',
      storage: fakeStorage(),
      delayMs: 25,
      reload: () => { reloads++; },
    });
    assert.equal(lost.willAutoReload, true);
    assert.ok(document.getElementById('webgl-context-lost'));

    showWebGLUnavailable('vi');
    assert.equal(document.getElementById('webgl-context-lost'), null);
    assert.ok(document.getElementById('webgl-unavailable'));

    await new Promise((r) => setTimeout(r, 60));
    assert.equal(reloads, 0, 'cancelled auto-reload timer must never fire once WebGL unavailable screen is shown');
  } finally {
    restore();
  }
});

test('createWebGLRenderer failure suppresses context-lost banners and cancels synchronous context-loss during factory', async () => {
  const restore = installMiniDom();
  try {
    let reloads = 0;
    const okCanvas = { getContext: () => ({}) };
    const failed = createWebGLRenderer(okCanvas, () => {
      handleWebGLContextLost({
        language: () => 'en',
        storage: fakeStorage(),
        delayMs: 20,
        reload: () => { reloads++; },
      });
      throw new Error('Error creating WebGL context.');
    });
    assert.equal(failed, null);
    assert.equal(isWebGLContextLostSuppressed(), true);
    assert.equal(document.getElementById('webgl-context-lost'), null);

    // Subsequent context-lost events are also ignored after startup failure.
    const late = handleWebGLContextLost({
      language: () => 'en',
      storage: fakeStorage(),
      delayMs: 20,
      reload: () => { reloads++; },
    });
    assert.equal(late.willAutoReload, false);
    assert.equal(document.getElementById('webgl-context-lost'), null);
    await new Promise((r) => setTimeout(r, 50));
    assert.equal(reloads, 0);

    // A successful WebGLRenderer creation allows normal runtime context-lost handling.
    const renderer = createWebGLRenderer(okCanvas, () => ({ getContext: () => ({ isContextLost: () => false }) }));
    assert.ok(renderer);
    assert.equal(isWebGLContextLostSuppressed(), false);
    const runtime = handleWebGLContextLost({
      language: () => 'en',
      storage: fakeStorage(),
      delayMs: 15,
      reload: () => { reloads++; },
    });
    assert.equal(runtime.willAutoReload, true);
    assert.ok(document.getElementById('webgl-context-lost'));
    await new Promise((r) => setTimeout(r, 40));
    assert.equal(reloads, 1);
  } finally {
    restore();
  }
});
