import assert from 'node:assert/strict';
import test from 'node:test';
import {
  EventCountdownQueue,
  formatEventAlertMessage,
} from '../src/ui/eventCountdownQueue.ts';

test('formats EN and VI alert messages cleanly for all events', () => {
  assert.equal(
    formatEventAlertMessage('bloodCastle', '5m', 'en'),
    'Blood Castle opens in 5m',
  );
  assert.equal(
    formatEventAlertMessage('bloodCastle', '5m', 'vi'),
    'Blood Castle mở sau 5 phút',
  );
  assert.equal(
    formatEventAlertMessage('goldenDragon', '1m', 'vi'),
    'Xâm lăng Rồng Vàng mở sau 1 phút',
  );
  assert.equal(
    formatEventAlertMessage('redDragon', 'open', 'en'),
    'Red Dragon Invasion is open now!',
  );
});

test('sorts upcoming alerts and deduplicates per (eventId, cycleKey, threshold)', () => {
  const queue = new EventCountdownQueue();
  const base = Date.UTC(2026, 0, 1, 12, 0, 0);

  const schedules = [
    { eventId: 'bloodCastle', cycleKey: 'c1', startsAtMs: base + 5 * 60_000 },
    { eventId: 'devilSquare', cycleKey: 'c1', startsAtMs: base + 60_000 },
    { eventId: 'chaosCastle', cycleKey: 'c1', startsAtMs: base },
  ];

  const first = queue.poll(schedules, base, 'en');
  assert.deepEqual(
    first.map((a) => `${a.eventId}:${a.threshold}`),
    ['chaosCastle:open', 'devilSquare:1m', 'bloodCastle:5m'],
  );

  // Repeating poll at same timestamp emits zero duplicate alerts.
  const second = queue.poll(schedules, base, 'en');
  assert.equal(second.length, 0);

  // New cycleKey emits fresh alerts.
  const nextCycle = queue.poll(
    [{ eventId: 'bloodCastle', cycleKey: 'c2', startsAtMs: base + 5 * 60_000 }],
    base,
    'vi',
  );
  assert.equal(nextCycle.length, 1);
  assert.equal(nextCycle[0].message, 'Blood Castle mở sau 5 phút');
});

test('safely ignores unknown event IDs, expired negative deltas, and NaN timestamps', () => {
  const queue = new EventCountdownQueue();
  const now = 1_000_000;

  assert.equal(queue.poll([{ eventId: 'bloodCastle', cycleKey: 'c1', startsAtMs: now }], Number.NaN).length, 0);

  const alerts = queue.poll(
    [
      { eventId: 'unknownEvent', cycleKey: 'c1', startsAtMs: now },
      { eventId: 'kalima', cycleKey: 'c1', startsAtMs: now - 10 * 60_000, openWindowMs: 5 * 60_000 },
      { eventId: 'crywolf', cycleKey: 'c1', startsAtMs: now - 1_000, openWindowMs: 5 * 60_000 },
    ],
    now,
    'en',
  );

  assert.equal(alerts.length, 1);
  assert.equal(alerts[0].eventId, 'crywolf');
  assert.equal(alerts[0].threshold, 'open');
  assert.equal(alerts[0].remainingMs, 0);
});
