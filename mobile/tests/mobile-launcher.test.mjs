import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const mobileRoot = path.resolve(__dirname, '..');
const repoRoot = path.resolve(mobileRoot, '..');

const {
  extractEnabledRealms,
  isValidHealthPayload,
  probeHnmoServer,
  buildTargetGameUrl,
  buildTargetAccountUrl,
  bootMobileLauncher,
} = await import('../public/js/mobileLauncher.js');
const {
  isPrivateOrLanHostname,
  isAllowedNativeServerOrigin,
} = await import('../public/js/mobileBridge.js');

const BINARY_IMAGE_EXT = /\.(png|jpe?g|webp|gif|ico|bmp|avif)$/i;

function makeMockEl(tag, id = '') {
  const attrs = new Map();
  const listeners = new Map();
  const children = [];
  const classes = new Set();
  const el = {
    tagName: tag.toUpperCase(),
    id,
    value: '',
    textContent: '',
    innerHTML: '',
    title: '',
    type: 'button',
    hidden: false,
    className: '',
    dataset: {},
    children,
    style: {
      values: new Map(),
      display: 'block',
      visibility: 'visible',
      setProperty(k, v) { this.values.set(k, String(v)); },
      getPropertyValue(k) { return this.values.get(k) ?? ''; },
    },
    classList: {
      add(...names) { for (const n of names) classes.add(n); },
      remove(...names) { for (const n of names) classes.delete(n); },
      contains(n) { return classes.has(n); },
      toggle(n, force) {
        const next = force === undefined ? !classes.has(n) : Boolean(force);
        if (next) classes.add(n);
        else classes.delete(n);
        return next;
      },
      [Symbol.iterator]() { return classes[Symbol.iterator](); },
    },
    setAttribute(k, v) { attrs.set(k, String(v)); },
    getAttribute(k) { return attrs.get(k) ?? null; },
    append(...els) { children.push(...els); },
    appendChild(child) { children.push(child); return child; },
    replaceChildren(...els) { children.splice(0, children.length, ...els); },
    remove() {},
    addEventListener(type, fn) {
      if (!listeners.has(type)) listeners.set(type, []);
      listeners.get(type).push(fn);
    },
    removeEventListener(type, fn) {
      const arr = listeners.get(type);
      if (arr) listeners.set(type, arr.filter((f) => f !== fn));
    },
    dispatchEvent(ev) {
      for (const fn of listeners.get(ev.type) ?? []) fn(ev);
      return true;
    },
    click() {
      this.dispatchEvent({ type: 'click', defaultPrevented: false, button: 0, target: this, preventDefault() {}, stopPropagation() {} });
    },
    querySelectorAll() { return []; },
    querySelector() { return null; },
    closest() { return null; },
    matches() { return false; },
    blur() {},
  };
  return el;
}

test('mobile/src/mobileBridge.ts stays byte-identical to canonical client/web/src/mobileBridge.ts', () => {
  const canonical = fs.readFileSync(path.resolve(mobileRoot, '../client/web/src/mobileBridge.ts'), 'utf8');
  const mirror = fs.readFileSync(path.join(mobileRoot, 'src/mobileBridge.ts'), 'utf8');
  assert.equal(mirror, canonical);
});

test('no binary image files (PNG/JPG/WebP/GIF/ICO) are tracked in git or present in mobile branch history', () => {
  const tracked = execFileSync('git', ['ls-files', 'mobile/'], { cwd: repoRoot, encoding: 'utf8' })
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean);
  const binaries = tracked.filter((filePath) => BINARY_IMAGE_EXT.test(filePath));
  assert.deepEqual(
    binaries,
    [],
    `Binary images must NOT be committed in mobile/; generate from SVG at build time instead: ${binaries.join(', ')}`,
  );

  // H1: Verify clean branch history against origin/main (when present) has zero committed binary images
  const hasOriginMain = (() => {
    try {
      execFileSync('git', ['rev-parse', '--verify', 'origin/main'], { cwd: repoRoot, stdio: 'ignore' });
      return true;
    } catch {
      return false;
    }
  })();
  if (hasOriginMain) {
    const historyImgs = execFileSync(
      'git',
      ['log', '--stat', 'origin/main..HEAD', '--', '*.png', '*.jpg', '*.jpeg', '*.webp', '*.gif', '*.ico', '*.bmp', '*.avif'],
      { cwd: repoRoot, encoding: 'utf8' },
    ).trim();
    assert.equal(
      historyImgs,
      '',
      `Branch history origin/main..HEAD must never contain binary images:\n${historyImgs}`,
    );
  }

  assert.equal(fs.existsSync(path.join(mobileRoot, 'resources', 'icon.svg')), true);
  assert.equal(fs.existsSync(path.join(mobileRoot, 'scripts', 'generate-assets.mjs')), true);
  const gitignore = fs.readFileSync(path.join(mobileRoot, '.gitignore'), 'utf8');
  assert.match(gitignore, /public\/images\/\*\.png|icon-192\.png/);
  assert.match(gitignore, /resources\/\*\.png|resources\/icon\.png/);
});

