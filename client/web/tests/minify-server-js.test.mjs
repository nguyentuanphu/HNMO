// Unit tests for tools/minify-server-js.mjs and package-hnmo.sh recursive artifact cleanup.
import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { minifyServerFolder, shouldMinifyServerJs } from '../tools/minify-server-js.mjs';
import { bundleWebRoot, isRootServiceWorker } from '../tools/hnmo/bundle-web.mjs';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const repoRoot = path.resolve(__dirname, '../../..');
const packageShPath = path.join(repoRoot, 'client/web/tools/package-hnmo.sh');

test('shouldMinifyServerJs targets only unminified HNMO server/Razor JS assets', () => {
  assert.equal(shouldMinifyServerJs('_content/HNMO.Web.AdminPanel/Components/Layout/ReconnectModal.razor.js'), true);
  assert.equal(shouldMinifyServerJs('_content/HNMO.Web.Shared/Components/MapEditor/MapEditor.razor.js'), true);
  assert.equal(shouldMinifyServerJs('_content/HNMO.Web.Map/js/map-launcher.js'), true);
  assert.equal(shouldMinifyServerJs('_content/HNMO.Web.AdminPanel/js/auth.js'), true);

  assert.equal(shouldMinifyServerJs('_content/HNMO.Web.Map/js/three.min.js'), false);
  assert.equal(shouldMinifyServerJs('_content/HNMO.Web.Map/js/Stats.js'), false);
  assert.equal(shouldMinifyServerJs('_content/HNMO.Web.Map/js/system-production.js'), false);
  assert.equal(shouldMinifyServerJs('_content/BlazorInputFile/inputfile.js'), false);
  assert.equal(shouldMinifyServerJs('_content/Microsoft.AspNetCore.Components.QuickGrid/QuickGrid.razor.js'), false);
  assert.equal(shouldMinifyServerJs('_framework/blazor.web.js'), false);
});

