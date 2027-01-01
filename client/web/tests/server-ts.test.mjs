// Strict TypeScript verification, deterministic emit parity, JS inventory guard,
// and runtime unit tests for server Web JS/TS modules (U070).
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import vm from 'node:vm';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');
const repoRoot = path.resolve(webRoot, '../..');
const tscCli = path.join(webRoot, 'node_modules/typescript/bin/tsc');

const VENDORED_SERVER_JS = new Set([
  'server/src/Web/Map/wwwroot/js/Stats.js',
  'server/src/Web/Map/wwwroot/js/system-production.js',
  'server/src/Web/Map/wwwroot/js/three.min.js',
  'server/src/Web/Map/wwwroot/js/tween.min.js',
]);

const GENERATED_SERVER_JS = new Map([
  ['server/src/Web/AdminPanel/wwwroot/js/world-editor.js', { source: 'client/web/src/worldEditor.ts', required: true }],
]);

const TYPED_JS_CONFIGS = new Set([
  'server/docs-website/docusaurus.config.js',
  'server/docs-website/sidebars.js',
]);

const MIGRATED_PAIRS = [
  {
    ts: 'server/src/Dapr/GameServer.Host/Layout/ReconnectModal.razor.ts',
    js: 'server/src/Dapr/GameServer.Host/Layout/ReconnectModal.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/AdminPanel/Components/Layout/ReconnectModal.razor.ts',
    js: 'server/src/Web/AdminPanel/Components/Layout/ReconnectModal.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/AdminPanel/Components/NetworkAnalyzer/PacketGrid.razor.ts',
    js: 'server/src/Web/AdminPanel/Components/NetworkAnalyzer/PacketGrid.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/AdminPanel/Pages/LogFiles.razor.ts',
    js: 'server/src/Web/AdminPanel/Pages/LogFiles.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/Shared/Components/EasyForm/MapPlaceField.razor.ts',
    js: 'server/src/Web/Shared/Components/EasyForm/MapPlaceField.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/Shared/Components/Form/ItemStorageField.razor.ts',
    js: 'server/src/Web/Shared/Components/Form/ItemStorageField.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/Shared/Components/MapEditor/MapEditor.razor.ts',
    js: 'server/src/Web/Shared/Components/MapEditor/MapEditor.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/Shared/Components/Modal/ModalStack.razor.ts',
    js: 'server/src/Web/Shared/Components/Modal/ModalStack.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/Shared/Components/TerrainEditor/TerrainEditor.razor.ts',
    js: 'server/src/Web/Shared/Components/TerrainEditor/TerrainEditor.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/Shared/Components/ThemeSelector.razor.ts',
    js: 'server/src/Web/Shared/Components/ThemeSelector.razor.js',
    config: 'server/src/Web/tsconfig.razor.json',
    kind: 'razor',
  },
  {
    ts: 'server/src/Web/AdminPanel/Scripts/auth.ts',
    js: 'server/src/Web/AdminPanel/wwwroot/js/auth.js',
    config: 'server/src/Web/tsconfig.admin-scripts.json',
    kind: 'admin-script',
  },
  {
    ts: 'server/src/Web/AdminPanel/Scripts/clipboard.ts',
    js: 'server/src/Web/AdminPanel/wwwroot/js/clipboard.js',
    config: 'server/src/Web/tsconfig.admin-scripts.json',
    kind: 'admin-script',
  },
  {
    ts: 'server/src/Web/AdminPanel/Scripts/createHostAccount.ts',
    js: 'server/src/Web/AdminPanel/wwwroot/js/createHostAccount.js',
    config: 'server/src/Web/tsconfig.admin-scripts.json',
    kind: 'admin-script',
  },
  {
    ts: 'server/src/Web/AdminPanel/Scripts/fold-details.ts',
    js: 'server/src/Web/AdminPanel/wwwroot/js/fold-details.js',
    config: 'server/src/Web/tsconfig.admin-scripts.json',
    kind: 'admin-script',
  },
  {
    ts: 'server/src/Web/AdminPanel/Scripts/setup-preflight.ts',
    js: 'server/src/Web/AdminPanel/wwwroot/js/setup-preflight.js',
    config: 'server/src/Web/tsconfig.admin-scripts.json',
    kind: 'admin-script',
  },
  {
    ts: 'server/src/Web/AdminPanel/Scripts/event-calendar.ts',
    js: 'server/src/Web/AdminPanel/wwwroot/js/event-calendar.js',
    config: 'server/src/Web/tsconfig.admin-page-scripts.json',
    kind: 'admin-page-script',
  },
  {
    ts: 'server/src/Web/AdminPanel/Scripts/phone-tables.ts',
    js: 'server/src/Web/AdminPanel/wwwroot/js/phone-tables.js',
    config: 'server/src/Web/tsconfig.admin-page-scripts.json',
    kind: 'admin-page-script',
  },
  {
    ts: 'server/src/Web/Map/Scripts/map-launcher.ts',
    js: 'server/src/Web/Map/wwwroot/js/map-launcher.js',
    config: 'server/src/Web/tsconfig.map-launcher.json',
    kind: 'map-launcher',
  },
];

