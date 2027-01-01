import assert from 'node:assert/strict';
import test from 'node:test';
import {
  INSPECT_SLOT_COUNT,
  buildEquipmentInspectModal,
  isInspectFeatureVisible,
  parseInspectCommand,
} from '../public/js/ui/equipmentInspectModal.js';
import {
  MAX_EVENT_REMINDERS,
  buildEventsTableView,
  createEventReminder,
  evaluateDueReminders,
  parseEventReminders,
  serializeEventReminders,
} from '../public/js/ui/eventsTimetableModal.js';

const SAMPLE_INSPECT_OK = {
  schemaVersion: 1,
  status: 'ok',
  message: null,
  character: {
    characterName: 'KnightDemo',
    classCode: 'BK',
    className: { en: 'Blade Knight', vi: 'Chiến Binh' },
    level: 380,
    resetCount: 12,
    masterResetCount: 2,
    guildName: 'Valiant',
  },
  slots: [
    {
      slotIndex: 0,
      slotKey: 'weapon_left',
      itemGroup: 0,
      itemNumber: 19,
      itemName: { en: 'Sword of Destruction', vi: 'Kiếm Hủy Diệt' },
      upgradeLevel: 13,
      hasSkill: true,
      hasLuck: true,
      additionalOptionLevel: 4,
      excellentOptions: ['exc_rate_10pct'],
      ancientSetName: null,
      harmonyOption: 'harm_min_dmg',
      has380Option: true,
      socketOptions: ['fire_lv1'],
    },
  ],
};

test('IE-T01..IE-T04: enforces default OFF, hidden_by_player zero leak, 12 slots, and Classic 0.97d purity', () => {
  assert.equal(isInspectFeatureVisible(false), false);
  assert.equal(buildEquipmentInspectModal(false, SAMPLE_INSPECT_OK, 'en').visible, false);
  assert.equal(parseInspectCommand('/inspect KnightDemo'), 'KnightDemo');
  assert.equal(parseInspectCommand('/inspect <script>'), null);

  const hidden = buildEquipmentInspectModal(
    true,
    { schemaVersion: 1, status: 'hidden_by_player', message: null, character: null, slots: [] },
    'vi',
  );
  assert.equal(hidden.visible, true);
  assert.equal(hidden.characterHeader, null);
  assert.equal(hidden.slots.length, 0);

  const s6 = buildEquipmentInspectModal(true, SAMPLE_INSPECT_OK, 'en', 's6.3');
  assert.equal(s6.slots.length, INSPECT_SLOT_COUNT);
  assert.equal(s6.slots[0].item.harmonyOption, 'harm_min_dmg');
  assert.equal(s6.slots[0].item.has380Option, true);
  assert.equal(s6.characterHeader.masterResetCount, 2);

  const classic = buildEquipmentInspectModal(true, SAMPLE_INSPECT_OK, 'vi', 'classic');
  assert.equal(classic.slots.length, INSPECT_SLOT_COUNT);
  assert.equal(classic.slots[0].item.harmonyOption, null);
  assert.equal(classic.slots[0].item.has380Option, false);
  assert.deepEqual(classic.slots[0].item.socketOptions, []);
  assert.equal(classic.characterHeader.masterResetCount, 0);
});

test('EV-T01..EV-T03: enforces default OFF, clock-skew countdown, Classic filter, cap 50, and exactly-once reminders', () => {
  const events = [
    { eventId: 'bc', nameEn: 'Blood Castle', nameVi: 'Huyết Lâu', nextStartUtc: '2026-12-30T11:30:00Z', classicEnabled: true },
    { eventId: 'cc', nameEn: 'Chaos Castle', nameVi: 'Hỗn Nguyên Lâu', nextStartUtc: '2026-12-30T12:00:00Z', classicEnabled: false },
  ];

  const offView = buildEventsTableView({
    switchEnabled: false,
    events,
    serverNowUtc: '2026-12-30T11:20:00Z',
    clientNowMs: Date.parse('2026-12-30T14:20:00Z'), // +3h skewed
    seasonCode: 's6.3',
    locale: 'en',
  });
  assert.equal(offView.visible, false);
  assert.equal(offView.buttonRendered, false);

  const classicSkewed = buildEventsTableView({
    switchEnabled: true,
    events,
    serverNowUtc: '2026-12-30T11:20:00Z',
    clientNowMs: Date.parse('2026-12-30T14:20:00Z'), // +3h skewed client clock
    seasonCode: 'classic',
    locale: 'vi',
  });
  assert.equal(classicSkewed.rows.length, 1);
  assert.equal(classicSkewed.rows[0].eventId, 'bc');
  assert.equal(classicSkewed.rows[0].countdownText, '10:00');

  const rem = createEventReminder(events[0], 10);
  assert.ok(rem);
  const firstFire = evaluateDueReminders([rem], Date.parse('2026-12-30T11:20:05Z'), {
    audioMuted: true,
    notificationGranted: false,
    locale: 'vi',
  });
  assert.equal(firstFire.alerts.length, 1);
  assert.equal(firstFire.alerts[0].playChime, false);
  assert.equal(firstFire.alerts[0].showBrowserNotification, false);

  // Already fired -> must NOT fire a second time.
  const secondFire = evaluateDueReminders(firstFire.updated, Date.parse('2026-12-30T11:21:00Z'), {
    audioMuted: false,
    notificationGranted: true,
    locale: 'vi',
  });
  assert.equal(secondFire.alerts.length, 0);

  // Persistence cap (<= 50) and expired pruning.
  const many = Array.from({ length: 60 }, (_, i) => ({ ...rem, id: `r_${i}` }));
  const roundTrip = parseEventReminders(serializeEventReminders(many), Date.parse('2026-12-30T11:00:00Z'));
  assert.equal(roundTrip.length, MAX_EVENT_REMINDERS);
  const pruned = parseEventReminders(serializeEventReminders([rem]), Date.parse('2026-12-30T12:00:00Z'));
  assert.equal(pruned.length, 0);
});

