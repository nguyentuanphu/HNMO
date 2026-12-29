import assert from 'node:assert/strict';
import test from 'node:test';
import {
  buildChaosMixPreview,
  clampSuccessRate,
} from '../src/ui/chaosMixPreviewHelper.ts';

test('clamps success rate strictly to 0..100', () => {
  assert.equal(clampSuccessRate(-15), 0);
  assert.equal(clampSuccessRate(45.6), 46);
  assert.equal(clampSuccessRate(140), 100);
  assert.equal(clampSuccessRate(Number.NaN), 0);
});

test('computes required/provided/missing materials and blocks when missing', () => {
  const missing = buildChaosMixPreview(
    {
      kind: 'itemUpgrade',
      rawSuccessRate: 60,
      provided: { bless: 1, soul: 0, chaos: 1, zen: 1_000_000 },
    },
    'en',
  );
  assert.equal(missing.canMix, false);
  assert.equal(missing.successRatePercent, 60);
  assert.equal(missing.materials.find((m) => m.key === 'soul')?.missing, 1);
  assert.equal(missing.materials.find((m) => m.key === 'zen')?.missing, 1_000_000);
  assert.ok(missing.warnings.some((w) => w.code === 'missing-materials'));

  const ok = buildChaosMixPreview(
    {
      kind: 'itemUpgrade',
      rawSuccessRate: 75,
      provided: { bless: 1, soul: 1, chaos: 1, zen: 2_000_000 },
    },
    'vi',
  );
  assert.equal(ok.canMix, true);
  assert.equal(ok.warnings.length, 0);
  assert.equal(ok.materials.find((m) => m.key === 'bless')?.label, 'Ngọc Ước Nguyện');
});

test('emits Level-380 single-item warning and <+4 weak refine-stone warning in EN and VI', () => {
  const lv380Bad = buildChaosMixPreview(
    {
      kind: 'level380Option',
      rawSuccessRate: 80,
      provided: { zen: 10_000_000 },
      targetItemCount: 2,
    },
    'en',
  );
  assert.equal(lv380Bad.canMix, false);
  assert.ok(lv380Bad.warnings.some((w) => w.code === 'level380-single-item'));

  const lv380Ok = buildChaosMixPreview(
    {
      kind: 'level380Option',
      rawSuccessRate: 80,
      provided: { zen: 10_000_000 },
      targetItemCount: 1,
    },
    'en',
  );
  assert.equal(lv380Ok.canMix, true);
  assert.equal(lv380Ok.warnings.length, 0);

  const weakStoneVi = buildChaosMixPreview(
    {
      kind: 'refineStone',
      rawSuccessRate: 50,
      provided: {},
      itemLevel: 3,
    },
    'vi',
  );
  assert.equal(weakStoneVi.canMix, true);
  const warn = weakStoneVi.warnings.find((w) => w.code === 'weak-refine-stone-item');
  assert.ok(warn);
  assert.ok(warn.message.includes('dưới +4'));

  const strongStone = buildChaosMixPreview(
    {
      kind: 'refineStone',
      rawSuccessRate: 50,
      provided: {},
      itemLevel: 4,
    },
    'en',
  );
  assert.equal(strongStone.warnings.some((w) => w.code === 'weak-refine-stone-item'), false);
});
