import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const webRoot = path.resolve(__dirname, '..');

function readSrc(rel) {
  return fs.readFileSync(path.join(webRoot, rel), 'utf8');
}

test('Web/Mobile touch parity: IME offset, scrollable #touchMore, gauge touch-action, Escrow buttons/dispute input, and VIP/Escrow flags', () => {
  const hnmoPanelSrc = readSrc('src/ui/hnmoPanel.ts');
  const imeMatches = hnmoPanelSrc.match(/calc\(env\(safe-area-inset-bottom, 0px\) \+ var\(--hnmo-keyboard-inset, 0px\)\)/g) ?? [];
  assert.equal(imeMatches.length, 2, 'both pointer:coarse and modern-hud modal rules must offset by --hnmo-keyboard-inset');
  const heightMatches = hnmoPanelSrc.match(/min\(calc\(100vh - 20px - var\(--hnmo-keyboard-inset, 0px\)\), 520px\)/g) ?? [];
  assert.equal(heightMatches.length, 2, 'both responsive modal rules must clamp max-height against --hnmo-keyboard-inset');

  const touchControlsSrc = readSrc('src/ui/touchControls.ts');
  assert.match(touchControlsSrc, /#touchMore\s*\{[^}]*max-height:\s*calc\(100vh - 24px\)[^}]*overflow-y:[ \t]*auto/);
  assert.doesNotMatch(touchControlsSrc, /fullScreenLandscape\(\)[\s\S]{0,60}dismissed|dismissed\s*=\s*true;\s*rotate\.classList\.remove/, 'portrait rotation guard must not be bypassable by tapping full screen');
  assert.match(touchControlsSrc, /element\.dataset\.event\s*=\s*entry\.event/);
  assert.match(touchControlsSrc, /body\.hnmo-no-escrow #touchMore \[data-event="hnmo-escrow-open"\]/);
  assert.doesNotMatch(touchControlsSrc, /body\[data-panel-open="true"\]\s+#touchBar\b/);

  const mobileHudSrc = readSrc('src/ui/mobileHud.ts');
  assert.match(mobileHudSrc, /b\.dataset\.menuEvent\s*=\s*entry\.event/);
  assert.doesNotMatch(mobileHudSrc, /body\[data-panel-open="true"\]\s+#touchBar\b/);

  const autoPlaySrc = readSrc('src/ui/autoPlayWindows.ts');
  assert.match(autoPlaySrc, /hit\.style\.touchAction\s*=\s*'none'/);
  const settingsSrc = readSrc('src/ui/settingsWindow.ts');
  assert.match(settingsSrc, /\.level-gauge-hit\s*\{\s*touch-action:\s*none;\s*\}/);

  const mainSrc = readSrc('src/main.ts');
  assert.match(mainSrc, /window\.addEventListener\('hnmo-vip-open',\s*\(\)\s*=>\s*\{\s*if\s*\(!vipEnabled\)\s*return;/);
  assert.match(mainSrc, /syncVipBodyClass\(vipEnabled\)/);
  assert.match(readSrc('src/ui/vipWindow.ts'), /document\.body\.classList\.toggle\(NO_VIP_CLASS,\s*!enabled\)/);
  assert.match(mainSrc, /window\.addEventListener\('hnmo-escrow-open',\s*\(\)\s*=>\s*\{\s*if\s*\(!escrowEnabled \|\| realmFeatures\(\)\.isClassic\)\s*return;/);
  assert.match(mainSrc, /document\.body\.classList\.toggle\('hnmo-no-escrow',\s*!escrowEnabled\)/);

  const escrowSrc = readSrc('src/ui/escrowWindow.ts');
  assert.match(escrowSrc, /document\.body\.classList\.toggle\('hnmo-no-escrow',\s*!next\.enabled\)/);
  assert.match(escrowSrc, /createDisputeControl\(/);
  assert.match(escrowSrc, /reasonIn\.addEventListener\('input',\s*\(\)\s*=>\s*\{\s*this\.disputeReasonInput\s*=\s*reasonIn\.value;\s*\}\)/);
  assert.match(escrowSrc, /tradeCreditCashOuts/);
  assert.match(escrowSrc, /tradeCreditLedger/);

  const buttonMatches = escrowSrc.match(/document\.createElement\('button'\)/g) ?? [];
  const hnmoBtnMatches = escrowSrc.match(/\.className\s*=\s*'hnmo-btn'/g) ?? [];
  assert.equal(hnmoBtnMatches.length, buttonMatches.length, 'every clickable button/tab in EscrowWindow must have class hnmo-btn');
});
