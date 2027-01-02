import assert from 'node:assert/strict';
import fs from 'node:fs';
import test from 'node:test';

const src = fs.readFileSync(new URL('../src/accountPage.ts', import.meta.url), 'utf8');

test('My Account: afkCompanionHidden starts as true', () => {
  assert.match(src, /let\s+afkCompanionHidden\s*=\s*true;/);
});

test('My Account: sectionIsHidden covers vip, escrow, resets, security, and afk-companion', () => {
  assert.match(src, /if \(id === 'vip' && snapshot\?\.vipEnabled === false\) return true;/);
  assert.match(src, /if \(id === 'escrow' && snapshot\?\.escrowShown === false\) return true;/);
  assert.match(src, /if \(id === 'resets' && snapshot\?\.resetsEnabled === false\) return true;/);
  assert.match(src, /if \(id === 'security' && snapshot\?\.accountSafetyEnabled === false\) return true;/);
  assert.match(src, /if \(id === 'afk-companion' && afkCompanionHidden\) return true;/);
});

test('My Account: sectionFromHash handles ?section= query parameter and falls back when hidden', () => {
  assert.match(src, /new URLSearchParams\(location\.search\)\.get\('section'\)/);
  assert.match(src, /visibleAccountSections\(\)\.some\(s => s\.id === requested\) \? requested : 'overview'/);
});

test('My Account: gift, resets, and safety legacy blocks hide when switched off', () => {
  assert.match(src, /function applyLegacySectionVisibility\(\): void/);
  assert.match(src, /giftEl\.hidden = !snapshot \|\| snapshot\.giftCodesEnabled === false;/);
  assert.match(src, /resetsEl\.hidden = !snapshot \|\| snapshot\.resetsEnabled === false;/);
  assert.match(src, /safetyEl\.hidden = !snapshot \|\| snapshot\.accountSafetyEnabled === false;/);
  assert.doesNotMatch(src, /for \(const id of \['play', 'gift', 'resets', 'safety'\]\) element\(id\)\.hidden = false;/);
});