function runTsc(args) {
  return execFileSync(process.execPath, [tscCli, ...args], {
    cwd: repoRoot,
    encoding: 'utf8',
    stdio: 'pipe',
  });
}

function collectFilesRecursive(dir) {
  const results = [];
  for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
    const full = path.join(dir, entry.name);
    if (entry.isDirectory()) {
      results.push(...collectFilesRecursive(full));
    } else {
      results.push(full);
    }
  }
  return results;
}

function withMockGlobals(overrides, fn) {
  const saved = new Map();
  for (const [key, value] of Object.entries(overrides)) {
    saved.set(key, Object.getOwnPropertyDescriptor(globalThis, key));
    Object.defineProperty(globalThis, key, {
      configurable: true,
      writable: true,
      value,
    });
  }
  const restore = () => {
    for (const [key, desc] of saved.entries()) {
      if (desc) {
        Object.defineProperty(globalThis, key, desc);
      } else {
        delete globalThis[key];
      }
    }
  };
  try {
    const result = fn();
    if (result && typeof result.then === 'function') {
      return result.finally(restore);
    }
    restore();
    return result;
  } catch (err) {
    restore();
    throw err;
  }
}

let importNonce = 0;
async function importServerJs(relPath) {
  const fullPath = path.join(repoRoot, relPath);
  return import(`${pathToFileURL(fullPath).href}?t=${++importNonce}`);
}

function createEventTargetStub(initial = {}) {
  const listeners = new Map();
  return {
    ...initial,
    addEventListener(type, listener) {
      const list = listeners.get(type) ?? [];
      list.push(listener);
      listeners.set(type, list);
    },
    removeEventListener(type, listener) {
      const list = listeners.get(type);
      if (!list) return;
      listeners.set(
        type,
        list.filter((fn) => fn !== listener),
      );
    },
    dispatchEvent(event) {
      const list = listeners.get(event.type) ?? [];
      for (const listener of [...list]) {
        listener(event);
      }
      return true;
    },
    async dispatchEventAsync(event) {
      const list = listeners.get(event.type) ?? [];
      for (const listener of [...list]) {
        await listener(event);
      }
      return true;
    },
    listenerCount(type) {
      return (listeners.get(type) ?? []).length;
    },
  };
}

