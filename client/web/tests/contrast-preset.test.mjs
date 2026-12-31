import assert from 'node:assert/strict';
import test from 'node:test';
import {
  CONTRAST_PALETTES,
  contrastRatio,
  getContrastPresetLabel,
  loadContrastPreset,
  meetsWcagAA,
  relativeLuminance,
  saveContrastPreset,
} from '../src/ui/contrastPresetHelper.ts';

test('relativeLuminance and contrastRatio match WCAG 2.1 reference values', () => {
  assert.equal(relativeLuminance('#000000'), 0);
  assert.ok(Math.abs(relativeLuminance('#ffffff') - 1) < 1e-6);
  assert.ok(Math.abs(contrastRatio('#000000', '#ffffff') - 21) < 1e-6);
  assert.ok(Math.abs(contrastRatio('#ffffff', '#ffffff') - 1) < 1e-6);
  assert.throws(() => relativeLuminance('not-a-color'), /Invalid hex color/);
});

test('all default and high-contrast foreground/background pairs meet WCAG AA', () => {
  for (const palette of Object.values(CONTRAST_PALETTES)) {
    assert.equal(meetsWcagAA(palette.text, palette.surface), true, `${palette.id} text`);
    assert.equal(meetsWcagAA(palette.muted, palette.surface), true, `${palette.id} muted`);
    assert.equal(meetsWcagAA(palette.accent, palette.surface), true, `${palette.id} accent`);
    assert.equal(meetsWcagAA(palette.accentText, palette.accent), true, `${palette.id} accentText`);
    assert.equal(meetsWcagAA(palette.danger, palette.surface), true, `${palette.id} danger`);
    assert.equal(meetsWcagAA(palette.border, palette.surface, true), true, `${palette.id} border UI`);
  }

  // High-contrast strictly improves or matches default text contrast.
  assert.ok(
    contrastRatio(CONTRAST_PALETTES['high-contrast'].text, CONTRAST_PALETTES['high-contrast'].surface)
    > contrastRatio(CONTRAST_PALETTES.default.text, CONTRAST_PALETTES.default.surface),
  );
});

test('contrast preset persists safely and provides EN/VI labels', () => {
  const map = new Map();
  const storage = {
    getItem: (k) => (map.has(k) ? map.get(k) : null),
    setItem: (k, v) => { map.set(k, v); },
  };
  assert.equal(loadContrastPreset(storage), 'default');
  assert.equal(saveContrastPreset(storage, 'high-contrast'), true);
  assert.equal(loadContrastPreset(storage), 'high-contrast');

  const throwing = {
    getItem() { throw new Error('SecurityError'); },
    setItem() { throw new Error('QuotaExceededError'); },
  };
  assert.equal(loadContrastPreset(throwing), 'default');
  assert.equal(saveContrastPreset(throwing, 'high-contrast'), false);

  assert.equal(getContrastPresetLabel('default', 'en'), 'Default');
  assert.equal(getContrastPresetLabel('default', 'vi'), 'Mặc định');
  assert.equal(getContrastPresetLabel('high-contrast', 'en'), 'High contrast');
  assert.equal(getContrastPresetLabel('high-contrast', 'vi'), 'Tương phản cao');
});
