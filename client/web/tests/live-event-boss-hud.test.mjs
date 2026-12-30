import assert from 'node:assert/strict';
import test from 'node:test';
import { buildLiveEventBossHud } from '../public/js/ui/liveEventBossHud.js';
import { evaluateCrossHostVenueGate } from '../public/js/ui/wave2SchemaContracts.js';

const SAMPLE_EVENTS = [
  { id: 'worldBoss', remainingMs: 2 * 3600_000 + 15 * 60_000, bossName: 'Kundun' },
  { id: 'bloodCastle', remainingMs: 5 * 60_000 },
  { id: 'devilSquare', remainingMs: 0, isOpen: true },
  { id: 'chaosCastle', remainingMs: 45 * 60_000 },
];

test('sorts open events first and collapses cleanly on 390x844 mobile viewport', () => {
  const mobile = buildLiveEventBossHud({
    events: SAMPLE_EVENTS,
    viewportWidth: 390,
    locale: 'vi',
  });
  assert.equal(mobile.isMobileLayout, true);
  assert.equal(mobile.expanded, false);
  assert.equal(mobile.title, 'Sự kiện & Boss');
  assert.equal(mobile.toggleLabel, 'Xem tất cả');
  assert.equal(mobile.visibleRows.length, 1);
  assert.equal(mobile.hiddenRowCount, 3);
  assert.equal(mobile.visibleRows[0].id, 'devilSquare');
  assert.equal(mobile.visibleRows[0].timerText, 'Đang mở');

  const desktop = buildLiveEventBossHud({
    events: SAMPLE_EVENTS,
    viewportWidth: 1280,
    locale: 'en',
  });
  assert.equal(desktop.isMobileLayout, false);
  assert.equal(desktop.expanded, true);
  assert.equal(desktop.visibleRows.length, 4);
  assert.equal(desktop.hiddenRowCount, 0);
  assert.equal(desktop.visibleRows[0].timerText, 'Open');
  assert.equal(desktop.visibleRows[1].timerText, '05:00');
  assert.equal(desktop.visibleRows[3].label, 'World Boss: Kundun');
  assert.equal(desktop.visibleRows[3].timerText, '2h 15m');
});

test('strictly hides Cross-Host Event badge unless both Hub and Host enable Cross-Host Arena', () => {
  const gateOff = evaluateCrossHostVenueGate({
    hubMasterGateState: 'on',
    enabled: false,
    hostOptInEnabled: true,
  });
  const hudOff = buildLiveEventBossHud({
    events: SAMPLE_EVENTS,
    viewportWidth: 1280,
    crossHostGate: gateOff,
    locale: 'en',
  });
  assert.equal(hudOff.crossHostBadgeVisible, false);
  assert.equal(hudOff.crossHostBadgeLabel, undefined);

  const gateOn = evaluateCrossHostVenueGate({
    hubMasterGateState: 'pilot',
    enabled: true,
    hostOptInEnabled: true,
  });
  const hudOn = buildLiveEventBossHud({
    events: SAMPLE_EVENTS,
    viewportWidth: 1280,
    crossHostGate: gateOn,
    locale: 'vi',
  });
  assert.equal(hudOn.crossHostBadgeVisible, true);
  assert.equal(hudOn.crossHostBadgeLabel, 'Sự kiện Giao Lưu Liên Máy Chủ');
});