test('minifyServerFolder minifies HNMO JS in-place and synchronizes staticwebassets endpoint hashes', async () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-srv-min-'));
  try {
    const sharedDir = path.join(root, 'wwwroot', '_content', 'HNMO.Web.Shared', 'Components', 'MapEditor');
    const mapDir = path.join(root, 'wwwroot', '_content', 'HNMO.Web.Map', 'js');
    const vendorDir = path.join(root, 'wwwroot', '_content', 'BlazorInputFile');
    fs.mkdirSync(sharedDir, { recursive: true });
    fs.mkdirSync(mapDir, { recursive: true });
    fs.mkdirSync(vendorDir, { recursive: true });

    const esmRel = '_content/HNMO.Web.Shared/Components/MapEditor/MapEditor.razor.js';
    const esmOriginal = [
      '// MapEditor module comment that should be stripped',
      'export function initialize(containerElement, dotNetObjectReference) {',
      '    const localValue = containerElement ? 1 : 0;',
      '    return dotNetObjectReference ? localValue + 1 : localValue;',
      '}',
      '//# sourceMappingURL=MapEditor.razor.js.map',
      '',
    ].join('\n');
    fs.writeFileSync(path.join(root, 'wwwroot', esmRel), esmOriginal, 'utf8');

    const classicRel = '_content/HNMO.Web.Map/js/map-launcher.js';
    const classicOriginal = [
      '// Classic global script called from Blazor JS interop',
      'function CreateMap(serverId, mapId, containerId, appId) {',
      '    const unusedDebugMessage = "create";',
      '    return Boolean(unusedDebugMessage && serverId && mapId && containerId && appId);',
      '}',
      '',
    ].join('\n');
    fs.writeFileSync(path.join(root, 'wwwroot', classicRel), classicOriginal, 'utf8');

    const vendorRel = '_content/BlazorInputFile/inputfile.js';
    const vendorOriginal = '// Keep third-party asset untouched\nfunction thirdParty(argOne) { return argOne; }\n';
    fs.writeFileSync(path.join(root, 'wwwroot', vendorRel), vendorOriginal, 'utf8');

    const manifest = {
      Version: 1,
      Endpoints: [
        {
          Route: esmRel,
          AssetFile: esmRel,
          Selectors: [],
          ResponseHeaders: [
            { Name: 'Content-Length', Value: String(Buffer.byteLength(esmOriginal)) },
            { Name: 'ETag', Value: '"oldEtag1"' },
            { Name: 'Last-Modified', Value: 'Mon, 01 Jan 2024 00:00:00 GMT' },
          ],
          EndpointProperties: [
            { Name: 'integrity', Value: 'sha256-oldIntegrity1' },
          ],
        },
        {
          Route: '_content/HNMO.Web.Shared/Components/MapEditor/MapEditor.oldfp12345.razor.js',
          AssetFile: esmRel,
          Selectors: [],
          ResponseHeaders: [
            { Name: 'Content-Length', Value: String(Buffer.byteLength(esmOriginal)) },
            { Name: 'ETag', Value: '"oldEtag1"' },
            { Name: 'Last-Modified', Value: 'Mon, 01 Jan 2024 00:00:00 GMT' },
          ],
          EndpointProperties: [
            { Name: 'fingerprint', Value: 'oldfp12345' },
            { Name: 'integrity', Value: 'sha256-oldIntegrity1' },
            { Name: 'label', Value: esmRel },
          ],
        },
        {
          Route: classicRel,
          AssetFile: classicRel,
          Selectors: [],
          ResponseHeaders: [
            { Name: 'Content-Length', Value: String(Buffer.byteLength(classicOriginal)) },
            { Name: 'ETag', Value: '"oldEtag2"' },
          ],
          EndpointProperties: [
            { Name: 'integrity', Value: 'sha256-oldIntegrity2' },
          ],
        },
      ],
    };
    const manifestPath = path.join(root, 'HNMO.Startup.staticwebassets.endpoints.json');
    fs.writeFileSync(manifestPath, JSON.stringify(manifest));

    const { minified, manifestsUpdated } = await minifyServerFolder(root);
    assert.equal(minified.length, 2);
    assert.equal(manifestsUpdated, 1);

    const esmMinBytes = fs.readFileSync(path.join(root, 'wwwroot', esmRel));
    const esmMinText = esmMinBytes.toString('utf8');
    assert.ok(esmMinBytes.length < Buffer.byteLength(esmOriginal));
    assert.match(esmMinText, /\bexport function initialize\b/);
    assert.doesNotMatch(esmMinText, /sourceMappingURL/);

    const classicMinBytes = fs.readFileSync(path.join(root, 'wwwroot', classicRel));
    const classicMinText = classicMinBytes.toString('utf8');
    assert.ok(classicMinBytes.length < Buffer.byteLength(classicOriginal));
    assert.match(classicMinText, /\bfunction CreateMap\b/);

    // Third-party asset must stay untouched.
    assert.equal(fs.readFileSync(path.join(root, 'wwwroot', vendorRel), 'utf8'), vendorOriginal);

    const updatedManifest = JSON.parse(fs.readFileSync(manifestPath, 'utf8'));
    const esmShaB64 = crypto.createHash('sha256').update(esmMinBytes).digest('base64');
    const esmFingerprinted = updatedManifest.Endpoints.find((e) => e.EndpointProperties.some((p) => p.Name === 'fingerprint'));
    assert.ok(esmFingerprinted);
    const newFp = esmFingerprinted.EndpointProperties.find((p) => p.Name === 'fingerprint').Value;
    assert.notEqual(newFp, 'oldfp12345');
    assert.equal(esmFingerprinted.Route, `_content/HNMO.Web.Shared/Components/MapEditor/MapEditor.${newFp}.razor.js`);
    assert.equal(esmFingerprinted.ResponseHeaders.find((h) => h.Name === 'Content-Length').Value, String(esmMinBytes.length));
    assert.equal(esmFingerprinted.ResponseHeaders.find((h) => h.Name === 'ETag').Value, `"${esmShaB64}"`);
    assert.equal(esmFingerprinted.EndpointProperties.find((p) => p.Name === 'integrity').Value, `sha256-${esmShaB64}`);

    const classicShaB64 = crypto.createHash('sha256').update(classicMinBytes).digest('base64');
    const classicEp = updatedManifest.Endpoints.find((e) => e.AssetFile === classicRel);
    assert.equal(classicEp.ResponseHeaders.find((h) => h.Name === 'Content-Length').Value, String(classicMinBytes.length));
    assert.equal(classicEp.EndpointProperties.find((p) => p.Name === 'integrity').Value, `sha256-${classicShaB64}`);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test('bundleWebRoot bundles /js modules, minifies root service workers, and strips maps/comments', async () => {
  assert.equal(isRootServiceWorker('sw-game.js'), true);
  assert.equal(isRootServiceWorker('sw-alerts.js'), true);
  assert.equal(isRootServiceWorker('main.js'), false);

  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'hnmo-web-bundle-'));
  try {
    fs.mkdirSync(path.join(root, 'js'), { recursive: true });
    fs.writeFileSync(
      path.join(root, 'index.html'),
      '<!doctype html><html><body><script type="module" src="/js/main.js"></script></body></html>\n',
      'utf8',
    );
    fs.writeFileSync(
      path.join(root, 'js', 'main.js'),
      '// App comment\nexport function bootGame(longParamName) { return longParamName ? "ok" : "no"; }\nconsole.log(bootGame(true));\n',
      'utf8',
    );
    const swOriginal = [
      '"use strict";',
      '// Service worker architecture comment that should not ship',
      'const CACHE_NAME = "hnmo-shell-v4";',
      'self.addEventListener("fetch", (longEventArgName) => {',
      '  if (longEventArgName && longEventArgName.request && longEventArgName.request.url.endsWith("/ping")) {',
      '    longEventArgName.respondWith(new Response(CACHE_NAME));',
      '  }',
      '});',
      '//# sourceMappingURL=sw-game.js.map',
      '',
    ].join('\n');
    fs.writeFileSync(path.join(root, 'sw-game.js'), swOriginal, 'utf8');
    fs.writeFileSync(
      path.join(root, 'sw-alerts.js'),
      '// Push alerts comment\nself.addEventListener("push", (pushEventArg) => { void pushEventArg; });\n',
      'utf8',
    );

    await bundleWebRoot(root);

    const html = fs.readFileSync(path.join(root, 'index.html'), 'utf8');
    assert.match(html, /\/js\/main\.min\.js/);
    assert.equal(fs.existsSync(path.join(root, 'js', 'main.min.js')), true);
    assert.equal(fs.existsSync(path.join(root, 'js', 'main.min.js.map')), false);

    const swGameMin = fs.readFileSync(path.join(root, 'sw-game.js'), 'utf8');
    assert.ok(Buffer.byteLength(swGameMin, 'utf8') < Buffer.byteLength(swOriginal, 'utf8'));
    assert.doesNotMatch(swGameMin, /architecture comment/);
    assert.doesNotMatch(swGameMin, /sourceMappingURL/);
    assert.doesNotMatch(swGameMin, /^\s*(?:export|import)\s/m);
    assert.equal(fs.existsSync(path.join(root, 'sw-game.js.map')), false);

    const swAlertsMin = fs.readFileSync(path.join(root, 'sw-alerts.js'), 'utf8');
    assert.doesNotMatch(swAlertsMin, /Push alerts comment/);
    assert.doesNotMatch(swAlertsMin, /^\s*(?:export|import)\s/m);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test('package-hnmo.sh uses recursive artifact cleanup without -maxdepth 1 and runs minify-server-js', () => {
  const pkg = fs.readFileSync(packageShPath, 'utf8');
  assert.doesNotMatch(pkg, /find\s+"\$OUT\/server"\s+"\$OUT\/web"\s+-maxdepth\s+1/);
  assert.match(pkg, /strip_debug_artifacts\s+"\$OUT\/server"\s+"\$OUT\/web"\s+"\$OUT\/launcher"/);
  assert.match(pkg, /\*\.pdb/);
  assert.match(pkg, /\*\.pdb\.tmp/);
  assert.match(pkg, /\*\.js\.map/);
  assert.match(pkg, /\*\.css\.map/);
  assert.match(pkg, /\*\.mjs\.map/);
  assert.match(pkg, /\*\.cjs\.map/);
  assert.match(pkg, /HNMO\.\*\.xml/);
  assert.match(pkg, /minify-server-js\.mjs/);

  const bash = process.platform === 'win32'
    ? path.join('C:', 'Program Files', 'Git', 'bin', 'bash.exe')
    : 'bash';
  if (fs.existsSync(bash) || process.platform !== 'win32') {
    execFileSync(bash, ['-n', packageShPath], { stdio: 'pipe' });
  }
});
