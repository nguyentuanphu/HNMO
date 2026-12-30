import assert from 'node:assert/strict';
import test from 'node:test';
import {
  CROSS_HOST_DISCLAIMER_STORAGE_KEY,
  CROSS_HOST_DISCLAIMER_VERSION,
  buildDisclaimerModalModel,
  canEnterCrossHostArena,
  createConsentRecord,
  hasValidCurrentConsent,
  parseConsentRecord,
  serializeConsentRecord,
} from '../public/js/ui/crossHostDisclaimerModal.js';
import { evaluateCrossHostVenueGate } from '../public/js/ui/wave2SchemaContracts.js';

const GATE_OFF = evaluateCrossHostVenueGate({
  hubMasterGateState: 'off',
  enabled: false,
  hostOptInEnabled: false,
});

const GATE_ON = evaluateCrossHostVenueGate({
  hubMasterGateState: 'on',
  enabled: true,
  hostOptInEnabled: true,
});

test('stays hidden and blocks entry when Cross-Host Arena gate is OFF', () => {
  const modal = buildDisclaimerModalModel(GATE_OFF, null, 'en');
  assert.equal(modal.visible, false);

  const entry = canEnterCrossHostArena(GATE_OFF, null, true, 'en');
  assert.equal(entry.canEnter, false);
  assert.equal(entry.reason, 'gate-closed');
});

test('provides complete EN + VI disclaimer copy covering all 3 mandatory clauses', () => {
  const en = buildDisclaimerModalModel(GATE_ON, null, 'en');
  assert.equal(en.visible, true);
  assert.equal(en.sections.length, 3);
  assert.ok(en.sections[0].body.includes('temporary clone'));
  assert.ok(en.sections[0].body.includes('Zero items or Zen'));
  assert.ok(en.sections[1].body.includes('Equalized'));
  assert.ok(en.sections[2].body.includes('as-is'));

  const vi = buildDisclaimerModalModel(GATE_ON, null, 'vi');
  assert.equal(vi.visible, true);
  assert.equal(vi.sections.length, 3);
  assert.ok(vi.sections[0].body.includes('bản sao tạm thời'));
  assert.ok(vi.sections[1].body.includes('Equalized'));
  assert.ok(vi.sections[2].body.includes('as-is'));
});

test('fails closed without checkbox consent and persists versioned UTC consent record', () => {
  assert.equal(CROSS_HOST_DISCLAIMER_STORAGE_KEY, 'hnmo.crossHost.disclaimerConsent');

  // Unchecked box blocks entry.
  const blocked = canEnterCrossHostArena(GATE_ON, null, false, 'en');
  assert.equal(blocked.canEnter, false);
  assert.equal(blocked.reason, 'consent-required');

  // Checked box grants entry and emits versioned UTC record.
  const fixedTime = '2026-12-30T00:45:00.000Z';
  const accepted = canEnterCrossHostArena(GATE_ON, null, true, 'vi', fixedTime);
  assert.equal(accepted.canEnter, true);
  assert.equal(accepted.consentRecord?.version, CROSS_HOST_DISCLAIMER_VERSION);
  assert.equal(accepted.consentRecord?.acceptedAtUtc, fixedTime);
  assert.equal(accepted.consentRecord?.locale, 'vi');

  // Round-trip persistence.
  const parsed = parseConsentRecord(serializeConsentRecord(accepted.consentRecord));
  assert.deepEqual(parsed, accepted.consentRecord);
  assert.equal(hasValidCurrentConsent(parsed), true);
  assert.equal(buildDisclaimerModalModel(GATE_ON, parsed, 'vi').visible, false);

  // Stale version or corrupt JSON requires fresh consent.
  const stale = createConsentRecord('en', fixedTime);
  stale.version = 0;
  assert.equal(hasValidCurrentConsent(stale), false);
  assert.equal(parseConsentRecord('corrupt-json'), null);
  assert.equal(parseConsentRecord('{"version":0,"acceptedAtUtc":"bad"}'), null);
});
