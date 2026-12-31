import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {
  buildStatusUrl,
  describeAfkError,
  formatExpPerHour,
  getAfkCompanionLabels,
  nextLootPreset,
  percent,
} from '../public/js/ui/afkCompanionModel.js';

test('MAFK-AM-01: afk-companion.html contains zero 3D canvas or Three.js dependencies', () => {
  const html = fs.readFileSync(new URL('../public/afk-companion.html', import.meta.url), 'utf8');
  assert.equal(/<canvas/i.test(html), false, 'must not include a 3D canvas');
  assert.equal(/three(\.min)?\.js/i.test(html), false, 'must not load Three.js');
  assert.match(html, /afkCompanionEntry\.js/);
  assert.match(html, /orientation:\s*landscape/);
});

test('MAFK-AM-01: no invented sample character or fake loot remains in source', () => {
  const model = fs.readFileSync(new URL('../src/ui/afkCompanionModel.ts', import.meta.url), 'utf8');
  const entry = fs.readFileSync(new URL('../src/afkCompanionEntry.ts', import.meta.url), 'utf8');
  for (const forbidden of ['createSampleAfkSnapshot', 'KnightDemo', 'Box of Kundun']) {
    assert.equal(model.includes(forbidden), false, `model must not contain ${forbidden}`);
    assert.equal(entry.includes(forbidden), false, `entry must not contain ${forbidden}`);
  }
  assert.match(model, /\/portal\/afk-companion\/status/);
  assert.match(entry, /buildStatusUrl\(/);
  assert.match(entry, /\/portal\/afk-companion\/action/);
  assert.match(entry, /\/account\.html\?play=1/);
});

test('MAFK-AM-01: EN/VI labels, error descriptions, URL builder, and loot preset cycling work', () => {
  const en = getAfkCompanionLabels('en');
  const vi = getAfkCompanionLabels('vi');
  assert.equal(en.btnSafeTown, 'Safe Town');
  assert.equal(vi.btnSafeTown, 'Về thành an toàn');
  assert.match(en.alertsPageOpenNote, /while this page is open/i);
  assert.match(vi.alertsPageOpenNote, /khi trang này đang mở/i);

  assert.equal(describeAfkError('unauthorized', 'en'), en.errorMessages.unauthorized);
  assert.equal(describeAfkError('offlevel_blocked_by_host_policy', 'vi'), vi.errorMessages.offlevel_blocked_by_host_policy);
  assert.equal(describeAfkError(null, 'en'), en.noAnswer);

  assert.equal(buildStatusUrl('s9', 'MyHero'), '/portal/afk-companion/status?realm=s9&character=MyHero');
  assert.equal(buildStatusUrl('s6', null), '/portal/afk-companion/status?realm=s6');

  assert.equal(percent(1480, 1850), 80);
  assert.equal(percent(0, 0), 0);
  assert.equal(formatExpPerHour(12_480_000), '12.48M');
  assert.equal(formatExpPerHour(45_200), '45.2K');

  assert.equal(nextLootPreset('default', ['default', 'jewels_only', 'exc_ancient']), 'jewels_only');
  assert.equal(nextLootPreset('exc_ancient', ['default', 'jewels_only', 'exc_ancient']), 'default');
  assert.equal(nextLootPreset('default', []), null);
});
