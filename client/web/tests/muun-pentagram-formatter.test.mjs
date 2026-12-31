import assert from 'node:assert/strict';
import test from 'node:test';
import {
  formatElementBadge,
  formatMuunBag,
  formatPentagram,
} from '../src/ui/muunPentagramFormatter.ts';

test('handles enabled: false, null, undefined, and missing bag/errtels without throwing', () => {
  const disabledMuun = formatMuunBag({ enabled: false }, 'en');
  assert.equal(disabledMuun.enabled, false);
  assert.equal(disabledMuun.count, 0);
  assert.equal(disabledMuun.entries.length, 0);

  const nullMuun = formatMuunBag(null, 'vi');
  assert.equal(nullMuun.enabled, false);
  assert.ok(nullMuun.statusText.includes('tắt'));

  const missingBag = formatMuunBag({ enabled: true }, 'en');
  assert.equal(missingBag.enabled, true);
  assert.equal(missingBag.count, 0);
  assert.equal(missingBag.statusText, 'Muun bag is empty');

  const disabledPentagram = formatPentagram({ enabled: false }, 'en');
  assert.equal(disabledPentagram.enabled, false);
  assert.equal(disabledPentagram.errtelCount, 0);

  const missingErrtels = formatPentagram({ enabled: true, name: 'Kundun Seal', element: 'water' }, 'en');
  assert.equal(missingErrtels.enabled, true);
  assert.equal(missingErrtels.errtelCount, 0);
  assert.equal(missingErrtels.elementBadge, 'Water');
});

test('formats Muun energy/evo progress and skips null entries cleanly in EN and VI', () => {
  const payload = {
    enabled: true,
    bag: [
      { id: 'm1', name: 'Tibeton', energy: 75, maxEnergy: 100, evo: 2, maxEvo: 5 },
      null,
      { id: 'm2', name: 'Desmodus', energy: 250, maxEnergy: 100, evo: 5, maxEvo: 5 },
    ],
  };

  const en = formatMuunBag(payload, 'en');
  assert.equal(en.count, 2);
  assert.equal(en.entries[0].energyPercent, 75);
  assert.equal(en.entries[0].energyText, 'Energy: 75%');
  assert.equal(en.entries[0].evoText, 'Evo: 2/5');
  assert.equal(en.entries[1].energyPercent, 100);

  const vi = formatMuunBag(payload, 'vi');
  assert.equal(vi.entries[0].energyText, 'Năng lượng: 75%');
  assert.equal(vi.entries[0].evoText, 'Tiến hóa: 2/5');
});

test('formats all 5 S9 elemental affinity badges and Errtel lists in EN and VI', () => {
  assert.equal(formatElementBadge('fire', 'en'), 'Fire');
  assert.equal(formatElementBadge('water', 'vi'), 'Nước');
  assert.equal(formatElementBadge('earth', 'vi'), 'Đất');
  assert.equal(formatElementBadge('wind', 'vi'), 'Gió');
  assert.equal(formatElementBadge('darkness', 'vi'), 'Bóng Tối');
  assert.equal(formatElementBadge('unknown', 'en'), 'None');

  const pent = formatPentagram(
    {
      enabled: true,
      name: 'Lyra\'s Seal',
      element: 'darkness',
      errtels: [{ slot: 1, rank: 7, name: 'Anger', element: 'darkness' }, undefined],
    },
    'vi',
  );
  assert.equal(pent.errtelCount, 1);
  assert.equal(pent.errtels[0].rank, 5);
  assert.equal(pent.elementBadge, 'Bóng Tối');
  assert.ok(pent.statusText.includes('Bóng Tối'));
});
