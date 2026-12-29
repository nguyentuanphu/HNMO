import assert from 'node:assert/strict';
import test from 'node:test';
import {
  computeServerNowMs,
  formatCountdownDuration,
  getUpcomingEvents,
} from '../src/ui/eventCountdownHelper.ts';

test('applies server clock offset and formats countdown durations', () => {
  assert.equal(computeServerNowMs(1_000, 5_000), 6_000);
  assert.equal(computeServerNowMs(10_000, -2_500), 7_500);
  assert.equal(formatCountdownDuration(0), '00:00');
  assert.equal(formatCountdownDuration(65_000), '01:05');
  assert.equal(formatCountdownDuration(3_661_000), '01:01:01');
});

test('filters events by season and hides S6.3/S9 events on Classic', () => {
  const t0 = Date.UTC(2026, 0, 1, 0, 0, 0);

  const classicIds = getUpcomingEvents(t0, 0, 'classic', 'en').map((e) => e.id);
  assert.deepEqual(classicIds.sort(), ['bloodCastle', 'chaosCastle', 'devilSquare']);

  const s63Ids = getUpcomingEvents(t0, 0, 's6.3', 'en').map((e) => e.id);
  assert.equal(s63Ids.includes('illusionTemple'), true);
  assert.equal(s63Ids.includes('worldBoss'), true);
  assert.equal(s63Ids.includes('darkElf412'), false);

  const s9Ids = getUpcomingEvents(t0, 0, 's9', 'en').map((e) => e.id);
  assert.equal(s9Ids.includes('darkElf412'), true);
  assert.equal(s9Ids.length, 6);
});

test('shows localized Open now / Đang mở badges and Dark Elf 412 3h cadence using server offset', () => {
  // At 00:02:00 UTC server time, Blood Castle and Dark Elf 412 are inside their open window.
  const clientNow = Date.UTC(2026, 0, 1, 0, 0, 0);
  const serverOffset = 2 * 60 * 1000;

  const en = getUpcomingEvents(clientNow, serverOffset, 's9', 'en');
  const bcEn = en.find((e) => e.id === 'bloodCastle');
  const deEn = en.find((e) => e.id === 'darkElf412');
  assert.equal(bcEn?.isOpen, true);
  assert.equal(bcEn?.badgeText, 'Open now');
  assert.equal(deEn?.isOpen, true);

  const vi = getUpcomingEvents(clientNow, serverOffset, 's9', 'vi');
  const bcVi = vi.find((e) => e.id === 'bloodCastle');
  assert.equal(bcVi?.badgeText, 'Đang mở');

  // At 01:00:00 UTC server time, Dark Elf 412 (3h cadence from 00:00) has 02:00:00 remaining.
  const deLater = getUpcomingEvents(Date.UTC(2026, 0, 1, 1, 0, 0), 0, 's9', 'en').find(
    (e) => e.id === 'darkElf412',
  );
  assert.equal(deLater?.isOpen, false);
  assert.equal(deLater?.badgeText, '02:00:00');
});
