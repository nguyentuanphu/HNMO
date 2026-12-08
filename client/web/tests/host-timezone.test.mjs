import { test } from 'node:test';
import assert from 'node:assert/strict';
import { getHostTimeZone, setHostTimeZone } from '../public/js/hostTimeZone.js';
import { websiteEventTime } from '../public/js/websiteEventTime.js';
import { formatSydneyTime } from '../public/js/giftBoxTexts.js';

test('client/web formatters follow configured host timezone and ignore invalid values', () => {
  const prev = getHostTimeZone();
  try {
    assert.equal(setHostTimeZone('Asia/Ho_Chi_Minh'), 'Asia/Ho_Chi_Minh');
    assert.equal(getHostTimeZone(), 'Asia/Ho_Chi_Minh');
    assert.equal(setHostTimeZone('Invalid/No_Such_Zone'), 'Asia/Ho_Chi_Minh');

    // 2026-11-16T13:00:00Z = 20:00 in Asia/Ho_Chi_Minh (+07:00), vs 00:00 (+1 day) in Sydney (+11:00)
    const eventFmt = websiteEventTime('2026-11-16T13:00:00Z', 'en', 'UTC');
    assert.ok(eventFmt);
    assert.match(eventFmt.sydney, /16 Nov 2026,\s*20:00/);
    assert.match(eventFmt.visitor, /16 Nov 2026,\s*13:00/);

    const giftFmt = formatSydneyTime('2026-11-16T13:00:00Z', 'en');
    assert.match(giftFmt, /16\/11\/2026.*08:00\s*pm/i);
  } finally {
    setHostTimeZone(prev);
  }
});
