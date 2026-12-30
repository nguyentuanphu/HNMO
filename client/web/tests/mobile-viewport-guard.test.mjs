import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const INDEX_HTML = fs.readFileSync(path.join(HERE, '..', 'public', 'index.html'), 'utf8');
const MOBILE_HUD = fs.readFileSync(path.join(HERE, '..', 'src', 'ui', 'mobileHud.ts'), 'utf8');

test('index.html configures viewport-fit=cover and all four safe-area-inset variables', () => {
  assert.match(INDEX_HTML, /<meta\s+name="viewport"[^>]*viewport-fit=cover/);
  for (const side of ['top', 'right', 'bottom', 'left']) {
    assert.match(INDEX_HTML, new RegExp(`--hnmo-safe-${side}:\\s*env\\(safe-area-inset-${side},\\s*0px\\)`));
  }
});

test('index.html meets 44px mobile touch-target floor on back-home and login language buttons', () => {
  assert.match(INDEX_HTML, /\.website-back-home\s*\{[^}]*min-height:\s*44px/);
  assert.match(INDEX_HTML, /#loginLanguage button\s*\{[^}]*height:\s*44px;\s*min-width:\s*44px/);
  assert.match(INDEX_HTML, /body\.hnmo-modern-hud \.hnmo-guide-button\s*\{[^}]*height:\s*44px;\s*min-width:\s*44px/);
});

test('mobileHud.ts preserves 44px touch targets and safe-area clamping at 390x844 / 414x896', () => {
  assert.match(MOBILE_HUD, /\.mh-chat-tab\s*\{[^}]*min-width:\s*44px;\s*height:\s*44px/);
  assert.match(MOBILE_HUD, /\.mh-chat-input-row input\s*\{[^}]*height:\s*44px/);
  assert.match(MOBILE_HUD, /\.mh-macro-btn\s*\{[^}]*min-width:\s*44px;\s*height:\s*44px/);
  assert.match(MOBILE_HUD, /#hnmoTouchAssign button\s*\{[^}]*min-height:\s*44px/);
  assert.match(MOBILE_HUD, /env\(safe-area-inset-left,\s*0px\)/);
  assert.match(MOBILE_HUD, /env\(safe-area-inset-right,\s*0px\)/);
  assert.match(MOBILE_HUD, /env\(safe-area-inset-bottom,\s*0px\)/);
  assert.match(MOBILE_HUD, /env\(safe-area-inset-top,\s*0px\)/);
});

test('index.html defines responsive breakpoints covering 390x844 and 414x896 viewports', () => {
  assert.match(INDEX_HTML, /@media\s*\(max-width:\s*399px\)/);
  assert.match(INDEX_HTML, /@media\s*\(max-width:\s*480px\)/);
  assert.match(INDEX_HTML, /@media\s*\(max-width:\s*560px\)/);
  assert.match(INDEX_HTML, /@media\s*\(max-width:\s*600px\)/);
});
