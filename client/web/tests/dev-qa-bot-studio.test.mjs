import assert from 'node:assert/strict';
import test from 'node:test';
import {
  DEV_QA_LEASE_DOMAIN,
  DEV_QA_SWITCH,
  createDevQaPanelController,
  evaluateDevQaLeaseGate,
  buildReportUploadRequest,
} from '../public/js/devqa/devQaPanel.js';
import {
  DEV_QA_STATUS_PATH,
  DEV_QA_LEASE_PATH,
  DEV_QA_STOP_ALL_PATH,
  fetchDevQaStatus,
  fetchDevQaLeaseEnvelope,
  postDevQaStopAll,
} from '../public/js/devqa/devQaPanelView.js';
import {
  DEV_QA_SCENARIOS,
  MAX_REDACTED_PACKETS,
  MAX_SCREENSHOT_BYTES,
  buildDevQaReport,
  redactPackets,
  validateCanvasScreenshot,
} from '../public/js/devqa/devQaScenarios.js';

const NOW = Date.parse('2026-12-30T10:20:00Z');
const VALID_LEASE = {
  leaseId: 'dqb_test0001',
  domain: DEV_QA_LEASE_DOMAIN,
  featureSwitch: DEV_QA_SWITCH,
  issuedAtUtc: '2026-12-30T10:00:00Z',
  expiresAtUtc: '2026-12-31T10:00:00Z',
  revoked: false,
  maxVisibleBots: 5,
  maxSwarmBots: 50,
  allowIsolatedTestSpeedMultiplier: false,
  isIsolatedTestMode: false,
  signatureVerified: true,
};

test('DQB-T01: panel is invisible and F9 is inert without a valid lease or when master switch is off', () => {
  const noLease = createDevQaPanelController({ masterSwitchEnabled: true, lease: null, nowMs: NOW }, 'en');
  assert.equal(noLease.getState().buttonRendered, false);
  assert.equal(noLease.getState().hotkeyActive, false);
  assert.equal(noLease.handleF9Hotkey(), false);
  assert.equal(noLease.play(1, 0), false);

  const switchOff = createDevQaPanelController({ masterSwitchEnabled: false, lease: VALID_LEASE, nowMs: NOW }, 'vi');
  assert.equal(switchOff.getGate().allowed, false);
  assert.equal(switchOff.handleF9Hotkey(), false);
});

test('DQB-T02 & DQB-T03: enforces domain, expiry, clock rollback, and instant revoke teardown', () => {
  assert.equal(
    evaluateDevQaLeaseGate({ masterSwitchEnabled: true, lease: { ...VALID_LEASE, domain: 'OTHER' }, nowMs: NOW }).reason,
    'invalid-lease-domain',
  );
  assert.equal(
    evaluateDevQaLeaseGate({
      masterSwitchEnabled: true,
      lease: { ...VALID_LEASE, expiresAtUtc: '2026-12-30T10:15:00Z' },
      nowMs: NOW,
    }).reason,
    'lease-expired',
  );
  assert.equal(
    evaluateDevQaLeaseGate({
      masterSwitchEnabled: true,
      lease: VALID_LEASE,
      nowMs: NOW,
      clockHighWaterMs: NOW + 10 * 60 * 1000,
    }).reason,
    'clock-rollback-detected',
  );

  const ctrl = createDevQaPanelController({ masterSwitchEnabled: true, lease: VALID_LEASE, nowMs: NOW }, 'vi');
  assert.equal(ctrl.handleF9Hotkey(), true);
  assert.equal(ctrl.play(5, 50), true);
  assert.equal(ctrl.getState().activeVisibleBots, 5);
  assert.equal(ctrl.getState().activeSwarmBots, 50);

  ctrl.revokeNow();
  assert.equal(ctrl.getState().visible, false);
  assert.equal(ctrl.getState().buttonRendered, false);
  assert.equal(ctrl.getState().activeVisibleBots, 0);
  assert.equal(ctrl.getState().activeSwarmBots, 0);
  assert.equal(ctrl.getState().runState, 'stopped');
});

test('DQB-T04 & DQB-T05: supports Play/Pause/Step/Stop, 1x/2x/4x pacing, prod speed lock, and all 6 scenarios', () => {
  assert.equal(DEV_QA_SCENARIOS.length, 6);
  const ids = DEV_QA_SCENARIOS.map((s) => s.id);
  assert.deepEqual(ids, [
    'new-player-flow',
    'all-maps-npc-sweep',
    'cash-shop-197-sweep',
    'combat-immortal-hp0-detector',
    'en-vi-mobile-390x844-ui-sweep',
    'multi-bot-stress',
  ]);

  const prodCtrl = createDevQaPanelController({
    masterSwitchEnabled: true,
    lease: { ...VALID_LEASE, allowIsolatedTestSpeedMultiplier: true, isIsolatedTestMode: false },
    nowMs: NOW,
  });
  assert.equal(prodCtrl.setTestServerSpeedMultiplier(4), false);
  assert.equal(prodCtrl.getState().testServerSpeedMultiplier, 1);

  prodCtrl.setPacing(4);
  assert.equal(prodCtrl.getState().pacing, 4);
  assert.equal(prodCtrl.play(99, 999), true);
  // Clamped to lease caps (5 visible, 50 swarm).
  assert.equal(prodCtrl.getState().activeVisibleBots, 5);
  assert.equal(prodCtrl.getState().activeSwarmBots, 50);
  prodCtrl.pause();
  assert.equal(prodCtrl.getState().runState, 'paused');
  assert.equal(prodCtrl.step(), true);
  assert.equal(prodCtrl.getState().stepCount, 1);
  prodCtrl.stop();
  assert.equal(prodCtrl.getState().runState, 'stopped');
});

