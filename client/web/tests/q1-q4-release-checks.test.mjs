import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import {
  Q4_EXPECTED_COMBINATIONS,
  Q4_V7_DOCS,
  computeHpRatio,
  validateQ1CombatAndShop,
  validateQ1S9Realm,
  validateQ4DocumentResult,
  validateQ4Matrix,
} from './releaseCheckValidators.mjs';

test('Q1 negative controls fail closed on missing hero, wrong season, immortal monster, no drop, no shop, refused purchase, and frozen HP', () => {
  assert.throws(() => computeHpRatio(null), /Missing hero or invalid maxHp/);
  assert.throws(() => computeHpRatio({ hp: 100, maxHp: 0 }), /Missing hero or invalid maxHp/);
  assert.equal(computeHpRatio({ hp: 50, maxHp: 100 }), 0.5);

  assert.throws(() => validateQ1S9Realm({ realms: { s9: { state: 'off' } } }, 's9'), /not ready/);
  assert.throws(() => validateQ1S9Realm({ realms: { s9: { state: 'ready' } } }, 's6'), /must be s9/);
  assert.doesNotThrow(() => validateQ1S9Realm({ realms: { s9: { state: 'ready' } } }, 's9'));

  const valid = {
    killedCount: 1,
    inventoryBeforeDrop: 2,
    inventoryAfterDrop: 3,
    currencyBeforeShop: 500,
    currencyAfterShop: 400,
    inventoryAfterShop: 4,
    initialHpRatio: 1.0,
    minHpRatio: 0.7,
    recoveredHpRatio: 0.95,
  };
  assert.doesNotThrow(() => validateQ1CombatAndShop(valid));
  assert.throws(() => validateQ1CombatAndShop({ ...valid, killedCount: 0 }), /monster kill/);
  assert.throws(() => validateQ1CombatAndShop({ ...valid, inventoryAfterDrop: 2 }), /drop pickup/);
  assert.throws(() => validateQ1CombatAndShop({ ...valid, currencyAfterShop: 500 }), /spend currency/);
  assert.throws(() => validateQ1CombatAndShop({ ...valid, inventoryAfterShop: 3 }), /add item/);
  assert.throws(() => validateQ1CombatAndShop({ ...valid, minHpRatio: 1.0 }), /HP to drop/);
  assert.throws(() => validateQ1CombatAndShop({ ...valid, recoveredHpRatio: 0.7 }), /HP to recover/);
});

test('Q4 negative controls fail closed on missing doc, open exception, zero-size, off-screen, overlap, clipped label, unresolved binding, wrong locale/theme, and incomplete matrix', () => {
  assert.equal(Q4_V7_DOCS.length, 29);
  assert.equal(Q4_EXPECTED_COMBINATIONS, 116);

  const okDoc = {
    ok: true,
    inViewport: true,
    localeApplied: true,
    themeApplied: true,
    unresolved: [],
    clipped: [],
    overlaps: [],
  };
  assert.doesNotThrow(() => validateQ4DocumentResult(okDoc, 'guide_window (en 1280x720)'));

  assert.throws(() => validateQ4DocumentResult({ ...okDoc, ok: false, error: '404' }, 'missing_doc'), /failed to open/);
  assert.throws(() => validateQ4DocumentResult({ ...okDoc, inViewport: false }, 'zero_or_offscreen'), /zero-sized or outside viewport/);
  assert.throws(() => validateQ4DocumentResult({ ...okDoc, localeApplied: false }, 'wrong_locale'), /locale did not take effect/);
  assert.throws(() => validateQ4DocumentResult({ ...okDoc, themeApplied: false }, 'wrong_theme'), /theme styles/);
  assert.throws(() => validateQ4DocumentResult({ ...okDoc, unresolved: ['{{title}}'] }, 'binding'), /unresolved bindings/);
  assert.throws(() => validateQ4DocumentResult({ ...okDoc, clipped: ['btn_ok'] }, 'clipped'), /clipped labels/);
  assert.throws(() => validateQ4DocumentResult({ ...okDoc, overlaps: ['tab_0<->tab_1'] }, 'overlap'), /overlapping controls/);

  assert.doesNotThrow(() => validateQ4Matrix(116));
  assert.throws(() => validateQ4Matrix(0), /Expected 116/);
  assert.throws(() => validateQ4Matrix(104), /Expected 116/);
});

test('Q4 doc list covers every V7 window in RmlLayoutFixture test inventory', () => {
  const fixtureTestPath = path.resolve(import.meta.dirname, '../../tests/ui/test_v7_hnmo_windows.cpp');
  if (!fs.existsSync(fixtureTestPath)) return; // Only present once #628 merges.
  const src = fs.readFileSync(fixtureTestPath, 'utf8');
  for (const entry of Q4_V7_DOCS) {
    if (entry.doc === 'mu_helper_config' || entry.doc === 'ultimate_autoplay_window') continue;
    assert.ok(src.includes(entry.doc), `Expected ${entry.doc} in test_v7_hnmo_windows.cpp`);
  }
});
