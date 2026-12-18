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