test('server Web TypeScript configs pass strict --noEmit and Map tsconfig excludes map-launcher.ts', () => {
  for (const configRel of [
    'server/src/Web/tsconfig.razor.json',
    'server/src/Web/tsconfig.admin-scripts.json',
    'server/src/Web/tsconfig.admin-page-scripts.json',
    'server/src/Web/tsconfig.map-launcher.json',
    'server/src/Web/Map/tsconfig.json',
  ]) {
    runTsc(['-p', configRel, '--noEmit']);
  }

  const mapConfig = JSON.parse(fs.readFileSync(path.join(repoRoot, 'server/src/Web/Map/tsconfig.json'), 'utf8'));
  assert.equal(mapConfig.exclude.includes('Scripts/map-launcher.ts'), true);

  const adminScriptsConfig = JSON.parse(
    fs.readFileSync(path.join(repoRoot, 'server/src/Web/tsconfig.admin-scripts.json'), 'utf8'),
  );
  assert.deepEqual(adminScriptsConfig.files, [
    'AdminPanel/Scripts/auth.ts',
    'AdminPanel/Scripts/clipboard.ts',
    'AdminPanel/Scripts/createHostAccount.ts',
    'AdminPanel/Scripts/fold-details.ts',
    'AdminPanel/Scripts/setup-preflight.ts',
  ]);
  assert.equal('include' in adminScriptsConfig, false);
});

test('every tracked .js/.mjs/.cjs under server/ is classified and compiled .js matches strict .ts deterministically', () => {
  const trackedServerJs = execFileSync('git', ['ls-files', 'server/'], {
    cwd: repoRoot,
    encoding: 'utf8',
    maxBuffer: 32 * 1024 * 1024,
  })
    .trim()
    .split(/\r?\n/)
    .filter((f) => /\.(m|c)?jsx?$/i.test(f));

  const trackedSet = new Set(trackedServerJs);
  for (const [jsRel, meta] of GENERATED_SERVER_JS.entries()) {
    if (meta.required) {
      assert.equal(trackedSet.has(jsRel), true, `Expected required generated asset ${jsRel} to be tracked`);
    }
  }

  const migratedByJs = new Map(MIGRATED_PAIRS.map((p) => [p.js, p]));
  for (const relPath of trackedServerJs) {
    if (VENDORED_SERVER_JS.has(relPath)) continue;
    if (GENERATED_SERVER_JS.has(relPath)) {
      const { source: sourceRel } = GENERATED_SERVER_JS.get(relPath);
      assert.equal(fs.existsSync(path.join(repoRoot, sourceRel)), true, `missing source ${sourceRel} for ${relPath}`);
      continue;
    }
    if (TYPED_JS_CONFIGS.has(relPath)) {
      const content = fs.readFileSync(path.join(repoRoot, relPath), 'utf8');
      assert.match(content, /^\/\/ @ts-check/m, `${relPath} must keep @ts-check`);
      continue;
    }
    const pair = migratedByJs.get(relPath);
    assert.ok(pair, `Unclassified standalone JS file under server/: ${relPath}`);
    assert.equal(fs.existsSync(path.join(repoRoot, pair.ts)), true, `Missing TypeScript source ${pair.ts}`);
  }

  // Ensure every migrated pair builds deterministically to exact checked-in JS bytes without maps or .d.ts files.
  const tmpRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-server-ts-'));
  try {
    const razorOut = path.join(tmpRoot, 'razor');
    const adminOut = path.join(tmpRoot, 'admin');
    const adminPageOut = path.join(tmpRoot, 'admin-page');
    const mapOut = path.join(tmpRoot, 'map');

    runTsc(['-p', 'server/src/Web/tsconfig.razor.json', '--outDir', razorOut]);
    runTsc(['-p', 'server/src/Web/tsconfig.admin-scripts.json', '--outDir', adminOut]);
    runTsc(['-p', 'server/src/Web/tsconfig.admin-page-scripts.json', '--outDir', adminPageOut]);
    runTsc(['-p', 'server/src/Web/tsconfig.map-launcher.json', '--outDir', mapOut]);

    for (const outDir of [razorOut, adminOut, adminPageOut, mapOut]) {
      const emitted = collectFilesRecursive(outDir);
      assert.equal(
        emitted.some((f) => f.endsWith('.map') || f.endsWith('.d.ts')),
        false,
        `Unexpected .map or .d.ts emitted in ${outDir}`,
      );
    }

    const adminEmitted = collectFilesRecursive(adminOut)
      .map((f) => path.relative(adminOut, f).replace(/\\/g, '/'))
      .sort();
    assert.deepEqual(
      adminEmitted,
      MIGRATED_PAIRS.filter((p) => p.kind === 'admin-script')
        .map((p) => path.basename(p.js))
        .sort(),
    );

    for (const pair of MIGRATED_PAIRS) {
      let emittedPath;
      if (pair.kind === 'razor') {
        const relFromSrc = path.relative('server/src', pair.js);
        emittedPath = path.join(razorOut, relFromSrc);
      } else if (pair.kind === 'admin-script') {
        emittedPath = path.join(adminOut, path.basename(pair.js));
      } else if (pair.kind === 'admin-page-script') {
        emittedPath = path.join(adminPageOut, path.basename(pair.js));
      } else {
        emittedPath = path.join(mapOut, path.basename(pair.js));
      }

      assert.equal(fs.existsSync(emittedPath), true, `Expected emitted file at ${emittedPath}`);
      const expected = fs.readFileSync(emittedPath, 'utf8').replace(/\r\n/g, '\n');
      const actual = fs.readFileSync(path.join(repoRoot, pair.js), 'utf8').replace(/\r\n/g, '\n');
      assert.equal(actual, expected, `Checked-in ${pair.js} is out of sync with ${pair.ts}`);
    }
  } finally {
    fs.rmSync(tmpRoot, { recursive: true, force: true });
  }
});

