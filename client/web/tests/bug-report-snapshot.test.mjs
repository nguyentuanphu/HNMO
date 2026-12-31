import assert from 'node:assert/strict';
import test from 'node:test';
import {
  BUG_REPORT_LABELS,
  ConsoleErrorRingBuffer,
  MAX_CONSOLE_ERRORS,
  buildBugReportSnapshot,
  redactBugReportSecrets,
} from '../src/ui/bugReportDiagnostics.ts';

test('redactBugReportSecrets strips cookies, Bearer/session tokens, emails, and passwords', () => {
  const raw = [
    'Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.secret.sig',
    'Cookie: hnmo_session=abc123; theme=dark',
    'password=MySecretPassword token=tok_999 HNMO_LOGIN_TICKET=tkt_123 apiKey=key_456',
    'Failed login for player.one@example.com',
  ].join('\n');

  const clean = redactBugReportSecrets(raw);
  assert.doesNotMatch(clean, /eyJhbGciOiJIUzI1NiJ9/);
  assert.doesNotMatch(clean, /hnmo_session=abc123/);
  assert.doesNotMatch(clean, /MySecretPassword/);
  assert.doesNotMatch(clean, /tok_999/);
  assert.doesNotMatch(clean, /tkt_123/);
  assert.doesNotMatch(clean, /key_456/);
  assert.doesNotMatch(clean, /player\.one@example\.com/);
  assert.match(clean, /<redacted>/);
  assert.match(clean, /<email>/);
});

test('ConsoleErrorRingBuffer caps at last 20 sanitized errors', () => {
  const ring = new ConsoleErrorRingBuffer();
  for (let i = 1; i <= 25; i++) {
    ring.push(`Error #${i} password=secret${i}`);
  }
  const list = ring.snapshot();
  assert.equal(list.length, MAX_CONSOLE_ERRORS);
  assert.equal(list[0], 'Error #6 password=<redacted>');
  assert.equal(list[19], 'Error #25 password=<redacted>');

  ring.clear();
  assert.deepEqual(ring.snapshot(), []);
});

test('buildBugReportSnapshot caps errors, formats viewport, and emits EN/VI summary labels', () => {
  const errors = Array.from({ length: 30 }, (_, i) => `err-${i + 1} alice@example.com`);
  const enSnap = buildBugReportSnapshot({
    clientVersion: '1.1.0',
    realmName: 'Origin-2',
    seasonId: 's6',
    viewportWidth: 390,
    viewportHeight: 844,
    webglRenderer: 'ANGLE SwiftShader',
    language: 'en',
    recentErrors: errors,
  });
  assert.equal(enSnap.viewport, '390x844');
  assert.equal(enSnap.recentErrors.length, 20);
  assert.equal(enSnap.recentErrors[0], 'err-11 <email>');
  assert.match(enSnap.summaryLabel, /^Diagnostic snapshot ready: Origin-2 \(s6, 390x844, 20 err\)$/);

  const viSnap = buildBugReportSnapshot({
    clientVersion: '1.1.0',
    realmName: 'Origin-2',
    seasonId: 's6',
    viewportWidth: 1280,
    viewportHeight: 720,
    webglRenderer: 'ANGLE Metal',
    language: 'vi',
    recentErrors: [],
  });
  assert.match(viSnap.summaryLabel, new RegExp(`^${BUG_REPORT_LABELS.vi.summaryPrefix}`));
  assert.equal(BUG_REPORT_LABELS.vi.title, 'Báo lỗi (Alt+B)');
});
