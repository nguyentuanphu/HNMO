import test from 'node:test';
import assert from 'node:assert/strict';
import { EventMatches } from '../public/js/game/events.js';

function createHarness({ safeZone = true, map = 0, level = 200, classIndex = 0, master = false } = {}) {
  const sent = [];
  const oks = [];
  const asked = [];
  const connection = {
    onPacket() {},
    send(dir, name, values) {
      sent.push({ dir, name, values });
    },
  };
  const actions = {
    mapNumber: () => map,
    flags: () => null,
    heroName: 'Tester',
    hero: () => ({ level, classIndex, master }),
    safeZone: () => safeZone,
    ok: (text) => oks.push(text),
    confirm: async (lines) => { asked.push(lines); return false; },
    message: () => {},
    openEntry: () => {},
    closeWindows: () => {},
    showResult: () => {},
    play: () => {},
    stop: () => {},
  };
  const events = new EventMatches(connection, actions);
  return { events, sent, oks, asked };
}

test('useTicket handles free tickets 13:46 (Devil Square), 13:47 (Blood Castle), and 13:121 (Chaos Castle)', () => {
  // Level 200 Dark Knight (classIndex 0): DS band 2 (181-230), BC band 3 (181-230)
  const { events, sent } = createHarness({ level: 200, classIndex: 0 });

  assert.equal(events.useTicket(12, { group: 13, number: 46, level: 0 }), true);
  assert.deepEqual(sent.at(-1), {
    dir: 'ClientToServer',
    name: 'MiniGameOpeningStateRequest',
    values: { EventType: 1, EventLevel: 2 },
  });

  assert.equal(events.useTicket(13, { group: 13, number: 47, level: 0 }), true);
  assert.deepEqual(sent.at(-1), {
    dir: 'ClientToServer',
    name: 'MiniGameOpeningStateRequest',
    values: { EventType: 2, EventLevel: 3 },
  });

  assert.equal(events.useTicket(14, { group: 13, number: 121, level: 2 }), true);
  assert.deepEqual(sent.at(-1), {
    dir: 'ClientToServer',
    name: 'MiniGameOpeningStateRequest',
    values: { EventType: 4, EventLevel: 2 },
  });
});

test('useTicket rejects 13:121 outside safe zone with message box', () => {
  const { events, sent, oks } = createHarness({ safeZone: false });
  assert.equal(events.useTicket(14, { group: 13, number: 121, level: 1 }), true);
  assert.equal(sent.length, 0);
  assert.equal(oks.length, 1);
});

test('useTicket sends Master band (DS 6, BC 7) for Master level 400 character', () => {
  const { events, sent } = createHarness({ level: 400, classIndex: 0, master: true });

  assert.equal(events.useTicket(12, { group: 13, number: 46, level: 0 }), true);
  assert.deepEqual(sent.at(-1), {
    dir: 'ClientToServer',
    name: 'MiniGameOpeningStateRequest',
    values: { EventType: 1, EventLevel: 6 },
  });

  assert.equal(events.useTicket(13, { group: 13, number: 47, level: 0 }), true);
  assert.deepEqual(sent.at(-1), {
    dir: 'ClientToServer',
    name: 'MiniGameOpeningStateRequest',
    values: { EventType: 2, EventLevel: 7 },
  });
});

test('the Chaos Castle ticket tells the whole wait cleanly instead of "when %d"', () => {
  const { events, asked } = createHarness();
  events.openingState(4, 0, 0, 197);
  events.openingState(4, 1, 0, 4); // the wait has two bytes
  assert.deepEqual(asked, [['Chaos Castle will open in 3h 17m.'], ['Chaos Castle will open in 4h 20m.']]);
});
