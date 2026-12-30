import assert from 'node:assert/strict';
import test from 'node:test';
import {
  ACCENT_COLORS,
  clampItemLevel,
  getHdEffectsOptions,
  resolveItemUpgradeVisualProfile,
} from '../public/js/ui/itemUpgradeVisualProfile.js';

test('clamps out-of-range item levels strictly to 0..15 and maps glow bands', () => {
  assert.equal(clampItemLevel(-5), 0);
  assert.equal(clampItemLevel(Number.NaN), 0);
  assert.equal(clampItemLevel(22), 15);

  assert.equal(resolveItemUpgradeVisualProfile({ level: 6 }).band, 'none');
  assert.equal(resolveItemUpgradeVisualProfile({ level: 7 }).band, 'low');
  assert.equal(resolveItemUpgradeVisualProfile({ level: 10 }).band, 'mid');
  assert.equal(resolveItemUpgradeVisualProfile({ level: 15 }).band, 'high');
  assert.equal(resolveItemUpgradeVisualProfile({ level: 99 }).clampedLevel, 15);
});

test('maps rarity accents (Excellent, Ancient, 380, Socket) and respects Off / Standard / Enhanced quality', () => {
  const exc = resolveItemUpgradeVisualProfile({ level: 13, isExcellent: true, quality: 'standard' });
  assert.equal(exc.accent, 'excellent');
  assert.equal(exc.accentHex, ACCENT_COLORS.excellent);
  assert.equal(exc.enableBloom, false);

  const anc = resolveItemUpgradeVisualProfile({ level: 15, isAncient: true, quality: 'enhanced' });
  assert.equal(anc.accent, 'ancient');
  assert.equal(anc.accentHex, ACCENT_COLORS.ancient);
  assert.equal(anc.enableBloom, true);
  assert.equal(anc.glowIntensity, 1);
  assert.ok(anc.particleCount > exc.particleCount);

  const off = resolveItemUpgradeVisualProfile({ level: 15, isLevel380: true, quality: 'off' });
  assert.equal(off.accent, 'level380');
  assert.equal(off.glowIntensity, 0);
  assert.equal(off.particleCount, 0);
  assert.equal(off.enableBloom, false);

  const sock = resolveItemUpgradeVisualProfile({ level: 9, hasSockets: true });
  assert.equal(sock.accent, 'socket');
  assert.equal(sock.accentHex, ACCENT_COLORS.socket);
});

test('provides localized EN and VI HD Effects quality labels', () => {
  const en = getHdEffectsOptions('en');
  assert.deepEqual(en.map((o) => o.label), ['Off', 'Standard', 'Enhanced (HD)']);

  const vi = getHdEffectsOptions('vi');
  assert.deepEqual(vi.map((o) => o.label), ['Tắt', 'Tiêu chuẩn', 'Nâng cao (HD)']);
});