test('DQB-T06: redacts sensitive packets (<= 10), validates canvas screenshots (<= 2 MB), and scrubs PII', () => {
  const many = Array.from({ length: 15 }, (_, i) => ({
    opcode: i === 12 ? '0xF1:0x01' : '0x11',
    direction: 'C2S',
    byteLength: 16,
    offsetMs: i * 100,
    hexPreview: 'deadbeef',
  }));
  const tail = redactPackets(many);
  assert.equal(tail.length, MAX_REDACTED_PACKETS);
  assert.equal(tail[7].hexPreview, '<redacted>');

  assert.equal(validateCanvasScreenshot('image/webp', MAX_SCREENSHOT_BYTES, 'canvas').ok, true);
  assert.equal(validateCanvasScreenshot('image/webp', MAX_SCREENSHOT_BYTES + 1, 'canvas').ok, false);
  assert.equal(validateCanvasScreenshot('image/png', 1024, 'desktop-outside').ok, false);

  const fakeEmail = ['qa', 'example.test'].join('@');
  const fakeHost = ['git', 'hub.com'].join('');
  const fakeIp = ['10', '0', '0', '1'].join('.');
  const report = buildDevQaReport({
    leaseId: 'dqb_test0001',
    reportId: 'rep_0001',
    scenarioId: 'combat-immortal-hp0-detector',
    createdAtUtc: '2026-12-30T10:20:00Z',
    totalChecks: 4,
    passedChecks: 3,
    findings: [
      {
        severity: 'P1',
        code: 'ALIVE_HP_ZERO',
        messageEn: `Player ${fakeEmail} at ${fakeIp} saw HP=0 (ref ${fakeHost})`,
        messageVi: 'Nhân vật còn sống nhưng hiện HP=0',
        mapId: 2,
        coords: { x: 210, y: 40 },
        packets: many,
      },
    ],
  });

  assert.equal(report.summary.failed, 1);
  assert.equal(report.summary.p1, 1);
  assert.equal(report.findings[0].messageEn.includes(fakeEmail), false);
  assert.equal(report.findings[0].messageEn.includes(fakeIp), false);
  assert.equal(report.findings[0].messageEn.includes(fakeHost), false);
  assert.equal(report.findings[0].lastPacketsRedacted.length, MAX_REDACTED_PACKETS);

  assert.equal(buildReportUploadRequest('http://insecure.invalid/upload', report), null);
  assert.equal(buildReportUploadRequest('https://hnmo.au/api/dev-qa/reports', report)?.method, 'POST');
});

test('DQB-T07: devQaPanelView API client matches DevQaBotStudioEndpoints paths and fails closed', async () => {
  assert.equal(DEV_QA_STATUS_PATH, '/api/admin/devqa/status');
  assert.equal(DEV_QA_LEASE_PATH, '/api/admin/devqa/lease');
  assert.equal(DEV_QA_STOP_ALL_PATH, '/api/admin/devqa/stop-all');

  const closedStatus = await fetchDevQaStatus({
    fetchImpl: async () => new Response('{}', { status: 403 }),
  });
  assert.equal(closedStatus.featureAllowed, false);
  assert.equal(closedStatus.leaseValid, false);
  assert.equal(closedStatus.errorCode, 'http-403');

  const openStatus = await fetchDevQaStatus({
    fetchImpl: async () => new Response(JSON.stringify({
      featureAllowed: true,
      leaseValid: true,
      activeVisibleBots: 2,
      activeSwarmBots: 10,
    }), { status: 200 }),
  });
  assert.equal(openStatus.featureAllowed, true);
  assert.equal(openStatus.activeVisibleBots, 2);
  assert.equal(openStatus.activeSwarmBots, 10);

  assert.equal(await fetchDevQaLeaseEnvelope({ fetchImpl: async () => new Response('', { status: 403 }) }), null);
  assert.equal(
    await fetchDevQaLeaseEnvelope({ fetchImpl: async () => new Response('{"lease":"ok"}', { status: 200 }) }),
    '{"lease":"ok"}',
  );
  assert.equal(await postDevQaStopAll({ fetchImpl: async () => new Response('', { status: 500 }) }), null);
  assert.deepEqual(
    await postDevQaStopAll({ fetchImpl: async () => new Response('{"stoppedCount":3}', { status: 200 }) }),
    { stoppedCount: 3 },
  );
});
