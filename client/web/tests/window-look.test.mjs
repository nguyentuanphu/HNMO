import test from 'node:test';
import assert from 'node:assert/strict';
import {
  WINDOW_LOOK_PALETTES,
  buildApprovedFrameSvg,
  buildApprovedHeadSvg,
  resolveWindowLookSeason,
} from '../public/js/ui/windowLook.js';

test('windowLook resolves seasons and emits crisp SVG frame and header for s6, classic, s9, and arena', () => {
  assert.equal(resolveWindowLookSeason('s6'), 's6');
  assert.equal(resolveWindowLookSeason('arena'), 's6');
  assert.equal(resolveWindowLookSeason('classic'), 'classic');
  assert.equal(resolveWindowLookSeason('s9'), 's9');

  const s6 = WINDOW_LOOK_PALETTES.s6;
  assert.equal(s6.title, '#ffffff');
  assert.equal(s6.lab, '#ffffff');
  assert.equal(s6.p1, '#2f6390');

  const frameSvg = buildApprovedFrameSvg(s6);
  assert.ok(frameSvg.includes('viewBox="0 0 418 952"'));
  assert.ok(frameSvg.includes(s6.m5));
  assert.ok(frameSvg.includes(s6.p1));

  const headSvg = buildApprovedHeadSvg(s6);
  assert.ok(headSvg.includes('viewBox="0 0 314 50"'));
  assert.ok(headSvg.includes(s6.a1));
});
