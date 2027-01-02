import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  SHARED_WINDOW_ART,
  WINDOW_LOOK_PALETTES,
  applyApprovedWindowLook,
  resolveWindowLookSeason,
} from '../public/js/ui/windowLook.js';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const dataRoot = path.resolve(__dirname, '../../src/bin/Data');

test('windowLook resolves seasons and points to existing shared theme art PNGs for s6, classic, s9, and arena', () => {
  assert.equal(resolveWindowLookSeason('s6'), 's6');
  assert.equal(resolveWindowLookSeason('arena'), 's6');
  assert.equal(resolveWindowLookSeason('classic'), 'classic');
  assert.equal(resolveWindowLookSeason('s9'), 's9');

  const s6 = WINDOW_LOOK_PALETTES.s6;
  assert.equal(s6.title, '#ffffff');
  assert.equal(s6.lab, '#ffffff');
  assert.equal(s6.p1, '#2f6390');

  for (const season of ['s6', 'classic', 's9']) {
    const art = SHARED_WINDOW_ART[season];
    for (const url of Object.values(art)) {
      assert.ok(url.startsWith('/data/Interface/RmlUi/themes/'), `Expected shared theme path: ${url}`);
      const diskPath = path.join(dataRoot, url.slice('/data/'.length));
      assert.equal(fs.existsSync(diskPath), true, `Missing shared art asset: ${diskPath}`);
    }
  }
});

test('applyApprovedWindowLook styles inventory, character, docked-item, party, guild, quest, friends, and menu with shared PNG art, and leaves Season 9 its own frame', () => {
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
      if (season === 's9') {
        // Season 9 draws its own frame and buttons (seasonNineLayout / seasonNineFallback); a second frame must not appear.
        assert.equal(classes.has('hnmo-approved-panel'), false, `${season}/${kind} must keep its own frame`);
        assert.equal(insertedHtml, '', `${season}/${kind} must not get a second frame`);
        assert.equal(styles.length, 0, `${season}/${kind} must not get the palette CSS`);
        continue;
      }
      assert.ok(classes.has('hnmo-approved-panel'), `${season}/${kind} missing class`);
      assert.ok(insertedHtml.includes('hnmo-approved-frame'), `${season}/${kind} missing shared frame`);
      assert.ok(insertedHtml.includes('/data/Interface/RmlUi/themes/'), `${season}/${kind} missing shared PNG path`);
      assert.ok(styles.length === 1 && styles[0].includes('--m3:'), `${season}/${kind} missing palette CSS`);
    }
  }
});

test('applyApprovedWindowLook skips inserting a second frame when #panel or child decorator styles already use a shared theme frame', () => {
  for (const frameName of ['frame_steel_s6.png', 'frame_brass_classic.png', 'frame_bronze_s9.png']) {
    let inserted = false;
    const panel = {
      style: { backgroundImage: `url("/data/Interface/RmlUi/themes/legacy/art/${frameName}")` },
      classList: { add: () => {}, contains: () => false },
      hasAttribute: () => false,
      querySelector: () => null,
      insertAdjacentHTML: () => { inserted = true; },
    };
    const doc = {
      seasonNine: null,
      host: { shadowRoot: { append: () => {}, querySelectorAll: () => [] } },
      $: (sel) => (sel === '#panel' ? panel : null),
    };
    applyApprovedWindowLook(doc, 'docked-item', 's6');
    assert.equal(inserted, false, `Expected no second frame when ${frameName} is already on #panel`);
  }

  for (const [kind, docName] of [['quest', 'my_quest_info'], ['friends', 'friend_shell']]) {
    let inserted = false;
    const panel = {
      classList: { add: () => {}, contains: () => false },
      hasAttribute: () => false,
      querySelector: () => null,
      insertAdjacentHTML: () => { inserted = true; },
    };
    const themedStyle = {
      textContent: `/* ${docName} */ .s6-frame { background-image: url("/data/Interface/RmlUi/themes/legacy/art/frame_steel_s6.png"); }`,
    };
    const doc = {
      seasonNine: null,
      host: { shadowRoot: { append: () => {}, querySelectorAll: () => [themedStyle] } },
      $: (sel) => (sel === '#panel' ? panel : null),
    };
    applyApprovedWindowLook(doc, kind, 's6');
    assert.equal(inserted, false, `Expected exactly one frame for themed ${docName}`);
  }
});
