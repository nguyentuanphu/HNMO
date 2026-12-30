import assert from 'node:assert/strict';
import test from 'node:test';
import {
  buildOfficeCompatibilityProfile,
  isLikelyLowSpecIntegratedGpu,
} from '../public/js/ui/lowSpecOfficePreset.js';

test('detects older Intel HD / SwiftShader / low-RAM / 2-core office machines safely', () => {
  assert.equal(
    isLikelyLowSpecIntegratedGpu({ rendererString: 'ANGLE (Intel(R) HD Graphics 5500)' }),
    true,
  );
  assert.equal(isLikelyLowSpecIntegratedGpu({ rendererString: 'Intel HD 4000' }), true);
  assert.equal(isLikelyLowSpecIntegratedGpu({ rendererString: 'Google SwiftShader' }), true);
  assert.equal(isLikelyLowSpecIntegratedGpu({ deviceMemoryGb: 4 }), true);
  assert.equal(isLikelyLowSpecIntegratedGpu({ hardwareConcurrency: 2 }), true);

  assert.equal(
    isLikelyLowSpecIntegratedGpu({
      rendererString: 'NVIDIA GeForce RTX 4070',
      deviceMemoryGb: 16,
      hardwareConcurrency: 12,
    }),
    false,
  );
  assert.equal(isLikelyLowSpecIntegratedGpu(null), false);
});

test('Office PC / Low-Spec preset disables shadows and post-FX, keeps UI 1.0x, and localizes EN/VI', () => {
  const en = buildOfficeCompatibilityProfile('en');
  assert.equal(en.id, 'office-low-spec');
  assert.equal(en.shadowQuality, 'off');
  assert.equal(en.postFxEnabled, false);
  assert.equal(en.bloomEnabled, false);
  assert.equal(en.ssaoEnabled, false);
  assert.equal(en.anisotropy, 1);
  assert.equal(en.uiNativeScaleLocked, 1.0);
  assert.ok(en.particleScale <= 0.5);
  assert.ok(en.label.includes('Office PC'));

  const vi = buildOfficeCompatibilityProfile('vi');
  assert.ok(vi.label.includes('PC Văn Phòng'));
  assert.ok(vi.description.includes('Intel HD'));
});