test('native config, AndroidManifest, Info.plist, and native bridges enforce HTTPS security, WebMessageListener origin/frame isolation, iOS delegate forwarding, and test-build store defaults', () => {
  const capConfig = fs.readFileSync(path.join(mobileRoot, 'capacitor.config.ts'), 'utf8');
  assert.doesNotMatch(capConfig, /allowNavigation:\s*\[\s*['"]\*['"]\s*\]/);
  assert.doesNotMatch(capConfig, /\bcleartext:\s*true\b/);
  assert.match(capConfig, /\bcleartext:\s*false\b/);
  // A1: WKWebView rejects custom https scheme handlers and falls back to capacitor://
  assert.match(capConfig, /iosScheme:\s*'capacitor'/);

  const manifest = fs.readFileSync(path.join(mobileRoot, 'android/app/src/main/AndroidManifest.xml'), 'utf8');
  assert.match(manifest, /android:allowBackup="false"/);
  assert.match(manifest, /android:usesCleartextTraffic="false"/);
  assert.match(manifest, /android:networkSecurityConfig="@xml\/network_security_config"/);
  assert.match(manifest, /android:name="au\.hnmo\.mobile\.STORE_MODE"[\s\S]*?android:value="false"/);

  const netSec = fs.readFileSync(path.join(mobileRoot, 'android/app/src/main/res/xml/network_security_config.xml'), 'utf8');
  assert.match(netSec, /<base-config\s+cleartextTrafficPermitted="true"/);
  assert.doesNotMatch(netSec, /\/\d+\s*<\/domain>/);

  const infoPlist = fs.readFileSync(path.join(mobileRoot, 'ios/App/App/Info.plist'), 'utf8');
  assert.match(infoPlist, /<key>HNMOStoreMode<\/key>\s*<false\/>/);
  assert.match(infoPlist, /<key>NSAllowsArbitraryLoads<\/key>\s*<false\/>/);
  assert.match(infoPlist, /<key>NSAllowsLocalNetworking<\/key>\s*<true\/>/);

  const kt = fs.readFileSync(path.join(mobileRoot, 'android/app/src/main/java/au/hnmo/mobile/MainActivity.kt'), 'utf8');
  // M1: Must NOT expose global addJavascriptInterface("HNMONativeAndroid") which leaks to third-party iframes
  assert.doesNotMatch(kt, /addJavascriptInterface/);
  assert.doesNotMatch(kt, /HNMONativeAndroid/);
  assert.match(kt, /WebViewCompat\.addWebMessageListener/);
  assert.match(kt, /allowedOriginRules/);
  assert.match(kt, /if\s*\(\s*!isMainFrame\s*\)/);
  assert.match(kt, /isAuthorizedBridgeOrigin\(\s*(?:originStr|sourceOrigin\.toString\(\))\s*\)/);
  assert.match(kt, /isAuthorizedLauncherOrigin\(\s*originStr\s*\)/);
  assert.match(kt, /isHttpsExternalUri|scheme\?\.equals\("https"/);
  assert.match(kt, /isPrivateOrLanHost/);
  // Dual-gate HTTP enforcement: MainActivity must gate BOTH shouldOverrideUrlLoading AND shouldInterceptRequest
  // plus ServiceWorkerClientCompat for service-worker fetches and WebSocket/cleartext JS guard for ws://
  assert.match(kt, /override\s+fun\s+shouldOverrideUrlLoading/);
  assert.match(kt, /override\s+fun\s+shouldInterceptRequest/);
  assert.match(kt, /ServiceWorkerControllerCompat\.getInstance\(\)/);
  assert.match(kt, /ServiceWorkerClientCompat/);
  assert.match(kt, /interceptDisallowedCleartextRequest/);
  assert.match(kt, /LanOriginPolicy\.isPrivateOrLanHost/);
  assert.match(kt, /WebViewFeature\.DOCUMENT_START_JAVASCRIPT/);
  assert.match(kt, /WebViewCompat\.addDocumentStartJavaScript/);
  assert.match(kt, /GuardedCtor\.prototype\s*=\s*Object\.create\(rawProto\)/);
  assert.match(kt, /Object\.defineProperty\(rawProto,\s*'constructor'/);
  assert.doesNotMatch(kt, /Guarded(?:WS|ES|Ctor)\.prototype\s*=\s*(?:OrigWS|OrigES|RawCtor)\.prototype/);
  assert.doesNotMatch(kt, /Object\.setPrototypeOf\(\s*Guarded(?:WS|ES|Ctor)\s*,/);
  assert.match(kt, /EventSource/);
  assert.match(kt, /WebSocket/);

  const policyGradlePath = path.join(mobileRoot, 'android/policy-test/build.gradle.kts');
  const policySettingsPath = path.join(mobileRoot, 'android/policy-test/settings.gradle.kts');
  assert.equal(fs.existsSync(policyGradlePath), true, 'minimal Gradle JVM test build.gradle.kts must exist');
  assert.equal(fs.existsSync(policySettingsPath), true, 'minimal Gradle JVM test settings.gradle.kts must exist');
  const policyGradle = fs.readFileSync(policyGradlePath, 'utf8');
  assert.match(policyGradle, /kotlin\("jvm"\)/);
  assert.match(policyGradle, /junit:junit:/);
  assert.match(policyGradle, /LanOriginPolicy\.kt/);
  assert.match(policyGradle, /LanOriginPolicyTest\.kt/);

  const webWorkflowPath = path.join(repoRoot, '.github/workflows/web-client.yml');
  const webWorkflow = fs.readFileSync(webWorkflowPath, 'utf8');
  assert.match(webWorkflow, /mobile\/android\/policy-test/);
  assert.match(webWorkflow, /actions\/setup-java@v4/);
  assert.match(webWorkflow, /gradle\/actions\/setup-gradle@[0-9a-f]{40} # v4/);
  assert.match(webWorkflow, /gradle-version:\s*['"]8\.14['"]/);
  assert.match(webWorkflow, /validate-wrappers:\s*false/);
  assert.match(webWorkflow, /mobile\/android\/policy-test\/build\/test-results\/test\/TEST-\*\.xml/);
  assert.match(webWorkflow, /tests\s*<=\s*0/);
  assert.match(
    webWorkflow,
    /(?:^|\r?\n)  push:\r?\n(?:    [^\r\n]*\r?\n)*?    paths:\s*\[[^\]]*['"]mobile\/\*\*['"][^\]]*\]/,
    'web-client.yml push.paths must include mobile/**',
  );
  assert.match(
    webWorkflow,
    /(?:^|\r?\n)  pull_request:\r?\n(?:    [^\r\n]*\r?\n)*?    paths:\s*\[[^\]]*['"]mobile\/\*\*['"][^\]]*\]/,
    'web-client.yml pull_request.paths must include mobile/**',
  );

  const lanPolicyPath = path.join(mobileRoot, 'android/app/src/main/java/au/hnmo/mobile/LanOriginPolicy.kt');
  assert.equal(fs.existsSync(lanPolicyPath), true, 'LanOriginPolicy.kt pure-Kotlin host policy must exist');
  const lanPolicyKt = fs.readFileSync(lanPolicyPath, 'utf8');
  assert.doesNotMatch(lanPolicyKt, /^import\s+(?:android|androidx)\./m);
  assert.match(lanPolicyKt, /\^\(0\|\[1-9\]\[0-9\]\{0,2\}\)\$/);

  const lanPolicyTestPath = path.join(mobileRoot, 'android/app/src/test/java/au/hnmo/mobile/LanOriginPolicyTest.kt');
  assert.equal(fs.existsSync(lanPolicyTestPath), true, 'LanOriginPolicyTest.kt JVM unit test must exist');
  const lanPolicyTestKt = fs.readFileSync(lanPolicyTestPath, 'utf8');
  for (const needle of ['010.1.2.3', '012.0.0.1', '192.168.01.1', '+10.0.0.1', '172.16.0.1', '172.15.255.255', '100.64.0.1', '100.128.0.1', 'myserver.local']) {
    assert.ok(lanPolicyTestKt.includes(needle), `LanOriginPolicyTest.kt must cover ${needle}`);
  }

  const swift = fs.readFileSync(path.join(mobileRoot, 'ios/App/App/HnmoBridgeViewController.swift'), 'utf8');
  assert.match(swift, /HNMOStoreMode"\)\s*as\?\s*Bool\)\s*\?\?\s*false/);
  assert.match(swift, /isAuthorizedBridgeOrigin|isAuthorizedOrigin/);
  assert.match(swift, /isPrivateOrLanHost/);
  assert.match(swift, /\^\(0\|\[1-9\]\[0-9\]\{0,2\}\)\$/);
  assert.doesNotMatch(swift, /guard\s+url\.scheme\s*==\s*"http"\s*\|\|\s*url\.scheme\s*==\s*"https"\s*else\s*\{\s*UIApplication\.shared\.open/);
  // A1: Support capacitor://<localHost> bundled launcher origin AND forward WKNavigationDelegate methods
  assert.match(swift, /capacitor:\/\/\\\(localHost\)|capacitor:\/\/app\.hnmo\.local/);
  for (const delegateMethod of [
    'didStartProvisionalNavigation',
    'didCommit',
    'didFail',
    'didFailProvisionalNavigation',
    'webViewWebContentProcessDidTerminate',
  ]) {
    assert.ok(
      swift.includes(delegateMethod),
      `HnmoBridgeViewController.swift must forward WKNavigationDelegate.${delegateMethod} to originalNavigationDelegate`,
    );
  }
  // WKUIDelegate JS dialog panels + Capacitor originalUiDelegate permission forwarding (camera/media/QR + orientation/motion origin-gated, iframe media denied)
  assert.match(swift, /originalUiDelegate\s*=\s*webView\?\.uiDelegate/);
  assert.match(swift, /requestDeviceOrientationAndMotionPermissionFor[\s\S]{0,400}isAuthorizedOrigin\([\s\S]{0,160}decisionHandler\(\.deny\)/);
  assert.match(swift, /requestMediaCapturePermissionFor[\s\S]{0,300}frame\.isMainFrame[\s\S]{0,200}isAuthorizedOrigin\([\s\S]{0,160}decisionHandler\(\.deny\)/);
  assert.match(swift, /GuardedCtor\.prototype\s*=\s*Object\.create\(rawProto\)/);
  assert.match(swift, /Object\.defineProperty\(rawProto,\s*'constructor'/);
  assert.doesNotMatch(swift, /Guarded(?:WS|ES|Ctor)\.prototype\s*=\s*(?:OrigWS|OrigES|RawCtor)\.prototype/);
  assert.doesNotMatch(swift, /Object\.setPrototypeOf\(\s*Guarded(?:WS|ES|Ctor)\s*,/);
  assert.match(swift, /EventSource/);
  assert.match(swift, /WebSocket/);
  for (const uiMethod of [
    'runJavaScriptAlertPanelWithMessage',
    'runJavaScriptConfirmPanelWithMessage',
    'runJavaScriptTextInputPanelWithPrompt',
    'UIAlertController',
    'requestMediaCapturePermissionFor',
    'requestDeviceOrientationAndMotionPermissionFor',
    'webViewDidClose',
  ]) {
    assert.ok(
      swift.includes(uiMethod),
      `HnmoBridgeViewController.swift must implement/forward WKUIDelegate.${uiMethod}`,
    );
  }

  const launcherHtml = fs.readFileSync(path.join(mobileRoot, 'public/launcher.html'), 'utf8');
  for (const id of ['deepLinkConfirmDialog', 'confirmHostTitle', 'confirmHostOrigin', 'confirmHostMeta', 'confirmHostAccept', 'confirmHostCancel', 'lanHttpWarning']) {
    assert.match(launcherHtml, new RegExp(`id="${id}"`), `launcher.html missing #${id}`);
  }
  assert.doesNotMatch(launcherHtml, /http:\/\/192\.168\./);
});

test('extractEnabledRealms filters disabled realms and includes classic when active', () => {
  assert.deepEqual(
    extractEnabledRealms({ connect: { s6: 44406, s9: false, arena: false, classic: 44706 } }),
    ['classic', 's6'],
  );

  assert.deepEqual(
    extractEnabledRealms({ connect: { s6: 44406, s9: 44506, arena: false, classic: false } }),
    ['s6', 's9'],
  );

  assert.deepEqual(
    extractEnabledRealms({ realms: { s6: true, classic: { enabled: true }, arena: { enabled: false }, s9: false } }),
    ['s6', 'classic'],
  );

  // Real /data/seasons.json payload emitted by HNMO.Web Program.cs
  assert.deepEqual(
    extractEnabledRealms({
      s6: true,
      s9: true,
      classic: true,
      connect: { s6: 44406, s9: null, arena: null, classic: 44706 },
      realms: {
        s6: { state: 'ready', ready: true },
        s9: { state: 'off', ready: false },
        arena: { state: 'off', ready: false },
        classic: { state: 'ready', ready: true },
      },
    }),
    ['s6', 'classic'],
  );

  assert.deepEqual(
    extractEnabledRealms({
      realms: {
        s6: { state: 'Ready', ready: true },
        s9: { state: 'Off', ready: false },
        arena: { state: 'starting', ready: false },
        classic: { state: 'Off', ready: true },
      },
    }),
    ['s6'],
  );

  assert.equal(extractEnabledRealms(undefined), undefined);
});

test('isValidHealthPayload accepts "ok" or JSON status and rejects HTML captive portal 200 responses', () => {
  assert.equal(isValidHealthPayload('ok'), true);
  assert.equal(isValidHealthPayload(' ok\n'), true);
  assert.equal(isValidHealthPayload({ ok: true }), true);
  assert.equal(isValidHealthPayload('<!doctype html><html><body>Wi-Fi Login</body></html>'), false);
  assert.equal(isValidHealthPayload(''), false);
});

test('probeHnmoServer verifies /health === "ok" and forwards selected ?season= to game and account URLs', async () => {
  const origFetch = globalThis.fetch;
  try {
    globalThis.fetch = async (url) => {
      const s = String(url);
      if (s.endsWith('/health')) return new Response('<!doctype html><html>Captive</html>', { status: 200 });
      return new Response('{}', { status: 200 });
    };
    const captive = await probeHnmoServer('https://play.hnmo.au');
    assert.equal(captive.reachable, false);
    assert.match(captive.error ?? '', /captive portal/i);

    globalThis.fetch = async (url) => {
      const s = String(url);
      if (s.endsWith('/health')) return new Response('ok', { status: 200 });
      if (s.endsWith('/game-name.json')) return new Response(JSON.stringify({ name: 'Test Realm' }), { status: 200 });
      if (s.endsWith('/website/settings')) return new Response(JSON.stringify({ requireWebsiteLogin: true }), { status: 200 });
      if (s.endsWith('/data/seasons.json')) return new Response(JSON.stringify({ connect: { s6: 44406, s9: 44506 } }), { status: 200 });
      return new Response('', { status: 404 });
    };
    const ok = await probeHnmoServer('https://play.hnmo.au');
    assert.equal(ok.reachable, true);
    assert.equal(ok.serverName, 'Test Realm');
    assert.equal(ok.requireWebsiteLogin, true);
    assert.deepEqual(ok.seasons, ['s6', 's9']);
  } finally {
    globalThis.fetch = origFetch;
  }

  assert.equal(
    buildTargetGameUrl('https://play.hnmo.au', null, 's9'),
    'https://play.hnmo.au/index.html#season=s9',
  );
  assert.equal(
    buildTargetAccountUrl('https://play.hnmo.au', 's9'),
    'https://play.hnmo.au/account.html?from=launcher&season=s9',
  );
});

test('launcher requires confirmation before saving/navigating on unrecognized hnmo://join?url= and preserves classic on Account', async () => {
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevNavDesc = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  const prevFetch = globalThis.fetch;
  const prevEvent = globalThis.Event;
  const prevCustomEvent = globalThis.CustomEvent;
  const prevGetComputedStyle = globalThis.getComputedStyle;

  try {
    const storage = new Map();
    const assignedUrls = [];
    const syncedHostPayloads = [];
    const confirmCalls = [];
    let nextConfirmResult = false;

    const elements = new Map([
      ['serverList', makeMockEl('div', 'serverList')],
      ['serverUrlInput', makeMockEl('input', 'serverUrlInput')],
      ['serverNameInput', makeMockEl('input', 'serverNameInput')],
      ['probeServerBtn', makeMockEl('button', 'probeServerBtn')],
      ['connectServerBtn', makeMockEl('button', 'connectServerBtn')],
      ['scanQrBtn', makeMockEl('button', 'scanQrBtn')],
      ['probeStatus', makeMockEl('div', 'probeStatus')],
      ['probeTitle', makeMockEl('div', 'probeTitle')],
      ['probeMeta', makeMockEl('div', 'probeMeta')],
      ['probeRealms', makeMockEl('div', 'probeRealms')],
      ['openAccountBtn', makeMockEl('button', 'openAccountBtn')],
    ]);

    const docEl = makeMockEl('html');
    const head = makeMockEl('head');
    const body = makeMockEl('body');
    const docListeners = new Map();
    const winListeners = new Map();

    globalThis.Event = class FakeEvent { constructor(type) { this.type = type; } };
    globalThis.CustomEvent = class FakeCustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } };
    globalThis.getComputedStyle = (el) => el.style;
    Object.defineProperty(globalThis, 'navigator', {
      configurable: true,
      writable: true,
      value: { userAgent: 'Mozilla/5.0 (Linux; Android 14)', onLine: false, maxTouchPoints: 5 },
    });
    const fetchCalls = [];
    globalThis.fetch = async (url) => {
      fetchCalls.push(String(url));
      return new Response('ok', { status: 200 });
    };

    globalThis.document = {
      readyState: 'complete',
      documentElement: docEl,
      head,
      body,
      activeElement: null,
      hidden: false,
      createElement: (tag) => makeMockEl(tag),
      getElementById: (id) => elements.get(id) ?? null,
      querySelector: () => null,
      querySelectorAll: () => [],
      addEventListener(type, fn) {
        if (!docListeners.has(type)) docListeners.set(type, []);
        docListeners.get(type).push(fn);
      },
      removeEventListener(type, fn) {
        const arr = docListeners.get(type);
        if (arr) docListeners.set(type, arr.filter((f) => f !== fn));
      },
      dispatchEvent(ev) {
        for (const fn of docListeners.get(ev.type) ?? []) fn(ev);
        return true;
      },
    };

    globalThis.window = {
      location: {
        href: 'https://app.hnmo.local/launcher.html',
        origin: 'https://app.hnmo.local',
        pathname: '/launcher.html',
        assign(u) { assignedUrls.push(String(u)); },
      },
      screen: { width: 844, height: 390 },
      innerWidth: 844,
      innerHeight: 390,
      history: { length: 1 },
      localStorage: {
        getItem: (k) => (storage.has(k) ? storage.get(k) : null),
        setItem: (k, v) => storage.set(k, String(v)),
        removeItem: (k) => storage.delete(k),
      },
      HNMONative: {
        platform: 'android',
        isTablet: false,
        storeMode: false,
        syncSavedHosts: (json) => syncedHostPayloads.push(JSON.parse(json)),
        getSafeAreaInsets: () => ({ top: 0, right: 0, bottom: 0, left: 0 }),
      },
      confirm: (msg) => {
        confirmCalls.push(String(msg));
        return nextConfirmResult;
      },
      addEventListener(type, fn) {
        if (!winListeners.has(type)) winListeners.set(type, []);
        winListeners.get(type).push(fn);
      },
      removeEventListener(type, fn) {
        const arr = winListeners.get(type);
        if (arr) winListeners.set(type, arr.filter((f) => f !== fn));
      },
      dispatchEvent(ev) {
        for (const fn of winListeners.get(ev.type) ?? []) fn(ev);
        return true;
      },
      setInterval: () => 1,
      clearInterval: () => {},
      setTimeout,
    };

    bootMobileLauncher();

    // 1. Unrecognized host over hnmo://join?url= MUST confirm before saving or navigating; declining leaves it unsaved
    nextConfirmResult = false;
    globalThis.window.dispatchEvent(new globalThis.CustomEvent('hnmo-deep-link', {
      detail: { url: 'hnmo://join?url=https://evil.example&name=EvilRealm&season=classic' },
    }));
    await new Promise((r) => setTimeout(r, 20));
    assert.equal(confirmCalls.length, 1);
    assert.deepEqual(assignedUrls, []);
    const savedAfterDecline = JSON.parse(storage.get('hnmo.mobile.savedServers.v1') ?? '[]');
    assert.equal(savedAfterDecline.some((s) => s.url === 'https://evil.example'), false);

    // 2. Confirming unrecognized host saves & navigates
    nextConfirmResult = true;
    globalThis.window.dispatchEvent(new globalThis.CustomEvent('hnmo-deep-link', {
      detail: { url: 'hnmo://join?url=https://trusted-guild.example&name=Guild&season=classic' },
    }));
    await new Promise((r) => setTimeout(r, 20));
    assert.equal(confirmCalls.length, 2);
    assert.deepEqual(assignedUrls, ['https://trusted-guild.example/index.html#season=classic']);

    // 3. Public http:// deep links are rejected in native mode; LAN http:// requires confirmation and shows EN/VI warning
    assignedUrls.length = 0;
    for (const badPublic of [
      'hnmo://join?url=http://public.example:8080&season=classic',
      'hnmo://join?url=http://172.15.0.1:8080&season=classic',
      'hnmo://join?url=http://172.32.0.1:8080&season=classic',
      'hnmo://join?url=http://100.63.0.1:8080&season=classic',
      'hnmo://join?url=http://100.128.0.1:8080&season=classic',
      'hnmo://join?url=http://8.8.8.8:8080&season=classic',
    ]) {
      globalThis.window.dispatchEvent(new globalThis.CustomEvent('hnmo-deep-link', { detail: { url: badPublic } }));
    }
    await new Promise((r) => setTimeout(r, 20));
    assert.deepEqual(assignedUrls, []);

    nextConfirmResult = true;
    globalThis.window.dispatchEvent(new globalThis.CustomEvent('hnmo-deep-link', {
      detail: { url: 'hnmo://join?url=http://192.168.1.99:8080&season=classic' },
    }));
    await new Promise((r) => setTimeout(r, 20));
    assert.equal(confirmCalls.length, 3);
    assert.match(confirmCalls[2], /LAN connection, not encrypted/i);
    assert.deepEqual(assignedUrls, ['http://192.168.1.99:8080/index.html#season=classic']);

    // 4. Account button preserves season=classic from input link without requiring ticket
    assignedUrls.length = 0;
    elements.get('serverUrlInput').value = 'https://play.hnmo.au/index.html#season=classic';
    elements.get('openAccountBtn').click();
    assert.deepEqual(assignedUrls, ['https://play.hnmo.au/account.html?from=launcher&season=classic']);
  } finally {
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    if (prevNavDesc) Object.defineProperty(globalThis, 'navigator', prevNavDesc);
    globalThis.fetch = prevFetch;
    globalThis.Event = prevEvent;
    globalThis.CustomEvent = prevCustomEvent;
    globalThis.getComputedStyle = prevGetComputedStyle;
  }
});

test('bootMobileLauncher syncs saved hosts via WebMessageListener hnmoNativeChannel only on top frame', () => {
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevNavDesc = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  const prevFetch = globalThis.fetch;
  const prevEvent = globalThis.Event;
  const prevCustomEvent = globalThis.CustomEvent;
  const prevGetComputedStyle = globalThis.getComputedStyle;

  try {
    const storage = new Map([
      [
        'hnmo.mobile.savedServers.v1',
        JSON.stringify([
          { url: 'http://evil-public.example:8080', name: 'Public HTTP', realms: ['s6'] },
          { url: 'http://192.168.1.10:8080', name: 'LAN HTTP', realms: ['s6'] },
          { url: 'https://guild.example', name: 'Guild', realms: ['classic'] },
        ]),
      ],
    ]);
    const postedMessages = [];
    const ids = [
      'serverList', 'serverUrlInput', 'serverNameInput', 'probeServerBtn',
      'connectServerBtn', 'scanQrBtn', 'probeStatus', 'probeTitle',
      'probeMeta', 'probeRealms', 'openAccountBtn', 'lanHttpWarning',
    ];
    const elements = new Map(ids.map((id) => [id, makeMockEl('div', id)]));
    globalThis.Event = class FakeEvent { constructor(type) { this.type = type; } };
    globalThis.CustomEvent = class FakeCustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } };
    globalThis.getComputedStyle = (el) => el.style;
    Object.defineProperty(globalThis, 'navigator', {
      configurable: true,
      writable: true,
      value: { userAgent: 'Mozilla/5.0 (Linux; Android 14)', onLine: false, maxTouchPoints: 5 },
    });
    const fetchCalls = [];
    globalThis.fetch = async (url) => {
      fetchCalls.push(String(url));
      return new Response('ok', { status: 200 });
    };
    globalThis.document = {
      readyState: 'complete',
      documentElement: makeMockEl('html'),
      head: makeMockEl('head'),
      body: makeMockEl('body'),
      activeElement: null,
      hidden: false,
      createElement: (tag) => makeMockEl(tag),
      getElementById: (id) => elements.get(id) ?? null,
      querySelector: () => null,
      querySelectorAll: () => [],
      addEventListener() {},
      removeEventListener() {},
      dispatchEvent: () => true,
    };

    const winObj = {
      location: { href: 'https://app.hnmo.local/launcher.html', origin: 'https://app.hnmo.local', pathname: '/launcher.html', assign() {} },
      screen: { width: 844, height: 390 },
      innerWidth: 844,
      innerHeight: 390,
      history: { length: 1 },
      localStorage: {
        getItem: (k) => (storage.has(k) ? storage.get(k) : null),
        setItem: (k, v) => storage.set(k, String(v)),
        removeItem: (k) => storage.delete(k),
      },
      hnmoNativeChannel: {
        postMessage: (msg) => postedMessages.push(JSON.parse(msg)),
        onmessage: null,
      },
      addEventListener() {},
      removeEventListener() {},
      dispatchEvent: () => true,
      setInterval: () => 1,
      clearInterval() {},
      setTimeout,
    };
    winObj.self = winObj;
    winObj.top = { foreign: true }; // Framed (third-party or nested iframe)
    globalThis.window = winObj;

    bootMobileLauncher();
    assert.deepEqual(postedMessages, []); // Must NOT post from non-top frame

    winObj.top = winObj;
    bootMobileLauncher();
    assert.equal(postedMessages.length, 1);
    assert.equal(postedMessages[0].action, 'syncSavedHosts');
    assert.deepEqual(JSON.parse(postedMessages[0].originsJson), ['http://192.168.1.10:8080', 'https://guild.example']);
  } finally {
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    if (prevNavDesc) Object.defineProperty(globalThis, 'navigator', prevNavDesc);
    globalThis.fetch = prevFetch;
    globalThis.Event = prevEvent;
    globalThis.CustomEvent = prevCustomEvent;
    globalThis.getComputedStyle = prevGetComputedStyle;
  }
});

test('private/LAN http:// allowlist accepts RFC1918/Tailscale/mDNS/loopback, rejects public http://, and shows EN/VI LAN warning', async () => {
  // Allowed private/LAN & loopback hosts on http://
  for (const allowedHttp of [
    'http://10.0.0.1:8080',
    'http://10.255.255.254',
    'http://172.16.0.1:8080',
    'http://172.31.255.254',
    'http://192.168.0.1',
    'http://192.168.1.50:8080',
    'http://100.64.0.1:8080',
    'http://100.127.255.254',
    'http://myserver.local:8080',
    'http://nas.local',
    'http://localhost:8081',
    'http://127.0.0.1:8081',
    'http://[::1]:8081',
  ]) {
    const parsed = new URL(allowedHttp);
    assert.equal(isPrivateOrLanHostname(parsed.hostname), true, `expected private/LAN host: ${allowedHttp}`);
    assert.equal(isAllowedNativeServerOrigin(allowedHttp), true, `expected allowed origin: ${allowedHttp}`);
  }

  // Ambiguous leading-zero / signed IPv4 octets MUST be refused across helper and launcher
  for (const ambiguousHttp of [
    'http://010.1.2.3:8080',
    'http://012.0.0.1:8080',
    'http://192.168.01.1:8080',
    'http://+10.0.0.1:8080',
  ]) {
    assert.equal(isAllowedNativeServerOrigin(ambiguousHttp), false, `ambiguous IPv4 octet must be refused: ${ambiguousHttp}`);
  }
  assert.equal(isPrivateOrLanHostname('010.1.2.3'), false);
  assert.equal(isPrivateOrLanHostname('192.168.01.1'), false);
  assert.equal(isPrivateOrLanHostname('+10.0.0.1'), false);

  // Boundary & public hosts MUST be rejected on http:// while allowed on https://
  for (const host of [
    'play.hnmo.au',
    'evil.example',
    '8.8.8.8',
    '11.0.0.1',
    '172.15.255.255',
    '172.32.0.1',
    '100.63.255.255',
    '100.128.0.1',
    '192.167.1.1',
    '192.169.1.1',
    'app.hnmo.local',
  ]) {
    const httpUrl = `http://${host}:8080`;
    assert.equal(isAllowedNativeServerOrigin(httpUrl), false, `public http:// must be rejected: ${httpUrl}`);
    assert.equal(isAllowedNativeServerOrigin(`https://${host}`), true, `https:// should be allowed: https://${host}`);
  }

  // Launcher UI displays EN/VI unencrypted LAN warning whenever LAN http:// is entered and blocks public http:// connect
  const prevWindow = globalThis.window;
  const prevDocument = globalThis.document;
  const prevNavDesc = Object.getOwnPropertyDescriptor(globalThis, 'navigator');
  const prevFetch = globalThis.fetch;
  const prevEvent = globalThis.Event;
  const prevCustomEvent = globalThis.CustomEvent;
  const prevGetComputedStyle = globalThis.getComputedStyle;

  try {
    const storage = new Map();
    const assignedUrls = [];
    const elements = new Map(
      [
        'serverList', 'serverUrlInput', 'serverNameInput', 'probeServerBtn',
        'connectServerBtn', 'scanQrBtn', 'probeStatus', 'probeTitle',
        'probeMeta', 'probeRealms', 'openAccountBtn', 'lanHttpWarning',
      ].map((id) => [id, makeMockEl(id.endsWith('Input') ? 'input' : id.endsWith('Btn') ? 'button' : 'div', id)]),
    );
    globalThis.Event = class FakeEvent { constructor(type) { this.type = type; } };
    globalThis.CustomEvent = class FakeCustomEvent { constructor(type, init) { this.type = type; this.detail = init?.detail; } };
    globalThis.getComputedStyle = (el) => el.style;
    Object.defineProperty(globalThis, 'navigator', {
      configurable: true,
      writable: true,
      value: { userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0)', onLine: false, maxTouchPoints: 5 },
    });
    const fetchCalls = [];
    globalThis.fetch = async (url) => {
      fetchCalls.push(String(url));
      return new Response('ok', { status: 200 });
    };
    globalThis.document = {
      readyState: 'complete',
      documentElement: makeMockEl('html'),
      head: makeMockEl('head'),
      body: makeMockEl('body'),
      activeElement: null,
      hidden: false,
      createElement: (tag) => makeMockEl(tag),
      getElementById: (id) => elements.get(id) ?? null,
      querySelector: () => null,
      querySelectorAll: () => [],
      addEventListener() {},
      removeEventListener() {},
      dispatchEvent: () => true,
    };
    const winObj = {
      location: { href: 'capacitor://app.hnmo.local/launcher.html', origin: 'capacitor://app.hnmo.local', pathname: '/launcher.html', assign: (u) => assignedUrls.push(String(u)) },
      screen: { width: 844, height: 390 },
      innerWidth: 844,
      innerHeight: 390,
      history: { length: 1 },
      localStorage: {
        getItem: (k) => (storage.has(k) ? storage.get(k) : null),
        setItem: (k, v) => storage.set(k, String(v)),
        removeItem: (k) => storage.delete(k),
      },
      HNMONative: { platform: 'ios', isTablet: false, storeMode: false, getSafeAreaInsets: () => ({ top: 0, right: 0, bottom: 0, left: 0 }) },
      confirm: () => true,
      addEventListener() {},
      removeEventListener() {},
      dispatchEvent: () => true,
      setInterval: () => 1,
      clearInterval() {},
      setTimeout,
    };
    winObj.self = winObj;
    winObj.top = winObj;
    globalThis.window = winObj;

    bootMobileLauncher();

    const urlInput = elements.get('serverUrlInput');
    const lanWarning = elements.get('lanHttpWarning');
    urlInput.value = 'http://192.168.1.50:8080';
    urlInput.dispatchEvent({ type: 'input' });
    assert.equal(lanWarning.hidden, false);
    assert.match(lanWarning.textContent, /LAN connection, not encrypted/);
    assert.match(lanWarning.textContent, /Kết nối LAN, không mã hóa/);

    urlInput.value = 'https://play.hnmo.au';
    urlInput.dispatchEvent({ type: 'input' });
    assert.equal(lanWarning.hidden, true);

    // Public http:// and leading-zero/signed IPv4 http:// hosts must be refused on Test Host, Play Now, AND Account (zero fetch or navigation);
    // Tailscale CGNAT http://100.64.10.5 must succeed
    for (const blockedHttp of [
      'http://172.32.0.1:8080',
      'http://evil.example:8080',
      'http://8.8.8.8:8080',
      'http://010.1.2.3:8080',
      'http://192.168.01.1:8080',
      'http://+10.0.0.1:8080',
    ]) {
      urlInput.value = blockedHttp;
      elements.get('probeServerBtn').click();
      await new Promise((r) => setTimeout(r, 10));
      assert.match(elements.get('probeTitle').textContent, /HTTPS required|Invalid server URL/i);

      elements.get('connectServerBtn').click();
      elements.get('openAccountBtn').click();
      await new Promise((r) => setTimeout(r, 10));
      assert.deepEqual(fetchCalls, []);
      assert.deepEqual(assignedUrls, []);
    }

    urlInput.value = 'http://100.64.10.5:8080';
    elements.get('connectServerBtn').click();
    await new Promise((r) => setTimeout(r, 10));
    assert.deepEqual(assignedUrls, ['http://100.64.10.5:8080/index.html']);
  } finally {
    globalThis.window = prevWindow;
    globalThis.document = prevDocument;
    if (prevNavDesc) Object.defineProperty(globalThis, 'navigator', prevNavDesc);
    globalThis.fetch = prevFetch;
    globalThis.Event = prevEvent;
    globalThis.CustomEvent = prevCustomEvent;
    globalThis.getComputedStyle = prevGetComputedStyle;
  }
});

test('Android and iOS injected JS WebSocket and EventSource guards block all prototype-chain constructor bypasses at runtime', () => {
  const kt = fs.readFileSync(path.join(mobileRoot, 'android/app/src/main/java/au/hnmo/mobile/MainActivity.kt'), 'utf8');
  const ktMatch = kt.match(/private fun cleartextNetworkGuardScript\(\): String \{\s*return """([\s\S]*?)"""\.trimIndent\(\)/);
  assert.ok(ktMatch, 'Could not extract cleartextNetworkGuardScript() from MainActivity.kt');
  const androidGuardJs = ktMatch[1];

  const swift = fs.readFileSync(path.join(mobileRoot, 'ios/App/App/HnmoBridgeViewController.swift'), 'utf8');
  const swiftMatch = swift.match(/if \(!window\.__hnmoCleartextGuardInstalled\) \{[\s\S]*?\n          \}/);
  assert.ok(swiftMatch, 'Could not extract cleartext guard snippet from HnmoBridgeViewController.swift');
  const iosGuardJs = `(function(){\n${swiftMatch[0].replace(/\\\\/g, '\\')}\n})();`;

  for (const [label, script] of [
    ['Android MainActivity cleartextNetworkGuardScript', androidGuardJs],
    ['iOS HnmoBridgeViewController cleartext guard', iosGuardJs],
  ]) {
    const wsOpened = [];
    const esOpened = [];
    class OrigWS {
      static CONNECTING = 0;
      static OPEN = 1;
      static CLOSING = 2;
      static CLOSED = 3;
      constructor(url) {
        wsOpened.push(String(url));
      }
    }
    class OrigES {
      static CONNECTING = 0;
      static OPEN = 1;
      static CLOSED = 2;
      constructor(url) {
        esOpened.push(String(url));
      }
    }
    class FakeDOMException extends Error {
      constructor(msg, name) {
        super(msg);
        this.name = name;
      }
    }
    const sandboxWin = {
      location: { href: 'http://192.168.1.50:8080/index.html', origin: 'http://192.168.1.50:8080' },
      WebSocket: OrigWS,
      EventSource: OrigES,
      XMLHttpRequest: function FakeXHR() {},
      fetch: async () => ({ status: 200 }),
    };
    sandboxWin.XMLHttpRequest.prototype.open = function () {};
    sandboxWin.window = sandboxWin;

    const ctx = vm.createContext({
      window: sandboxWin,
      DOMException: FakeDOMException,
      URL,
      Object,
      Error,
      Promise,
    });
    vm.runInContext(script, ctx);

    assert.throws(() => new sandboxWin.WebSocket('ws://public.example/relay'), /SecurityError|Blocked insecure/i, `${label}: direct public ws://`);
    assert.throws(() => new sandboxWin.WebSocket('ws://012.0.0.1:8080/relay'), /SecurityError|Blocked insecure/i, `${label}: octal ws://`);
    assert.throws(() => new sandboxWin.WebSocket('ws://172.32.0.1:8080/relay'), /SecurityError|Blocked insecure/i, `${label}: non-RFC1918 ws://`);
    assert.notEqual(sandboxWin.WebSocket.prototype, OrigWS.prototype, `${label}: prototype must not alias OrigWS.prototype`);
    assert.notEqual(Object.getPrototypeOf(sandboxWin.WebSocket), OrigWS, `${label}: Object.getPrototypeOf(WebSocket) must not expose OrigWS`);
    assert.throws(
      () => new (Object.getPrototypeOf(sandboxWin.WebSocket))('ws://public.example/relay'),
      TypeError,
      `${label}: Object.getPrototypeOf(WebSocket) bypass must fail`,
    );
    assert.throws(
      () => new sandboxWin.WebSocket.prototype.constructor('ws://public.example/relay'),
      /SecurityError|Blocked insecure/i,
      `${label}: WebSocket.prototype.constructor bypass must throw`,
    );
    assert.throws(
      () => new (Object.getPrototypeOf(sandboxWin.WebSocket.prototype).constructor)('ws://public.example/relay'),
      /SecurityError|Blocked insecure/i,
      `${label}: Object.getPrototypeOf(WebSocket.prototype).constructor bypass must throw`,
    );

    const wssInstance = new sandboxWin.WebSocket('wss://play.hnmo.au/relay');
    assert.equal(wssInstance instanceof OrigWS, true, `${label}: wss instance still instanceof OrigWS`);
    assert.equal(wssInstance instanceof sandboxWin.WebSocket, true, `${label}: wss instance instanceof GuardedWS`);
    assert.throws(
      () => new wssInstance.constructor('ws://public.example/relay'),
      /SecurityError|Blocked insecure/i,
      `${label}: wsInstance.constructor bypass must throw`,
    );
    assert.throws(
      () => new (Object.getPrototypeOf(Object.getPrototypeOf(wssInstance)).constructor)('ws://public.example/relay'),
      /SecurityError|Blocked insecure/i,
      `${label}: instance prototype chain constructor bypass must throw`,
    );

    const lanInstance = new sandboxWin.WebSocket('ws://192.168.1.50:8080/relay');
    assert.equal(lanInstance instanceof OrigWS, true);
    assert.deepEqual(wsOpened, ['wss://play.hnmo.au/relay', 'ws://192.168.1.50:8080/relay']);

    assert.notEqual(sandboxWin.EventSource.prototype, OrigES.prototype, `${label}: EventSource prototype must not alias`);
    assert.notEqual(Object.getPrototypeOf(sandboxWin.EventSource), OrigES, `${label}: Object.getPrototypeOf(EventSource) must not expose OrigES`);
    assert.throws(
      () => new (Object.getPrototypeOf(sandboxWin.EventSource))('http://public.example/events'),
      TypeError,
      `${label}: Object.getPrototypeOf(EventSource) bypass must fail`,
    );
    assert.throws(
      () => new sandboxWin.EventSource.prototype.constructor('http://public.example/events'),
      /SecurityError|Blocked insecure/i,
      `${label}: EventSource.prototype.constructor bypass must throw`,
    );
    assert.throws(
      () => new (Object.getPrototypeOf(sandboxWin.EventSource.prototype).constructor)('http://public.example/events'),
      /SecurityError|Blocked insecure/i,
      `${label}: Object.getPrototypeOf(EventSource.prototype).constructor bypass must throw`,
    );
    const lanEs = new sandboxWin.EventSource('http://192.168.1.50:8080/events');
    assert.equal(lanEs instanceof OrigES, true);
    assert.equal(lanEs instanceof sandboxWin.EventSource, true);
    assert.throws(
      () => new lanEs.constructor('http://public.example/events'),
      /SecurityError|Blocked insecure/i,
      `${label}: esInstance.constructor bypass must throw`,
    );
    assert.deepEqual(esOpened, ['http://192.168.1.50:8080/events']);
  }
});