test('auth.js and clipboard.js execute signIn, signOut, clipboard API, and fallback cleanly', async () => {
  const fetchCalls = [];
  await withMockGlobals(
    {
      fetch: async (url, init) => {
        fetchCalls.push({ url, init });
        return { ok: url === 'auth/complete' };
      },
    },
    async () => {
      const auth = await importServerJs('server/src/Web/AdminPanel/wwwroot/js/auth.js');
      assert.equal(await auth.signIn('ticket-123'), true);
      assert.equal(await auth.signOut(), false);
      assert.equal(fetchCalls.length, 2);
      assert.equal(fetchCalls[0].url, 'auth/complete');
      assert.equal(fetchCalls[0].init.method, 'POST');
      assert.equal(fetchCalls[0].init.body, JSON.stringify({ ticket: 'ticket-123' }));
      assert.equal(fetchCalls[1].url, 'auth/logout');
    },
  );

  const copiedWrites = [];
  const appended = [];
  let removed = false;
  let selectedCalled = false;
  const fakeTextArea = {
    value: '',
    style: {},
    setAttribute() {},
    select() { selectedCalled = true; },
    focus() {},
    setSelectionRange() {},
    remove() { removed = true; },
  };
  await withMockGlobals(
    {
      navigator: { clipboard: { writeText: async (t) => { copiedWrites.push(t); } } },
      window: { isSecureContext: true },
      document: {
        createElement: () => fakeTextArea,
        execCommand: () => true,
        body: {
          appendChild: (el) => { appended.push(el); },
          removeChild: () => { removed = true; },
        },
      },
    },
    async () => {
      const clipboard = await importServerJs('server/src/Web/AdminPanel/wwwroot/js/clipboard.js');
      assert.equal(await clipboard.copyText('abc'), true);
      assert.deepEqual(copiedWrites, ['abc']);

      // Fallback when clipboard API is unavailable (insecure context)
      globalThis.window.isSecureContext = false;
      assert.equal(await clipboard.copyText('fallback-key'), true);
      assert.equal(fakeTextArea.value, 'fallback-key');
      assert.equal(selectedCalled, true);
      assert.equal(appended.length, 1);
      assert.equal(removed, true);

      let inputSelected = false;
      clipboard.selectElementText({ select: () => { inputSelected = true; } });
      assert.equal(inputSelected, true);
      clipboard.selectElementText(null);
    },
  );
});

