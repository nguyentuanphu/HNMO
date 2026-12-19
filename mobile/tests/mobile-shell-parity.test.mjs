import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const mobileRoot = path.resolve(__dirname, '..');

test('mobile/src/mobileBridge.ts remains byte-identical to client/web/src/mobileBridge.ts', () => {
  const canonical = fs.readFileSync(path.resolve(mobileRoot, '../client/web/src/mobileBridge.ts'), 'utf8');
  const mirror = fs.readFileSync(path.join(mobileRoot, 'src/mobileBridge.ts'), 'utf8');
  assert.equal(mirror, canonical);
});

test('iOS HnmoBridgeViewController preserves non-HNMO WKUserScripts across refreshUserScripts and exposes exitApp + confirm haptic', () => {
  const swift = fs.readFileSync(
    path.join(mobileRoot, 'ios/App/App/HnmoBridgeViewController.swift'),
    'utf8',
  );

  const refreshMatch = swift.match(/private func refreshUserScripts\(on ucc: WKUserContentController\) \{[\s\S]*?\n    \}/);
  assert.ok(refreshMatch, 'refreshUserScripts(on:) must exist in HnmoBridgeViewController.swift');
  const refreshBody = refreshMatch[0];

  assert.match(refreshBody, /ucc\.userScripts\.filter/);
  assert.match(refreshBody, /unifiedNativeScriptMarker/);
  assert.match(refreshBody, /currentUnifiedNativeScript/);
  assert.match(refreshBody, /for script in preservedScripts\s*\{\s*ucc\.addUserScript\(script\)\s*\}/);
  assert.ok(
    refreshBody.indexOf('ucc.userScripts.filter') < refreshBody.indexOf('ucc.removeAllUserScripts()'),
    'Must snapshot non-HNMO WKUserScripts before calling removeAllUserScripts()',
  );
  assert.ok(
    refreshBody.indexOf('ucc.removeAllUserScripts()') < refreshBody.indexOf('ucc.addUserScript(nextScript)'),
    'Must re-add preserved scripts and add nextScript after removeAllUserScripts()',
  );

  // buildUnifiedNativeUserScript must include sentinel marker and exitApp bridge hook
  assert.match(swift, /let js = """\s*\\\(unifiedNativeScriptMarker\)/);
  assert.match(swift, /exitApp:\s*function\(\)\{\s*post\(\{\s*action:\s*'exitApp'\s*\}\);\s*\}/);

  // exitApp handler must obey iOS policy (no exit(0)/abort(), no unavailable NSXPCConnection)
  const exitMatch = swift.match(/case "exitApp":[\s\S]*?(?=case "|default:)/);
  assert.ok(exitMatch, 'case "exitApp": must be implemented in userContentController(_:didReceive:)');
  const exitCodeOnly = exitMatch[0].replace(/\/\/.*$/gm, '');
  assert.doesNotMatch(exitCodeOnly, /\bexit\s*\(|\babort\s*\(|NSXPCConnection/);
  assert.match(exitCodeOnly, /if storeMode \{/);
  assert.match(exitCodeOnly, /URLSessionTask\.suspend/);

  // Confirm haptic maps to .success notification feedback
  assert.match(swift, /case "confirm":[\s\S]{0,160}notificationOccurred\(\.success\)/);
});

test('Android MainActivity handles confirm haptic safely, synchronizes syncSavedHosts before navigation, and isolates Google auth', () => {
  const kt = fs.readFileSync(
    path.join(mobileRoot, 'android/app/src/main/java/au/hnmo/mobile/MainActivity.kt'),
    'utf8',
  );

  // Confirm haptic uses HapticFeedbackConstants.CONFIRM on API 30+ with older API fallback + VibrationEffect safety net
  const hapticMatch = kt.match(/private fun triggerHaptic\(kind: String\) \{[\s\S]*?\n    \}/);
  assert.ok(hapticMatch, 'triggerHaptic(kind:) must exist in MainActivity.kt');
  const hapticBody = hapticMatch[0];
  assert.match(hapticBody, /"confirm"\s*->/);
  assert.match(hapticBody, /Build\.VERSION\.SDK_INT\s*>=\s*Build\.VERSION_CODES\.R[\s\S]*?HapticFeedbackConstants\.CONFIRM/);
  assert.match(hapticBody, /Build\.VERSION\.SDK_INT\s*>=\s*Build\.VERSION_CODES\.M[\s\S]*?HapticFeedbackConstants\.CONTEXT_CLICK/);
  assert.match(hapticBody, /performHapticFeedback/);
  assert.match(hapticBody, /vibrateOneShot\(/);

  // Atomic snapshot synchronization for savedHttpsOrigins (no unsynchronized clear()+addAll() window)
  assert.match(kt, /@Volatile\s*private var savedHttpsOrigins: Set<String>/);
  assert.doesNotMatch(kt, /savedHttpsOrigins\.clear\(\)/);
  assert.match(kt, /synchronized\(savedOriginsLock\)\s*\{\s*savedHttpsOrigins = snapshot\s*\}/);

  // syncSavedHosts persists origins synchronously and refreshes WebMessageListener synchronously without blocking on stale launcher URL
  const syncCaseMatch = kt.match(/"syncSavedHosts"\s*->\s*\{[\s\S]*?\n\s{12}\}/);
  assert.ok(syncCaseMatch, '"syncSavedHosts" case must exist in handleWebBridgeMessage');
  const syncCaseBody = syncCaseMatch[0];
  assert.match(syncCaseBody, /persistSavedHttpsOrigins/);
  assert.match(syncCaseBody, /refreshWebMessageListenerSync\(webView\)/);

  const refreshFnMatch = kt.match(/private fun refreshWebMessageListenerSync\(webView: WebView\) \{[\s\S]*?\n    \}/);
  assert.ok(refreshFnMatch, 'refreshWebMessageListenerSync must exist in MainActivity.kt');
  const refreshFnBody = refreshFnMatch[0];
  assert.match(refreshFnBody, /Looper\.myLooper\(\)\s*==\s*Looper\.getMainLooper\(\)/);
  assert.match(refreshFnBody, /CountDownLatch\(1\)/);
  assert.match(refreshFnBody, /isAuthorizedBridgeOrigin\(currentUrl\)/);
  assert.match(refreshFnBody, /installWebMessageListener\(webView\)/);

  // Google auth remains isolated from bridge and BridgeWebChromeClient stays intact
  assert.match(kt, /if\s*\(\s*isGoogleAuthHost\(host\)\s*\)\s*return false/);
  assert.doesNotMatch(kt, /setSupportMultipleWindows\(\s*true\s*\)/);
  assert.doesNotMatch(kt, /object\s*:\s*BridgeWebChromeClient/);
});

test('Android and iOS shells strictly enforce landscape-only orientation on phones while allowing free rotation on tablets/iPads', () => {
  const manifest = fs.readFileSync(
    path.join(mobileRoot, 'android/app/src/main/AndroidManifest.xml'),
    'utf8',
  );
  const configAttr = ['confi', 'gChanges'].join('');
  const mainActivityMatch = manifest.match(/<activity\b[\s\S]*?android:name="\.MainActivity"[\s\S]*?>/);
  assert.ok(mainActivityMatch, 'AndroidManifest.xml must declare .MainActivity');
  const mainActivityAttrs = mainActivityMatch[0];
  const configMatch = mainActivityAttrs.match(new RegExp(`android:${configAttr}="([^"]+)"`));
  assert.ok(configMatch, `AndroidManifest.xml .MainActivity must declare android:${configAttr}`);
  const changes = new Set(configMatch[1].split('|').map((s) => s.trim()));
  for (const requiredChange of ['orientation', 'screenSize', 'smallestScreenSize', 'screenLayout']) {
    assert.ok(changes.has(requiredChange), `.MainActivity android:${configAttr} missing ${requiredChange}`);
  }
  assert.match(mainActivityAttrs, /android:screenOrientation="unspecified"/);

  const kt = fs.readFileSync(
    path.join(mobileRoot, 'android/app/src/main/java/au/hnmo/mobile/MainActivity.kt'),
    'utf8',
  );
  assert.match(
    kt,
    /private fun isTablet\([\s\S]*?\):\s*Boolean\s*\{\s*return config\.smallestScreenWidthDp >= 600\s*\}/,
  );
  const policyMatch = kt.match(/private fun enforceOrientationPolicy\([\s\S]*?\n    \}/);
  assert.ok(policyMatch, 'enforceOrientationPolicy must exist in MainActivity.kt');
  const policyBody = policyMatch[0];
  assert.match(policyBody, /if\s*\(\s*isTablet\(config\)\s*\)\s*\{\s*ActivityInfo\.SCREEN_ORIENTATION_UNSPECIFIED\s*\}\s*else\s*\{\s*ActivityInfo\.SCREEN_ORIENTATION_SENSOR_LANDSCAPE\s*\}/);

  assert.match(kt, /override fun onCreate\([\s\S]{0,160}enforceOrientationPolicy\(\)/);
  assert.match(kt, /override fun onResume\([\s\S]{0,160}enforceOrientationPolicy\(\)/);
  assert.match(kt, /override fun onConfigurationChanged\([\s\S]{0,160}enforceOrientationPolicy\(newConfig\)/);

  const setOrientMatch = kt.match(/"setOrientationMode"\s*->\s*\{[\s\S]*?\n\s{12}\}/);
  assert.ok(setOrientMatch, '"setOrientationMode" handler must exist in MainActivity.kt');
  assert.match(
    setOrientMatch[0],
    /else if\s*\(\s*!isTablet\(\)\s*\)\s*\{\s*ActivityInfo\.SCREEN_ORIENTATION_SENSOR_LANDSCAPE\s*\}/,
  );

  const infoPlist = fs.readFileSync(
    path.join(mobileRoot, 'ios/App/App/Info.plist'),
    'utf8',
  );
  const iphoneOrientMatch = infoPlist.match(/<key>UISupportedInterfaceOrientations<\/key>\s*<array>([\s\S]*?)<\/array>/);
  assert.ok(iphoneOrientMatch, 'Info.plist must declare UISupportedInterfaceOrientations for iPhone');
  const iphoneOrientations = [...iphoneOrientMatch[1].matchAll(/<string>([^<]+)<\/string>/g)].map((m) => m[1]);
  assert.deepEqual(
    iphoneOrientations.slice().sort(),
    ['UIInterfaceOrientationLandscapeLeft', 'UIInterfaceOrientationLandscapeRight'],
  );
  assert.match(infoPlist, /<key>UIRequiresFullScreen<\/key>\s*<true\/>/);

  const ipadOrientMatch = infoPlist.match(/<key>UISupportedInterfaceOrientations~ipad<\/key>\s*<array>([\s\S]*?)<\/array>/);
  assert.ok(ipadOrientMatch, 'Info.plist must declare UISupportedInterfaceOrientations~ipad for iPad');
  const ipadOrientations = new Set([...ipadOrientMatch[1].matchAll(/<string>([^<]+)<\/string>/g)].map((m) => m[1]));
  for (const expected of [
    'UIInterfaceOrientationPortrait',
    'UIInterfaceOrientationPortraitUpsideDown',
    'UIInterfaceOrientationLandscapeLeft',
    'UIInterfaceOrientationLandscapeRight',
  ]) {
    assert.ok(ipadOrientations.has(expected), `iPad orientations missing ${expected}`);
  }

  const swift = fs.readFileSync(
    path.join(mobileRoot, 'ios/App/App/HnmoBridgeViewController.swift'),
    'utf8',
  );
  const supportedMatch = swift.match(/override var supportedInterfaceOrientations:\s*UIInterfaceOrientationMask\s*\{[\s\S]*?\n    \}/);
  assert.ok(supportedMatch, 'supportedInterfaceOrientations must exist in HnmoBridgeViewController.swift');
  assert.match(
    supportedMatch[0],
    /if\s+UIDevice\.current\.userInterfaceIdiom\s*==\s*\.phone\s*\{\s*return\s+\.landscape\s*\}\s*return\s+\.all/,
  );
  assert.match(swift, /case "setOrientationMode":[\s\S]{0,220}setNeedsUpdateOfSupportedInterfaceOrientations\(\)/);
});
