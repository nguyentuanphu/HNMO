import assert from 'node:assert/strict';
import test from 'node:test';
import {
  DEFAULT_AUTO_PLAY_POLICY,
  clampPlayerVipTier,
  evaluateAllAutoPlayFeatures,
  evaluateAutoPlayFeature,
  mapHostAutoPlayPolicy,
} from '../src/ui/autoPlayPolicyMapper.ts';

test('applies server-authoritative defaults and safely ignores unknown future flags', () => {
  const mapped = mapHostAutoPlayPolicy({
    autoHunt: 'free',
    autoRepair: 'DISABLED',
    futureFeatureXYZ: 'VIP',
    autoLoot: 'bogus-value',
  });

  assert.equal(mapped.autoHunt, 'Free');
  assert.equal(mapped.autoRepair, 'Disabled');
  assert.equal(mapped.autoLoot, DEFAULT_AUTO_PLAY_POLICY.autoLoot);
  assert.equal('futureFeatureXYZ' in mapped, false);

  const nullMapped = mapHostAutoPlayPolicy(null);
  assert.deepEqual(nullMapped, DEFAULT_AUTO_PLAY_POLICY);
});

test('clamps VIP tier and evaluates Free, VIP, HigherVIP, and Disabled gates in EN and VI', () => {
  assert.equal(clampPlayerVipTier(-2), 0);
  assert.equal(clampPlayerVipTier(Number.NaN), 0);
  assert.equal(clampPlayerVipTier(1), 1);
  assert.equal(clampPlayerVipTier(9), 2);

  const policy = mapHostAutoPlayPolicy({
    autoHunt: 'Free',
    autoRepair: 'VIP',
    offAttack: 'HigherVIP',
    autoParty: 'Disabled',
  });

  const vipEn = evaluateAutoPlayFeature('autoRepair', policy, 0, 'en');
  assert.equal(vipEn.allowed, false);
  assert.equal(vipEn.lockedReason, 'requires-vip');
  assert.equal(vipEn.tooltip, 'Auto-Repair requires VIP.');

  const higherVipVi = evaluateAutoPlayFeature('offAttack', policy, 1, 'vi');
  assert.equal(higherVipVi.allowed, false);
  assert.equal(higherVipVi.lockedReason, 'requires-higher-vip');
  assert.ok(higherVipVi.tooltip.includes('VIP cao cấp'));

  const disabledVi = evaluateAutoPlayFeature('autoParty', policy, 2, 'vi');
  assert.equal(disabledVi.allowed, false);
  assert.equal(disabledVi.lockedReason, 'disabled-by-host');
  assert.ok(disabledVi.tooltip.includes('máy chủ tắt'));

  const allowedHigher = evaluateAutoPlayFeature('offAttack', policy, 2, 'en');
  assert.equal(allowedHigher.allowed, true);
});

test('evaluateAllAutoPlayFeatures returns all known features deterministically', () => {
  const results = evaluateAllAutoPlayFeatures(undefined, 0, 'en');
  assert.equal(results.length, 8);
  assert.equal(results.filter((r) => r.allowed).length, 4);
  assert.equal(results.filter((r) => !r.allowed).length, 4);
});
