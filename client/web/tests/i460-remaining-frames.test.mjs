import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const uiDir = path.resolve(__dirname, '..', 'src', 'ui');

test('escrow lapsed card, PWA update banner, and temple tooltip use gameArt classes instead of flat boxes', () => {
  const escrow = fs.readFileSync(path.join(uiDir, 'escrowWindow.ts'), 'utf8');
  assert.ok(escrow.includes("card.className = 'hnmo-box hnmo-escrow-lapsed';"));
  assert.equal(escrow.includes('border:1px solid #c97a2b;border-radius:6px;'), false);

  const pwa = fs.readFileSync(path.join(uiDir, 'pwaInstall.ts'), 'utf8');
  assert.ok(pwa.includes('void ensureGameArt();'));
  assert.ok(pwa.includes("banner.className = 'hnmo-panel hnmo-sw-update';"));
  assert.ok(pwa.includes("reloadBtn.className = 'hnmo-btn';"));
  assert.ok(pwa.includes("closeBtn.className = 'hnmo-panel-close';"));
  assert.equal(pwa.includes('background:#d4af37'), false);
  assert.equal(pwa.includes('background:rgba(18,16,13,0.94)'), false);

  const instance = fs.readFileSync(path.join(uiDir, 'instanceEventWindows.ts'), 'utf8');
  assert.ok(instance.includes('void ensureGameArt();'));
  assert.ok(instance.includes("tip.className = 'hnmo-box hnmo-temple-tooltip';"));
  assert.equal(instance.includes("background: 'rgba(0, 0, 0, 0.8)', border: '1px solid #555'"), false);
});
