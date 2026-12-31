import assert from 'node:assert/strict';
import test from 'node:test';
import { DEV_QA_LEASE_DOMAIN, DEV_QA_SWITCH } from '../public/js/devqa/devQaPanel.js';
import { mountDevQaPanel, resolveDevQaGateInput } from '../public/js/devqa/devQaPanelView.js';

const NOW = Date.parse('2026-12-31T08:00:00Z');
const VALID_LEASE = {
  leaseId: 'dqb_wire0001',
  domain: DEV_QA_LEASE_DOMAIN,
  featureSwitch: DEV_QA_SWITCH,
  issuedAtUtc: '2026-12-31T07:00:00Z',
  expiresAtUtc: '2027-01-01T07:00:00Z',
  revoked: false,
  maxVisibleBots: 5,
  maxSwarmBots: 50,
  allowIsolatedTestSpeedMultiplier: false,
  isIsolatedTestMode: false,
  signatureVerified: true,
};

test('resolveDevQaGateInput fails closed for missing or invalid inputs', () => {
  const empty = resolveDevQaGateInput(undefined);
  assert.equal(empty.masterSwitchEnabled, false);
  assert.equal(empty.lease, null);

  const valid = resolveDevQaGateInput({
    masterSwitchEnabled: true,
    lease: VALID_LEASE,
    nowMs: NOW,
  });
  assert.equal(valid.masterSwitchEnabled, true);
  assert.equal(valid.lease?.leaseId, 'dqb_wire0001');
});

test('mountDevQaPanel renders zero DOM and ignores toggle when lease or switch is missing', () => {
  const handleNoLease = mountDevQaPanel({
    gateInput: { masterSwitchEnabled: true, lease: null, nowMs: NOW },
    locale: () => 'en',
  });
  assert.equal(handleNoLease.isAllowed, false);
  assert.equal(handleNoLease.toggle(), false);
  assert.equal(handleNoLease.getState().buttonRendered, false);

  const handleOff = mountDevQaPanel({
    gateInput: { masterSwitchEnabled: false, lease: VALID_LEASE, nowMs: NOW },
    locale: () => 'vi',
  });
  assert.equal(handleOff.isAllowed, false);
  assert.equal(handleOff.toggle(), false);
  handleOff.dispose();
});
