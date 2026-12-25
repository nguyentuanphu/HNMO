import test from 'node:test';
import assert from 'node:assert/strict';
import { seasonFieldVisibility } from '../public/js/calculator.js';

test('calculator hides Master Level and Command on Classic and shows them on Season 6.3, Season 9, and Arena', () => {
  assert.deepEqual(seasonFieldVisibility('classic'), { hideMaster: true, hideLeadership: true });
  for (const season of ['s6', 's9', 'arena']) {
    assert.deepEqual(seasonFieldVisibility(season), { hideMaster: false, hideLeadership: false });
  }
});

test('calculator derives Master Level and Command visibility from server class metadata', () => {
  assert.deepEqual(
    seasonFieldVisibility('classic', [{ isMaster: false, defaults: { leadership: 0 } }]),
    { hideMaster: true, hideLeadership: true },
  );
  assert.deepEqual(
    seasonFieldVisibility('s6', [
      { isMaster: false, defaults: { leadership: 0 } },
      { isMaster: true, defaults: { cmd: 25 } },
    ]),
    { hideMaster: false, hideLeadership: false },
  );
});
