import test from 'node:test';
import assert from 'node:assert/strict';
import {
  filterSpectatableEvents,
  formatStartsIn,
  LiveEventsWatchController,
} from '../public/js/ui/liveEventsWatchPanel.js';

test('LiveEventsWatchController defaults OFF and fails closed when unauthenticated', async () => {
  let fetched = false;
  const disabledCtrl = new LiveEventsWatchController({
    realm: 's6',
    isAuthenticated: () => true,
    fetchImpl: async () => { fetched = true; throw new Error('should not fetch'); },
  });
  const s1 = await disabledCtrl.refresh();
  assert.equal(s1.enabled, false);
  assert.equal(fetched, false);

  const authCtrl = new LiveEventsWatchController({
    realm: 's9',
    enabled: true,
    viewerPolicy: { requireAuthenticatedViewer: true },
    isAuthenticated: () => false,
    fetchImpl: async () => { fetched = true; throw new Error('should not fetch'); },
  });
  const s2 = await authCtrl.refresh();
  assert.equal(s2.accessAllowed, false);
  assert.equal(s2.accessReason, 'auth-required');
  assert.equal(fetched, false);
});

test('filterSpectatableEvents enforces Classic 0.97d purity across all realms', () => {
  const sample = [
    { id: 'bc-4', type: 'blood_castle', name: 'Blood Castle 4', level: 4, active: true },
    { id: 'bc-7', type: 'blood_castle', name: 'Blood Castle 7', level: 7, active: true },
    { id: 'ds-3', type: 'devil_square', name: 'Devil Square 3', level: 3, active: false, startsInSeconds: 120 },
    { id: 'ds-5', type: 'devil_square', name: 'Devil Square 5', level: 5, active: false, startsInSeconds: 60 },
    { id: 'cc-1', type: 'chaos_castle', name: 'Chaos Castle 1', level: 1, active: true },
    { id: 'it-1', type: 'illusion_temple', name: 'Illusion Temple', level: 1, active: true },
    { id: 'cs-1', type: 'castle_siege', name: 'Castle Siege', level: 1, active: true },
  ];

  const classic = filterSpectatableEvents('classic', sample);
  assert.deepEqual(classic.map((e) => e.id), ['bc-4', 'ds-3']);

  for (const realm of ['s6', 's9', 'arena']) {
    const rows = filterSpectatableEvents(realm, sample);
    assert.equal(rows.length, 7, `${realm} should keep all 7 events`);
  }
});

test('LiveEventsWatchController handles ETag 304 and reports missing event map stream honestly', async () => {
  let calls = 0;
  const ctrl = new LiveEventsWatchController({
    realm: 's6',
    enabled: true,
    isAuthenticated: () => true,
    fetchImpl: async (_url, init) => {
      calls++;
      if (calls === 1) {
        return {
          ok: true,
          status: 200,
          headers: new Map([['etag', '"v1"']]),
          json: async () => ({
            events: [
              { id: 'bc-1', type: 'blood_castle', name: 'Blood Castle 1', level: 1, active: true },
              { id: 'ds-1', type: 'devil_square', name: 'Devil Square 1', level: 1, active: true, spectatorCharacter: 'ObserverBot' },
            ],
          }),
        };
      }
      assert.equal(init?.headers?.['If-None-Match'], '"v1"');
      return { ok: false, status: 304, headers: new Map(), json: async () => ({}) };
    },
  });

  const s1 = await ctrl.refresh();
  assert.equal(s1.events.length, 2);
  assert.equal(s1.events[0].canWatch, false);
  assert.equal(s1.events[1].canWatch, true);

  const s2 = await ctrl.refresh();
  assert.equal(s2.events.length, 2);

  const missing = ctrl.selectWatch('bc-1');
  assert.equal(missing, null);
  assert.equal(ctrl.getState().streamUnavailable, true);

  const ok = ctrl.selectWatch('ds-1');
  assert.equal(ok?.spectatorCharacter, 'ObserverBot');
  assert.equal(ctrl.getState().watchingId, 'ds-1');
  assert.equal(ctrl.getState().streamUnavailable, false);

  ctrl.stopWatching();
  assert.equal(ctrl.getState().watchingId, null);
});

test('formatStartsIn renders EN and VI labels cleanly', () => {
  assert.equal(formatStartsIn(0, true, false), 'LIVE');
  assert.equal(formatStartsIn(0, true, true), 'TRỰC TIẾP');
  assert.equal(formatStartsIn(95, false, false), '01:35');
  assert.equal(formatStartsIn(3700, false, true), '1h 01m');
});