test('PacketGrid.razor.js, LogFiles.razor.js, and ThemeSelector.razor.js track scroll and theme state', async () => {
  const el = createEventTargetStub({ scrollHeight: 500, clientHeight: 200, scrollTop: 300 });
  const calls = [];
  const grid = await importServerJs('server/src/Web/AdminPanel/Components/NetworkAnalyzer/PacketGrid.razor.js');
  const dotNetRef = {
    invokeMethodAsync: async (method, arg) => {
      calls.push([method, arg]);
    },
  };
  grid.observe(el, dotNetRef);
  grid.observe(el, dotNetRef); // duplicate observe must be ignored
  assert.equal(el.listenerCount('scroll'), 1);

  el.scrollTop = 100; // 500 - 200 - 100 = 200 >= 32 -> not at bottom
  el.dispatchEvent({ type: 'scroll' });
  assert.deepEqual(calls, [['SetAtBottomAsync', false]]);

  grid.scrollToBottom(el);
  assert.equal(el.scrollTop, 500);
  el.scrollTop = 120;
  el.dispatchEvent({ type: 'scroll' });
  assert.deepEqual(calls, [['SetAtBottomAsync', false], ['SetAtBottomAsync', false]]);

  await withMockGlobals(
    {
      document: {
        getElementById: (id) => (id === 'term' ? { scrollHeight: 400, clientHeight: 150, scrollTop: 220 } : null),
        documentElement: { getAttribute: (name) => (name === 'data-bs-theme' ? 'dark' : null) },
      },
    },
    async () => {
      const logFiles = await importServerJs('server/src/Web/AdminPanel/Pages/LogFiles.razor.js');
      assert.equal(logFiles.isScrolledToBottom('term'), true);
      assert.equal(logFiles.isScrolledToBottom('missing'), true);
      logFiles.scrollToBottom('missing');

      const theme = await importServerJs('server/src/Web/Shared/Components/ThemeSelector.razor.js');
      assert.equal(theme.current(), 'dark');
    },
  );
});

test('MapPlaceField.razor.js finds the field under the pointer and keeps the keys of the map', async () => {
  const mapPlace = await importServerJs('server/src/Web/Shared/Components/EasyForm/MapPlaceField.razor.js');
  const map = { getBoundingClientRect: () => ({ left: 10, top: 20, width: 512, height: 512 }) };

  // The first number is the row, the second one the column.
  assert.deepEqual(mapPlace.fieldAt(map, 10, 20), [0, 0]);
  assert.deepEqual(mapPlace.fieldAt(map, 10 + 245, 20 + 271), [135, 122]);
  assert.deepEqual(mapPlace.fieldAt(map, 9999, -5), [0, 255]);
  assert.equal(mapPlace.fieldAt(null, 1, 1), null);

  const dialog = createEventTargetStub();
  mapPlace.keepKeys(dialog);
  const press = (key, tagName, isMap) => {
    const calls = [];
    const target = { tagName, classList: { contains: () => isMap }, blur: () => calls.push('blur'), focus: () => calls.push('focus') };
    dialog.dispatchEvent({ type: 'keydown', key, target, preventDefault: () => calls.push('prevented') });
    return calls;
  };
  assert.deepEqual(press('ArrowUp', 'DIV', true), ['prevented']);
  assert.deepEqual(press('Tab', 'DIV', true), []);
  assert.deepEqual(press('ArrowUp', 'INPUT', false), []);
  assert.deepEqual(press('Enter', 'INPUT', false), ['prevented', 'blur', 'focus']);
  assert.deepEqual(press('Enter', 'BUTTON', false), []);

  let options;
  mapPlace.showMark({ scrollIntoView: (value) => { options = value; } });
  assert.deepEqual(options, { block: 'nearest', inline: 'nearest' });
  mapPlace.showMark(null);
});

