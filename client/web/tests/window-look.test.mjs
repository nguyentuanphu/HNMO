import test from 'node:test';
import assert from 'node:assert/strict';
import {
  WINDOW_LOOK_PALETTES,
  applyApprovedWindowLook,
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

test('applyApprovedWindowLook styles inventory, character, docked-item, party, guild, quest, friends, and menu across all 4 realms', () => {
  const kinds = ['inventory', 'character', 'docked-item', 'party', 'guild', 'quest', 'friends', 'menu'];
  const seasons = ['s6', 'classic', 's9', 'arena'];
  for (const season of seasons) {
    for (const kind of kinds) {
      const classes = new Set();
      let insertedHtml = '';
      const styles = [];
      const panel = {
        classList: { add: (c) => classes.add(c) },
        querySelector: () => null,
        insertAdjacentHTML: (_pos, html) => { insertedHtml = html; },
      };
      const doc = {
        seasonNine: null,
        host: { shadowRoot: { append: (el) => styles.push(el.textContent ?? '') } },
        $: (sel) => (sel === '#panel' ? panel : null),
      };
      const origCreate = globalThis.document?.createElement;
      globalThis.document = {
        ...(globalThis.document ?? {}),
        createElement: () => ({ textContent: '' }),
      };
      try {
        applyApprovedWindowLook(doc, kind, season);
      } finally {
        if (origCreate) globalThis.document.createElement = origCreate;
      }
      assert.ok(classes.has('hnmo-approved-panel'), `${season}/${kind} missing class`);
      assert.ok(insertedHtml.includes('hnmo-approved-frame'), `${season}/${kind} missing SVG frame`);
      assert.ok(styles.length === 1 && styles[0].includes('--m3:'), `${season}/${kind} missing palette CSS`);
      if (kind !== 'inventory' && kind !== 'character') {
        assert.ok(!styles[0].includes('top: 394px'), `${season}/${kind} must not force Bag/Character button top:394px`);
      }
      if (kind === 'docked-item') {
        assert.ok(styles[0].includes('#their_gold_bg::before') && styles[0].includes('#mix_zen_bg::before'), 'Zen label must cover their_gold_bg and mix_zen_bg');
      }
    }
  }

  // Season 9 with a native Season 9 RML frame must be left untouched.
  const s9Classes = new Set();
  let s9Inserted = '';
  const s9Panel = {
    classList: { add: (c) => s9Classes.add(c) },
    querySelector: () => null,
    insertAdjacentHTML: (_pos, html) => { s9Inserted = html; },
  };
  applyApprovedWindowLook(
    { seasonNine: { width: 190, height: 429, top: 0 }, host: { shadowRoot: { append: () => {} } }, $: () => s9Panel },
    'inventory',
    's9',
  );
  assert.equal(s9Classes.size, 0);
  assert.equal(s9Inserted, '');
});