test('R21: seasonNineClient F5 59 parses inspectEquipment and eventsTableReminders fail-closed', async () => {
  const { readFileSync } = await import('node:fs');
  const src = readFileSync(new URL('../src/game/seasonNineClient.ts', import.meta.url), 'utf8');
  assert.match(src, /eventsTableReminders:\s*false/);
  assert.match(src, /inspectEquipment:\s*false/);
  assert.match(src, /typeof value\.eventsTableReminders === 'boolean'/);
  assert.match(src, /typeof value\.inspectEquipment === 'boolean'/);
});

test('R21 AQ2 F2/F4: desktop maps all 4 realms and wires privacy toggle', async () => {
  const { readFileSync } = await import('node:fs');
  const quickSrc = readFileSync(
    new URL('../../src/source/UI/HUD/QuickCommandWindow.cpp', import.meta.url),
    'utf8',
  );
  assert.match(quickSrc, /RealmKey::SeasonNine/);
  assert.match(quickSrc, /RealmKey::Arena/);
  assert.match(quickSrc, /season = "s9"/);
  assert.match(quickSrc, /season = "arena"/);

  const nameSrc = readFileSync(
    new URL('../../src/source/UI/Character/NameWindow.cpp', import.meta.url),
    'utf8',
  );
  assert.match(nameSrc, /RequestSetPrivacy/);
  assert.match(nameSrc, /CHnmoInspectWindow::Instance\(\)\.Sync\(\)/);

  // The label and the button stand in the framed window since it replaced the text lines.
  const inspectSrc = readFileSync(
    new URL('../../src/source/UI/Hnmo/HnmoInspectWindow.cpp', import.meta.url),
    'utf8',
  );
  assert.match(inspectSrc, /vm\.hideToggleLabel/);
  assert.match(inspectSrc, /RequestSetPrivacy/);
  assert.match(inspectSrc, /return "s9"/);
  assert.match(inspectSrc, /return "arena"/);
});

test('EV-T04: reminders are season-scoped, reconcile moved/cancelled/off events, preserve ahead-clock on reload, and report true minutes left', async () => {
  const { reconcileRemindersWithTimetable } = await import('../public/js/ui/eventsTimetableModal.js');
  const startUtc = '2026-12-30T12:00:00.000Z';
  const movedUtc = '2026-12-30T12:30:00.000Z';
  const s6Rem = createEventReminder({
    eventId: 'bc',
    nameEn: 'Blood Castle',
    nameVi: 'Huyết Lâu',
    nextStartUtc: startUtc,
    classicEnabled: true,
  }, 10, 's6');
  assert.ok(s6Rem.id.startsWith('s6:'));

  const loadedWithoutClock = parseEventReminders(serializeEventReminders([s6Rem]));
  assert.equal(loadedWithoutClock.length, 1);

  const classicEval = evaluateDueReminders([s6Rem], Date.parse('2026-12-30T11:54:00.000Z'), {
    audioMuted: false,
    notificationGranted: false,
    locale: 'en',
    seasonCode: 'classic',
  });
  assert.equal(classicEval.alerts.length, 0);

  const s6Eval = evaluateDueReminders([s6Rem], Date.parse('2026-12-30T11:54:00.000Z'), {
    audioMuted: false,
    notificationGranted: false,
    locale: 'en',
    seasonCode: 's6',
  });
  assert.equal(s6Eval.alerts.length, 1);
  assert.match(s6Eval.alerts[0].message, /6 minutes/);

  const moved = reconcileRemindersWithTimetable([s6Rem], {
    seasonCode: 's6',
    off: false,
    entries: [{ eventId: 'bc', active: false, nextStartUtc: movedUtc }],
    effectiveNowMs: Date.parse('2026-12-30T11:54:00.000Z'),
  });
  assert.equal(moved.length, 1);
  assert.equal(moved[0].eventStartUtc, movedUtc);

  const cancelled = reconcileRemindersWithTimetable([s6Rem], {
    seasonCode: 's6',
    off: false,
    entries: [],
    effectiveNowMs: Date.parse('2026-12-30T11:54:00.000Z'),
  });
  assert.equal(cancelled.length, 0);

  const turnedOff = reconcileRemindersWithTimetable([s6Rem], {
    seasonCode: 's6',
    off: true,
    entries: [{ eventId: 'bc', active: false, nextStartUtc: startUtc }],
    effectiveNowMs: Date.parse('2026-12-30T11:54:00.000Z'),
  });
  assert.equal(turnedOff.length, 0);
});