test('ItemStorageField.razor.js, MapEditor.razor.js, and TerrainEditor.razor.js handle edge scroll, zoom, and painting', async () => {
  const docTarget = createEventTargetStub({
    scrollingElement: null,
    documentElement: { scrollTop: 100 },
    body: {},
    getElementById: () => null,
  });
  await withMockGlobals(
    {
      document: docTarget,
      window: { innerHeight: 800 },
      getComputedStyle: () => ({ overflowY: 'visible' }),
      requestAnimationFrame: () => 42,
      cancelAnimationFrame: () => {},
    },
    async () => {
      const storageJs = await importServerJs('server/src/Web/Shared/Components/Form/ItemStorageField.razor.js');
      const container = {
        parentElement: null,
        getBoundingClientRect: () => ({ left: 0, right: 200, top: 0, bottom: 200 }),
      };
      storageJs.start(container);
      assert.equal(docTarget.listenerCount('dragover'), 1);
      docTarget.dispatchEvent({ type: 'dragover', clientX: 50, clientY: 10 });
      storageJs.stop();
      assert.equal(docTarget.listenerCount('dragover'), 0);
    },
  );

  const mapDoc = createEventTargetStub({ getElementById: () => null });
  const frames = [];
  await withMockGlobals(
    {
      document: mapDoc,
      requestAnimationFrame: (callback) => frames.push(callback),
      cancelAnimationFrame: () => {},
    },
    async () => {
      const mapEditor = await importServerJs('server/src/Web/Shared/Components/MapEditor/MapEditor.razor.js');
      const zoomLabel = { textContent: '' };
      const scale = { value: '' };
      const content = { style: { setProperty: (name, value) => { if (name === '--map-scale') scale.value = value; } } };
      const host = {
        nodeType: 1,
        classList: { contains: (name) => name === 'map-host' },
        parentNode: null,
        scrollLeft: 0,
        scrollTop: 0,
        getBoundingClientRect: () => ({ left: 0, top: 0, width: 400, height: 400 }),
        querySelector: (sel) => (sel === '.map-content' ? content : null),
        closest: () => ({ querySelector: (sel) => (sel === '.zoom-label' ? zoomLabel : null) }),
      };
      const calls = [];
      const dotNet = { invokeMethodAsync: async (...args) => { calls.push(args); } };
      mapEditor.initialize(host, dotNet, 1.0, 3);
      assert.equal(scale.value, '3px');
      assert.equal(zoomLabel.textContent, '100%');
      assert.equal(mapEditor.zoomTo(host, 10), 4.0);
      assert.equal(zoomLabel.textContent, '400%');

      // The wheel zooms in the browser: several events in one frame are one step, and the page hears of it once, afterwards.
      assert.equal(mapEditor.resetZoom(host), 1.0);
      let prevented = 0;
      for (let i = 0; i < 3; i++) {
        mapDoc.dispatchEvent({ type: 'wheel', target: host, deltaY: -100, deltaMode: 0, clientX: 100, clientY: 100, preventDefault: () => { prevented++; } });
      }
      assert.equal(prevented, 3);
      assert.equal(frames.length, 1);
      frames.shift()();
      assert.equal(zoomLabel.textContent, '133%');
      assert.equal(calls.length, 0);
      await new Promise((resolve) => setTimeout(resolve, 250));
      assert.deepEqual(calls.map((call) => call[0]), ['OnZoomChangedAsync']);
      assert.ok(Math.abs(calls[0][1] - 1.331) < 0.001);

      // The page replaced the element: the zoom stays.
      mapEditor.initialize(host, dotNet, 1.0, 3, false);
      assert.equal(zoomLabel.textContent, '133%');
      mapEditor.dispose();
      assert.equal(mapDoc.listenerCount('wheel'), 0);
    },
  );

  const terrainDoc = createEventTargetStub({ getElementById: () => null });
  await withMockGlobals(
    {
      document: terrainDoc,
    },
    async () => {
      const terrainJs = await importServerJs('server/src/Web/Shared/Components/TerrainEditor/TerrainEditor.razor.js');
      const hostEl = createEventTargetStub({
        scrollLeft: 0,
        scrollTop: 0,
        clientWidth: 256,
        clientHeight: 256,
        classList: { toggle() {}, add() {}, remove() {} },
        style: { setProperty() {} },
        getBoundingClientRect: () => ({ left: 0, top: 0 }),
      });
      const canvasEl = {
        width: 0,
        height: 0,
        style: { width: '', height: '' },
        getBoundingClientRect: () => ({ left: 0, top: 0 }),
        getContext: () => ({
          createImageData: (w, h) => ({ data: new Uint8ClampedArray(w * h * 4) }),
          putImageData() {},
        }),
      };
      const selectionEl = { style: { display: '', top: '', left: '', height: '', width: '' } };
      const statusEl = { textContent: '' };
      const editor = terrainJs.createEditor(hostEl, canvasEl, selectionEl, statusEl, null, {
        palette: [{ mask: 4, color: '#7a3b3b' }],
        walkableColor: '#50c850',
        flagNames: [{ mask: 4, name: 'Blocked' }],
        zoom: 2,
        minimumZoom: 1,
        maximumZoom: 16,
      });
      editor.setTool('brush', 1, 'add', 4);
      editor.applyBrushLine({ x: 1, y: 1 }, { x: 3, y: 1 });
      const data = editor.getData();
      assert.equal(data[(1 * 256) + 1], 4);
      assert.equal(data[(1 * 256) + 2], 4);
      assert.equal(data[(1 * 256) + 3], 4);
      assert.equal(editor.zoomBy(20), 16);
      editor.dispose();
    },
  );
});

test('both ReconnectModal.razor.js modules handle show/hide/failed/rejected and retry/resume', async () => {
  for (const relPath of [
    'server/src/Dapr/GameServer.Host/Layout/ReconnectModal.razor.js',
    'server/src/Web/AdminPanel/Components/Layout/ReconnectModal.razor.js',
  ]) {
    let modalShown = false;
    let modalClosed = false;
    let reloads = 0;
    let reconnectResult = false;
    let resumeResult = true;

    const modalEl = createEventTargetStub({
      showModal() { modalShown = true; },
      close() { modalClosed = true; },
    });
    const retryBtn = createEventTargetStub();
    const resumeBtn = createEventTargetStub();
    const doc = createEventTargetStub({
      visibilityState: 'hidden',
      getElementById: (id) => {
        if (id === 'components-reconnect-modal') return modalEl;
        if (id === 'components-reconnect-button') return retryBtn;
        if (id === 'components-resume-button') return resumeBtn;
        return null;
      },
      querySelector: () => null,
    });

    await withMockGlobals(
      {
        document: doc,
        location: { reload() { reloads++; } },
        Blazor: {
          reconnect: async () => reconnectResult,
          resumeCircuit: async () => resumeResult,
        },
      },
      async () => {
        await importServerJs(relPath);
        modalEl.dispatchEvent({ type: 'components-reconnect-state-changed', detail: { state: 'show' } });
        assert.equal(modalShown, true);
        modalEl.dispatchEvent({ type: 'components-reconnect-state-changed', detail: { state: 'hide' } });
        assert.equal(modalClosed, true);

        modalClosed = false;
        await retryBtn.dispatchEventAsync({ type: 'click' });
        assert.equal(modalClosed, true);

        modalEl.dispatchEvent({ type: 'components-reconnect-state-changed', detail: { state: 'rejected' } });
        assert.equal(reloads, 1);

        resumeResult = false;
        await resumeBtn.dispatchEventAsync({ type: 'click' });
        assert.equal(reloads, 2);
      },
    );
  }
});

test('AdminPanel reconnect notice says that the season restarts and comes back once it answers', async () => {
  for (const switching of [true, false]) {
    let reloads = 0;
    let up = false;
    let tick = null;
    const asked = [];
    const note = { hidden: true };
    const modalEl = createEventTargetStub({ showModal() {}, close() {} });
    await withMockGlobals(
      {
        document: createEventTargetStub({
          baseURI: 'http://localhost:8095/',
          getElementById: (id) => (id === 'components-reconnect-modal' ? modalEl : id === 'components-season-switch-note' ? note : null),
          querySelector: (selector) => (switching && selector === '[data-season-switch]' ? {} : null),
        }),
        location: { reload() { reloads++; } },
        setInterval: (callback) => { tick = callback; return 7; },
        clearInterval: (id) => { if (id === 7) tick = null; },
        fetch: async (url) => {
          asked.push(String(url));
          if (!up) throw new TypeError('refused');
          return { ok: true };
        },
      },
      async () => {
        await importServerJs('server/src/Web/AdminPanel/Components/Layout/ReconnectModal.razor.js');
        modalEl.dispatchEvent({ type: 'components-reconnect-state-changed', detail: { state: 'show' } });
        assert.equal(note.hidden, !switching);
        assert.equal(tick !== null, switching);
        if (!switching) return;

        await tick();
        assert.equal(reloads, 0, 'the season is still down');
        up = true;
        await tick();
        assert.equal(reloads, 1);
        assert.equal(tick, null, 'asks no more after it is back');
        assert.deepEqual(asked, ['http://localhost:8095/login', 'http://localhost:8095/login']);
      },
    );
  }
});

test('map-launcher.js exposes global helpers, populates selection DOM, and cancels disposed pending maps', async () => {
  const source = fs.readFileSync(path.join(repoRoot, 'server/src/Web/Map/wwwroot/js/map-launcher.js'), 'utf8');
  const elements = new Map([
    ['map_1_id', { after() {} }],
    ['selected_info', { style: { display: '' } }],
    ['objectData_name', { textContent: '' }],
    ['objectData_id', { textContent: '' }],
    ['objectData_x', { textContent: '' }],
    ['objectData_y', { textContent: '' }],
    ['objectData_level_container', { style: { display: '' } }],
    ['objectData_level', { textContent: '' }],
  ]);

  let resolveImport;
  let constructed = 0;
  let disposed = 0;
  const ctx = {
    console: { debug() {}, error() {} },
    document: { getElementById: (id) => elements.get(id) ?? null },
    System: {
      import: () => new Promise((r) => { resolveImport = r; }),
    },
    window: null,
  };
  ctx.window = ctx;
  vm.createContext(ctx);
  vm.runInContext(source, ctx);

  class FakeMapApp {
    constructor(_stats, _serverId, _mapId, _container, onPick) {
      constructed++;
      this.onPick = onPick;
    }
    dispose() { disposed++; }
    highlightByName(name) { return name === 'Hero'; }
    selectObject(id) { return id === 77; }
    setMonsterFilter(mode, text) { this.filter = [mode, text]; }
    getMonsterFilterMatches() { return [{ id: 1, name: 'Spider', x: 10, y: 20 }]; }
  }

  // Cancel before System.import resolves -> must NOT instantiate MapApp
  const pending = ctx.CreateMap(1, 'm1', 'map_1_id', 'app_1');
  ctx.DisposeMap('app_1');
  resolveImport({ MapApp: FakeMapApp });
  await pending;
  assert.equal(constructed, 0);

  // Normal creation + selection + filters + dispose
  const active = ctx.CreateMap(1, 'm2', 'map_1_id', 'app_2');
  resolveImport({ MapApp: FakeMapApp });
  await active;
  assert.equal(constructed, 1);

  ctx.window.app_2.onPick({ id: 9, name: 'Bull - Id:9', x: 120, y: 130, level: 50, masterLevel: 5 });
  assert.equal(elements.get('selected_info').style.display, 'block');
  assert.equal(elements.get('objectData_name').textContent, 'Bull');
  assert.equal(elements.get('objectData_id').textContent, '9');
  assert.equal(elements.get('objectData_level').textContent, '50 (+5 master)');

  assert.equal(ctx.HighlightFollowedPlayer(1, 'm2', 'Hero'), true);
  assert.equal(ctx.SelectMapObject(1, 'm2', 77), true);
  assert.equal(ctx.SetMapMonsterFilter(1, 'm2', 0, 'Spi'), true);
  assert.deepEqual(ctx.GetMapMonsterFilterMatches(1, 'm2'), [{ id: 1, name: 'Spider', x: 10, y: 20 }]);

  ctx.DisposeMap('app_2');
  assert.equal(disposed, 1);
  assert.equal(ctx.HighlightFollowedPlayer(1, 'm2', 'Hero'), false);
});
